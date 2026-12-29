using DbClient.Core.Models;
using DbClient.Core.Services;
using DbClient.Drivers.Sqlite;
using DbClient.ViewModels;

namespace DbClient.Tests.Core;

public sealed class QueriesPanelTests : MainViewModelTests
{
    private readonly string _root;

    public QueriesPanelTests() : base(new SqliteDriver())
    {
        _root = Path.Combine(Dir, "queries");
        Put("select 'a1'", "a", "one.sql");
        Put("select 'b1'", "b", "two.sql");
        Put("select 0", "loose.sql");
        Platform.HasRecycleBin = _ => true;
        Platform.Recycle = path => { if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); };
    }

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Put(string text, params string[] parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(parts))!);
        File.WriteAllText(At(parts), text);
    }

    private static QueryNode Node(MainViewModel vm, string name) => vm.QueryRoots.SelectMany(r => r.All()).Single(n => n.Name == name);

    private static string[] Files(MainViewModel vm) => [.. vm.QueryRoots.SelectMany(r => r.All()).Where(n => !n.IsRoot && !n.IsHidden).Select(n => n.Name)];

    private static QueryTabViewModel Tab(MainViewModel vm) => Assert.IsType<QueryTabViewModel>(vm.SelectedTab);

    private static void Answer(MainViewModel vm, string? input = null)
    {
        var sheet = Assert.IsType<ConfirmViewModel>(vm.Sheet);
        if (input is not null) sheet.Input = input;
        Assert.True(sheet.ConfirmCommand.CanExecute(null));
        sheet.ConfirmCommand.Execute(null);
    }

    [Fact]
    public Task Panel_ListsTheFolder_AndIsRemembered() => OnUiThread(async () =>
    {
        var (vm, _, _) = await StartAsync();
        Assert.Equal(["a", "one.sql", "b", "two.sql", "loose.sql"], Files(vm));
        Assert.True(Settings.QueriesOpen);
        var saved = new SettingsStore(Path.Combine(Dir, "settings.json")).Load();
        Assert.True(saved.QueriesOpen);
        Assert.Equal(_root, saved.QueryFolder);

        vm.QuerySearch = "TWO";
        Assert.Equal(["b", "two.sql"], Files(vm));
        vm.QuerySearch = "zzz";
        Assert.True(vm.HasNoQueryMatches);
        vm.QuerySearch = "";
        Assert.Equal(5, Files(vm).Length);
        Assert.False(Node(vm, "b").IsExpanded);
        Close(vm);
    });

    [Fact]
    public Task Open_SwitchesToTheLinkedConnection_AndReusesTheTab() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        vm.LinkQuery(Node(vm, "b"), b);
        Assert.Same(b, vm.LinkFor(At("b", "two.sql")));
        Assert.Null(vm.LinkFor(At("a", "one.sql")));

        await vm.OpenQueryFileCommand.ExecuteAsync(Node(vm, "loose.sql"));
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Assert.Equal(("select 0", "loose.sql"), (Tab(vm).Text, Tab(vm).Title));

        await vm.OpenQueryFileCommand.ExecuteAsync(Node(vm, "two.sql"));
        Assert.Equal(b.Id, vm.ActiveConnection!.Id);
        Assert.Equal("select 'b1'", Tab(vm).Text);
        await vm.NewQueryCommand.ExecuteAsync(null);
        await vm.OpenQueryFileCommand.ExecuteAsync(Node(vm, "two.sql"));
        Assert.Equal(2, vm.Tabs.Count);
        Assert.Equal("two.sql", Tab(vm).Title);
        Assert.True(Node(vm, "two.sql").IsSelected);
        Close(vm);
    });

    [Fact]
    public Task Open_UsesTheOtherWindowOfThatConnection() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        vm.LinkQuery(Node(vm, "b"), b);
        var other = Create(vm.Connections);
        await other.OpenConnectionAsync(b);
        vm.FindOtherWindow = id => id == b.Id ? other : null;

        await vm.OpenQueryFileCommand.ExecuteAsync(Node(vm, "two.sql"));
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Assert.Empty(vm.Tabs);
        Assert.Equal("select 'b1'", Tab(other).Text);
        Close(vm);
        Close(other);
    });

    [Fact]
    public Task Save_WritesTheFile_AndAsksWhenItChangedOnDisk() => OnUiThread(async () =>
    {
        var (vm, _, _) = await StartAsync();
        await vm.OpenFileAsync(At("loose.sql"));
        var tab = Tab(vm);
        tab.Text = "select 1";
        Assert.True(await vm.SaveQueryAsync(tab));
        Assert.Equal("select 1", File.ReadAllText(At("loose.sql")));
        Assert.False(tab.IsDirty);

        tab.Text = "mine";
        Put("theirs", "loose.sql");
        var saving = vm.SaveQueryAsync(tab);
        await Until(() => vm.Sheet is not null);
        vm.Sheet!.Cancel();
        Assert.False(await saving);
        Assert.Equal("theirs", File.ReadAllText(At("loose.sql")));

        saving = vm.SaveQueryAsync(tab);
        await Until(() => vm.Sheet is not null);
        Answer(vm);
        Assert.True(await saving);
        Assert.Equal("mine", File.ReadAllText(At("loose.sql")));
        Close(vm);
    });

    [Fact]
    public Task Save_NewQuery_GoesIntoTheConnectionsFolder_WithoutOverwriting() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        vm.LinkQuery(Node(vm, "a"), a);
        await vm.NewQueryCommand.ExecuteAsync(null);
        var tab = Tab(vm);
        tab.Text = "select 'new'";
        var saving = vm.SaveQueryAsync(tab);
        await Until(() => vm.Sheet is not null);
        Assert.Contains("queries / a", Assert.IsType<ConfirmViewModel>(vm.Sheet).Message);
        Answer(vm, "one");
        await Until(() => vm.Sheet is ConfirmViewModel sheet && sheet.Message.Contains("already exists"));
        Answer(vm, "../x");
        await Until(() => vm.Sheet is ConfirmViewModel sheet && sheet.Message.Contains("can't contain"));
        Answer(vm, "three");
        Assert.True(await saving);
        Assert.Equal("select 'a1'", File.ReadAllText(At("a", "one.sql")));
        Assert.Equal("select 'new'", File.ReadAllText(At("a", "three.sql")));
        Assert.Equal("three.sql", tab.Title);
        Assert.True(Node(vm, "three.sql").IsSelected);

        vm.LinkQuery(vm.QueryRoots[0], b);
        vm.LinkQuery(Node(vm, "a"), null);
        await vm.NewQueryCommand.ExecuteAsync(null);
        saving = vm.SaveQueryAsync(Tab(vm));
        await Until(() => vm.Sheet is not null);
        Answer(vm, "four");
        Assert.True(await saving);
        Assert.Same(a, vm.LinkFor(At("four.sql")));
        Close(vm);
    });

    [Fact]
    public Task Rename_KeepsOpenTabsAndLinks() => OnUiThread(async () =>
    {
        var (vm, a, _) = await StartAsync();
        vm.LinkQuery(Node(vm, "a"), a);
        await vm.OpenFileAsync(At("a", "one.sql"));
        Tab(vm).Text = "edited";

        var renaming = vm.RenameQueryCommand.ExecuteAsync(Node(vm, "a"));
        Answer(vm, "sales");
        await renaming;
        Assert.Equal(At("sales", "one.sql"), Tab(vm).FilePath);
        Assert.Same(a, vm.LinkFor(At("sales", "one.sql")));

        await vm.MoveQueryAsync(Node(vm, "one.sql"), Node(vm, "b"));
        Assert.Equal(At("b", "one.sql"), Tab(vm).FilePath);
        Assert.True(await vm.SaveQueryAsync(Tab(vm)));
        Assert.Equal("edited", File.ReadAllText(At("b", "one.sql")));
        Assert.False(File.Exists(At("sales", "one.sql")));
        Close(vm);
    });

    [Fact]
    public Task Move_RefusesATakenName_AndItsOwnFolder() => OnUiThread(async () =>
    {
        Put("other", "a", "loose.sql");
        var (vm, _, _) = await StartAsync();
        var loose = vm.QueryRoots[0].Children.Single(n => n.Name == "loose.sql");
        Assert.False(vm.CanMoveQuery(loose, vm.QueryRoots[0]));
        Assert.False(vm.CanMoveQuery(Node(vm, "a"), Node(vm, "a")));
        await vm.MoveQueryAsync(loose, Node(vm, "a"));
        Assert.Contains(vm.Toasts, t => t.Kind == ToastKind.Error);
        Assert.Equal("other", File.ReadAllText(At("a", "loose.sql")));
        Assert.Equal("select 0", File.ReadAllText(At("loose.sql")));
        Close(vm);
    });

    [Fact]
    public Task Delete_AsksFirst_AndKeepsTheTextOfOpenTabs() => OnUiThread(async () =>
    {
        Put("keep", "a", "notes.txt");
        var (vm, a, _) = await StartAsync();
        vm.LinkQuery(Node(vm, "a"), a);
        await vm.OpenFileAsync(At("a", "one.sql"));

        var deleting = vm.DeleteQueryCommand.ExecuteAsync(Node(vm, "a"));
        await Until(() => vm.Sheet is not null);
        Assert.Contains("2 files", Assert.IsType<ConfirmViewModel>(vm.Sheet).Message);
        Assert.Contains("1 of them isn't listed", ((ConfirmViewModel)vm.Sheet!).Message);
        vm.Sheet!.Cancel();
        await deleting;
        Assert.True(File.Exists(At("a", "one.sql")));

        deleting = vm.DeleteQueryCommand.ExecuteAsync(Node(vm, "a"));
        await Until(() => vm.Sheet is not null);
        Answer(vm);
        await deleting;
        Assert.Equal(["b", "two.sql", "loose.sql"], Files(vm));
        Assert.Empty(Settings.QueryLinks);
        Assert.Equal("select 'a1'", Tab(vm).Text);
        Assert.True(Tab(vm).IsDirty);
        Assert.False(vm.DeleteQueryCommand.CanExecute(vm.QueryRoots[0]));
        Close(vm);
    });

    [Fact]
    public Task ChangesFromOutside_ShowUp_ButNeverReplaceEdits() => OnUiThread(async () =>
    {
        var (vm, _, _) = await StartAsync();
        await vm.OpenFileAsync(At("a", "one.sql"));
        var clean = Tab(vm);
        await vm.OpenFileAsync(At("b", "two.sql"));
        var edited = Tab(vm);
        edited.Text = "mine";

        Put("from git", "a", "one.sql");
        Put("from git", "b", "two.sql");
        Put("", "c", "new.sql");
        await Until(() => Files(vm).Contains("new.sql") && clean.Text == "from git");
        Assert.False(clean.IsDirty);
        Assert.Equal("mine", edited.Text);

        var saving = vm.SaveQueryAsync(edited);
        await Until(() => vm.Sheet is not null);
        vm.Sheet!.Cancel();
        await saving;
        Close(vm);
    });

    [Fact]
    public Task RestoredTabs_ShowTheFileAsItIsNow() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        await vm.OpenFileAsync(At("a", "one.sql"));
        await vm.OpenFileAsync(At("b", "two.sql"));
        Tab(vm).Text = "mine";
        await vm.SwitchConnectionCommand.ExecuteAsync(b);
        Put("newer", "a", "one.sql");
        Put("newer", "b", "two.sql");
        await vm.SwitchConnectionCommand.ExecuteAsync(a);
        await Until(() => vm.Tabs.Count == 2 && ((QueryTabViewModel)vm.Tabs[0]).Text == "newer");
        Assert.Equal("mine", ((QueryTabViewModel)vm.Tabs[1]).Text);

        var saving = vm.SaveQueryAsync((QueryTabViewModel)vm.Tabs[1]);
        await Until(() => vm.Sheet is not null);
        Assert.Equal("File changed on disk", Assert.IsType<ConfirmViewModel>(vm.Sheet).Title);
        ((ConfirmViewModel)vm.Sheet!).AlternativeCommand.Execute(null);
        Assert.True(await saving);
        Assert.Equal("newer", ((QueryTabViewModel)vm.Tabs[1]).Text);
        Close(vm);
    });

    [Fact]
    public Task MissingFolder_IsExplained() => OnUiThread(async () =>
    {
        var (vm, _, _) = await StartAsync();
        vm.PickQueryFolder = _ => At("gone");
        vm.ChooseQueryFolderCommand.Execute(null);
        await Until(() => vm.QueriesError is not null);
        Assert.Empty(vm.QueryRoots);
        vm.PickQueryFolder = _ => At("a");
        vm.ChooseQueryFolderCommand.Execute(null);
        await Until(() => vm.QueryRoots.Count == 1);
        Assert.Null(vm.QueriesError);
        Assert.Equal(["one.sql"], Files(vm));
        Close(vm);
    });

    private async Task<(MainViewModel Vm, ConnectionProfile A, ConnectionProfile B)> StartAsync()
    {
        var (a, b) = (Profile("a", null), Profile("b", null));
        var vm = Create([a, b]);
        await vm.OpenConnectionAsync(a);
        Assert.Equal(a.Id, vm.ActiveConnection?.Id);
        await Until(() => !vm.IsExplorerLoading);
        vm.PickQueryFolder = _ => _root;
        vm.ToggleQueriesCommand.Execute(null);
        vm.ChooseQueryFolderCommand.Execute(null);
        await Until(() => vm.QueryRoots.Count == 1);
        return (vm, a, b);
    }
}
