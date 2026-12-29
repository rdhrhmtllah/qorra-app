using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using DbClient.Core;
using DbClient.Core.Models;
using DbClient.Core.Services;
using DbClient.ViewModels;
using Microsoft.Data.Sqlite;

namespace DbClient.Tests.Core;

[Collection("Main view model")]
public abstract class MainViewModelTests(IDatabaseDriver driver)
{
    protected readonly string Dir = Directory.CreateTempSubdirectory("dbclient-main-").FullName;
    protected readonly AppSettings Settings = new();

    protected MainViewModel Create(ObservableCollection<ConnectionProfile> connections) =>
        new([driver], connections, new ConnectionStore(Path.Combine(Dir, "connections.json")),
            new CredentialStore(Path.Combine(Dir, "credentials.json"), () => new byte[32]), new SettingsStore(Path.Combine(Dir, "settings.json")),
            Settings, new WorkspaceStore(Path.Combine(Dir, "workspaces")), new HistoryStore(Path.Combine(Dir, "history")));

    protected ConnectionProfile Profile(string name, string? color)
    {
        var path = Path.Combine(Dir, name + ".db");
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE t (id INTEGER PRIMARY KEY, name TEXT); INSERT INTO t (name) VALUES ('x');";
        cmd.ExecuteNonQuery();
        return new ConnectionProfile { Name = name, Kind = DatabaseKind.Sqlite, Database = path, Color = color };
    }

    protected static void Close(MainViewModel vm)
    {
        vm.Detach();
        vm.SaveWorkspace(wait: true);
    }

    protected static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    private async Task RunAndCleanUpAsync(Func<Task> test)
    {
        try { await test(); }
        catch
        {
            try { Directory.Delete(Dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        await Until(DeleteDirectory);
    }

    // Fails while a connection is still open, so every test also checks that switching closes the old one.
    private bool DeleteDirectory()
    {
        try
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    protected Task OnUiThread(Func<Task> test)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var context = new QueueContext();
            SynchronizationContext.SetSynchronizationContext(context);
            var task = RunAndCleanUpAsync(test);
            task.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
            context.Run();
            if (task.Exception is { } error) done.SetException(error.InnerExceptions);
            else done.SetResult();
        }) { IsBackground = true };
        thread.Start();
        return done.Task;
    }

    private sealed class QueueContext : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { _queue.Add((d, state)); }
            catch (InvalidOperationException) { }
        }

        public void Complete() => _queue.CompleteAdding();

        public void Run()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable()) callback(state);
        }
    }
}
