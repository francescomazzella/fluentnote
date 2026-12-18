using System.Globalization;

namespace Simplenote.Core.Models
{
    public static class CommandSearch
    {
        /// <summary>
        /// The names that have every word of <paramref name="query"/> in them (ignoring case and accents, like search),
        /// those starting with it first, otherwise in the order given. Everything when nothing is typed.
        /// </summary>
        public static IEnumerable<T> Filter<T>(IEnumerable<T> items, Func<T, string> name, string query)
        {
            string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0)
            {
                return items;
            }

            CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            string start = query.Trim();
            return items
                .Where(item => words.All(word => compare.IndexOf(name(item), word, Options) >= 0))
                .OrderBy(item => compare.IsPrefix(name(item), start, Options) ? 0 : 1);
        }
    }
}
