using DbClient.Core;

namespace DbClient.Tests.Core;

// "|" is a cursor, "[abc|]" a selection with the caret at its end and "[|abc]" one with the caret at its start.
public sealed class TextCommandsTests
{
    [Theory]
    [InlineData("a|b\nc|d", "ax|b\ncx|d")]
    [InlineData("[ab|] [ab|]", "x| x|")]
    public void Insert_TypesAtEveryCursor(string before, string after) => Check(before, after, (t, c) => TextCommands.Insert(t, c, "x"));

    [Theory]
    [InlineData("[a|] [b|]", "1\r\n2", "1| 2|")]
    [InlineData("[a|] [b|]", "1\r\n2\r\n", "1| 2|")]
    [InlineData("[a|] [b|]", "1", "1| 1|")]
    public void Paste_SplitsLinesWhenTheyMatchTheCursors(string before, string clip, string after) => Check(before, after, (t, c) => TextCommands.Paste(t, c, clip));

    [Theory]
    [InlineData("ab|c ab|c", false, "a|c a|c")]
    [InlineData("ab|c| x", false, "a| x")]
    [InlineData("a\r\n|b", false, "a|b")]
    [InlineData("one two| three|", true, "one | |")]
    public void Backspace(string before, bool word, string after) => Check(before, after, (t, c) => TextCommands.Backspace(t, c, word));

    [Theory]
    [InlineData("|abc |abc", false, "|bc |bc")]
    [InlineData("|one two", true, "| two")]
    [InlineData("ab|", false, "ab|")]
    public void Delete(string before, bool word, string after) => Check(before, after, (t, c) => TextCommands.Delete(t, c, word));

    [Theory]
    [InlineData("a\nb|b\nc", "a\nc|")]
    [InlineData("a\nb|b", "a|")]
    [InlineData("ab|c", "|")]
    [InlineData("a|\nb\nc|\nd", "b|\nd|")]
    [InlineData("[a\nb\n|]c", "|c")]
    public void DeleteLines(string before, string after) => Check(before, after, TextCommands.DeleteLines);

    [Theory]
    [InlineData("a\r\nb|b\r\nc", -1, "b|b\r\na\r\nc")]
    [InlineData("a\r\nb|b", -1, "b|b\r\na")]
    [InlineData("a|\nb\nc|\nd", 1, "b\na|\nd\nc|")]
    [InlineData("x\n[a\nb|]\nc", 1, "x\nc\n[a\nb|]")]
    public void MoveLines(string before, int direction, string after) => Check(before, after, (t, c) => TextCommands.MoveLines(t, c, direction)!);

    [Fact]
    public void MoveLines_StopsAtTheEdges()
    {
        Assert.Null(TextCommands.MoveLines("a\nb", [TextCursor.At(0)], -1));
        Assert.Null(TextCommands.MoveLines("a\nb", [TextCursor.At(3)], 1));
    }

    [Theory]
    [InlineData("a|b\nc", 1, "ab\na|b\nc")]
    [InlineData("a|b\nc", -1, "a|b\nab\nc")]
    [InlineData("a|\nb\nc|", 1, "a\na|\nb\nc\nc|")]
    [InlineData("a|\nb\nc|", -1, "a|\na\nb\nc|\nc")]
    [InlineData("[a\nb|]\nc", 1, "a\nb\n[a\nb|]\nc")]
    public void CopyLines(string before, int direction, string after) => Check(before, after, (t, c) => TextCommands.CopyLines(t, c, direction));

    [Theory]
    [InlineData("  a|b\nc", false, "  ab\n  |\nc")]
    [InlineData("  a|b\nc", true, "  |\n  ab\nc")]
    [InlineData("a|\nb|", false, "a\n|\nb\n|")]
    public void InsertLine(string before, bool above, string after) => Check(before, after, (t, c) => TextCommands.InsertLine(t, c, above));

    [Theory]
    [InlineData("[a\n\nb|]", "[  a\n\n  b|]")]
    [InlineData("a|", "  a|")]
    public void Indent(string before, string after) => Check(before, after, (t, c) => TextCommands.Indent(t, c, 2, spaces: true));

    [Theory]
    [InlineData("[   a\n b\n\tc|]", "[ a\nb\nc|]")]
    [InlineData("  |  a", "|  a")]
    [InlineData("a|", "a|")]
    public void Outdent(string before, string after) => Check(before, after, (t, c) => TextCommands.Outdent(t, c, 2));

    [Theory]
    [InlineData("a|", " ", "a   |")]
    [InlineData("a|", "\t", "a\t|")]
    public void Tab_GoesToTheNextStop(string before, string kind, string after) => Check(before, after, (t, c) => TextCommands.Tab(t, c, 4, kind == " "));

