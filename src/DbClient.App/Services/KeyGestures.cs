using System.Windows.Input;
using DbClient.ViewModels;

namespace DbClient.App.Services;

public static class KeyGestures
{
    private sealed record Gesture((Key Key, ModifierKeys Modifiers) Keys, (Key Key, ModifierKeys Modifiers)? First);

    private static (Key Key, ModifierKeys Modifiers)? _chord;

    public static event EventHandler? Changed;

    public static void Apply(string preset, IReadOnlyDictionary<string, string> overrides)
    {
        _current = Build(preset, overrides);
        _chord = null;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static Dictionary<string, Gesture?> Build(string preset, IReadOnlyDictionary<string, string> overrides) =>
        Keymap.Resolve(preset, overrides).ToDictionary(k => k.Key, k => ParseGesture(k.Value));

    private static Gesture? ParseGesture(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries) switch
    {
        [var keys] when Parse(keys) is { } k => new(k, null),
        [var first, var keys] when Parse(first) is { } f && Parse(keys) is { } k => new(k, f),
        _ => null,
    };

    public static string Text(string id) => _current.GetValueOrDefault(id) is not { } g ? ""
        : (g.First is { } first ? Format(first.Key, first.Modifiers) + " " : "") + Format(g.Keys.Key, g.Keys.Modifiers);

    public static bool Is(string id, KeyEventArgs e) => _current.GetValueOrDefault(id) is { } g && g.First == _chord && g.Keys == Pressed(e);

    /// <summary>Text of the first half of a two-step shortcut, while waiting for the second.</summary>
    public static string? Chord => _chord is { } c ? Format(c.Key, c.Modifiers) : null;

    public static bool StartChord(KeyEventArgs e)
    {
        var pressed = Pressed(e);
        if (_chord is not null || !_current.Values.Any(g => g?.First == pressed)) return false;
        _chord = pressed;
        return true;
    }

    public static void EndChord() => _chord = null;

    private static (Key Key, ModifierKeys Modifiers) Pressed(KeyEventArgs e) => (Normalize(e.Key == Key.System ? e.SystemKey : e.Key), Keyboard.Modifiers);

    private static Key Normalize(Key key) => key switch
    {
        Key.NumPad0 => Key.D0,
        Key.Divide => Key.Oem2,
        Key.Return => Key.Enter,
        _ => key,
    };

    private static readonly Dictionary<string, Key> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        [","] = Key.OemComma, ["."] = Key.OemPeriod, ["/"] = Key.Oem2, [";"] = Key.Oem1, ["'"] = Key.Oem7, ["["] = Key.Oem4, ["]"] = Key.Oem6,
        ["\\"] = Key.Oem5, ["-"] = Key.OemMinus, ["="] = Key.OemPlus, ["`"] = Key.Oem3, ["Enter"] = Key.Enter, ["Esc"] = Key.Escape,
        ["Del"] = Key.Delete, ["Ins"] = Key.Insert, ["Back"] = Key.Back, ["Backspace"] = Key.Back, ["Space"] = Key.Space,
        ["PgUp"] = Key.PageUp, ["PgDn"] = Key.PageDown,
    };

    private static Dictionary<string, Gesture?> _current = Build("Qorra", new Dictionary<string, string>());

    public static (Key Key, ModifierKeys Modifiers)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+');
        var keyText = parts[^1].Length == 0 ? "=" : parts[^1];
        var mods = ModifierKeys.None;
        foreach (var m in parts[..^1])
        {
            switch (m.Trim().ToLowerInvariant())
            {
                case "ctrl": mods |= ModifierKeys.Control; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "win": mods |= ModifierKeys.Windows; break;
                default: return null;
            }
        }
        if (Named.TryGetValue(keyText, out var named)) return (named, mods);
        if (keyText.Length == 1 && char.IsDigit(keyText[0])) return (Key.D0 + (keyText[0] - '0'), mods);
        return Enum.TryParse<Key>(keyText, ignoreCase: true, out var key) && key != Key.None ? (key, mods) : null;
    }

    public static string Format(Key key, ModifierKeys mods)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        var name = Named.FirstOrDefault(n => n.Value == key && n.Key.Length <= 5 && n.Key != "Backspace" && n.Key != "Del" && n.Key != "Ins").Key
                   ?? (key is >= Key.D0 and <= Key.D9 ? ((char)('0' + (key - Key.D0))).ToString() : key.ToString());
        parts.Add(name);
        return string.Join('+', parts);
    }

    public static bool IsModifier(KeyEventArgs e) => (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift
        or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    public static string? FromEvent(KeyEventArgs e)
    {
        var (key, modifiers) = Pressed(e);
        return IsModifier(e) || key is Key.None or Key.DeadCharProcessed or Key.ImeProcessed ? null : Format(key, modifiers);
    }
}
