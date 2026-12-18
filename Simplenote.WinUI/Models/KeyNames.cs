namespace Simplenote.WinUI.Models
{
    /// <summary>The names of the keys a shortcut is written with, in the language in use.</summary>
    /// <remarks>
    /// Windows writes a shortcut differently in each language: Shift is MAIUSC in Italian, Enter is
    /// INVIO, Delete is CANC, and they are written in capitals. So the key names are resources, while
    /// the combinations are composed here — the alternative was forty resources that a translator
    /// would have to retype key by key, with a plus sign in each one to get wrong.
    /// </remarks>
    internal static class KeyNames
    {
        /// <summary>The control key.</summary>
        public static string Ctrl => App.Localizer[LocalizationKeys.Keys.Ctrl];

        /// <summary>The shift key.</summary>
        public static string Shift => App.Localizer[LocalizationKeys.Keys.Shift];

        /// <summary>The enter key.</summary>
        public static string Enter => App.Localizer[LocalizationKeys.Keys.Enter];

        /// <summary>The delete key.</summary>
        public static string Delete => App.Localizer[LocalizationKeys.Keys.Delete];

        /// <summary>The tab key.</summary>
        public static string Tab => App.Localizer[LocalizationKeys.Keys.Tab];

        /// <summary>Keys pressed together, as in Ctrl + Shift + A.</summary>
        /// <param name="keys">The keys, in the order they are written.</param>
        /// <returns>The combination.</returns>
        public static string Combo(params string[] keys)
        {
            return string.Join(" + ", keys);
        }

        /// <summary>Two forms of one shortcut, as in F3 / Shift + F3.</summary>
        /// <param name="first">The first form.</param>
        /// <param name="second">The second form.</param>
        /// <returns>The pair.</returns>
        public static string Either(string first, string second)
        {
            return first + " / " + second;
        }

        /// <summary>Two different shortcuts for the same action, as in Ctrl + N or Ctrl + Shift + I.</summary>
        /// <param name="first">The first shortcut.</param>
        /// <param name="second">The second shortcut.</param>
        /// <returns>The pair, joined by the word the language uses.</returns>
        public static string Or(string first, string second)
        {
            return first + " " + App.Localizer[LocalizationKeys.Keys.Or] + " " + second;
        }
    }
}
