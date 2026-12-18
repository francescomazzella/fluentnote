namespace Simplenote.Core.Editing
{
    public static class CaretPosition
    {
        public static (int Prefix, int Suffix) CommonEnds(string oldText, string newText)
        {
            int prefix = 0;
            int shortest = Math.Min(oldText.Length, newText.Length);
            while (prefix < shortest && oldText[prefix] == newText[prefix])
            {
                prefix++;
            }

            int suffix = 0;
            while (suffix < shortest - prefix && oldText[^(suffix + 1)] == newText[^(suffix + 1)])
            {
                suffix++;
            }

            return (prefix, suffix);
        }

        public static int Map(string oldText, string newText, int index)
        {
            (int prefix, int suffix) = CommonEnds(oldText, newText);
            if (index <= prefix)
            {
                return index;
            }

            int mapped = index >= oldText.Length - suffix
                ? index + (newText.Length - oldText.Length)
                : newText.Length - suffix;

            if (mapped > 0 && mapped < newText.Length && char.IsHighSurrogate(newText[mapped - 1]) && char.IsLowSurrogate(newText[mapped]))
            {
                return mapped - 1;
            }

            return Math.Clamp(mapped, 0, newText.Length);
        }
    }
}
