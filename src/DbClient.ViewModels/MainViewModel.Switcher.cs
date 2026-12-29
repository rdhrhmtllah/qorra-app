using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbClient.Core.Models;

namespace DbClient.ViewModels;

public partial class MainViewModel
{
    private ConnectionProfile? _switchingTo;
    private int _switchVersion;
    private Task _tabsRestored = Task.CompletedTask;

    public ObservableCollection<ConnectionProfile> SwitcherResults { get; } = [];

    [ObservableProperty]
    public partial bool IsSwitcherOpen { get; set; }

    [ObservableProperty]
    public partial string SwitcherText { get; set; } = "";

    [ObservableProperty]
    public partial ConnectionProfile? SwitcherSelected { get; set; }

    partial void OnSwitcherTextChanged(string value) => FilterSwitcher();

    [RelayCommand]
    private void OpenSwitcher()
    {
        if (ActiveConnection is null) return;
        CloseGoto();
        SwitcherText = "";
        FilterSwitcher();
        IsSwitcherOpen = true;
    }

    [RelayCommand]
    private void CloseSwitcher()
    {
        IsSwitcherOpen = false;
        SwitcherResults.Clear();
    }

    private void FilterSwitcher()
    {
        var active = ActiveConnection?.Id;
        var terms = Terms(SwitcherText);
        Reset(SwitcherResults, Connections.Where(c => Matches(c, terms)).OrderByDescending(c => c.Id == active).ThenByDescending(c => c.LastUsed));
        SwitcherSelected = (terms.Length == 0 ? SwitcherResults.FirstOrDefault(c => c.Id != active) : null) ?? SwitcherResults.FirstOrDefault();
    }

    [RelayCommand]
    private Task SwitchConnectionAsync(ConnectionProfile? profile) => SwitchAsync(profile, newQuery: false);

    [RelayCommand]
    private Task QueryConnectionAsync(ConnectionProfile? profile) => SwitchAsync(profile, newQuery: true);

    [RelayCommand]
    private void OpenConnectionWindow(ConnectionProfile? profile)
    {
        if ((profile ?? SwitcherSelected) is not { } target) return;
        CloseSwitcher();
        if (target.Id == ActiveConnection?.Id) return;
        if (FindOtherWindow?.Invoke(target.Id) is { } other) other.BringToFront?.Invoke();
        else OpenInNewWindow?.Invoke(target, false);
    }

    private async Task SwitchAsync(ConnectionProfile? profile, bool newQuery)
    {
        if ((profile ?? SwitcherSelected) is not { } target) return;
        CloseSwitcher();
        var version = ++_switchVersion;
        if (ConnectCommand.IsRunning)
        {
            ConnectCancelCommand.Execute(null);
            await (ConnectCommand.ExecutionTask ?? Task.CompletedTask);
            if (version != _switchVersion) return;
        }
        if (target.Id == ActiveConnection?.Id)
        {
            if (newQuery) await NewQueryCommand.ExecuteAsync(null);
            return;
        }
        if (FindOtherWindow?.Invoke(target.Id) is { } other)
        {
            other.BringToFront?.Invoke();
            if (newQuery) await other.NewQueryCommand.ExecuteAsync(null);
            return;
        }
        if (_settings.NewWindowPerConnection && OpenInNewWindow is { } openInNewWindow)
        {
            openInNewWindow(target, newQuery);
            return;
        }
        if (!ConnectCommand.CanExecute(target)) return;
        _switchingTo = target;
        await OpenConnectionAsync(target, newQuery);
    }

    public async Task OpenConnectionAsync(ConnectionProfile profile, bool newQuery)
    {
        await ConnectCommand.ExecuteAsync(profile);
        if (!newQuery || ActiveConnection?.Id != profile.Id) return;
        var session = _session;
        await Task.WhenAny(_tabsRestored);
        await ExplorerReadyAsync();
        if (_session == session) await NewQueryCommand.ExecuteAsync(null);
    }

    private async Task ExplorerReadyAsync()
    {
        bool Ready() => _session is null || !IsExplorerLoading || CurrentDatabase is not null && CurrentSchema is not null;
        if (Ready()) return;
        var ready = new TaskCompletionSource();
        void Check(object? sender, PropertyChangedEventArgs e)
        {
            if (Ready()) ready.TrySetResult();
        }
        PropertyChanged += Check;
        try { await ready.Task; }
        finally { PropertyChanged -= Check; }
    }

    private static bool IsRunning(ResultTabViewModel tab) => tab is QueryTabViewModel { LoadMoreCommand.IsRunning: true };

    private bool LosesText(ResultTabViewModel tab) => !_settings.RestoreTabs && tab is QueryTabViewModel { IsDirty: true };

    private List<ResultTabViewModel> LostOnSwitch() => [.. AllTabs.Where(t => t.HasChanges || IsRunning(t) || LosesText(t))];

    private async Task<bool> ConfirmSwitchAsync(ConnectionProfile target, IReadOnlyList<ResultTabViewModel> tabs)
    {
        if (tabs.Count == 0) return true;
        static string Names(IEnumerable<ResultTabViewModel> tabs) => string.Join(", ", tabs.Select(t => t.Title.TrimEnd(' ', '•')));
        var edits = tabs.Where(t => t is not QueryTabViewModel || LosesText(t)).ToList();
        var transactions = tabs.Where(t => t is QueryTabViewModel { HasChanges: true }).ToList();
        var running = tabs.Where(IsRunning).ToList();
        var parts = new List<string>();
        if (edits.Count > 0) parts.Add($"{Names(edits)} {(edits.Count == 1 ? "has" : "have")} changes that weren't saved.");
        if (transactions.Count > 0) parts.Add($"{Names(transactions)} {(transactions.Count == 1 ? "has an open transaction" : "have open transactions")}; it will be rolled back.");
        if (running.Count > 0) parts.Add($"{Names(running)} {(running.Count == 1 ? "is" : "are")} still running and will be stopped.");
        var (title, accept) = edits.Count > 0 ? ("Discard unsaved changes", "Discard")
            : transactions.Count > 0 ? ("Roll back transaction", "Roll back")
            : ("Stop running query", "Stop");
        return await ShowSheetAsync(new ConfirmViewModel(title, $"{string.Join(" ", parts)} Switch to {target.Name}?", accept));
    }
}
