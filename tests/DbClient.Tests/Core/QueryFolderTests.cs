using System.Text;
using DbClient.Core.Services;

namespace DbClient.Tests.Core;

public sealed class QueryFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dbclient-queries-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private string Put(string text, params string[] parts)
    {
        var path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Outline(QueryItem item) => item.IsFolder ? $"{item.Name}({string.Join(",", item.Children.Select(Outline))})" : item.Name;

    [Fact]
    public void Scan_ListsQueries_FoldersFirst_InNaturalOrder()
    {
        Put("", "10 last.sql");
        Put("", "2 first.SQL");
        Put("", "reports", "b.sql");
        Put("", "reports", "notes.txt");
        Put("", "src", "deep", "code.cs");
        Put("", ".git", "hidden.sql");
        Directory.CreateDirectory(At("empty"));

        var scan = QueryFolder.Scan(_root, TestContext.Current.CancellationToken);
        Assert.True(scan.IsComplete);
        Assert.Equal($"{Path.GetFileName(_root)}(empty(),reports(b.sql),2 first.SQL,10 last.sql)", Outline(scan.Root));
    }

    [Fact]
    public void Scan_MissingFolder_Throws() =>
        Assert.Throws<DirectoryNotFoundException>(() => QueryFolder.Scan(At("gone"), TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("orders", true)]
    [InlineData("v1.2 final.sql", true)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData(".sql", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("..\\up", false)]
    [InlineData("C:x", false)]
    [InlineData("con.sql", false)]
    [InlineData("dot.", false)]
    public void NameProblem_RefusesNamesThatLeaveTheFolderOrFail(string name, bool ok) => Assert.Equal(ok, QueryFolder.NameProblem(name) is null);

    [Fact]
    public void Create_AddsTheExtension_AndNeverOverwrites()
    {
        var path = QueryFolder.CreateFile(_root, " report.v2 ", "select 1");
        Assert.Equal(At("report.v2.sql"), path);
        var ex = Assert.Throws<IOException>(() => QueryFolder.CreateFile(_root, "REPORT.V2.SQL", "other"));
        Assert.Contains("already exists", ex.Message);
        Assert.Equal("select 1", File.ReadAllText(path));
    }

    [Fact]
    public void Move_RenamesAndMoves_ButNeverOverwritesOrNests()
    {
        var a = Put("a", "a.sql");
        Put("b", "sub", "b.sql");
        Assert.Throws<IOException>(() => QueryFolder.Move(a, At("sub"), "b"));
        Assert.Throws<IOException>(() => QueryFolder.Move(At("sub"), At("sub"), "sub"));
        Assert.Equal("b", File.ReadAllText(At("sub", "b.sql")));

        Assert.Equal(At("sub", "c.sql"), QueryFolder.Move(a, At("sub"), "c"));
        Assert.Equal("a", File.ReadAllText(At("sub", "c.sql")));
        Assert.False(File.Exists(a));
    }

    [Fact]
    public void Move_CanChangeOnlyTheCase()
    {
        QueryFolder.Move(Put("", "orders.sql"), _root, "Orders");
        Put("", "sub", "x.sql");
        QueryFolder.Move(At("sub"), _root, "Sub");
        Assert.Equal(["Sub", "Orders.sql"], QueryFolder.Scan(_root, TestContext.Current.CancellationToken).Root.Children.Select(c => c.Name));
    }

    [Fact]
    public void Rebase_ChangesOnlyPathsInside()
    {
        Assert.Equal(At("new", "x.sql"), QueryFolder.Rebase(At("OLD", "x.sql"), At("old"), At("new")));
        Assert.Equal(At("new"), QueryFolder.Rebase(At("old"), At("old"), At("new")));
        Assert.Null(QueryFolder.Rebase(At("older", "x.sql"), At("old"), At("new")));
    }

    [Theory]
    [InlineData("utf-8", false)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", true)]
    [InlineData("windows-1252", false)]
    public void Write_KeepsTheEncodingAndLineEndings(string name, bool mark)
    {
        var encoding = name == "windows-1252" ? CodePagesEncodingProvider.Instance.GetEncoding(1252)!
            : name == "utf-16" ? new UnicodeEncoding(false, mark) : (Encoding)new UTF8Encoding(mark);
        byte[] Bytes(string text) => [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
        var path = At("café.sql");
        File.WriteAllBytes(path, Bytes("select 'café'\nfrom t\r\n"));

        var read = QueryFolder.Read(path);
        Assert.Equal("select 'café'\nfrom t\r\n", read.Text);
        var written = QueryFolder.Write(path, read.Text + "-- é");
        Assert.Equal(Bytes("select 'café'\nfrom t\r\n-- é"), File.ReadAllBytes(path));
        Assert.Equal(written.Hash, QueryFolder.Read(path).Hash);
    }

    [Fact]
    public void Write_UsesUtf8WhenTheOldEncodingCantHoldTheText()
    {
        var path = At("old.sql");
        File.WriteAllBytes(path, [0x27, 0xE9, 0x27]);
        QueryFolder.Write(path, "'日本'");
        Assert.Equal("'日本'", QueryFolder.Read(path).Text);
    }
}