    [Theory]
    [InlineData("[  a\n    b|]", CommentMode.Toggle, "[  -- a\n  --   b|]")]
    [InlineData("[-- a\n--b|]", CommentMode.Toggle, "[a\nb|]")]
    [InlineData("[-- a\nb|]", CommentMode.Add, "[-- -- a\n-- b|]")]
    [InlineData("[-- a\nb|]", CommentMode.Remove, "[a\nb|]")]
    [InlineData("a|\nb\nc|", CommentMode.Toggle, "-- a|\nb\n-- c|")]
    public void Comment(string before, CommentMode mode, string after) => Check(before, after, (t, c) => TextCommands.Comment(t, c, mode));

    [Theory]
    [InlineData("x [ab|] y", "x /* [ab|] */ y")]
    [InlineData("x /* [ab|] */ y", "x [ab|] y")]
    [InlineData("x [/* ab */|] y", "x [ab|] y")]
    [InlineData("x|", "x/* | */")]
    [InlineData("x/* | */", "x|")]
    public void BlockComment(string before, string after) => Check(before, after, TextCommands.BlockComment);

    [Fact]
    public void TrimTrailingSpace() => Check("a  \r\nb \t|\r\nc", "a\r\nb|\r\nc", TextCommands.TrimTrailingSpace);

    [Fact]
    public void NewLine_KeepsTheIndent() => Check("  a|b\n|c", "  a\n  |b\n\n|c", TextCommands.NewLine);

    [Theory]
    [InlineData("id, i|d2, id", "id, [id2|], id")]
    [InlineData("[id|], id2, ID", "[id|], [id|]2, ID")]
    [InlineData("a [id|] [id|]", "a [id|] [id|]")]
    public void AddNextMatch_Selection(string before, string after) => CheckCursors(before, after, (t, c) => TextCommands.AddNextMatch(t, c, wholeWord: false));

    [Fact]
    public void AddNextMatch_WholeWordSkipsLongerWordsAndWraps()
    {
        const string text = "id id2 x.id ID";
        var cursors = TextCommands.AddNextMatch(text, [TextCursor.At(9)], true);
        Assert.Equal([new(9, 11)], cursors);
        cursors = TextCommands.AddNextMatch(text, cursors, true);
        Assert.Equal([new(9, 11), new(0, 2)], cursors);
        Assert.Equal(cursors, TextCommands.AddNextMatch(text, cursors, true));
    }

    [Fact]
    public void MoveToNextMatch_DropsTheLastOne() =>
        CheckCursors("[a|] [a|] a", "[a|] a [a|]", (t, c) => TextCommands.MoveToNextMatch(t, c, false));

    [Fact]
    public void SelectAllMatches() => CheckCursors("a|b x ab abc", "[ab|] x [ab|] abc", (t, c) => TextCommands.SelectAllMatches(t, c[0], true));

    [Theory]
    [InlineData("ab|c\na\nabc", 1, "ab|c\na|\nabc")]
    [InlineData("a|\nb|\nc", 1, "a|\nb|\nc|")]
    [InlineData("a|\nb", -1, "a|\nb")]
    public void AddCursorVertically(string before, int direction, string after) =>
        CheckCursors(before, after, (t, c) => TextCommands.AddCursorVertically(t, c, direction));

    [Fact]
    public void AddCursorVertically_MakesTheNewestTheMainOne()
    {
        var cursors = TextCommands.AddCursorVertically("a\nb\nc", [TextCursor.At(4)], -1);
        cursors = TextCommands.AddCursorVertically("a\nb\nc", cursors, -1);
        Assert.Equal([4, 2, 0], cursors.Select(c => c.Caret));
    }

    [Fact]
    public void CursorsAtLineEnds() => CheckCursors("[ab\nc\n|]d", "ab|\nc|\nd", TextCommands.CursorsAtLineEnds);

    [Theory]
    [InlineData("a|b\ncd\ne", "[ab\n|]cd\ne")]
    [InlineData("[ab\n|]cd\ne", "[ab\ncd\n|]e")]
    public void SelectLines_GrowsWhenRepeated(string before, string after) => CheckCursors(before, after, TextCommands.SelectLines);

