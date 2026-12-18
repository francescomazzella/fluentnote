using System.Text;

namespace Simplenote.Core.Editing
{
    /// <summary>
    /// Maps between a note's text (lines ending in "\n") and the editor's: lines ending in "\r", and "- [ ]" or "- [x]"
    /// at a line's start shown as one checkbox character, as in the macOS app. Notes that already have a checkbox
    /// character are shown as they are, so the mapping round-trips.
    /// </summary>
    public static class EditorDisplay
    {
        public const char Unchecked = '';
        public const char Checked = '';

        private const int MarkerLength = 5;

        public static bool CanShowCheckboxes(string note)
        {
            return note.IndexOfAny([Unchecked, Checked]) < 0;
        }

        public static bool IsCheckbox(char c)
        {
            return c is Unchecked or Checked;
        }

        public static string ToDisplay(string note, bool checkboxes)
        {
            StringBuilder display = new(note.Length);
            int copied = 0;
            if (checkboxes)
            {
                foreach (int marker in Markers(note))
                {
                    display.Append(note, copied, marker - copied).Append(note[marker + 3] == 'x' ? Checked : Unchecked);
                    copied = marker + MarkerLength;
                }
            }

            return display.Append(note, copied, note.Length - copied).Replace('\n', '\r').ToString();
        }

        /// <summary>Line breaks typed with Shift+Enter ("\v") also become "\n".</summary>
        public static string ToNote(string display, bool checkboxes)
        {
            StringBuilder note = new(display.Length);
            foreach (char c in display)
            {
                _ = c switch
                {
                    '\r' or '\v' => note.Append('\n'),
                    Unchecked when checkboxes => note.Append("- [ ]"),
                    Checked when checkboxes => note.Append("- [x]"),
                    _ => note.Append(c),
                };
            }

            return note.ToString();
        }

        public static int ToNoteIndex(string display, int index, bool checkboxes)
        {
            if (!checkboxes)
            {
                return index;
            }

            int glyphs = 0;
            for (int i = 0; i < index && i < display.Length; i++)
            {
                if (IsCheckbox(display[i]))
                {
                    glyphs++;
                }
            }

            return index + (glyphs * (MarkerLength - 1));
        }

        /// <summary>An index inside a checkbox marker maps to just after its checkbox.</summary>
        public static int ToDisplayIndex(string note, int index, bool checkboxes)
        {
            if (!checkboxes)
            {
                return index;
            }

            int shift = 0;
            foreach (int marker in Markers(note))
            {
                if (marker >= index)
                {
                    break;
                }

                if (index < marker + MarkerLength)
                {
                    return marker - shift + 1;
                }

                shift += MarkerLength - 1;
            }

            return index - shift;
        }

        // Where each "- [ ]" or "- [x]" shown as a checkbox starts: at the start of a line after any indent, followed
        // by a space, a tab or the end of the line.
        private static IEnumerable<int> Markers(string note)
        {
            int lineStart = 0;
            while (lineStart <= note.Length)
            {
                int i = lineStart;
                while (i < note.Length && note[i] is ' ' or '\t')
                {
                    i++;
                }

                if (IsMarker(note, i))
                {
                    yield return i;
                }

                int lineEnd = note.IndexOf('\n', i);
                if (lineEnd < 0)
                {
                    yield break;
                }

                lineStart = lineEnd + 1;
            }
        }

        private static bool IsMarker(string note, int i)
        {
            return i + MarkerLength <= note.Length
                && string.CompareOrdinal(note, i, "- [", 0, 3) == 0
                && note[i + 3] is ' ' or 'x'
                && note[i + 4] == ']'
                && (i + MarkerLength == note.Length || note[i + MarkerLength] is ' ' or '\t' or '\n');
        }
    }
}
