using System.Globalization;
using System.Text;

namespace DbClient.Core;

public readonly record struct TextCursor(int Anchor, int Caret)
{
    public static TextCursor At(int offset) => new(offset, offset);

    public int Start => Math.Min(Anchor, Caret);
    public int End => Math.Max(Anchor, Caret);
    public int Length => End - Start;
    public bool IsEmpty => Anchor == Caret;
}

public readonly record struct TextEdit(int Start, int Length, string Text);

/// <summary>Edits are sorted, don't overlap and use offsets in the old text. Cursors use offsets in the new text.</summary>
public sealed record EditResult(IReadOnlyList<TextEdit> Edits, IReadOnlyList<TextCursor> Cursors)
{
    public string Apply(string text)
    {
        var result = new StringBuilder();
        var at = 0;
        foreach (var e in Edits)
        {
            result.Append(text, at, e.Start - at).Append(e.Text);
            at = e.Start + e.Length;
        }
        return result.Append(text, at, text.Length - at).ToString();
    }
}

public enum CursorMove { Left, Right, WordLeft, WordRight, Up, Down, LineStart, LineEnd, TextStart, TextEnd }

public enum CommentMode { Toggle, Add, Remove }

/// <summary>Editor commands for one or more cursors. The last cursor in a list is the main one.</summary>
public static class TextCommands
{
    public static IReadOnlyList<TextCursor> Merge(IReadOnlyList<TextCursor> cursors)
    {
        if (cursors.Count < 2) return cursors;
        var merged = new List<(TextCursor Cursor, int Order)>();
        foreach (var (cursor, order) in cursors.Select((c, i) => (c, i)).OrderBy(x => x.c.Start).ThenBy(x => x.c.End))
        {
            if (merged.Count > 0 && merged[^1] is var (last, lastOrder)
                && (cursor.Start < last.End || cursor.Start == last.End && (cursor.IsEmpty || last.IsEmpty)))
            {
                var (start, end) = (Math.Min(last.Start, cursor.Start), Math.Max(last.End, cursor.End));
                var newer = order > lastOrder ? cursor : last;
                merged[^1] = (newer.Caret < newer.Anchor ? new(end, start) : new(start, end), Math.Max(order, lastOrder));
            }
            else merged.Add((cursor, order));
        }
        return [.. merged.OrderBy(m => m.Order).Select(m => m.Cursor)];
    }

    public static EditResult Insert(string text, IReadOnlyList<TextCursor> cursors, string insert) =>
        Replace(cursors, (c, _) => (c.Start, c.End, insert));

    public static EditResult Paste(string text, IReadOnlyList<TextCursor> cursors, string insert)
    {
        var parts = insert.ReplaceLineEndings("\n").Split('\n');
        if (parts.Length == cursors.Count + 1 && parts[^1].Length == 0) parts = parts[..^1];
        return parts.Length == cursors.Count && parts.Length > 1
            ? Replace(cursors, (c, i) => (c.Start, c.End, parts[i]))
            : Insert(text, cursors, insert);
    }

    public static string Copy(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        return string.Join(Environment.NewLine, cursors.OrderBy(c => c.Start).Select(c => c.IsEmpty
            ? text[lines.Start(lines.At(c.Caret))..lines.End(lines.At(c.Caret))]
            : text[c.Start..c.End]));
    }

    public static EditResult Cut(string text, IReadOnlyList<TextCursor> cursors) =>
        cursors.All(c => c.IsEmpty) ? DeleteLines(text, cursors) : Insert(text, cursors, "");

    public static EditResult NewLine(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        return Replace(cursors, (c, _) =>
        {
            var line = lines.At(c.Start);
            return (c.Start, c.End, lines.Break(line) + text[lines.Start(line)..Math.Min(c.Start, lines.Indent(line))]);
        });
    }

    public static EditResult Tab(string text, IReadOnlyList<TextCursor> cursors, int size, bool spaces)
    {
        var lines = new Lines(text);
        if (cursors.Any(c => lines.At(c.Start) != lines.At(c.End))) return Indent(text, cursors, size, spaces);
        return Replace(cursors, (c, _) => (c.Start, c.End, spaces ? new string(' ', size - (c.Start - lines.Start(lines.At(c.Start))) % size) : "\t"));
    }

