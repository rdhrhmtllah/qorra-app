using System.Collections.ObjectModel;
using DbClient.Core;
using DbClient.Core.Models;
using DbClient.Core.Services;
using DbClient.Drivers.Sqlite;
using DbClient.ViewModels;

namespace DbClient.Tests.Core;

public sealed class ConnectionSwitcherTests : MainViewModelTests
{
    private readonly GatedDriver _driver;

    public ConnectionSwitcherTests() : this(new GatedDriver()) { }

    private ConnectionSwitcherTests(GatedDriver driver) : base(driver) => _driver = driver;

    [Fact]
    public Task Switch_KeepsTheWindow_AndRestoresTabsOnReturn() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        var opened = 0;
        vm.OpenInNewWindow = (_, _) => opened++;
        await vm.NewQueryCommand.ExecuteAsync(null);
        ((QueryTabViewModel)vm.SelectedTab!).Text = "select 'a'";

        await vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.Equal(b.Id, vm.ActiveConnection!.Id);
        Assert.Empty(vm.Tabs);

        await vm.QueryConnectionCommand.ExecuteAsync(b);
        Assert.Equal("Query 1", Assert.IsType<QueryTabViewModel>(vm.SelectedTab).Title);

        await vm.SwitchConnectionCommand.ExecuteAsync(a);
        await Until(() => vm.Tabs.Count == 1);
        Assert.Equal("select 'a'", Assert.IsType<QueryTabViewModel>(vm.Tabs[0]).Text);
        Assert.Equal(0, opened);
        Close(vm);
    });

    [Fact]
    public Task QueryConnection_AddsAnEmptyTabAfterTheRestoredOnes() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        await vm.NewQueryCommand.ExecuteAsync(null);
        ((QueryTabViewModel)vm.SelectedTab!).Text = "select 1";
        await vm.SwitchConnectionCommand.ExecuteAsync(b);

        await vm.QueryConnectionCommand.ExecuteAsync(a);
        Assert.Equal(["select 1", ""], vm.Tabs.Cast<QueryTabViewModel>().Select(t => t.Text));
        Assert.Same(vm.Tabs[1], vm.SelectedTab);
        Assert.True(vm.ShowExplorer);
        Close(vm);
    });

    [Fact]
    public Task FailedSwitch_StaysOnTheOldConnection() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        await vm.NewQueryCommand.ExecuteAsync(null);
        _driver.Fail = true;

        await vm.QueryConnectionCommand.ExecuteAsync(b);
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Assert.Single(vm.Tabs);
        Assert.Contains(vm.Toasts, t => t.Kind == ToastKind.Error);
        Close(vm);
    });

    [Fact]
    public Task UnsavedEdits_AskBeforeSwitching() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        await EditRowAsync(vm);

        var switching = vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.Contains("t has changes", Assert.IsType<ConfirmViewModel>(vm.Sheet).Message);
        vm.Sheet.Cancel();
        await switching;
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Assert.True(vm.Tabs[0].HasChanges);

        switching = vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.IsType<ConfirmViewModel>(vm.Sheet).ConfirmCommand.Execute(null);
        await switching;
        Assert.Equal(b.Id, vm.ActiveConnection!.Id);
        Close(vm);
    });

    [Fact]
    public Task EditsMadeWhileConnecting_AskAgain() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        var gate = _driver.Gate = new TaskCompletionSource();
        var switching = vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.Null(vm.Sheet);
        await EditRowAsync(vm);
        gate.SetResult();
        await Until(() => vm.Sheet is not null);

        vm.Sheet!.Cancel();
        await switching;
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Assert.True(vm.Tabs[0].HasChanges);
        Close(vm);
    });

    [Fact]
    public Task RunningQuery_AsksBeforeItIsStopped() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        await vm.NewQueryCommand.ExecuteAsync(null);
        var tab = (QueryTabViewModel)vm.SelectedTab!;
        var gate = _driver.Gate = new TaskCompletionSource();
        var run = tab.RunCommand.ExecuteAsync("select 1");
        await Until(() => tab.LoadMoreCommand.IsRunning);

        var switching = vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.Contains("still running", Assert.IsType<ConfirmViewModel>(vm.Sheet).Message);
        vm.Sheet.Cancel();
        await switching;
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        gate.SetResult();
        await run;
        Assert.Null(tab.Error);
        Close(vm);
    });

    [Fact]
    public Task PickingAnotherWhileConnecting_OpensTheLastPick() => OnUiThread(async () =>
    {
        var (vm, _, b) = await StartAsync();
        var c = Profile("c", null);
        vm.Connections.Add(c);
        _driver.Gate = new TaskCompletionSource();
        var first = vm.SwitchConnectionCommand.ExecuteAsync(b);
        _driver.Gate = null;
        await vm.QueryConnectionCommand.ExecuteAsync(c);
        await first;
        Assert.Equal(c.Id, vm.ActiveConnection!.Id);
        Assert.Single(vm.Tabs);
        Close(vm);
    });

    [Fact]
    public Task UnsavedText_AsksOnlyWhenTabsAreNotRestored() => OnUiThread(async () =>
    {
        var (vm, _, b) = await StartAsync();
        await vm.NewQueryCommand.ExecuteAsync(null);
        ((QueryTabViewModel)vm.SelectedTab!).Text = "select 1";
        Settings.RestoreTabs = false;

        var switching = vm.SwitchConnectionCommand.ExecuteAsync(b);
        Assert.Contains("Query 1 has changes", Assert.IsType<ConfirmViewModel>(vm.Sheet).Message);
        vm.Sheet.Cancel();
        await switching;
        Close(vm);
    });

    [Fact]
    public Task OtherWindow_IsBroughtToFrontInsteadOfSwitching() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        var other = Create(vm.Connections);
        await other.OpenConnectionAsync(b);
        var shown = 0;
        other.BringToFront = () => shown++;
        vm.FindOtherWindow = id => id == b.Id ? other : null;

        await vm.QueryConnectionCommand.ExecuteAsync(b);
        Assert.Equal(1, shown);
        Assert.Single(other.Tabs);
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Close(vm);
        Close(other);
    });

    [Fact]
    public Task NewWindowSetting_IsKept() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        Settings.NewWindowPerConnection = true;
        var opened = new List<(Guid?, bool)>();
        vm.OpenInNewWindow = (p, query) => opened.Add((p?.Id, query is not null));

        await vm.QueryConnectionCommand.ExecuteAsync(b);
        vm.OpenConnectionWindowCommand.Execute(b);
        Assert.Equal([(b.Id, true), (b.Id, false)], opened);
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Close(vm);
    });

    [Fact]
    public Task List_StartsWithTheActiveOne_SelectsThePreviousOne_AndFilters() => OnUiThread(async () =>
    {
        var (vm, a, b) = await StartAsync();
        var c = Profile("c", "#E5484D");
        c.LastUsed = DateTime.UtcNow.AddDays(1);
        vm.Connections.Add(c);

        vm.OpenSwitcherCommand.Execute(null);
        Assert.True(vm.IsSwitcherOpen);
        Assert.Equal([a, c, b], vm.SwitcherResults);
        Assert.Same(c, vm.SwitcherSelected);

        vm.SwitcherText = "production c";
        Assert.Equal([c], vm.SwitcherResults);
        vm.SwitcherText = "nothing like this";
        Assert.Empty(vm.SwitcherResults);
        await vm.SwitchConnectionCommand.ExecuteAsync(null);
        Assert.Equal(a.Id, vm.ActiveConnection!.Id);
        Close(vm);
    });

    private async Task<(MainViewModel Vm, ConnectionProfile A, ConnectionProfile B)> StartAsync()
    {
        var (a, b) = (Profile("a", null), Profile("b", null));
        var vm = Create([a, b]);
        await vm.OpenConnectionAsync(a);
        Assert.Equal(a.Id, vm.ActiveConnection?.Id);
        await Until(() => !vm.IsExplorerLoading);
        return (vm, a, b);
    }

    private static async Task EditRowAsync(MainViewModel vm)
    {
        vm.OpenTableCommand.Execute(vm.Tables.Single(t => t.Name == "t"));
        await Until(() => vm.SelectedTab is TableTabViewModel { Rows.Count: 1 });
        ((TableTabViewModel)vm.SelectedTab!).Rows[0].Set(1, "edited");
        Assert.True(vm.SelectedTab.HasChanges);
    }

    private sealed class GatedDriver : IDatabaseDriver
    {
        private readonly SqliteDriver _inner = new();

        public volatile TaskCompletionSource? Gate;
        public volatile bool Fail;

        public DatabaseKind Kind => _inner.Kind;
        public string DisplayName => _inner.DisplayName;
        public int DefaultPort => _inner.DefaultPort;

        public async Task<DatabaseConnection> OpenAsync(ConnectionProfile profile, string? password, CancellationToken ct)
        {
            if (Gate is { } gate) await gate.Task.WaitAsync(ct);
            if (Fail) throw new InvalidOperationException("Refused");
            return await _inner.OpenAsync(profile, password, ct);
        }
    }
}
