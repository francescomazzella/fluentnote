using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    /// <summary>Text with "|" for the caret or "{...}" for a selection, so a test reads like what's on screen.</summary>
    internal static class TextNotation
    {
        public static (string Text, int Start, int Length) Parse(string input)
        {
            int open = input.IndexOf('{', StringComparison.Ordinal);
            if (open >= 0)
            {
                int close = input.IndexOf('}', StringComparison.Ordinal);
                return (input.Remove(close, 1).Remove(open, 1), open, close - open - 1);
            }

            int caret = input.IndexOf('|', StringComparison.Ordinal);
            return (input.Remove(caret, 1), caret, 0);
        }

        /// <summary>The text after the edit, with its caret or selection marked; null when there was no edit.</summary>
        public static string? Apply(string text, TextEdit? edit)
        {
            if (edit is not { } change)
            {
                return null;
            }

            string result = text.Remove(change.Start, change.Length).Insert(change.Start, change.Text);
            return change.SelectionLength > 0
                ? result.Insert(change.SelectionStart + change.SelectionLength, "}").Insert(change.SelectionStart, "{")
                : result.Insert(change.SelectionStart, "|");
        }
    }
}
