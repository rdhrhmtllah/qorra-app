using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbClient.Core.Models;
using DbClient.Core.Services;

namespace DbClient.ViewModels;

public partial class MainViewModel
{
    private static event Action<string, string>? QueryPathChanged;

    private List<FileSystemWatcher> _queryWatchers = [];
    private CancellationTokenSource? _queryScan;
    private HashSet<string>? _expandedBeforeSearch;
    private readonly UiTimer _queryRefresh = new(TimeSpan.FromMilliseconds(300));

    public Func<string?, string?>? PickQueryFolder { get; set; }

    public ObservableCollection<QueryNode> QueryRoots { get; } = [];

    [ObservableProperty]
    public partial bool IsQueriesOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoQueryMatches))]
    public partial string QuerySearch { get; set; } = "";

    [ObservableProperty]
    public partial string? QueriesError { get; private set; }

    [ObservableProperty]
    public partial string? QueriesNotice { get; private set; }

    [ObservableProperty]
    public partial bool HasQueryFolder { get; private set; }

    public bool HasNoQueryMatches => QuerySearch.Trim().Length > 0 && QueryRoots.All(r => r.IsHidden);

    public double QueriesWidth
    {
        get => _settings.QueriesWidth;
        set
        {
            if (_settings.QueriesWidth == value) return;
            _settings.QueriesWidth = value;
            SaveSettings();
        }
    }

    public QueryNode? SelectedQuery => QueryRoots.SelectMany(r => r.All()).FirstOrDefault(n => n.IsSelected);

    private void InitQueries()
    {
        HasQueryFolder = _settings.QueryFolder is not null;
        IsQueriesOpen = _settings.QueriesOpen;
        _queryRefresh.Tick += (_, _) => _ = RefreshQueriesAsync();
        QueryPathChanged += OnQueryPathChanged;
    }

    private void DetachQueries()
    {
        QueryPathChanged -= OnQueryPathChanged;
        StopQueries();
    }

    private void StopQueries()
    {
        _queryRefresh.Stop();
        _queryScan?.Cancel();
        foreach (var watcher in _queryWatchers) watcher.Dispose();
        _queryWatchers = [];
        QueryRoots.Clear();
    }

    partial void OnIsQueriesOpenChanged(bool value)
    {
        if (_settings.QueriesOpen != value)
        {
            _settings.QueriesOpen = value;
            SaveSettings();
        }
        if (value) LoadQueries();
        else StopQueries();
    }

    [RelayCommand]
    private void ToggleQueries() => IsQueriesOpen = !IsQueriesOpen;

    private void OnQuerySettingsChanged()
    {
        HasQueryFolder = _settings.QueryFolder is not null;
        if (QueryFolder.Same(_settings.QueryFolder, QueryRoots.FirstOrDefault()?.Path)) UpdateQueryLinks();
        else LoadQueries();
    }

    private void LoadQueries()
    {
        if (!IsQueriesOpen || ActiveConnection is null || _detached) return;
        if (QueryRoots.Count > 0 && QueryFolder.Same(_settings.QueryFolder, QueryRoots[0].Path)) return;
        StopQueries();
        (QueriesError, QueriesNotice) = (null, null);
        if (_settings.QueryFolder is { } root) _ = RefreshQueriesAsync(root);
    }

    [RelayCommand]
    private Task RefreshQueriesAsync() => _settings.QueryFolder is { } root ? RefreshQueriesAsync(root) : Task.CompletedTask;

    private async Task RefreshQueriesAsync(string root)
    {
        _queryRefresh.Stop();
        if (!IsQueriesOpen || _detached) return;
        _queryScan?.Cancel();
        var scan = _queryScan = new CancellationTokenSource();
        QueryScan found;
        try { found = await Task.Run(() => QueryFolder.Scan(root, scan.Token), scan.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (scan.IsCancellationRequested) return;
            StopQueries();
            QueriesError = ex is DirectoryNotFoundException ? $"{root} wasn't found." : ex.Message;
            return;
        }
        if (scan.IsCancellationRequested || _detached) return;
        QueriesError = null;
        QueriesNotice = !found.IsComplete ? "This folder is very large, so not every file is listed."
            : found.Root.Children.Count == 0 ? "No .sql files yet" : null;
        if (QueryRoots.FirstOrDefault() is not { } node || !QueryFolder.Same(node.Path, root))
        {
            QueryRoots.Clear();
            QueryRoots.Add(node = new QueryNode(found.Root, null) { IsExpanded = true });
        }
        node.Update(found.Root);
        UpdateQueryLinks();
        FilterQueries();
        if (_queryWatchers.Count == 0)
        {
            WatchQueries(root);
            SelectQueryOf(SelectedTab);
        }
        await CheckOpenFilesAsync();
    }

    private void WatchQueries(string root)
    {
        FileSystemWatcher Watch(string filter, NotifyFilters notify)
        {
            var watcher = new FileSystemWatcher(root, filter) { IncludeSubdirectories = true, NotifyFilter = notify };
            void Changed(object? sender, FileSystemEventArgs e)
            {
                if (e.Name?.Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith('.')) == true) return;
                _ui.Post(_ => ScheduleQueryRefresh(watcher), null);
            }
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Changed += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, _) => _ui.Post(_ => ScheduleQueryRefresh(watcher), null);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        try
        {
            _queryWatchers.Add(Watch("*" + QueryFolder.Extension, NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size));
            _queryWatchers.Add(Watch("*", NotifyFilters.DirectoryName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorLog.Unexpected("Watch query folder", ex);
        }
    }

    private void ScheduleQueryRefresh(FileSystemWatcher watcher)
    {
        if (!_queryWatchers.Contains(watcher)) return;
        _queryRefresh.Stop();
        _queryRefresh.Start();
    }

    partial void OnQuerySearchChanged(string value) => FilterQueries();

    private void FilterQueries()
    {
        var terms = Terms(QuerySearch);
        if (QueryRoots.FirstOrDefault() is { } root)
        {
            if (terms.Length == 0)
            {
                foreach (var node in root.All())
                {
                    node.IsHidden = false;
                    if (_expandedBeforeSearch is { } expanded) node.IsExpanded = node.IsRoot || expanded.Contains(node.Path);
                }
                _expandedBeforeSearch = null;
            }
            else
            {
                _expandedBeforeSearch ??= [.. root.All().Where(n => n.IsExpanded).Select(n => n.Path)];
                Show(root);
            }

            bool Show(QueryNode node)
            {
                var path = node.Path[root.Path.Length..];
                var match = !node.IsRoot && terms.All(t => path.Contains(t, StringComparison.OrdinalIgnoreCase));
                var inner = false;
                foreach (var child in node.Children) inner |= Show(child);
                node.IsHidden = !match && !inner;
                if (inner) node.IsExpanded = true;
                return match || inner;
            }
        }
        OnPropertyChanged(nameof(HasNoQueryMatches));
    }

    private ConnectionProfile? OwnLink(string path)
    {
        var id = _settings.QueryLinks.FirstOrDefault(l => QueryFolder.Same(l.Key, path)).Value;
        return id == default ? null : Connections.FirstOrDefault(c => c.Id == id);
    }

    public ConnectionProfile? LinkFor(string path)
    {
        if (_settings.QueryFolder is not { } root || !QueryFolder.IsInside(root, path)) return null;
        for (var at = path; at is not null && QueryFolder.IsInside(root, at); at = Path.GetDirectoryName(at))
            if (OwnLink(at) is { } link) return link;
        return null;
    }

    private void UpdateQueryLinks()
    {
        foreach (var node in QueryRoots.SelectMany(r => r.All())) node.Link = OwnLink(node.Path);
    }

    public void LinkQuery(QueryNode node, ConnectionProfile? profile) => ChangeLinks(links =>
    {
        links.RemoveAll(l => QueryFolder.Same(l.Key, node.Path));
        if (profile is not null) links.Add(new(node.Path, profile.Id));
    });

    private void ChangeLinks(Action<List<KeyValuePair<string, Guid>>> change)
    {
        var links = _settings.QueryLinks.ToList();
        change(links);
        if (links.SequenceEqual(_settings.QueryLinks)) return;
        ChangeSettings(s => s.QueryLinks = links.DistinctBy(l => l.Key).ToDictionary());
    }

    [RelayCommand]
    private void ChooseQueryFolder()
    {
        if (PickQueryFolder?.Invoke(_settings.QueryFolder) is not { } folder) return;
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        QuerySearch = "";
        ChangeSettings(s => s.QueryFolder = folder);
    }

    private QueryTabViewModel? TabForFile(string path) =>
        AllTabs.OfType<QueryTabViewModel>().FirstOrDefault(t => QueryFolder.Same(t.FilePath, path));

    private void ShowTab(ResultTabViewModel tab)
    {
        if (!Tabs.Contains(tab) && _parked.FirstOrDefault(p => p.Value.Tabs.Contains(tab)) is { Key: { } database, Value: { } parked })
        {
            parked.Selected = tab;
            CurrentDatabase = database;
        }
        if (Tabs.Contains(tab)) SelectedTab = tab;
    }

    [RelayCommand]
    private Task OpenQueryFileAsync(QueryNode? node) => node is { IsFolder: false } ? OpenFileAsync(node.Path) : Task.CompletedTask;

    public Task OpenFileAsync(string path)
    {
        if (TabForFile(path) is null && LinkFor(path) is { } link && link.Id != ActiveConnection?.Id)
            return SwitchAsync(link, vm => vm.OpenFileHereAsync(path));
        return OpenFileHereAsync(path);
    }

    private async Task OpenFileHereAsync(string path)
    {
        if (_session is not { } primary) return;
        try
        {
            if (TabForFile(path) is null)
            {
                var file = await Task.Run(() => QueryFolder.Read(path));
                var session = await SessionFor(QueryDatabase());
                if (_session != primary) return;
                if (TabForFile(path) is null) OpenQuery(session, "")?.MarkLoaded(path, file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException or TimeoutException or InvalidOperationException)
        {
            Notify($"Couldn't open {Path.GetFileName(path)}", ex.Message, ToastKind.Error);
            if (ex is FileNotFoundException or DirectoryNotFoundException) _ = RefreshQueriesAsync();
            return;
        }
        if (TabForFile(path) is { } tab) ShowTab(tab);
    }

    private void SelectQueryOf(ResultTabViewModel? tab)
    {
        if (tab is QueryTabViewModel { FilePath: { } path } && QuerySearch.Length == 0) RevealQuery(path);
    }

    private static string FolderOf(QueryNode node) => node.IsFolder ? node.Path : node.Parent!.Path;

    private async Task<string?> AskNameAsync(string title, string message, string accept, string initial, Func<string, string> apply)
    {
        var problem = "";
        while (Sheet is null)
        {
            var sheet = new ConfirmViewModel(title, problem.Length > 0 ? problem : message, accept) { IsSafe = true, InputHint = "Name", Input = initial };
            if (!await ShowSheetAsync(sheet)) return null;
            initial = sheet.Input.Trim();
            if (QueryFolder.NameProblem(initial) is { } invalid) { problem = invalid; continue; }
            var name = initial;
            try { return await Task.Run(() => apply(name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }
        }
        return null;
    }

    [RelayCommand]
    private async Task NewQueryFileAsync(QueryNode? node)
    {
        if ((node ?? SelectedQuery ?? QueryRoots.FirstOrDefault()) is not { } near) return;
        var folder = FolderOf(near);
        if (await AskNameAsync("New query", $"Folder: {ShortPath(folder)}", "Create", "", name => QueryFolder.CreateFile(folder, name, "")) is not { } path) return;
        await RefreshQueriesAsync();
        await OpenFileAsync(path);
    }

    [RelayCommand]
    private async Task NewQueryFolderAsync(QueryNode? node)
    {
        if ((node ?? SelectedQuery ?? QueryRoots.FirstOrDefault()) is not { } near) return;
        var folder = FolderOf(near);
        if (await AskNameAsync("New folder", $"Folder: {ShortPath(folder)}", "Create", "", name => QueryFolder.CreateFolder(folder, name)) is not { } path) return;
        await RefreshQueriesAsync();
        RevealQuery(path);
    }

    private string ShortPath(string folder)
    {
        if (_settings.QueryFolder is not { } root) return folder;
        var name = QueryFolder.DisplayName(root);
        return QueryFolder.Same(root, folder) ? name
            : string.Join(" / ", Path.GetRelativePath(root, folder).Split(Path.DirectorySeparatorChar).Prepend(name));
    }

    private void RevealQuery(string path)
    {
        if (QueryRoots.SelectMany(r => r.All()).FirstOrDefault(n => QueryFolder.Same(n.Path, path)) is not { } node) return;
        if (node.IsHidden) QuerySearch = "";
        for (var folder = node.Parent; folder is not null; folder = folder.Parent) folder.IsExpanded = true;
        node.IsSelected = true;
    }

    private static bool IsInQueryFolder(QueryNode? node) => node is { IsRoot: false };

    [RelayCommand(CanExecute = nameof(IsInQueryFolder))]
    private async Task RenameQueryAsync(QueryNode? node)
    {
        if (node is not { Parent: { } parent }) return;
        var path = await AskNameAsync(node.IsFolder ? "Rename folder" : "Rename query", "", "Rename", node.Name, name => QueryFolder.Move(node.Path, parent.Path, name));
        if (path is not null) await AfterMoveAsync(node, path);
    }

    public bool CanMoveQuery(QueryNode node, QueryNode folder) =>
        !node.IsRoot && folder.IsFolder && folder != node.Parent && !QueryFolder.IsInside(node.Path, folder.Path);

    public async Task MoveQueryAsync(QueryNode node, QueryNode folder)
    {
        if (!CanMoveQuery(node, folder)) return;
        string path;
        try { path = await Task.Run(() => QueryFolder.Move(node.Path, folder.Path, node.Name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify($"Couldn't move {node.Name}", ex.Message, ToastKind.Error);
            return;
        }
        await AfterMoveAsync(node, path);
    }

    private async Task AfterMoveAsync(QueryNode node, string path)
    {
        var expanded = node.All().Where(n => n.IsExpanded).Select(n => QueryFolder.Rebase(n.Path, node.Path, path)).ToHashSet();
        QueryPathChanged?.Invoke(node.Path, path);
        ChangeLinks(links =>
        {
            for (var i = 0; i < links.Count; i++)
                if (QueryFolder.Rebase(links[i].Key, node.Path, path) is { } moved) links[i] = new(moved, links[i].Value);
        });
        await RefreshQueriesAsync();
        foreach (var moved in QueryRoots.SelectMany(r => r.All()).Where(n => expanded.Contains(n.Path))) moved.IsExpanded = true;
        RevealQuery(path);
    }

    private void OnQueryPathChanged(string from, string to)
    {
        foreach (var tab in AllTabs.OfType<QueryTabViewModel>())
            if (tab.FilePath is { } path && QueryFolder.Rebase(path, from, to) is { } moved) tab.FilePath = moved;
    }

    [RelayCommand(CanExecute = nameof(IsInQueryFolder))]
    private async Task DeleteQueryAsync(QueryNode? node)
    {
        if (node is not { IsRoot: false } || Sheet is not null) return;
        var inside = 0;
        if (node.IsFolder)
        {
            try { inside = await Task.Run(() => Directory.EnumerateFiles(node.Path, "*", SearchOption.AllDirectories).Count()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Notify($"Couldn't delete {node.Name}", ex.Message, ToastKind.Error);
                return;
            }
        }
        var listed = node.All().Count(n => !n.IsFolder);
        var what = !node.IsFolder || inside == 0 ? $"Delete {node.Name}?"
            : $"Delete {node.Name} and the {(inside == 1 ? "file" : $"{inside:N0} files")} in it?"
                + (inside > listed ? $" {inside - listed:N0} of them {(inside - listed == 1 ? "isn't" : "aren't")} listed in Qorra." : "");
        var bin = Platform.HasRecycleBin(node.Path);
        if (!await ShowSheetAsync(new ConfirmViewModel(node.IsFolder ? "Delete folder" : "Delete query",
                $"{what} {(bin ? "You can restore it from the Recycle Bin." : "This drive has no Recycle Bin, so this can't be undone.")}", "Delete"))) return;
        try { await Task.Run(() => Platform.Recycle(node.Path)); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify($"Couldn't delete {node.Name}", ex.Message, ToastKind.Error);
        }
        if (!Path.Exists(node.Path)) ChangeLinks(links => links.RemoveAll(l => QueryFolder.IsInside(node.Path, l.Key)));
        await RefreshQueriesAsync();
    }

    [RelayCommand]
    private void ShowQueryInFolder(QueryNode? node)
    {
        if (node is not null) Platform.OpenFolder(FolderOf(node));
    }

    public async Task<bool> SaveQueryAsync(QueryTabViewModel tab, bool saveAs = false)
    {
        if (Sheet is not null) return false;
        if (tab.FilePath is not { } path)
        {
            if (saveAs || _settings.QueryFolder is not { } root || !Directory.Exists(root)) return Saved(tab.Save(saveAs));
            return await SaveInFolderAsync(tab, root);
        }
        if (!saveAs && tab.FileHash is { } known)
        {
            QueryText? disk = null;
            try { disk = File.Exists(path) ? await Task.Run(() => QueryFolder.Read(path)) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (disk is not null && disk.Hash != known && disk.Text != tab.Text)
            {
                var sheet = new ConfirmViewModel("File changed on disk",
                    $"{Path.GetFileName(path)} was changed by another program after you opened it. Overwrite replaces that version with yours.", "Overwrite")
                    { AlternativeText = "Load the other version" };
                if (!await ShowSheetAsync(sheet)) return false;
                if (sheet.ChoseAlternative)
                {
                    tab.MarkLoaded(path, disk);
                    return true;
                }
            }
        }
        return Saved(tab.Save(saveAs));

        bool Saved(bool saved)
        {
            if (saved) _ = RefreshQueriesAsync();
            return saved;
        }
    }

    private string SaveFolder(string root)
    {
        bool Fits(string folder) => LinkFor(folder) is not { } link || link.Id == ActiveConnection?.Id;
        if (SelectedQuery is { } near && Fits(FolderOf(near))) return FolderOf(near);
        return _settings.QueryLinks.Where(l => l.Value == ActiveConnection?.Id && QueryFolder.IsInside(root, l.Key) && Directory.Exists(l.Key))
            .Select(l => l.Key).OrderBy(k => k.Length).FirstOrDefault() ?? root;
    }

    private async Task<bool> SaveInFolderAsync(QueryTabViewModel tab, string root)
    {
        var folder = SaveFolder(root);
        var (problem, name) = ("", "");
        while (true)
        {
            var sheet = new ConfirmViewModel("Save query", problem.Length > 0 ? problem : $"Folder: {ShortPath(folder)}", "Save")
                { IsSafe = true, InputHint = "Name", Input = name, AlternativeText = "Somewhere else…" };
            if (!await ShowSheetAsync(sheet)) return false;
            if (sheet.ChoseAlternative)
            {
                if (!tab.Save(saveAs: true)) return false;
                break;
            }
            name = sheet.Input.Trim();
            if (QueryFolder.NameProblem(name) is { } invalid) { problem = invalid; continue; }
            try
            {
                var path = await Task.Run(() => QueryFolder.CreateFile(folder, name, ""));
                tab.FilePath = path;
                if (!tab.Save()) return false;
                if (LinkFor(path) is { } link && link.Id != ActiveConnection?.Id && ActiveConnection is { } active)
                    ChangeLinks(links => links.Add(new(path, active.Id)));
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }
        }
        await RefreshQueriesAsync();
        if (tab.FilePath is { } saved) RevealQuery(saved);
        return true;
    }

    private bool _checkingFiles;

    public async Task CheckOpenFilesAsync()
    {
        if (_checkingFiles || _detached) return;
        _checkingFiles = true;
        try
        {
            foreach (var tab in AllTabs.OfType<QueryTabViewModel>().Where(t => t.FilePath is not null).ToList())
            {
                var (path, seen, text) = (tab.FilePath!, tab.FileModified, tab.Text);
                QueryText? disk;
                try
                {
                    disk = await Task.Run(() => !File.Exists(path) ? new QueryText("", "", default)
                        : File.GetLastWriteTimeUtc(path) == seen ? null : QueryFolder.Read(path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (disk is null || tab.FilePath != path || tab.Text != text) continue;
                if (disk.Hash.Length == 0) tab.MarkDirty();
                else if (disk.Text == text) tab.MarkLoaded(path, disk);
                else if (!tab.IsDirty) tab.MarkLoaded(path, disk);
                else tab.MarkSeen(disk.Modified);
            }
        }
        finally { _checkingFiles = false; }
    }
}