    public static EditResult Backspace(string text, IReadOnlyList<TextCursor> cursors, bool word = false) =>
        Replace(cursors, (c, _) => (!c.IsEmpty ? c.Start : word ? WordLeft(text, c.Caret) : Previous(text, c.Caret), c.End, ""));

    public static EditResult Delete(string text, IReadOnlyList<TextCursor> cursors, bool word = false) =>
        Replace(cursors, (c, _) => (c.Start, !c.IsEmpty ? c.End : word ? WordRight(text, c.Caret) : Next(text, c.Caret), ""));

    public static IReadOnlyList<TextCursor> Move(string text, IReadOnlyList<TextCursor> cursors, CursorMove move, bool extend)
    {
        var lines = new Lines(text);
        return Merge([.. cursors.Select(c =>
        {
            var caret = move switch
            {
                CursorMove.Left => c.IsEmpty || extend ? Previous(text, c.Caret) : c.Start,
                CursorMove.Right => c.IsEmpty || extend ? Next(text, c.Caret) : c.End,
                CursorMove.WordLeft => WordLeft(text, c.Caret),
                CursorMove.WordRight => WordRight(text, c.Caret),
                CursorMove.Up => lines.Vertical(c.Caret, -1) ?? 0,
                CursorMove.Down => lines.Vertical(c.Caret, 1) ?? text.Length,
                CursorMove.LineStart => lines.Indent(lines.At(c.Caret)) is var indent && indent != c.Caret ? indent : lines.Start(lines.At(c.Caret)),
                CursorMove.LineEnd => lines.End(lines.At(c.Caret)),
                CursorMove.TextStart => 0,
                _ => text.Length,
            };
            return new TextCursor(extend ? c.Anchor : caret, caret);
        })]);
    }

    public static IReadOnlyList<TextCursor> AddNextMatch(string text, IReadOnlyList<TextCursor> cursors, bool wholeWord)
    {
        if (cursors.Any(c => c.IsEmpty)) return Merge([.. cursors.Select(c => c.IsEmpty ? WordAt(text, c.Caret) : c)]);
        return NextMatch(text, cursors, wholeWord) is { } next ? [.. cursors, next] : cursors;
    }

    public static IReadOnlyList<TextCursor> MoveToNextMatch(string text, IReadOnlyList<TextCursor> cursors, bool wholeWord)
    {
        if (cursors.Any(c => c.IsEmpty)) return AddNextMatch(text, cursors, wholeWord);
        return NextMatch(text, cursors, wholeWord) is { } next ? [.. cursors.SkipLast(1), next] : cursors;
    }

    private static TextCursor? NextMatch(string text, IReadOnlyList<TextCursor> cursors, bool wholeWord)
    {
        var last = cursors[^1];
        var free = Matches(text, text[last.Start..last.End], wholeWord).Where(m => !cursors.Any(c => m.Start < c.End && c.Start < m.End)).ToList();
        if (free.Count == 0) return null;
        var after = free.FindIndex(m => m.Start >= last.End);
        return free[Math.Max(after, 0)];
    }

    public static IReadOnlyList<TextCursor> SelectAllMatches(string text, TextCursor cursor, bool wholeWord)
    {
        if (cursor.IsEmpty) cursor = WordAt(text, cursor.Caret);
        if (cursor.IsEmpty) return [cursor];
        return [.. Matches(text, text[cursor.Start..cursor.End], wholeWord).Where(m => m.End <= cursor.Start || m.Start >= cursor.End), cursor];
    }

