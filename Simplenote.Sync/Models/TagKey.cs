using System.Globalization;
using System.Text;

namespace Simplenote.Sync.Models
{
    /// <summary>
    /// A tag's key in the "tag" bucket, as the official apps build it: the name normalized (NFC), lowercased,
    /// and percent-encoded except for ASCII letters and digits.
    /// </summary>
    public static class TagKey
    {
        private static readonly CultureInfo _english = CultureInfo.GetCultureInfo("en-US");

        public static string Of(string name)
        {
            string lowercased = ToLowerLikeJavaScript(name.Normalize(NormalizationForm.FormC));
            StringBuilder key = new(lowercased.Length * 3);
            foreach (byte value in Encoding.UTF8.GetBytes(lowercased))
            {
                if (char.IsAsciiLetterOrDigit((char)value))
                {
                    key.Append((char)value);
                }
                else
                {
                    key.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
                }
            }

            return key.ToString();
        }

        // JavaScript's toLocaleLowerCase also applies Unicode's SpecialCasing rules, which .NET doesn't:
        // "İ" becomes "i" plus a combining dot, and a capital sigma ending a word becomes "ς"
        private static string ToLowerLikeJavaScript(string text)
        {
            StringBuilder result = new(text.Length + 4);
            for (int index = 0; index < text.Length; index++)
            {
                char current = text[index];
                if (current == '\u0130')
                {
                    result.Append("i\u0307");
                }
                else if (current == '\u03A3' && IsFinalSigma(text, index))
                {
                    result.Append('\u03C2');
                }
                else
                {
                    result.Append(char.ToLower(current, _english));
                }
            }

            return result.ToString();
        }

        private static bool IsFinalSigma(string text, int index)
        {
            return HasCasedLetter(text, index - 1, -1) && !HasCasedLetter(text, index + 1, 1);
        }

        private static bool HasCasedLetter(string text, int start, int step)
        {
            for (int index = start; index >= 0 && index < text.Length; index += step)
            {
                char current = text[index];
                if (IsCaseIgnorable(current))
                {
                    continue;
                }

                return char.IsUpper(current) || char.IsLower(current)
                    || CharUnicodeInfo.GetUnicodeCategory(current) == UnicodeCategory.TitlecaseLetter;
            }

            return false;
        }

        private static bool IsCaseIgnorable(char value)
        {
            return CharUnicodeInfo.GetUnicodeCategory(value) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format or UnicodeCategory.ModifierLetter or UnicodeCategory.ModifierSymbol
                || value is '\'' or '.' or ':' or '\u00B7' or '\u2019';
        }
    }
}
