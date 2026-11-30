using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ExPlane.Modules.Notes;

public enum ListKind { Bullet, Number }

/// <summary>Lists in plain-text notes, after any indentation: "● to do" / "✔ done" and "1. first".</summary>
public static class NoteLists
{
    public const char Open = '●';
    public const char Done = '✔';

    // A number needs the dot and a space, and at most three digits, so "3.5 kg" and "2026. " stay plain text.
    private static readonly Regex Marker = new(
        @"^(?<indent>[ \t]*)(?:(?<bullet>[●✔]) ?|(?<number>[0-9]{1,3})\. )", RegexOptions.CultureInvariant);

    private static readonly Regex OldBox = new(
        @"^(?<indent>[ \t]*)(?<box>[☐☑])", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>Turns the square boxes used before (☐ ☑) into bullets, at the start of lines only.</summary>
    public static string ReplaceOldBoxes(string text) =>
        OldBox.Replace(text, m => m.Groups["indent"].Value + (m.Groups["box"].Value == "☐" ? Open : Done));

    /// <summary>Index of the bullet on the line containing <paramref name="index"/>, or -1 if it isn't a bullet line.</summary>
    public static int BulletOnLine(string text, int index)
    {
        var start = LineStart(text, index);
        var bullet = Marker.Match(text[start..LineEnd(text, index)]).Groups["bullet"];
        return bullet.Success ? start + bullet.Index : -1;
    }

    /// <summary>
    /// Makes the selected lines this kind of list (replacing the other kind), or plain text if they all are already.
    /// Blank lines in between are skipped. Numbers carry on from the line above.
    /// Returns the range to replace (whole lines) and its new text.
    /// </summary>
    public static (int Start, int Length, string Text) ToggleLines(string text, int selectionStart, int selectionLength, ListKind kind)
    {
        var start = LineStart(text, selectionStart);
        var end = LineEnd(text, selectionLength > 0 ? selectionStart + selectionLength - 1 : selectionStart);
        var lines = text[start..end].Split('\n');

        var onlyBlank = lines.All(string.IsNullOrWhiteSpace);
        bool Affected(string line) => onlyBlank || !string.IsNullOrWhiteSpace(line);
        var group = kind == ListKind.Bullet ? "bullet" : "number";
        var remove = lines.Where(Affected).All(line => Marker.Match(line).Groups[group].Success);

        var next = start > 0 ? NumberOf(text[LineStart(text, start - 1)..(start - 1)]) + 1 ?? 1 : 1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Affected(lines[i])) continue;
            var marker = Marker.Match(lines[i]);
            var indent = marker.Success ? marker.Groups["indent"].Value : Indent(lines[i]);
            var content = lines[i][(marker.Success ? marker.Length : indent.Length)..];

            if (remove) lines[i] = indent + content;
            else if (kind == ListKind.Number) lines[i] = $"{indent}{Format(next++)}{content}";
            else if (!marker.Groups["bullet"].Success) lines[i] = $"{indent}{Open} {content}"; // a tick stays
        }
        return (start, end - start, string.Join('\n', lines));
    }

    /// <summary>
    /// Enter inside a list: starts the next item and moves the numbers after it up, or ends the list on an empty item.
    /// Returns the range to replace, its new text and where the caret goes; null for an ordinary Enter.
    /// </summary>
    public static (int Start, int Length, string Text, int Caret)? Continue(string text, int caret)
    {
        var start = LineStart(text, caret);
        var end = LineEnd(text, caret);
        var line = text[start..end];
        var marker = Marker.Match(line);
        if (!marker.Success || caret < start + marker.Length) return null;
        if (string.IsNullOrWhiteSpace(line[marker.Length..])) return (start, line.TrimEnd('\r').Length, "", start);

        var indent = marker.Groups["indent"].Value;
        var number = NumberOf(line);
        if (number >= 999) return null;
        var item = Environment.NewLine + indent + (number is { } n ? Format(n + 1) : $"{Open} ");

        // Only lines that carry on the count move up, so any other numbering is left alone.
        var result = new StringBuilder(item).Append(text, caret, end - caret);
        for (var expected = number + 1; expected < 999 && end < text.Length; expected++)
        {
            var lineStart = end + 1;
            var lineEnd = LineEnd(text, lineStart);
            var following = text[lineStart..lineEnd];
            var next = Marker.Match(following);
            if (NumberOf(following) != expected || next.Groups["indent"].Value != indent) break;

            result.Append('\n').Append(indent).Append(Format(expected.Value + 1)).Append(following, next.Length, following.Length - next.Length);
            end = lineEnd;
        }
        return (caret, end - caret, result.ToString(), caret + item.Length);
    }

    /// <summary>"3 left", "All done", "Empty", or else the first line.</summary>
    public static string Summarize(string text)
    {
        var bullets = text.Split('\n').Select(line => Marker.Match(line).Groups["bullet"]).Where(b => b.Success).ToList();
        if (bullets.Count == 0) return string.IsNullOrWhiteSpace(text) ? "Empty" : text.TrimStart().Split('\n', 2)[0].Trim();

        var open = bullets.Count(b => b.Value[0] == Open);
        return open == 0 ? "All done" : $"{open} left";
    }

    private static string Format(int number) => number.ToString(CultureInfo.InvariantCulture) + ". ";

    private static int? NumberOf(string line)
    {
        var number = Marker.Match(line).Groups["number"];
        return number.Success ? int.Parse(number.Value, CultureInfo.InvariantCulture) : null;
    }

    private static string Indent(string line) => line[..^line.TrimStart(' ', '\t').Length];

    private static int LineStart(string text, int index) => index <= 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;

    private static int LineEnd(string text, int index)
    {
        var end = text.IndexOf('\n', Math.Min(index, text.Length));
        return end < 0 ? text.Length : end;
    }
}