    private static IEnumerable<TextCursor> Matches(string text, string needle, bool wholeWord)
    {
        var comparison = wholeWord ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var at = text.IndexOf(needle, comparison); at >= 0; at = at < text.Length ? text.IndexOf(needle, at, comparison) : -1)
        {
            var end = at + needle.Length;
            if (wholeWord && (at > 0 && IsWordChar(text[at - 1]) || end < text.Length && IsWordChar(text[end]))) at++;
            else
            {
                yield return new(at, end);
                at = end;
            }
        }
    }

    public static IReadOnlyList<TextCursor> AddCursorVertically(string text, IReadOnlyList<TextCursor> cursors, int direction)
    {
        var lines = new Lines(text);
        var added = cursors.Select(c => lines.Vertical(c.Caret, direction)).OfType<int>().Select(TextCursor.At);
        return Merge([.. cursors, .. direction < 0 ? added.OrderByDescending(c => c.Caret) : added.OrderBy(c => c.Caret)]);
    }

    public static IReadOnlyList<TextCursor> CursorsAtLineEnds(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        return Merge([.. cursors.SelectMany(c =>
        {
            var (first, last) = lines.Of(c);
            return Enumerable.Range(first, last - first + 1).Select(l => TextCursor.At(lines.End(l)));
        })]);
    }

    public static IReadOnlyList<TextCursor> SelectLines(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        return Merge([.. cursors.Select(c => new TextCursor(lines.Start(lines.At(c.Start)), lines.FullEnd(lines.At(c.End))))]);
    }

    public static EditResult DeleteLines(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        var blocks = lines.Blocks(cursors);
        var edits = blocks.Select(b =>
        {
            var (start, end) = (lines.Start(b.First), lines.FullEnd(b.Last));
            if (b.Last == lines.Count - 1 && b.First > 0) start = lines.End(b.First - 1);
            return new TextEdit(start, end - start, "");
        }).ToList();
        return Relocate(text, edits, cursors.Select(c =>
        {
            var block = blocks.First(b => b.First <= lines.Of(c).First && lines.Of(c).First <= b.Last);
            var place = (block.First - blocks.TakeWhile(b => b != block).Sum(b => b.Last - b.First + 1), c.Caret - lines.Start(lines.At(c.Caret)));
            return (place, place);
        }));
    }

    public static EditResult? MoveLines(string text, IReadOnlyList<TextCursor> cursors, int direction)
    {
        var lines = new Lines(text);
        var blocks = lines.Blocks(cursors);
        if (direction < 0 ? blocks[0].First == 0 : blocks[^1].Last == lines.Count - 1) return null;
        var edits = blocks.Select(b =>
        {
            var other = direction < 0 ? b.First - 1 : b.Last + 1;
            var (top, bottom) = direction < 0 ? (other, b.Last) : (b.First, other);
            var block = text[lines.Start(b.First)..lines.End(b.Last)];
            var otherText = text[lines.Start(other)..lines.End(other)];
            var moved = direction < 0 ? block + lines.Break(other) + otherText : otherText + lines.Break(b.Last) + block;
            return new TextEdit(lines.Start(top), lines.End(bottom) - lines.Start(top), moved);
        }).ToList();
        return Relocate(text, edits, cursors.Select(c => (Down(lines.Place(c.Anchor)), Down(lines.Place(c.Caret)))));

        (int, int) Down((int Line, int Column) p) => (p.Line + direction, p.Column);
    }

    public static EditResult CopyLines(string text, IReadOnlyList<TextCursor> cursors, int direction)
    {
        var lines = new Lines(text);
        var blocks = lines.Blocks(cursors);
        var edits = blocks.Select(b => new TextEdit(lines.End(b.Last), 0, lines.Break(b.Last) + text[lines.Start(b.First)..lines.End(b.Last)])).ToList();
        return Relocate(text, edits, cursors.Select(c =>
        {
            var line = lines.Of(c).First;
            var shift = blocks.Where(b => b.Last < line || direction > 0 && b.First <= line).Sum(b => b.Last - b.First + 1);
            return (Down(lines.Place(c.Anchor), shift), Down(lines.Place(c.Caret), shift));
        }));

        static (int, int) Down((int Line, int Column) p, int by) => (p.Line + by, p.Column);
    }

    public static EditResult InsertLine(string text, IReadOnlyList<TextCursor> cursors, bool above)
    {
        var lines = new Lines(text);
        var at = cursors.Select(c => lines.At(c.Caret)).Distinct().ToList();
        return Replace([.. at.Select(l => TextCursor.At(above ? lines.Start(l) : lines.End(l)))], (c, _) =>
        {
            var line = lines.At(c.Caret);
            var indent = text[lines.Start(line)..lines.Indent(line)];
            return (c.Caret, c.Caret, above ? indent + lines.Break(line) : lines.Break(line) + indent);
        }, above ? inserted => inserted.TrimEnd('\r', '\n').Length : null);
    }

    public static EditResult Indent(string text, IReadOnlyList<TextCursor> cursors, int size, bool spaces)
    {
        var lines = new Lines(text);
        var touched = lines.Touched(cursors);
        var unit = spaces ? new string(' ', size) : "\t";
        return Mapped(cursors, [.. touched.Where(l => touched.Count == 1 || lines.End(l) > lines.Start(l)).Select(l => new TextEdit(lines.Start(l), 0, unit))]);
    }

    public static EditResult Outdent(string text, IReadOnlyList<TextCursor> cursors, int size)
    {
        var lines = new Lines(text);
        return Mapped(cursors, [.. lines.Touched(cursors).Select(l =>
        {
            var (start, length) = (lines.Start(l), 0);
            if (start < text.Length && text[start] == '\t') length = 1;
            else while (length < size && start + length < text.Length && text[start + length] == ' ') length++;
            return new TextEdit(start, length, "");
        }).Where(e => e.Length > 0)]);
    }

    public static EditResult Comment(string text, IReadOnlyList<TextCursor> cursors, CommentMode mode)
    {
        var lines = new Lines(text);
        var code = lines.Touched(cursors).Where(l => lines.Indent(l) < lines.End(l)).ToList();
        if (code.Count == 0) return new([], cursors);
        bool IsComment(int line) => string.CompareOrdinal(text, lines.Indent(line), "--", 0, 2) == 0;
        if (mode == CommentMode.Remove || mode == CommentMode.Toggle && code.All(IsComment))
            return Mapped(cursors, [.. code.Where(IsComment).Select(l =>
            {
                var at = lines.Indent(l);
                return new TextEdit(at, at + 2 < lines.End(l) && text[at + 2] == ' ' ? 3 : 2, "");
            })]);
        var column = code.Min(l => lines.Indent(l) - lines.Start(l));
        return Mapped(cursors, [.. code.Select(l => new TextEdit(lines.Start(l) + column, 0, "-- "))]);
    }

    public static EditResult BlockComment(string text, IReadOnlyList<TextCursor> cursors)
    {
        const string open = "/* ", close = " */";
        var edits = new List<TextEdit>();
        var results = new (int Start, int End, bool Backwards)[cursors.Count];
        var delta = 0;
        foreach (var (c, i) in cursors.Select((c, i) => (c, i)).OrderBy(x => x.c.Start))
        {
            var inside = text[c.Start..c.End];
            int start, end;
            if (c.Start >= 3 && string.CompareOrdinal(text, c.Start - 3, open, 0, 3) == 0 && string.CompareOrdinal(text, c.End, close, 0, 3) == 0)
            {
                edits.Add(new(c.Start - 3, 3, ""));
                edits.Add(new(c.End, 3, ""));
                start = c.Start + delta - 3;
                end = start + c.Length;
                delta -= 6;
            }
            else if (inside.Length >= 4 && inside.StartsWith("/*", StringComparison.Ordinal) && inside.EndsWith("*/", StringComparison.Ordinal))
            {
                var inner = inside[2..^2];
                if (inner.StartsWith(' ')) inner = inner[1..];
                if (inner.EndsWith(' ')) inner = inner[..^1];
                edits.Add(new(c.Start, c.Length, inner));
                start = c.Start + delta;
                end = start + inner.Length;
                delta += inner.Length - c.Length;
            }
            else
            {
                edits.Add(new(c.Start, c.Length, open + inside + close));
                start = c.Start + delta + 3;
                end = start + c.Length;
                delta += 6;
            }
            results[i] = (start, end, c.Caret < c.Anchor);
        }
        return new(edits, [.. results.Select(r => r.Backwards ? new TextCursor(r.End, r.Start) : new(r.Start, r.End))]);
    }

    public static EditResult TrimTrailingSpace(string text, IReadOnlyList<TextCursor> cursors)
    {
        var lines = new Lines(text);
        return Mapped(cursors, [.. Enumerable.Range(0, lines.Count).Select(l =>
        {
            var end = lines.End(l);
            var start = end;
            while (start > lines.Start(l) && text[start - 1] is ' ' or '\t') start--;
            return new TextEdit(start, end - start, "");
        }).Where(e => e.Length > 0)]);
    }

    public static TextCursor Expand(string text, TextCursor cursor)
    {
        var lines = new Lines(text);
        var (first, last) = lines.Of(cursor);
        var ranges = new List<(int Start, int End)>
        {
            (WordAt(text, cursor.Caret).Start, WordAt(text, cursor.Caret).End),
            (lines.Indent(first), lines.End(last)),
            (0, text.Length),
        };
        ranges.AddRange(SqlScript.Split(text).Select(s => (s.Start, s.End)));
        var open = new Stack<int>();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '(' or '[') open.Push(i);
            else if (c is ')' or ']')
            {
                if (open.TryPop(out var from)) Add(from, i);
            }
            else if (c is '\'' or '"' or '`')
            {
                var to = text.IndexOf(c, i + 1);
                while (to >= 0 && to + 1 < text.Length && text[to + 1] == c) to = to + 2 < text.Length ? text.IndexOf(c, to + 2) : -1;
                if (to < 0) break;
                Add(i, to);
                i = to;
            }
            else if (string.CompareOrdinal(text, i, "--", 0, 2) == 0) i = lines.End(lines.At(i));
            else if (string.CompareOrdinal(text, i, "/*", 0, 2) == 0)
            {
                var to = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (to < 0) break;
                i = to + 1;
            }
        }
        return ranges.Where(r => r.Start <= cursor.Start && r.End >= cursor.End && r.End - r.Start > cursor.Length)
            .OrderBy(r => r.End - r.Start).Select(r => new TextCursor(r.Start, r.End)).DefaultIfEmpty(cursor).First();

        void Add(int from, int to)
        {
            ranges.Add((from + 1, to));
            ranges.Add((from, to + 1));
        }
    }

    public static TextCursor WordAt(string text, int offset)
    {
        var (start, end) = (offset, offset);
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        while (end < text.Length && IsWordChar(text[end])) end++;
        return new(start, end);
    }

    /// <summary>Offset of "12" or "12:5" (line, column), kept inside the text.</summary>
    public static int? ParsePosition(string text, string position)
    {
        var parts = position.Split([':', ',']);
        if (parts.Length > 2 || !int.TryParse(parts[0], NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var line)) return null;
        var column = 1;
        if (parts.Length == 2 && parts[1].Trim().Length > 0 && !int.TryParse(parts[1], out column)) return null;
        var lines = new Lines(text);
        return lines.Offset((Math.Clamp(line, 1, lines.Count) - 1, Math.Max(column, 1) - 1));
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '#' or '@';

    private static int Previous(string text, int at) =>
        at < 2 ? 0 : text[at - 1] == '\n' && text[at - 2] == '\r' || char.IsSurrogatePair(text[at - 2], text[at - 1]) ? at - 2 : at - 1;

    private static int Next(string text, int at) =>
        at + 2 > text.Length ? text.Length : text[at] == '\r' && text[at + 1] == '\n' || char.IsSurrogatePair(text[at], text[at + 1]) ? at + 2 : at + 1;

    private static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : IsWordChar(c) ? 1 : 2;

    private static int WordLeft(string text, int at)
    {
        while (at > 0 && Kind(text[at - 1]) == 0) at--;
        if (at == 0) return 0;
        for (var kind = Kind(text[at - 1]); at > 0 && Kind(text[at - 1]) == kind;) at--;
        return at;
    }

    private static int WordRight(string text, int at)
    {
        while (at < text.Length && Kind(text[at]) == 0) at++;
        if (at == text.Length) return at;
        for (var kind = Kind(text[at]); at < text.Length && Kind(text[at]) == kind;) at++;
        return at;
    }

    private static EditResult Replace(IReadOnlyList<TextCursor> cursors, Func<TextCursor, int, (int Start, int End, string Insert)> edit,
        Func<string, int>? caretIn = null)
    {
        var edits = new List<TextEdit>();
        var results = new TextCursor[cursors.Count];
        var (done, delta, index) = (0, 0, 0);
        foreach (var (cursor, order) in cursors.Select((c, i) => (c, i)).OrderBy(x => x.c.Start))
        {
            var (start, end, insert) = edit(cursor, index++);
            start = Math.Max(start, done);
            end = Math.Max(end, start);
            if (end > start || insert.Length > 0) edits.Add(new(start, end - start, insert));
            results[order] = TextCursor.At(start + delta + (caretIn?.Invoke(insert) ?? insert.Length));
            delta += insert.Length - (end - start);
            done = end;
        }
        return new(edits, Merge(results));
    }

    private static EditResult Mapped(IReadOnlyList<TextCursor> cursors, IReadOnlyList<TextEdit> edits)
    {
        return new(edits, Merge([.. cursors.Select(c => c.IsEmpty ? TextCursor.At(Map(c.Caret, true))
            : new TextCursor(Map(c.Anchor, c.Anchor > c.Caret), Map(c.Caret, c.Caret > c.Anchor)))]));

        int Map(int offset, bool afterInsert)
        {
            var delta = 0;
            foreach (var e in edits)
            {
                if (e.Start > offset || e.Start == offset && !(afterInsert && e.Length == 0)) break;
                delta += e.Text.Length - Math.Min(e.Length, offset - e.Start);
            }
            return offset + delta;
        }
    }

    private static EditResult Relocate(string text, IReadOnlyList<TextEdit> edits, IEnumerable<((int, int) Anchor, (int, int) Caret)> places)
    {
        var lines = new Lines(new EditResult(edits, []).Apply(text));
        return new(edits, Merge([.. places.Select(p => new TextCursor(lines.Offset(p.Anchor), lines.Offset(p.Caret)))]));
    }

    private sealed class Lines
    {
        private readonly string _text;
        private readonly List<int> _starts = [0];

        public Lines(string text)
        {
            _text = text;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\n' || text[i] == '\r' && !(i + 1 < text.Length && text[i + 1] == '\n')) _starts.Add(i + 1);
        }

        public int Count => _starts.Count;

        public int At(int offset) => _starts.BinarySearch(offset) is var i && i >= 0 ? i : ~i - 1;

        public int Start(int line) => _starts[line];

        public int FullEnd(int line) => line + 1 < Count ? _starts[line + 1] : _text.Length;

        public int End(int line)
        {
            if (line + 1 >= Count) return _text.Length;
            var end = _starts[line + 1] - 1;
            return end > _starts[line] && _text[end] == '\n' && _text[end - 1] == '\r' ? end - 1 : end;
        }

        public int Indent(int line)
        {
            var (at, end) = (Start(line), End(line));
            while (at < end && _text[at] is ' ' or '\t') at++;
            return at;
        }

        public string Break(int line)
        {
            var from = line + 1 < Count ? line : line - 1;
            return from < 0 ? Environment.NewLine : _text[End(from)..FullEnd(from)];
        }

        public (int First, int Last) Of(TextCursor c)
        {
            var (first, last) = (At(c.Start), At(c.End));
            return last > first && Start(last) == c.End ? (first, last - 1) : (first, last);
        }

        public List<int> Touched(IReadOnlyList<TextCursor> cursors) =>
            [.. cursors.Select(Of).SelectMany(b => Enumerable.Range(b.First, b.Last - b.First + 1)).Distinct().Order()];

        public List<(int First, int Last)> Blocks(IReadOnlyList<TextCursor> cursors)
        {
            var blocks = new List<(int First, int Last)>();
            foreach (var line in Touched(cursors))
            {
                if (blocks.Count > 0 && blocks[^1].Last == line - 1) blocks[^1] = (blocks[^1].First, line);
                else blocks.Add((line, line));
            }
            return blocks;
        }

        public (int Line, int Column) Place(int offset) => (At(offset), offset - Start(At(offset)));

        public int Offset((int Line, int Column) place) => place.Line >= Count ? _text.Length : Math.Min(Start(Math.Max(place.Line, 0)) + place.Column, End(Math.Max(place.Line, 0)));

        public int? Vertical(int offset, int direction)
        {
            var (line, column) = Place(offset);
            return line + direction < 0 || line + direction >= Count ? null : Offset((line + direction, column));
        }
    }
}
