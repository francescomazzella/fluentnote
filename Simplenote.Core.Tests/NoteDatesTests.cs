using Simplenote.Core.Models;
using System.Globalization;

namespace Simplenote.Core.Tests
{
    public sealed class NoteDatesTests
    {
        // A Wednesday
        private static readonly DateTimeOffset _now = new(2026, 10, 21, 15, 30, 0, TimeSpan.FromHours(2));

        [Theory]
        [InlineData(2026, 10, 21, 9, 5, "09:05")]
        [InlineData(2026, 10, 20, 23, 59, "Yesterday")]
        [InlineData(2026, 10, 19, 8, 0, "Monday")]
        [InlineData(2026, 10, 15, 8, 0, "Thursday")]
        [InlineData(2026, 10, 14, 8, 0, "October 14")]
        [InlineData(2025, 12, 31, 8, 0, "12/31/2025")]
        public void TodayShowsTheTimeAndEarlierDaysOnlyTheDay(int year, int month, int day, int hour, int minute, string expected)
        {
            DateTimeOffset modified = new(year, month, day, hour, minute, 0, TimeSpan.FromHours(2));
            Assert.Equal(expected, NoteDates.ListDate(modified, _now, CultureInfo.InvariantCulture, "Yesterday"));
        }

        [Fact]
        public void DaysAreTheViewersDays()
        {
            // 23:30 UTC on the 20th is 01:30 on the 21st two hours east
            DateTimeOffset modified = new(2026, 10, 20, 23, 30, 0, TimeSpan.Zero);
            Assert.Equal("01:30", NoteDates.ListDate(modified, _now, CultureInfo.InvariantCulture, "Yesterday"));
        }

        [Fact]
        public void UsesTheViewersLanguage()
        {
            CultureInfo italian = CultureInfo.GetCultureInfo("it-IT");
            Assert.Equal("Ieri", NoteDates.ListDate(new DateTimeOffset(2026, 10, 20, 8, 0, 0, TimeSpan.FromHours(2)), _now, italian, "Ieri"));
            Assert.Equal("lunedì", NoteDates.ListDate(new DateTimeOffset(2026, 10, 19, 8, 0, 0, TimeSpan.FromHours(2)), _now, italian, "Ieri"));
            Assert.Equal("14 ottobre", NoteDates.ListDate(new DateTimeOffset(2026, 10, 14, 8, 0, 0, TimeSpan.FromHours(2)), _now, italian, "Ieri"));
        }
    }
}
