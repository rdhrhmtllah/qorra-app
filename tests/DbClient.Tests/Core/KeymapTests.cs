using DbClient.Core.Services;
using DbClient.ViewModels;

namespace DbClient.Tests.Core;

[Collection("Main view model")]
public sealed class KeymapTests
{
    private static readonly string[] ModifierOrder = ["Ctrl", "Shift", "Alt", "Win"];

    public static TheoryData<string> AllKeys()
    {
        var data = new TheoryData<string>();
        foreach (var keys in Keymap.Actions.Select(a => a.Default).Concat(Keymap.Presets.Values.SelectMany(p => p.Values)).Distinct())
            data.Add(keys);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllKeys))]
    public void Keys_UseRecordedModifierOrder(string keys)
    {
        Assert.All(keys.Split(' '), step =>
        {
            var mods = step.Split('+')[..^1];
            Assert.Equal(mods.OrderBy(m => Array.IndexOf(ModifierOrder, m)), mods);
            Assert.All(mods, m => Assert.Contains(m, ModifierOrder));
        });
    }

    [Fact]
    public void Presets_UseKnownActionsWithoutConflicts()
    {
        foreach (var name in SettingsViewModel.KeymapPresets)
        {
            Assert.All(Keymap.Presets[name].Keys, id => Assert.Contains(Keymap.Actions, a => a.Id == id));
            var vm = new SettingsViewModel(new AppSettings()) { KeymapPreset = name };
            Assert.All(vm.Shortcuts, s => Assert.False(s.IsChanged));
            Assert.Empty(vm.Shortcuts.Where(s => s.Conflict is not null && s.Scope == "Editor").Select(s => $"{name}: {s.Name} {s.Conflict}"));
        }
    }

    [Fact]
    public void VsCodePreset_DoesNotUseAChordStartOnItsOwn()
    {
        var keys = Keymap.Actions.Select(a => Keymap.KeysFor("VS Code", a)).ToList();
        Assert.All(keys.Where(k => k.Contains(' ')), k => Assert.DoesNotContain(k.Split(' ')[0], keys));
    }

    [Fact]
    public void Preset_ReachesSettingsSavedBeforeItGrew()
    {
        var vm = new SettingsViewModel(new AppSettings { KeymapPreset = "VS Code", Shortcuts = { ["editor.format"] = "Shift+Alt+F" } });
        Assert.Equal("Ctrl+D", vm.Shortcuts.Single(s => s.Action.Id == "editor.nextMatch").Keys);
        Assert.Equal(["Ctrl", "K", "Ctrl", "C"], vm.Shortcuts.Single(s => s.Action.Id == "editor.commentAdd").Parts);
    }

    [Fact]
    public void CustomKeys_ReplaceThePresetActionThatHadThem()
    {
        var settings = new AppSettings();
        var vm = new SettingsViewModel(settings) { KeymapPreset = "VS Code" };
        ShortcutItem Item(string id) => vm.Shortcuts.Single(s => s.Action.Id == id);
        string Keys(string id) => Keymap.Resolve(settings.KeymapPreset, settings.Shortcuts)[id];

        vm.SetShortcut(Item("editor.run"), "Ctrl+E");
        Assert.Equal("Ctrl+E", Keys("editor.run"));
        Assert.Null(Item("editor.run").Conflict);

        vm.SetShortcut(Item("editor.nextMatch"), "F5");
        Assert.Equal("F5", Keys("editor.nextMatch"));
        Assert.Equal("F5", Keys("grid.refresh"));

        vm.SetShortcut(Item("editor.run"), "Ctrl+P");
        Assert.Equal("", Keys("app.goto"));
        Assert.Equal("Replaces Go to object", Item("editor.run").Conflict);
        Assert.Equal("Used by Run statement", Item("app.goto").Conflict);

        vm.ResetShortcutCommand.Execute(Item("editor.run"));
        Assert.Equal("Ctrl+P", Keys("app.goto"));
        Assert.Null(Item("app.goto").Conflict);
    }

    [Fact]
    public void CustomKeys_ReplaceTwoStepShortcutsThatStartWithThem()
    {
        var settings = new AppSettings();
        var vm = new SettingsViewModel(settings) { KeymapPreset = "VS Code" };
        vm.SetShortcut(vm.Shortcuts.Single(s => s.Action.Id == "app.search"), "Ctrl+K");
        var keys = Keymap.Resolve(settings.KeymapPreset, settings.Shortcuts);
        Assert.Equal("Ctrl+K", keys["app.search"]);
        Assert.DoesNotContain(keys.Values, k => k.Contains(' '));
        Assert.StartsWith("Replaces ", vm.Shortcuts.Single(s => s.Action.Id == "app.search").Conflict, StringComparison.Ordinal);
    }

    [Fact]
    public void ResetShortcut_ReturnsToPresetValue()
    {
        var vm = new SettingsViewModel(new AppSettings()) { KeymapPreset = "SSMS" };
        var run = vm.Shortcuts.Single(s => s.Action.Id == "editor.run");
        Assert.Equal("Ctrl+E", run.Keys);
        Assert.False(run.IsChanged);

        vm.SetShortcut(run, "Ctrl+R");
        Assert.True(run.IsChanged);

        vm.ResetShortcutCommand.Execute(run);
        Assert.Equal("Ctrl+E", run.Keys);
        Assert.False(run.IsChanged);
    }
}
