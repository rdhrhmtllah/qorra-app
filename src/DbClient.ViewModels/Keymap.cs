namespace DbClient.ViewModels;

public sealed record KeyAction(string Id, string Name, string Scope, string Default);

public static class Keymap
{
    public static IReadOnlyList<KeyAction> Actions { get; } =
    [
        new("app.newConnection", "New connection", "Global", "Ctrl+N"),
        new("app.openFile", "Open SQLite file", "Global", "Ctrl+O"),
        new("app.newWindow", "New window", "Global", "Ctrl+Shift+N"),
        new("app.settings", "Settings", "Global", "Ctrl+,"),
        new("app.search", "Search", "Global", "Ctrl+K"),
        new("app.goto", "Go to object", "Global", "Ctrl+P"),
        new("app.switchConnection", "Switch connection", "Global", "Ctrl+Shift+O"),
        new("app.closeConnection", "Close connection", "Global", "Ctrl+Shift+W"),
        new("app.toggleSidebar", "Toggle sidebar", "Global", "Ctrl+B"),
        new("app.explorer", "Show explorer", "Global", "Ctrl+Shift+E"),
        new("app.editor", "Show or hide queries", "Global", "Ctrl+Shift+Q"),
        new("app.history", "Show query history", "Global", "Ctrl+Shift+H"),
        new("tab.newQuery", "New query", "Tabs", "Ctrl+T"),
        new("tab.close", "Close tab", "Tabs", "Ctrl+W"),
        new("tab.next", "Next tab", "Tabs", ""),
        new("tab.previous", "Previous tab", "Tabs", ""),
        new("editor.run", "Run statement", "Editor", "Ctrl+Enter"),
        new("editor.runAlt", "Run statement (alternate)", "Editor", "F5"),
        new("editor.runScript", "Run script", "Editor", "Ctrl+Shift+Enter"),
        new("editor.complete", "Show suggestions", "Editor", "Ctrl+Space"),
        new("editor.format", "Format SQL", "Editor", "Ctrl+Alt+L"),
        new("editor.comment", "Toggle comment", "Editor", "Ctrl+/"),
        new("editor.duplicate", "Duplicate line", "Editor", "Ctrl+D"),
        new("editor.moveUp", "Move line up", "Editor", "Shift+Alt+Up"),
        new("editor.moveDown", "Move line down", "Editor", "Shift+Alt+Down"),
        new("editor.save", "Save query", "Editor", "Ctrl+S"),
        new("editor.saveAs", "Save query as", "Editor", "Ctrl+Shift+S"),
        new("editor.toggleResults", "Toggle results", "Editor", "Ctrl+J"),
        new("editor.copyUp", "Copy line up", "Editor", ""),
        new("editor.copyDown", "Copy line down", "Editor", ""),
        new("editor.deleteLine", "Delete line", "Editor", ""),
        new("editor.lineBelow", "Insert line below", "Editor", ""),
        new("editor.lineAbove", "Insert line above", "Editor", ""),
        new("editor.indent", "Indent line", "Editor", ""),
        new("editor.outdent", "Outdent line", "Editor", ""),
        new("editor.commentAdd", "Add line comment", "Editor", ""),
        new("editor.commentRemove", "Remove line comment", "Editor", ""),
        new("editor.blockComment", "Toggle block comment", "Editor", ""),
        new("editor.formatSelection", "Format selection", "Editor", ""),
        new("editor.trimSpace", "Trim trailing spaces", "Editor", ""),
        new("editor.redoAlt", "Redo (alternate)", "Editor", ""),
        new("editor.nextMatch", "Add next match to selection", "Editor", ""),
        new("editor.moveToNextMatch", "Move selection to next match", "Editor", ""),
        new("editor.allMatches", "Select all matches", "Editor", ""),
        new("editor.allWords", "Select all matches of word", "Editor", ""),
        new("editor.cursorAbove", "Add cursor above", "Editor", ""),
        new("editor.cursorBelow", "Add cursor below", "Editor", ""),
        new("editor.cursorLineEnds", "Add cursors to line ends", "Editor", ""),
        new("editor.cursorUndo", "Undo last cursor change", "Editor", ""),
        new("editor.selectLine", "Select line", "Editor", ""),
        new("editor.expandSelection", "Expand selection", "Editor", ""),
        new("editor.shrinkSelection", "Shrink selection", "Editor", ""),
        new("editor.gotoLine", "Go to line", "Editor", ""),
        new("editor.gotoBracket", "Go to matching bracket", "Editor", ""),
        new("editor.nextProblem", "Next problem", "Editor", ""),
        new("editor.previousProblem", "Previous problem", "Editor", ""),
        new("editor.replace", "Replace", "Editor", ""),
        new("editor.findAll", "Select all find matches", "Editor", ""),
        new("editor.findCase", "Find: match case", "Editor", ""),
        new("editor.findWord", "Find: whole word", "Editor", ""),
        new("editor.findRegex", "Find: regex", "Editor", ""),
        new("editor.scrollUp", "Scroll line up", "Editor", ""),
        new("editor.scrollDown", "Scroll line down", "Editor", ""),
        new("editor.scrollPageUp", "Scroll page up", "Editor", ""),
        new("editor.scrollPageDown", "Scroll page down", "Editor", ""),
        new("editor.wordWrap", "Toggle word wrap", "Editor", ""),
        new("editor.zoomIn", "Larger text", "Editor", ""),
        new("editor.zoomOut", "Smaller text", "Editor", ""),
        new("editor.shortcuts", "Keyboard shortcuts", "Editor", ""),
        new("editor.commit", "Commit transaction", "Editor", "Ctrl+Alt+Enter"),
        new("editor.rollback", "Roll back transaction", "Editor", "Ctrl+Alt+Back"),
        new("grid.save", "Commit edits", "Table", "Ctrl+S"),
        new("grid.refresh", "Refresh", "Table", "F5"),
        new("grid.addRow", "Add row", "Table", "Ctrl+I"),
        new("grid.delete", "Delete rows", "Table", "Delete"),
        new("grid.setNull", "Set to NULL", "Table", "Ctrl+0"),
        new("grid.recordView", "Record view", "Table", "Ctrl+Shift+R"),
        new("grid.copyHeaders", "Copy with headers", "Table", "Ctrl+Shift+C"),
        new("grid.columns", "Column list", "Table", "Ctrl+Shift+L"),
    ];

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Presets { get; } = new Dictionary<string, IReadOnlyDictionary<string, string>>
    {
        ["Qorra"] = new Dictionary<string, string>(),
        ["DataGrip"] = new Dictionary<string, string>
        {
            ["editor.moveUp"] = "Ctrl+Shift+Up", ["editor.moveDown"] = "Ctrl+Shift+Down", ["app.settings"] = "Ctrl+Alt+S",
            ["app.goto"] = "Ctrl+Shift+A", ["editor.runAlt"] = "",
        },
        ["VS Code"] = new Dictionary<string, string>
        {
            ["editor.format"] = "Shift+Alt+F", ["editor.moveUp"] = "Alt+Up", ["editor.moveDown"] = "Alt+Down",
            ["app.search"] = "Ctrl+Shift+P", ["tab.next"] = "Ctrl+PgDn", ["tab.previous"] = "Ctrl+PgUp",
            ["editor.run"] = "F5", ["editor.runAlt"] = "", ["editor.runScript"] = "Ctrl+F5", ["editor.duplicate"] = "",
            ["editor.copyUp"] = "Shift+Alt+Up", ["editor.copyDown"] = "Shift+Alt+Down", ["editor.deleteLine"] = "Ctrl+Shift+K",
            ["editor.lineBelow"] = "Ctrl+Enter", ["editor.lineAbove"] = "Ctrl+Shift+Enter",
            ["editor.indent"] = "Ctrl+]", ["editor.outdent"] = "Ctrl+[",
            ["editor.commentAdd"] = "Ctrl+K Ctrl+C", ["editor.commentRemove"] = "Ctrl+K Ctrl+U", ["editor.blockComment"] = "Shift+Alt+A",
            ["editor.formatSelection"] = "Ctrl+K Ctrl+F", ["editor.trimSpace"] = "Ctrl+K Ctrl+X", ["editor.redoAlt"] = "Ctrl+Shift+Z",
            ["editor.nextMatch"] = "Ctrl+D", ["editor.moveToNextMatch"] = "Ctrl+K Ctrl+D",
            ["editor.allMatches"] = "Ctrl+Shift+L", ["editor.allWords"] = "Ctrl+F2",
            ["editor.cursorAbove"] = "Ctrl+Alt+Up", ["editor.cursorBelow"] = "Ctrl+Alt+Down", ["editor.cursorLineEnds"] = "Shift+Alt+I",
            ["editor.cursorUndo"] = "Ctrl+U", ["editor.selectLine"] = "Ctrl+L",
            ["editor.expandSelection"] = "Shift+Alt+Right", ["editor.shrinkSelection"] = "Shift+Alt+Left",
            ["editor.gotoLine"] = "Ctrl+G", ["editor.gotoBracket"] = "Ctrl+Shift+\\",
            ["editor.nextProblem"] = "F8", ["editor.previousProblem"] = "Shift+F8",
            ["editor.replace"] = "Ctrl+H", ["editor.findAll"] = "Alt+Enter",
            ["editor.findCase"] = "Alt+C", ["editor.findWord"] = "Alt+W", ["editor.findRegex"] = "Alt+R",
            ["editor.scrollUp"] = "Ctrl+Up", ["editor.scrollDown"] = "Ctrl+Down",
            ["editor.scrollPageUp"] = "Alt+PgUp", ["editor.scrollPageDown"] = "Alt+PgDn",
            ["editor.wordWrap"] = "Alt+Z", ["editor.zoomIn"] = "Ctrl+=", ["editor.zoomOut"] = "Ctrl+-",
            ["editor.shortcuts"] = "Ctrl+K Ctrl+S",
        },
        ["SSMS"] = new Dictionary<string, string>
        {
            ["editor.run"] = "Ctrl+E", ["editor.runAlt"] = "", ["editor.runScript"] = "F5", ["editor.comment"] = "Ctrl+Shift+/",
            ["grid.refresh"] = "Ctrl+R",
        },
    };

