using System.Text;

namespace Simplenote.Sync.Diff
{
    public static class TextMerge
    {
        private const long MaxComparisonCells = 4_000_000;

        public static string Merge(string original, string mine, string theirs)
        {
            if (mine == theirs || theirs == original)
            {
                return mine;
            }

            if (mine == original)
            {
                return theirs;
            }

            // Merged as if each text ended with a line break, so adding a line after the last one (which usually
            // has none) isn't also an edit of that line, and doesn't clash with editing it on the other device
            string[] baseLines = SplitLines(original + "\n");
            List<Hunk> mineHunks = Compare(baseLines, SplitLines(mine + "\n"));
            List<Hunk> theirHunks = Compare(baseLines, SplitLines(theirs + "\n"));

            StringBuilder result = new(Math.Max(mine.Length, theirs.Length));
            int position = 0;
            int nextMine = 0;
            int nextTheirs = 0;

            while (nextMine < mineHunks.Count || nextTheirs < theirHunks.Count)
            {
                bool startWithTheirs = nextMine >= mineHunks.Count
                    || (nextTheirs < theirHunks.Count && Precedes(theirHunks[nextTheirs], mineHunks[nextMine]));
                Hunk first = startWithTheirs ? theirHunks[nextTheirs++] : mineHunks[nextMine++];

                List<Hunk> groupMine = startWithTheirs ? [] : [first];
                List<Hunk> groupTheirs = startWithTheirs ? [first] : [];
                int start = first.Start;
                int end = first.End;

                bool grew = true;
                while (grew)
                {
                    grew = false;
                    if (nextMine < mineHunks.Count && Overlaps(start, end, mineHunks[nextMine]))
                    {
                        end = Math.Max(end, mineHunks[nextMine].End);
                        groupMine.Add(mineHunks[nextMine++]);
                        grew = true;
                    }

                    if (nextTheirs < theirHunks.Count && Overlaps(start, end, theirHunks[nextTheirs]))
                    {
                        end = Math.Max(end, theirHunks[nextTheirs].End);
                        groupTheirs.Add(theirHunks[nextTheirs++]);
                        grew = true;
                    }
                }

                AppendLines(result, baseLines, position, start);
                if (groupTheirs.Count == 0 || groupMine.Count == 0)
                {
                    AppendVersion(result, baseLines, start, end, groupTheirs.Count == 0 ? groupMine : groupTheirs);
                }
                else if (start == end)
                {
                    AppendInsertions(result, groupTheirs[0].Lines, groupMine[0].Lines);
                }
                else
                {
                    AppendVersion(result, baseLines, start, end, groupMine);
                }

                position = end;
            }

            AppendLines(result, baseLines, position, baseLines.Length);
            if (result.Length > 0 && result[^1] == '\n')
            {
                result.Length--;
            }

            return result.ToString();
        }

        private static string[] SplitLines(string text)
        {
            List<string> lines = [];
            int start = 0;
            for (int index = 0; index < text.Length; index++)
            {
                if (text[index] == '\n')
                {
                    lines.Add(text[start..(index + 1)]);
                    start = index + 1;
                }
            }

            if (start < text.Length)
            {
                lines.Add(text[start..]);
            }

            return [.. lines];
        }

        private static List<Hunk> Compare(string[] original, string[] other)
        {
            int prefix = 0;
            while (prefix < original.Length && prefix < other.Length && original[prefix] == other[prefix])
            {
                prefix++;
            }

            int suffix = 0;
            while (suffix < original.Length - prefix && suffix < other.Length - prefix
                && original[^(suffix + 1)] == other[^(suffix + 1)])
            {
                suffix++;
            }

            int originalCount = original.Length - prefix - suffix;
            int otherCount = other.Length - prefix - suffix;
            if (originalCount == 0 && otherCount == 0)
            {
                return [];
            }

            if (originalCount == 0 || otherCount == 0 || (long)originalCount * otherCount > MaxComparisonCells)
            {
                return [new Hunk(prefix, prefix + originalCount, other[prefix..(prefix + otherCount)])];
            }

            int[,] lengths = new int[originalCount + 1, otherCount + 1];
            for (int i = originalCount - 1; i >= 0; i--)
            {
                for (int j = otherCount - 1; j >= 0; j--)
                {
                    lengths[i, j] = original[prefix + i] == other[prefix + j]
                        ? lengths[i + 1, j + 1] + 1
                        : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
                }
            }

            List<Hunk> hunks = [];
            int a = 0;
            int b = 0;
            int hunkA = -1;
            int hunkB = -1;
            while (a < originalCount || b < otherCount)
            {
                if (a < originalCount && b < otherCount && original[prefix + a] == other[prefix + b])
                {
                    closeHunk();
                    a++;
                    b++;
                    continue;
                }

                if (hunkA < 0)
                {
                    hunkA = a;
                    hunkB = b;
                }

                if (b < otherCount && (a == originalCount || lengths[a, b + 1] >= lengths[a + 1, b]))
                {
                    b++;
                }
                else
                {
                    a++;
                }
            }

            closeHunk();
            return hunks;

            void closeHunk()
            {
                if (hunkA >= 0)
                {
                    hunks.Add(new Hunk(prefix + hunkA, prefix + a, other[(prefix + hunkB)..(prefix + b)]));
                    hunkA = -1;
                }
            }
        }

        private static bool Precedes(Hunk theirs, Hunk mine)
        {
            if (theirs.Start != mine.Start)
            {
                return theirs.Start < mine.Start;
            }

            return theirs.IsInsertion || !mine.IsInsertion;
        }

        private static bool Overlaps(int start, int end, Hunk hunk)
        {
            bool groupIsInsertion = start == end;
            if (groupIsInsertion && hunk.IsInsertion)
            {
                return start == hunk.Start;
            }

            if (groupIsInsertion)
            {
                return hunk.Start < start && start < hunk.End;
            }

            if (hunk.IsInsertion)
            {
                return start < hunk.Start && hunk.Start < end;
            }

            return hunk.Start < end && start < hunk.End;
        }

        private static void AppendLines(StringBuilder result, string[] lines, int from, int to)
        {
            for (int index = from; index < to; index++)
            {
                result.Append(lines[index]);
            }
        }

        private static void AppendVersion(StringBuilder result, string[] baseLines, int start, int end, List<Hunk> hunks)
        {
            int cursor = start;
            foreach (Hunk hunk in hunks)
            {
                AppendLines(result, baseLines, cursor, hunk.Start);
                AppendLines(result, hunk.Lines, 0, hunk.Lines.Length);
                cursor = hunk.End;
            }

            AppendLines(result, baseLines, cursor, end);
        }

        private static void AppendInsertions(StringBuilder result, string[] theirs, string[] mine)
        {
            if (StartsWith(mine, theirs))
            {
                AppendLines(result, mine, 0, mine.Length);
            }
            else if (StartsWith(theirs, mine))
            {
                AppendLines(result, theirs, 0, theirs.Length);
            }
            else
            {
                AppendLines(result, theirs, 0, theirs.Length);
                AppendLines(result, mine, 0, mine.Length);
            }
        }

        private static bool StartsWith(string[] lines, string[] prefix)
        {
            return prefix.Length <= lines.Length && lines.AsSpan(0, prefix.Length).SequenceEqual(prefix);
        }

        private sealed record Hunk(int Start, int End, string[] Lines)
        {
            public bool IsInsertion => Start == End;
        }
    }
}
