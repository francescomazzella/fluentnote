namespace Simplenote.Core.Editing
{
    public static class MarkdownLines
    {
        /// <summary>A heading line's level ("## Title" is 2), 0 if it isn't one; up to three spaces may come first.</summary>
        public static int HeadingLevel(string line)
        {
            int i = 0;
            while (i < line.Length && i < 3 && line[i] == ' ')
            {
                i++;
            }

            int level = 0;
            while (i + level < line.Length && line[i + level] == '#')
            {
                level++;
            }

            int after = i + level;
            return level is >= 1 and <= 6 && (after == line.Length || line[after] is ' ' or '\t' or '\r') ? level : 0;
        }
    }
}