    public static string KeysFor(string preset, KeyAction action) =>
        Presets.TryGetValue(preset, out var keys) && keys.TryGetValue(action.Id, out var own) ? own : action.Default;

    /// <summary>The keys every action really answers to: a key the user chose is taken away from the preset actions that had it.</summary>
    public static IReadOnlyDictionary<string, string> Resolve(string preset, IReadOnlyDictionary<string, string> overrides)
    {
        var all = Actions.Select(a => (Action: a, Preset: KeysFor(preset, a), Own: overrides.GetValueOrDefault(a.Id))).ToList();
        var custom = all.Where(a => a.Own is { Length: > 0 } && a.Own != a.Preset).ToList();
        return all.ToDictionary(a => a.Action.Id, a => a.Own is not null && a.Own != a.Preset ? a.Own
            : custom.Any(c => Clash(c.Action, c.Own!, a.Action, a.Preset)) ? "" : a.Preset);
    }

    /// <summary>Also true when one shortcut is the first step of the other, because the longer one could never finish.</summary>
    public static bool Clash(KeyAction a, string aKeys, KeyAction b, string bKeys) =>
        a.Id != b.Id && aKeys.Length > 0 && bKeys.Length > 0
        && (a.Scope == b.Scope || a.Scope is "Global" or "Tabs" || b.Scope is "Global" or "Tabs")
        && (aKeys == bKeys || aKeys.StartsWith(bKeys + " ", StringComparison.Ordinal) || bKeys.StartsWith(aKeys + " ", StringComparison.Ordinal));
}
