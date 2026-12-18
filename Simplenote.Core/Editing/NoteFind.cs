using System.Globalization;
using System.Text;

namespace Simplenote.Core.Editing
{
    /// <summary>
    /// Find and replace in a note's text. Matches ignore case and accents, as search does, and the text typed is found
    /// as a whole (spaces included), not word by word.
    /// </summary>
    /// <summary>How far a find has got, without saying it in any particular language.</summary>
    public enum FindProgress
    {
        /// <summary>Nothing is being searched for.</summary>
        Idle,

        /// <summary>There is nothing to find.</summary>
        NoMatches,

        /// <summary>There are matches, and none of them is the current one.</summary>
        Matches,

        /// <summary>One match is current.</summary>
        Position,
    }

    public static class NoteFind
    {
        /// <summary>Each match on its own, one after another, even where they touch (search's highlights merge those).</summary>
        public static IReadOnlyList<(int Start, int Length)> Matches(string text, string query)
        {
            List<(int Start, int Length)> matches = [];
            if (query.Length == 0)
            {
                return matches;
            }

            CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
            int start = 0;
            while (start < text.Length)
            {
                int index = compare.IndexOf(text.AsSpan(start), query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace, out int length);
                if (index < 0 || length == 0)
                {
                    break;
                }

                matches.Add((start + index, length));
                start += index + length;
            }

            return matches;
        }

        /// <summary>The match the selection is exactly on, or -1.</summary>
        public static int IndexOf(IReadOnlyList<(int Start, int Length)> matches, int selectionStart, int selectionLength)
        {
            for (int index = 0; index < matches.Count; index++)
            {
                if (matches[index].Start == selectionStart && matches[index].Length == selectionLength)
                {
                    return index;
                }
            }

            return -1;
        }

        /// <summary>
        /// The match to go to from the selection: the next starting after its start (or at it with
        /// <paramref name="includeCurrent"/>, so typing more of the word keeps the match), or the previous ending before
        /// it, wrapping round. -1 if there are none.
        /// </summary>
        public static int Next(IReadOnlyList<(int Start, int Length)> matches, int selectionStart, int selectionLength, bool forward, bool includeCurrent = false)
        {
            if (matches.Count == 0)
            {
                return -1;
            }

            if (forward)
            {
                // A match starting where the caret is counts too, but not the one already selected
                bool fromHere = includeCurrent || selectionLength == 0;
                for (int index = 0; index < matches.Count; index++)
                {
                    int start = matches[index].Start;
                    if (start > selectionStart || (start == selectionStart && fromHere))
                    {
                        return index;
                    }
                }

                return 0;
            }

            for (int index = matches.Count - 1; index >= 0; index--)
            {
                if (matches[index].Start < selectionStart)
                {
                    return index;
                }
            }

            return matches.Count - 1;
        }

        public static string ReplaceAll(string text, IReadOnlyList<(int Start, int Length)> matches, string replacement)
        {
            StringBuilder result = new(text.Length);
            int position = 0;
            foreach ((int start, int length) in matches)
            {
                _ = result.Append(text, position, start - position).Append(replacement);
                position = start + length;
            }

            return result.Append(text, position, text.Length - position).ToString();
        }

        /// <summary>
        /// Where the search has got to, for the UI to put into words.
        /// </summary>
        /// <param name="query">What is being searched for.</param>
        /// <param name="count">How many matches there are.</param>
        /// <param name="current">The index of the current match, or negative when there is none.</param>
        /// <returns>The state, the number of matches, and which one is current, counting from one.</returns>
        /// <remarks>
        /// This used to return the sentence itself — "3 of 12", "No results" — which put English in a
        /// library that has no business holding any. The rule is the part worth keeping and testing
        /// here; the wording belongs to whoever is showing it, in whatever language they are showing
        /// it in.
        /// </remarks>
        public static (FindProgress Progress, int Count, int Position) ProgressOf(string query, int count, int current)
        {
            return query.Length == 0 ? (FindProgress.Idle, 0, 0)
                : count == 0 ? (FindProgress.NoMatches, 0, 0)
                : current < 0 ? (FindProgress.Matches, count, 0)
                : (FindProgress.Position, count, current + 1);
        }
    }
}