    [Fact]
    public void Expand_GoesFromWordToStatement()
    {
        const string text = "select 1; select f(a.name, 'x y') from t; select 2";
        var cursor = TextCursor.At(text.IndexOf("name", StringComparison.Ordinal) + 1);
        var seen = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            cursor = TextCommands.Expand(text, cursor);
            seen.Add(text[cursor.Start..cursor.End]);
        }
        Assert.Equal(["name", "a.name, 'x y'", "(a.name, 'x y')", "select f(a.name, 'x y') from t"], seen.Select(s => s.TrimEnd(';')));
        var quoted = TextCommands.Expand(text, new(text.IndexOf('x'), text.IndexOf('x') + 1));
        Assert.Equal("x y", text[quoted.Start..quoted.End]);
        Assert.Equal(new(0, text.Length), TextCommands.Expand(text, new(0, text.Length)));
    }

    [Theory]
    [InlineData("a|b\ncd|", CursorMove.Left, false, "|ab\nc|d")]
    [InlineData("[ab|]", CursorMove.Left, false, "|ab")]
    [InlineData("a|b", CursorMove.Right, true, "a[b|]")]
    [InlineData("  a|b", CursorMove.LineStart, false, "  |ab")]
    [InlineData("  |ab", CursorMove.LineStart, false, "|  ab")]
    [InlineData("a|\nb|", CursorMove.Up, false, "|a|\nb")]
    [InlineData("one| two", CursorMove.WordRight, false, "one two|")]
    [InlineData("a|b|c", CursorMove.LineEnd, false, "abc|")]
    public void Move(string before, CursorMove move, bool extend, string after) => CheckCursors(before, after, (t, c) => TextCommands.Move(t, c, move, extend));

    [Theory]
    [InlineData("2", 3)]
    [InlineData("2:2", 4)]
    [InlineData("99", 6)]
    [InlineData("0", 0)]
    [InlineData("1:99", 2)]
    [InlineData("x", null)]
    [InlineData("", null)]
    public void ParsePosition(string position, int? offset) => Assert.Equal(offset, TextCommands.ParsePosition("ab\ncd\nef", position));

    [Fact]
    public void Commands_WorkOnEmptyText()
    {
        TextCursor[] at = [TextCursor.At(0)];
        Assert.All(new Func<EditResult?>[]
        {
            () => TextCommands.DeleteLines("", at), () => TextCommands.CopyLines("", at, 1), () => TextCommands.InsertLine("", at, true),
            () => TextCommands.Comment("", at, CommentMode.Toggle), () => TextCommands.Backspace("", at), () => TextCommands.Delete("", at),
            () => TextCommands.Outdent("", at, 4), () => TextCommands.NewLine("", at), () => TextCommands.TrimTrailingSpace("", at),
        }, run => Assert.All(run()!.Cursors, c => Assert.InRange(c.Caret, 0, run()!.Apply("").Length)));
        Assert.Equal(at, TextCommands.AddNextMatch("", at, true));
        Assert.Equal(at, TextCommands.SelectAllMatches("", at[0], true));
        Assert.Equal(at[0], TextCommands.Expand("", at[0]));
    }

    [Fact]
    public void Copy_TakesSelectionsOrWholeLines()
    {
        var (text, cursors) = Parse("[ab|] x\nc|d");
        Assert.Equal($"ab{Environment.NewLine}cd", TextCommands.Copy(text, cursors));
    }

    private static void Check(string before, string after, Func<string, IReadOnlyList<TextCursor>, EditResult> command)
    {
        var (text, cursors) = Parse(before);
        var change = command(text, cursors);
        for (var i = 1; i < change.Edits.Count; i++) Assert.True(change.Edits[i].Start >= change.Edits[i - 1].Start + change.Edits[i - 1].Length);
        Assert.Equal(after, Show(change.Apply(text), change.Cursors));
    }

    private static void CheckCursors(string before, string after, Func<string, IReadOnlyList<TextCursor>, IReadOnlyList<TextCursor>> command)
    {
        var (text, cursors) = Parse(before);
        Assert.Equal(after, Show(text, command(text, cursors)));
    }

    private static (string Text, IReadOnlyList<TextCursor> Cursors) Parse(string marked)
    {
        var text = new System.Text.StringBuilder();
        var cursors = new List<TextCursor>();
        int? open = null, caret = null;
        foreach (var c in marked)
        {
            if (c == '[') (open, caret) = (text.Length, null);
            else if (c == '|') { if (open is null) cursors.Add(TextCursor.At(text.Length)); else caret = text.Length; }
            else if (c == ']')
            {
                cursors.Add(caret == open && text.Length > open ? new(text.Length, open!.Value) : new(open!.Value, text.Length));
                open = null;
            }
            else text.Append(c);
        }
        return (text.ToString(), cursors);
    }

    private static string Show(string text, IReadOnlyList<TextCursor> cursors)
    {
        foreach (var c in cursors.OrderByDescending(c => c.Start))
            text = c.IsEmpty ? text.Insert(c.Caret, "|") : text.Insert(c.End, c.Caret == c.End ? "|]" : "]").Insert(c.Start, c.Caret == c.End ? "[" : "[|");
        return text;
    }
}
