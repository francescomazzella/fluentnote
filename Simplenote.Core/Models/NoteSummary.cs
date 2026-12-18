using System.Text.RegularExpressions;

namespace Simplenote.Core.Models
{
    /// <summary>
    /// The title and preview lines the note list shows. For a Markdown note the Markdown is taken out, so only the
    /// text shows (as in the other Simplenote apps): no "#", "**", "- [ ]", link addresses, rules or code fences.
    /// </summary>
    public static partial class NoteSummary
    {
        private static readonly string[] _lineBreaks = ["\r\n", "\r", "\n"];

        /// <summary>The note's non-empty lines as the list shows them.</summary>
        public static IEnumerable<string> Lines(string content, bool markdown)
        {
            foreach (string raw in content.Split(_lineBreaks, StringSplitOptions.None))
            {
                string line = (markdown ? StripMarkdown(raw) : raw).Trim();
                if (line.Length > 0)
                {
                    yield return line;
                }
            }
        }

        /// <summary>One line of Markdown as plain text; empty for lines that are only syntax (rules, fences, table rulers).</summary>
        public static string StripMarkdown(string line)
        {
            if (RuleOrFence().IsMatch(line) || TableRuler().IsMatch(line))
            {
                return string.Empty;
            }

            string text = BlockPrefix().Replace(line, string.Empty);
            text = Image().Replace(text, "$1");
            text = Link().Replace(text, "$1");
            text = FootnoteReference().Replace(text, string.Empty);
            text = AngleLink().Replace(text, "$1");
            text = Code().Replace(text, "$1");
            text = Delimited().Replace(text, "$2");
            text = Emphasis().Replace(text, "$2");
            text = TableBar().Replace(text, " ");
            return MultipleSpaces().Replace(text, " ");
        }

        // Quote markers, a heading's #s, list markers and a checkbox, at the start of a line.
        [GeneratedRegex(@"^\s*(?:>\s?)*(?:#{1,6}(?:\s+|$)|(?:[-*+]|\d{1,9}[.)])\s+(?:\[[ xX]\]\s+)?)?")]
        private static partial Regex BlockPrefix();

        [GeneratedRegex(@"^\s*(?:(?:[-*_]\s*){3,}|```.*|~~~.*)$")]
        private static partial Regex RuleOrFence();

        [GeneratedRegex(@"^\s*\|?\s*:?-{3,}:?\s*(?:\|\s*:?-{3,}:?\s*)*\|?\s*$")]
        private static partial Regex TableRuler();

        [GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)")]
        private static partial Regex Image();

        // [text](address) and [text][reference].
        [GeneratedRegex(@"\[([^\]\^][^\]]*)\](?:\([^)]*\)|\[[^\]]*\])")]
        private static partial Regex Link();

        [GeneratedRegex(@"\[\^[^\]]+\]")]
        private static partial Regex FootnoteReference();

        [GeneratedRegex(@"<((?:https?|mailto|simplenote):[^>\s]+)>")]
        private static partial Regex AngleLink();

        [GeneratedRegex(@"`([^`]+)`")]
        private static partial Regex Code();

        // **bold**, __bold__, ~~strike~~, ==mark==, ++underline++.
        [GeneratedRegex(@"(\*\*|__|~~|==|\+\+)(\S(?:.*?\S)?)\1")]
        private static partial Regex Delimited();

        // *italic* and _italic_ (not inside words, so snake_case stays).
        [GeneratedRegex(@"(?<![\w*])(\*|_)(\S(?:.*?\S)?)\1(?![\w*])")]
        private static partial Regex Emphasis();

        [GeneratedRegex(@"\s*\|\s*")]
        private static partial Regex TableBar();

        [GeneratedRegex(@" {2,}")]
        private static partial Regex MultipleSpaces();
    }
}
