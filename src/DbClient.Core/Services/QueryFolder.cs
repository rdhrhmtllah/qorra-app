using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DbClient.Core.Services;

public sealed record QueryItem(string Path, string Name, bool IsFolder, IReadOnlyList<QueryItem> Children);

public sealed record QueryScan(QueryItem Root, bool IsComplete);

public sealed record QueryText(string Text, string Hash, DateTime Modified);

public static class QueryFolder
{
    public const string Extension = ".sql";
    public const long MaxFileSize = 10 * 1024 * 1024;

    private const int MaxFiles = 5000;
    private const int MaxFolders = 20000;

    private static readonly StringComparer ByName =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static bool IsInside(string folder, string path) =>
        Same(folder, path) || path.StartsWith(WithSeparator(folder), StringComparison.OrdinalIgnoreCase);

    public static string? Rebase(string path, string from, string to) =>
        Same(path, from) ? to : IsInside(from, path) ? WithSeparator(to) + path[WithSeparator(from).Length..] : null;

    private static string WithSeparator(string folder) =>
        Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

    public static bool IsQuery(string path) => Same(Path.GetExtension(path), Extension);

    public static string FileName(string name)
    {
        name = name.Trim();
        return IsQuery(name) ? name : name + Extension;
    }

    public static string? NameProblem(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Same(name, Extension)) return "Type a name.";
        if (name.IndexOfAny(Invalid) >= 0 || name.Any(char.IsControl)) return "A name can't contain \\ / : * ? \" < > or |.";
        if (name.StartsWith('.')) return "A name can't start with a dot.";
        if (name.EndsWith('.')) return "A name can't end with a dot.";
        if (Reserved.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase)) return $"{name} is a name Windows keeps for itself.";
        return name.Length > 200 ? "That name is too long." : null;
    }

    public static QueryScan Scan(string root, CancellationToken ct)
    {
        var (files, folders) = (0, 0);
        var complete = true;
        var children = Read(new DirectoryInfo(root), out _);
        return new QueryScan(new QueryItem(root, DisplayName(root), true, children), complete);

        List<QueryItem> Read(DirectoryInfo folder, out bool hasOther)
        {
            ct.ThrowIfCancellationRequested();
            hasOther = false;
            var (inner, queries) = (new List<QueryItem>(), new List<QueryItem>());
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry.Name.StartsWith('.') || (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (entry is DirectoryInfo directory)
                {
                    if (directory.LinkTarget is not null) continue;
                    if (folders >= MaxFolders || files >= MaxFiles) { complete = false; continue; }
                    folders++;
                    List<QueryItem> items;
                    bool other;
                    try { items = Read(directory, out other); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    if (items.Count > 0 || !other) inner.Add(new QueryItem(directory.FullName, directory.Name, true, items));
                    else hasOther = true;
                }
                else if (!IsQuery(entry.Name)) hasOther = true;
                else if (files >= MaxFiles) complete = false;
                else
                {
                    files++;
                    queries.Add(new QueryItem(entry.FullName, entry.Name, false, []));
                }
            }
            return [.. inner.OrderBy(i => i.Name, ByName), .. queries.OrderBy(i => i.Name, ByName)];
        }
    }

    public static string DisplayName(string folder) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } name ? name : folder;

    public static string CreateFile(string folder, string name, string text)
    {
        var path = Path.Combine(folder, FileName(name));
        ThrowIfTaken(path);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(new UTF8Encoding(false).GetBytes(text));
        return path;
    }

    public static string CreateFolder(string folder, string name)
    {
        var path = Path.Combine(folder, name.Trim());
        ThrowIfTaken(path);
        Directory.CreateDirectory(path);
        return path;
    }

    public static string Move(string path, string folder, string name)
    {
        var isFolder = Directory.Exists(path);
        var target = Path.Combine(folder, isFolder ? name.Trim() : FileName(name));
        if (path == target) return path;
        if (isFolder && !Same(path, target) && IsInside(path, folder)) throw new IOException("A folder can't be moved into itself.");
        if (!Same(path, target)) ThrowIfTaken(target);
        if (isFolder) Directory.Move(path, target);
        else File.Move(path, target);
        return target;
    }

    private static void ThrowIfTaken(string path)
    {
        if (Path.Exists(path)) throw new IOException($"{Path.GetFileName(path)} already exists in {DisplayName(Path.GetDirectoryName(path)!)}.");
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static QueryText Read(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileSize) throw new IOException($"{info.Name} is larger than {MaxFileSize / 1024 / 1024} MB.");
        var modified = info.LastWriteTimeUtc;
        var text = Decode(File.ReadAllBytes(path)).Text;
        return new QueryText(text, Hash(text), modified);
    }

    public static QueryText Write(string path, string text)
    {
        var encoding = File.Exists(path) ? Decode(File.ReadAllBytes(path)).Encoding : new UTF8Encoding(false);
        if (encoding.GetString(encoding.GetBytes(text)) != text) encoding = new UTF8Encoding(false);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text, encoding);
        return new QueryText(text, Hash(text), File.GetLastWriteTimeUtc(path));
    }

    private static (string Text, Encoding Encoding) Decode(byte[] bytes)
    {
        Encoding[] marked = [new UTF8Encoding(true), new UTF32Encoding(false, true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true)];
        if (marked.FirstOrDefault(e => bytes.AsSpan().StartsWith(e.Preamble)) is { } found)
            return (found.GetString(bytes, found.Preamble.Length, bytes.Length - found.Preamble.Length), found);
        try { return (new UTF8Encoding(false, true).GetString(bytes), new UTF8Encoding(false)); }
        catch (DecoderFallbackException) { }
        var ansi = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        return (ansi.GetString(bytes), ansi);
    }
}
