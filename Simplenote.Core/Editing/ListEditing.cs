using System.Globalization;
using System.Text.RegularExpressions;

namespace Simplenote.Core.Editing
{
    public readonly record struct TextEdit(int Start, int Length, string Text, int SelectionStart, int SelectionLength = 0);

    /// <summary>
    /// List editing as in the other Simplenote apps: Enter continues a list, Tab and Shift+Tab indent it, and the
    /// checklist command adds or removes "- [ ] ". Lines may end in "\r" (TextBox) or "\n".
    /// </summary>
    public static partial class ListEditing
    {
        private const string Checkbox = "- [ ] ";

        /// <summary>The edit for Enter at <paramref name="caret"/>; null for a plain newline.</summary>
        public static TextEdit? ContinueList(string text, int caret, string newline)
        {
            (int lineStart, int lineEnd) = LineAt(text, caret);
            Match marker = ListMarker().Match(text, lineStart, lineEnd - lineStart);
            if (!marker.Success || caret < lineStart + marker.Length)
            {
                return null;
            }

            // Enter on an item with nothing after its marker ends the list.
            if (string.IsNullOrWhiteSpace(text[(lineStart + marker.Length)..lineEnd]))
            {
                return new TextEdit(lineStart, lineEnd - lineStart, string.Empty, lineStart);
            }

            string next = marker.Groups["indent"].Value + NextMarker(marker);
            return new TextEdit(caret, 0, newline + next, caret + newline.Length + next.Length);
        }

        public static TextEdit? Indent(string text, int caret, bool outdent)
        {
            (int lineStart, int lineEnd) = LineAt(text, caret);
            if (!ListMarker().Match(text, lineStart, lineEnd - lineStart).Success)
            {
                return null;
            }

            if (!outdent)
            {
                return new TextEdit(lineStart, 0, "\t", caret + 1);
            }

            int remove = text[lineStart] == '\t' ? 1 : CountLeadingSpaces(text, lineStart, max: 4);
            return remove == 0 ? null : new TextEdit(lineStart, remove, string.Empty, Math.Max(lineStart, caret - remove));
        }

        /// <summary>
        /// Adds a checkbox to each selected line, or removes them all if any has one. Bullets become checkboxes; blank
        /// lines in a multi-line selection are left alone.
        /// </summary>
        public static TextEdit ToggleChecklist(string text, int selectionStart, int selectionLength)
        {
            int blockStart = LineAt(text, selectionStart).Start;
            int blockEnd = LineAt(text, selectionStart + selectionLength).End;
            string block = text[blockStart..blockEnd];
            string[] lines = LineBreak().Split(block);
            string[] breaks = [.. LineBreak().Matches(block).Select(match => match.Value)];
            bool removing = lines.Any(line => ChecklistMarker().IsMatch(line));
            bool multiline = lines.Length > 1;

            System.Text.StringBuilder result = new();
            int caretShift = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string updated = removing ? RemoveCheckbox(line)
                    : multiline && string.IsNullOrWhiteSpace(line) ? line
                    : AddCheckbox(line);
                if (i == 0)
                {
                    caretShift = updated.Length - line.Length;
                }

                result.Append(updated);
                if (i < breaks.Length)
                {
                    result.Append(breaks[i]);
                }
            }

            string replacement = result.ToString();
            return multiline || selectionLength > 0
                ? new TextEdit(blockStart, block.Length, replacement, blockStart, replacement.Length)
                : new TextEdit(blockStart, block.Length, replacement, Math.Max(blockStart, selectionStart + caretShift));
        }

        private static string AddCheckbox(string line)
        {
            Match bullet = ListMarker().Match(line);
            if (bullet.Success && bullet.Groups["bullet"].Success)
            {
                return bullet.Groups["indent"].Value + Checkbox + line[bullet.Length..];
            }

            int indent = line.Length - line.TrimStart(' ', '\t').Length;
            return line[..indent] + Checkbox + line[indent..];
        }

        private static string RemoveCheckbox(string line)
        {
            Match checkbox = ChecklistMarker().Match(line);
            return checkbox.Success ? checkbox.Groups["indent"].Value + line[checkbox.Length..] : line;
        }

        // The marker for the next item: same bullet and spacing, an unticked box, or the next number.
        private static string NextMarker(Match marker)
        {
            if (marker.Groups["checkbox"].Success)
            {
                string checkbox = marker.Groups["checkbox"].Value.Replace("[x]", "[ ]", StringComparison.Ordinal).Replace("[X]", "[ ]", StringComparison.Ordinal);
                return checkbox.EndsWith(']') ? checkbox + " " : checkbox;
            }

            if (marker.Groups["number"].Success)
            {
                int number = int.Parse(marker.Groups["number"].Value, CultureInfo.InvariantCulture);
                return (number + 1).ToString(CultureInfo.InvariantCulture) + marker.Groups["numberEnd"].Value;
            }

            return marker.Groups["bullet"].Value;
        }

        private static (int Start, int End) LineAt(string text, int index)
        {
            int start = index;
            while (start > 0 && text[start - 1] is not ('\r' or '\n'))
            {
                start--;
            }

            int end = index;
            while (end < text.Length && text[end] is not ('\r' or '\n'))
            {
                end++;
            }

            return (start, end);
        }

        private static int CountLeadingSpaces(string text, int start, int max)
        {
            int count = 0;
            while (count < max && start + count < text.Length && text[start + count] == ' ')
            {
                count++;
            }

            return count;
        }

        // At the start of a line: indentation, then "- [ ] " / "- [x] ", a bullet ("- ", "* ", "+ ", "• ") or a number ("1. ", "1) ").
        // A checkbox may end the line without a space after it ("- [ ]"); the match is limited to one line, so $ is its end.
        [GeneratedRegex(@"\G(?<indent>[ \t]*)(?:(?<checkbox>-[ \t]+\[[ xX]\](?:[ \t]+|$))|(?<bullet>[-*+•][ \t]+)|(?<number>\d{1,9})(?<numberEnd>[.)][ \t]+))")]
        private static partial Regex ListMarker();

        [GeneratedRegex(@"^(?<indent>[ \t]*)-[ \t]+\[[ xX]\][ \t]?")]
        private static partial Regex ChecklistMarker();

        [GeneratedRegex(@"\r\n|\r|\n")]
        private static partial Regex LineBreak();
    }
}
