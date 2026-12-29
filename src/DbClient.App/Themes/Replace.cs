using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Search;

namespace DbClient.App.Themes;

/// <summary>Adds a replace row to AvalonEdit's search panel, which can only find.</summary>
public static class Replace
{
    public static readonly RoutedUICommand Next = new("Replace", "ReplaceNext", typeof(Replace));
    public static readonly RoutedUICommand All = new("Replace all", "ReplaceAll", typeof(Replace));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.RegisterAttached(
        "IsOpen", typeof(bool), typeof(Replace), new PropertyMetadata(false));

    public static bool GetIsOpen(DependencyObject d) => (bool)d.GetValue(IsOpenProperty);
    public static void SetIsOpen(DependencyObject d, bool value) => d.SetValue(IsOpenProperty, value);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Replace), new PropertyMetadata(""));

    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    public static void Install(SearchPanel panel, TextEditor editor)
    {
        panel.CommandBindings.Add(new CommandBinding(Next, (_, _) => ReplaceNext(panel, editor)));
        panel.CommandBindings.Add(new CommandBinding(All, (_, _) => ReplaceAll(panel, editor)));
        panel.Unloaded += (_, _) => SetIsOpen(panel, false);
    }

    public static IReadOnlyList<ISearchResult> Matches(SearchPanel panel, TextEditor editor)
    {
        if (string.IsNullOrEmpty(panel.SearchPattern)) return [];
        try
        {
            var strategy = SearchStrategyFactory.Create(panel.SearchPattern, !panel.MatchCase, panel.WholeWords, panel.UseRegex ? SearchMode.RegEx : SearchMode.Normal);
            return [.. strategy.FindAll(editor.Document, 0, editor.Document.TextLength).Where(m => m.Length > 0)];
        }
        catch (SearchPatternException) { return []; }
    }

    public static void ReplaceNext(SearchPanel panel, TextEditor editor)
    {
        if (Matches(panel, editor).FirstOrDefault(m => m.Offset == editor.SelectionStart && m.Length == editor.SelectionLength) is { } match)
        {
            var text = Replacement(panel, match);
            editor.Document.Replace(match.Offset, match.Length, text);
            editor.Select(match.Offset + text.Length, 0);
        }
        panel.FindNext();
    }

    public static void ReplaceAll(SearchPanel panel, TextEditor editor)
    {
        var matches = Matches(panel, editor);
        if (matches.Count == 0) return;
        using (editor.Document.RunUpdate())
            foreach (var match in matches.Reverse()) editor.Document.Replace(match.Offset, match.Length, Replacement(panel, match));
    }

    // The match always expands $1 and the like, so plain text needs its dollar signs escaped.
    private static string Replacement(SearchPanel panel, ISearchResult match) =>
        match.ReplaceWith(panel.UseRegex ? GetText(panel) : GetText(panel).Replace("$", "$$", StringComparison.Ordinal));
}
