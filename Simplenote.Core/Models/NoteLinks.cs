namespace Simplenote.Core.Models
{
    public static class NoteLinks
    {
        public const string Prefix = "simplenote://note/";

        /// <summary>A Markdown link to a note, with the brackets in its title escaped so they don't end the link's text.</summary>
        public static string ToMarkdown(string id, string title)
        {
            string text = title
                .Replace(@"\", @"\\", StringComparison.Ordinal)
                .Replace("[", @"\[", StringComparison.Ordinal)
                .Replace("]", @"\]", StringComparison.Ordinal);
            return $"[{text}]({Prefix}{id})";
        }

        /// <summary>
        /// The title being typed after a "[" for a link to a note, and where that "[" is; null when the caret isn't in
        /// one. A checkbox ("- [ ]", "- [x]"), a footnote ("[^1]") and an image ("![") aren't links.
        /// </summary>
        public static (int Start, string Query)? QueryAt(string text, int caret)
        {
            int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
            int bracket = caret == lineStart ? -1 : text.LastIndexOf('[', caret - 1, caret - lineStart);
            if (bracket < 0)
            {
                return null;
            }

            string query = text[(bracket + 1)..caret];
            bool isLink = query.Length > 0 && !query.Contains(']') && query[0] is not (' ' or '^') && (bracket == 0 || text[bracket - 1] is not ('!' or '\\'));
            bool isCheckbox = query is "x" or "X" && text[lineStart..bracket].Trim() is "-" or "*" or "+";
            return isLink && !isCheckbox ? (bracket, query) : null;
        }

        /// <summary>The notes outside the trash that link to the note with <paramref name="id"/>, most recently changed first.</summary>
        public static IReadOnlyList<Note> Referencing(string id, IEnumerable<Note> notes)
        {
            string link = Prefix + id;
            return [.. notes
                .Where(note => note.Id != id && !note.IsTrashed && ContainsLink(note.Content, link))
                .OrderByDescending(note => note.ModifiedAt)];
        }

        // The link must end there, so that one id isn't found inside a longer one.
        private static bool ContainsLink(string content, string link)
        {
            for (int index = content.IndexOf(link, StringComparison.Ordinal); index >= 0; index = content.IndexOf(link, index + 1, StringComparison.Ordinal))
            {
                int end = index + link.Length;
                if (end == content.Length || !char.IsLetterOrDigit(content[end]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
