using System.Globalization;

namespace Simplenote.Core.Models
{
    public static class NoteDates
    {
        /// <summary>
        /// When a note was changed, as the note list shows it: the time today, then only the day (Yesterday, the
        /// weekday this past week, the day and month this year, the date before that).
        /// </summary>
        /// <param name="modified">When the note was changed.</param>
        /// <param name="now">The viewer's time, with their time zone.</param>
        /// <param name="culture">The viewer's language.</param>
        /// <param name="yesterday">"Yesterday" in that language, which .NET has no word for.</param>
        /// <returns>The date to show.</returns>
        public static string ListDate(DateTimeOffset modified, DateTimeOffset now, CultureInfo culture, string yesterday)
        {
            DateTime day = modified.ToOffset(now.Offset).Date;
            DateTime today = now.Date;
            if (day == today)
            {
                return modified.ToOffset(now.Offset).ToString("t", culture);
            }

            if (day == today.AddDays(-1))
            {
                return yesterday;
            }

            if (day > today.AddDays(-7) && day < today)
            {
                return day.ToString("dddd", culture);
            }

            return day.Year == today.Year ? day.ToString("M", culture) : day.ToString("d", culture);
        }
    }
}
