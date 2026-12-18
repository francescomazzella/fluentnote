using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Simplenote.Core.Models
{
    /// <summary>
    /// What's typed in the search box: words and "quoted phrases" a note must all contain (ignoring case), and
    /// <c>tag:name</c> filters for tags it must all have, as in the other Simplenote apps.
    /// </summary>
    public sealed partial record SearchQuery(IReadOnlyList<string> Terms, IReadOnlyList<string> Tags)
    {
        private const string TagPrefix = "tag:";

        public static SearchQuery Empty { get; } = new([], []);

        public bool IsEmpty => Terms.Count == 0 && Tags.Count == 0;

        public static SearchQuery Parse(string text)
        {
            List<string> terms = [];
            List<string> tags = [];
            foreach (string token in Tokenize(text))
            {
                if (token.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    // A bare "tag:" (still being typed) doesn't filter anything.
                    if (token.Length > TagPrefix.Length)
                    {
                        tags.Add(token[TagPrefix.Length..]);
                    }
                }
                else
                {
                    terms.Add(token);
                }
            }

            return new SearchQuery(terms, tags);
        }

        /// <summary>
        /// Tags to offer for the word being typed at the end of <paramref name="text"/>: for "tag:sh" the tags starting
        /// with "sh", and for a plain word the tags starting with it. Each comes as "tag:name".
        /// </summary>
        public static IReadOnlyList<string> SuggestTags(string text, IEnumerable<string> tags)
        {
            string word = LastWord(text);
            string prefix = word.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase) ? word[TagPrefix.Length..] : word;
            if (word.Length == 0)
            {
                return [];
            }

            HashSet<string> chosen = new(Parse(text[..^word.Length]).Tags, StringComparer.OrdinalIgnoreCase);
            return [.. tags
                .Where(tag => tag.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase) && !chosen.Contains(tag))
                .Select(tag => TagPrefix + tag)];
        }

        /// <summary><paramref name="text"/> with the word being typed at its end replaced by <paramref name="suggestion"/>.</summary>
        public static string ApplySuggestion(string text, string suggestion)
        {
            return text[..^LastWord(text).Length] + suggestion + " ";
        }

        public bool Matches(Note note)
        {
            return Tags.All(tag => note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                && Terms.All(term => Find(note.Content, term, 0).Index >= 0);
        }

        /// <summary>
        /// For when no note matches exactly: the words in <paramref name="note"/> close to each term (a typo or two
        /// away), or null if a term has none. Tags must still match exactly, and so must phrases and short words.
        /// </summary>
        public IReadOnlyList<string>? FindNearMatches(Note note)
        {
            if (!Tags.All(tag => note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)))
            {
                return null;
            }

            List<string>? words = null;
            List<string> found = [];
            foreach (string term in Terms)
            {
                if (Find(note.Content, term, 0).Index >= 0)
                {
                    found.Add(term);
                    continue;
                }

                int allowed = AllowedTypos(term);
                if (allowed == 0)
                {
                    return null;
                }

                words ??= [.. Word().Matches(note.Content).Select(match => match.Value).Distinct(StringComparer.CurrentCultureIgnoreCase)];
                string folded = Fold(term);
                List<string> close = [.. words.Where(word => Math.Abs(word.Length - term.Length) <= allowed && Distance(Fold(word), folded, allowed) <= allowed)];
                if (close.Count == 0)
                {
                    return null;
                }

                found.AddRange(close);
            }

            return found;
        }

        /// <summary>Where the terms occur in <paramref name="text"/>, in order and without overlaps.</summary>
        public IReadOnlyList<(int Start, int Length)> FindMatches(string text)
        {
            List<(int Start, int Length)> found = [];
            foreach (string term in Terms)
            {
                for ((int index, int length) = Find(text, term, 0); index >= 0; (index, length) = Find(text, term, index + Math.Max(length, 1)))
                {
                    found.Add((index, length));
                }
            }

            found.Sort();
            List<(int Start, int Length)> merged = [];
            foreach ((int start, int length) in found)
            {
                if (merged.Count > 0 && start <= merged[^1].Start + merged[^1].Length)
                {
                    (int lastStart, int lastLength) = merged[^1];
                    merged[^1] = (lastStart, Math.Max(lastStart + lastLength, start + length) - lastStart);
                }
                else
                {
                    merged.Add((start, length));
                }
            }

            return merged;
        }

        // Ignores case and accents, so "cafe" finds "Café". The match can be longer or shorter than the term.
        private static (int Index, int Length) Find(string text, string term, int start)
        {
            if (start >= text.Length)
            {
                return (-1, 0);
            }

            int index = CultureInfo.CurrentCulture.CompareInfo.IndexOf(
                text.AsSpan(start), term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace, out int length);
            return index < 0 ? (-1, 0) : (start + index, length);
        }

        // Short words would be close to too much; phrases are meant to be exact.
        private static int AllowedTypos(string term)
        {
            return term.Contains(' ', StringComparison.Ordinal) ? 0
                : term.Length >= 7 ? 2
                : term.Length >= 4 ? 1
                : 0;
        }

        // Lower case without accents, so they don't count as typos.
        private static string Fold(string text)
        {
            StringBuilder folded = new(text.Length);
            foreach (char c in text.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    _ = folded.Append(char.ToLowerInvariant(c));
                }
            }

            return folded.ToString();
        }

        // Typos between two words: letters added, removed, changed or swapped with the next one. Stops counting
        // past max.
        private static int Distance(string a, string b, int max)
        {
            int[,] d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++)
            {
                d[i, 0] = i;
            }

            for (int j = 0; j <= b.Length; j++)
            {
                d[0, j] = j;
            }

            for (int i = 1; i <= a.Length; i++)
            {
                int rowBest = int.MaxValue;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int best = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    {
                        best = Math.Min(best, d[i - 2, j - 2] + 1);
                    }

                    d[i, j] = best;
                    rowBest = Math.Min(rowBest, best);
                }

                if (rowBest > max)
                {
                    return rowBest;
                }
            }

            return d[a.Length, b.Length];
        }

        [GeneratedRegex(@"[\p{L}\p{N}]+")]
        private static partial Regex Word();

        // The word at the end of text that's still being typed (empty after a space).
        private static string LastWord(string text)
        {
            int start = text.LastIndexOfAny([' ', '\t', '"']) + 1;
            return text[start..];
        }

        // Splits on spaces, keeping "quoted phrases" (quotes removed) together. An unclosed quote runs to the end.
        private static IEnumerable<string> Tokenize(string text)
        {
            StringBuilder token = new();
            bool quoted = false;
            foreach (char c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (token.Length > 0)
                    {
                        yield return token.ToString();
                        token.Clear();
                    }
                }
                else
                {
                    _ = token.Append(c);
                }
            }

            if (token.Length > 0)
            {
                yield return token.ToString();
            }
        }
    }
}
