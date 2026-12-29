using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DbClient.Core;
using DbClient.ViewModels;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace DbClient.App.Views;

/// <summary>Extra cursors for an editor. AvalonEdit's own caret and selection stay the main cursor.</summary>
internal sealed class EditorCursors : IBackgroundRenderer
{
    private readonly TextEditor _editor;
    private readonly List<(TextAnchor Anchor, TextAnchor Caret)> _extra = [];
    private readonly Stack<IReadOnlyList<TextCursor>> _history = new();
    private readonly Stack<IReadOnlyList<TextCursor>> _expanded = new();
    private IReadOnlyList<TextCursor> _last = [];
    private IReadOnlyList<TextCursor>? _beforeClick;
    private bool _wholeWord;

    public EditorCursors(TextEditor editor)
    {
        _editor = editor;
        editor.TextArea.TextView.BackgroundRenderers.Add(this);
        editor.TextArea.PreviewMouseLeftButtonDown += OnMouseDown;
        editor.TextArea.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnMouseUp), handledEventsToo: true);
        editor.TextChanged += (_, _) =>
        {
            _history.Clear();
            _expanded.Clear();
        };
    }

    public event EventHandler? Changed;

    public bool Active => _extra.Count > 0;

    public IReadOnlyList<TextCursor> All
    {
        get
        {
            var (caret, start, length) = (_editor.CaretOffset, _editor.SelectionStart, _editor.SelectionLength);
            var main = length == 0 ? TextCursor.At(caret) : caret == start ? new(start + length, start) : new TextCursor(start, start + length);
            return [.. _extra.Select(e => new TextCursor(e.Anchor.Offset, e.Caret.Offset)), main];
        }
    }

    public void Clear()
    {
        if (_extra.Count == 0) return;
        _extra.Clear();
        Redraw();
    }

    public void Set(IReadOnlyList<TextCursor> cursors)
    {
        cursors = TextCommands.Merge(cursors);
        _extra.Clear();
        _extra.AddRange(cursors.SkipLast(1).Select(c => (AnchorAt(c.Anchor), AnchorAt(c.Caret))));
        var main = cursors[^1];
        var area = _editor.TextArea;
        area.Caret.Offset = main.Caret;
        area.Selection = main.IsEmpty ? Selection.Create(area, main.Caret, main.Caret) : Selection.Create(area, main.Anchor, main.Caret);
        area.Caret.BringCaretToView();
        _last = cursors;
        Redraw();
    }

    private TextAnchor AnchorAt(int offset)
    {
        var anchor = _editor.Document.CreateAnchor(offset);
        anchor.SurviveDeletion = true;
        return anchor;
    }

    public void Select(IReadOnlyList<TextCursor> cursors)
    {
        var before = All;
        if (before.SequenceEqual(cursors)) return;
        _history.Push(before);
        Set(cursors);
    }

    public void Undo()
    {
        if (_history.TryPop(out var before)) Set(before);
    }

    public void Apply(EditResult change)
    {
        var document = _editor.Document;
        var before = All;
        using (document.RunUpdate())
        {
            document.UndoStack.Push(new Restore(undo: () => Set(before)));
            foreach (var e in change.Edits.Reverse()) document.Replace(e.Start, e.Length, e.Text);
            document.UndoStack.Push(new Restore(redo: () => Set(change.Cursors)));
        }
        Set(change.Cursors);
    }

    private sealed class Restore(Action? undo = null, Action? redo = null) : IUndoableOperation
    {
        public void Undo() => undo?.Invoke();
        public void Redo() => redo?.Invoke();
    }

    public void NextMatch(bool move)
    {
        var all = All;
        if (!all.SequenceEqual(_last)) _wholeWord = false;
        if (all.Any(c => c.IsEmpty)) _wholeWord = true;
        var text = _editor.Text;
        Select(move ? TextCommands.MoveToNextMatch(text, all, _wholeWord) : TextCommands.AddNextMatch(text, all, _wholeWord));
    }

    public void AllMatches(bool word)
    {
        var main = All[^1];
        if (word) main = TextCommands.WordAt(_editor.Text, main.Caret);
        else if (!All.SequenceEqual(_last)) _wholeWord = false;
        Select(TextCommands.SelectAllMatches(_editor.Text, main, word || main.IsEmpty || _wholeWord));
    }

    public void Expand()
    {
        var before = All;
        if (!before.SequenceEqual(_last)) _expanded.Clear();
        var text = _editor.Text;
        IReadOnlyList<TextCursor> after = TextCommands.Merge([.. before.Select(c => TextCommands.Expand(text, c))]);
        if (after.SequenceEqual(before)) return;
        _expanded.Push(before);
        Set(after);
    }

    public void Shrink()
    {
        if (All.SequenceEqual(_last) && _expanded.TryPop(out var before)) Set(before);
    }

    public bool Type(string text)
    {
        if (!Active) return false;
        Apply(TextCommands.Insert(_editor.Text, All, text));
        return true;
    }

    public bool HandleKey(KeyEventArgs e)
    {
        if (!Active || e.Key == Key.System) return false;
        var modifiers = Keyboard.Modifiers;
        var (ctrl, shift) = (modifiers.HasFlag(ModifierKeys.Control), modifiers.HasFlag(ModifierKeys.Shift));
        var (text, all) = (_editor.Text, All);
        CursorMove? move = e.Key switch
        {
            Key.Left => ctrl ? CursorMove.WordLeft : CursorMove.Left,
            Key.Right => ctrl ? CursorMove.WordRight : CursorMove.Right,
            Key.Up when !ctrl => CursorMove.Up,
            Key.Down when !ctrl => CursorMove.Down,
            Key.Home => ctrl ? CursorMove.TextStart : CursorMove.LineStart,
            Key.End => ctrl ? CursorMove.TextEnd : CursorMove.LineEnd,
            _ => null,
        };
        if (move is { } to)
        {
            Set(TextCommands.Move(text, all, to, shift));
            return true;
        }
        var (size, spaces) = (_editor.Options.IndentationSize, _editor.Options.ConvertTabsToSpaces);
        switch (e.Key)
        {
            case Key.Escape: Clear(); break;
            case Key.Enter when !ctrl: Apply(TextCommands.NewLine(text, all)); break;
            case Key.Back: Apply(TextCommands.Backspace(text, all, ctrl)); break;
            case Key.Delete when !shift: Apply(TextCommands.Delete(text, all, ctrl)); break;
            case Key.Tab when !ctrl: Apply(shift ? TextCommands.Outdent(text, all, size) : TextCommands.Tab(text, all, size, spaces)); break;
            case Key.C when modifiers == ModifierKeys.Control: Platform.CopyText(TextCommands.Copy(text, all)); break;
            case Key.X when modifiers == ModifierKeys.Control:
                if (Platform.CopyText(TextCommands.Copy(text, all))) Apply(TextCommands.Cut(text, all));
                break;
            case Key.V when modifiers == ModifierKeys.Control:
                if (Platform.ReadText() is { Length: > 0 } clip) Apply(TextCommands.Paste(text, all, clip));
                break;
            case Key.PageUp or Key.PageDown:
            case Key.A when modifiers == ModifierKeys.Control:
                Clear();
                return false;
            default: return false;
        }
        return true;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _beforeClick = Keyboard.Modifiers == ModifierKeys.Alt && e.ClickCount == 1 ? All : null;
        if (_beforeClick is null) Clear();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_beforeClick is not { } before) return;
        _beforeClick = null;
        if (_editor.SelectionLength > 0)
        {
            Clear();
            return;
        }
        var clicked = TextCursor.At(_editor.CaretOffset);
        var others = before.Where(c => c != clicked).ToList();
        Set(others.Count == before.Count || others.Count == 0 ? [.. others, clicked] : others);
    }

    private void Redraw()
    {
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_extra.Count == 0 || !textView.VisualLinesValid) return;
        foreach (var (anchor, caret) in _extra)
        {
            var (start, end) = (Math.Min(anchor.Offset, caret.Offset), Math.Max(anchor.Offset, caret.Offset));
            if (end > start)
            {
                var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true };
                builder.AddSegment(textView, new TextSegment { StartOffset = start, EndOffset = end });
                if (builder.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(_editor.TextArea.SelectionBrush, null, geometry);
            }
            var position = new TextViewPosition(caret.Location);
            if (textView.GetVisualLine(position.Line) is null) continue;
            var top = textView.GetVisualPosition(position, VisualYPosition.TextTop) - textView.ScrollOffset;
            var bottom = textView.GetVisualPosition(position, VisualYPosition.TextBottom) - textView.ScrollOffset;
            drawingContext.DrawRectangle(_editor.TextArea.Caret.CaretBrush, null, new Rect(Math.Round(top.X), top.Y, SystemParameters.CaretWidth, bottom.Y - top.Y));
        }
    }
}
