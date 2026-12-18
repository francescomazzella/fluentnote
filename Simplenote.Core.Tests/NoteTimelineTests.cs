using Simplenote.Core.History;
using Simplenote.Sync.History;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Simplenote.Core.Tests
{
    public sealed class NoteTimelineTests
    {
        private static readonly DateTimeOffset _now = new(2026, 10, 21, 15, 30, 0, TimeSpan.Zero);

        [Fact]
        public void StartsWithTheNoteAsItIsNow()
        {
            NoteTimeline timeline = new("now", _now);
            NoteVersion current = Assert.Single(timeline.Versions);
            Assert.True(current.IsCurrent);
            Assert.Equal("now", current.Content);
        }

        [Fact]
        public void OlderPagesGoInFrontOldestFirst()
        {
            NoteTimeline timeline = new("v4 edited", _now);
            Assert.Equal(3, timeline.AddOlder(Page(4, 3, 2)));
            Assert.Equal(2, timeline.AddOlder(Page(1, 0)));
            Assert.Equal(["v0", "v1", "v2", "v3", "v4", "v4 edited"], timeline.Versions.Select(version => version.Content));
        }

        [Fact]
        public void SyncedVersionWithTheSameTextAsNowIsLeftOut()
        {
            NoteTimeline timeline = new("v3", _now);
            Assert.Equal(2, timeline.AddOlder(Page(3, 2, 1)));
            Assert.Equal([1, 2, null], timeline.Versions.Select(version => version.Version));
        }

        [Fact]
        public void VersionsThatOnlyChangedTagsOrPinAreLeftOut()
        {
            NoteTimeline timeline = new("b", _now);
            HistoryPage page = new([Version(5, "b"), Version(4, "a"), Version(3, "a"), Version(2, "a")], 2, false, false);
            _ = timeline.AddOlder(page);
            // The newest of the versions with that text stands for them
            Assert.Equal([4, null], timeline.Versions.Select(version => version.Version));
        }

        [Fact]
        public void ReadsTheTextAndDateOfAVersion()
        {
            JsonObject data = (JsonObject)JsonNode.Parse("""{"content":"Hello","modificationDate":1792596600.5,"tags":["x"]}""")!;
            NoteVersion version = NoteVersion.FromData(7, data);
            Assert.Equal("Hello", version.Content);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1792596600500), version.ModifiedAt);
            Assert.Null(NoteVersion.FromData(1, []).ModifiedAt);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1792596600), NoteVersion.FromData(1, new JsonObject { ["modificationDate"] = 1792596600L }).ModifiedAt);
        }

        [Theory]
        [InlineData(0, VersionAgeKind.JustNow, 0)]
        [InlineData(1.5, VersionAgeKind.Minutes, 1)]
        [InlineData(25, VersionAgeKind.Minutes, 25)]
        [InlineData(61, VersionAgeKind.Hours, 1)]
        [InlineData(300, VersionAgeKind.Hours, 5)]
        public void RecentTimesAreRelative(double minutesAgo, VersionAgeKind kind, int count)
        {
            Assert.Equal(new VersionAge(kind, count), VersionAge.Of(_now.AddMinutes(-minutesAgo), _now, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void TimesAreShownInTheViewersTimeZone()
        {
            DateTimeOffset localNow = new(2026, 10, 21, 0, 30, 0, TimeSpan.FromHours(2));
            DateTimeOffset lateYesterdayUtc = new(2026, 10, 20, 21, 0, 0, TimeSpan.Zero);
            Assert.Equal(new VersionAge(VersionAgeKind.Hours, 1), VersionAge.Of(lateYesterdayUtc, localNow, CultureInfo.InvariantCulture));
            Assert.Equal(new VersionAge(VersionAgeKind.Yesterday, Text: "20:00"), VersionAge.Of(lateYesterdayUtc.AddHours(-3), localNow, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void OlderTimesAreDates()
        {
            CultureInfo culture = CultureInfo.InvariantCulture;
            Assert.Equal(VersionAgeKind.Yesterday, VersionAge.Of(_now.AddDays(-1), _now, culture).Kind);
            Assert.StartsWith("Saturday", VersionAge.Of(_now.AddDays(-4), _now, culture).Text, StringComparison.Ordinal);
            Assert.StartsWith("September 01", VersionAge.Of(new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero), _now, culture).Text, StringComparison.Ordinal);
            Assert.Equal("03/02/2025", VersionAge.Of(new DateTimeOffset(2025, 3, 2, 9, 0, 0, TimeSpan.Zero), _now, culture).Text);
            Assert.Equal(new VersionAge(VersionAgeKind.Unknown), VersionAge.Of(null, _now, culture));
        }

        [Fact]
        public void DaysOfTheWeekHaveATimeInEveryLanguage()
        {
            CultureInfo italian = CultureInfo.GetCultureInfo("it-IT");
            string when = VersionAge.Of(_now.AddDays(-2).AddHours(-3), _now, italian).Text;
            Assert.Matches(@"^lunedì, \d{1,2}[:.]\d{2}$", when);
        }

        [Theory]
        [InlineData("", 0)]
        [InlineData("one", 1)]
        [InlineData("a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z a b c d e f g h i j k l m n o p q r s t u v w x y z", 260)]
        [InlineData("Title\n- [ ] two  words\t", 6)]
        public void CountsWords(string content, int expected)
        {
            Assert.Equal(expected, HistoryText.CountWords(content));
        }

        private static ObjectVersion Version(int number, string content)
        {
            return new ObjectVersion(number, new JsonObject { ["content"] = content });
        }

        private static HistoryPage Page(params int[] numbers)
        {
            return new HistoryPage([.. numbers.Select(number => Version(number, $"v{number}"))], numbers[^1], numbers[^1] > 1, false);
        }
    }
}
