using Simplenote.Sync.History;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Simplenote.Core.History
{
    /// <summary>A note's text at one point: a version on the server, or the note as it is now (no version).</summary>
    public sealed record NoteVersion(int? Version, string Content, DateTimeOffset? ModifiedAt)
    {
        public bool IsCurrent => Version is null;

        /// <summary>Reads a version of a note object (its "content" and "modificationDate", in seconds).</summary>
        public static NoteVersion FromData(int version, JsonObject data)
        {
            string content = data["content"] is JsonValue text && text.TryGetValue(out string? value) ? value : string.Empty;
            DateTimeOffset? modified = Seconds(data["modificationDate"]) is { } seconds
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000))
                : null;
            return new NoteVersion(version, content, modified);
        }

        // Parsed JSON reads as double; a whole number set from code stays a long
        private static double? Seconds(JsonNode? node)
        {
            return node switch
            {
                JsonValue value when value.TryGetValue(out double seconds) => seconds,
                JsonValue value when value.TryGetValue(out long seconds) => seconds,
                _ => null,
            };
        }
    }

    /// <summary>
    /// A note's versions oldest first, ending with the note as it is now. Versions with the same text as the next
    /// one (a change of tags or pin only, or the synced version when there are no new edits) are left out, since
    /// restoring brings back the text.
    /// </summary>
    public sealed class NoteTimeline(string currentContent, DateTimeOffset modifiedAt)
    {
        private readonly List<NoteVersion> _versions = [new NoteVersion(null, currentContent, modifiedAt)];

        public IReadOnlyList<NoteVersion> Versions => _versions;

        /// <summary>Adds a page of older versions (newest first, as loaded); returns how many went in at the start.</summary>
        public int AddOlder(HistoryPage page)
        {
            List<NoteVersion> older = [];
            string newer = _versions[0].Content;
            foreach (ObjectVersion item in page.Versions)
            {
                NoteVersion version = NoteVersion.FromData(item.Version, item.Data);
                if (version.Content != newer)
                {
                    older.Add(version);
                    newer = version.Content;
                }
            }

            older.Reverse();
            _versions.InsertRange(0, older);
            return older.Count;
        }
    }

    public enum VersionAgeKind
    {
        Unknown,
        JustNow,
        Minutes,
        Hours,
        Yesterday,
        Date,
    }

    /// <summary>How long ago a version was made, for the app to put into words in the viewer's language.</summary>
    /// <param name="Kind">Which wording fits.</param>
    /// <param name="Count">How many minutes or hours.</param>
    /// <param name="Text">The time yesterday, or the whole date.</param>
    public sealed record VersionAge(VersionAgeKind Kind, int Count = 0, string Text = "")
    {
        public static VersionAge Of(DateTimeOffset? time, DateTimeOffset now, CultureInfo culture)
        {
            if (time is not { } moment)
            {
                return new VersionAge(VersionAgeKind.Unknown);
            }

            // Versions' times are UTC; dates are compared in the viewer's time zone
            moment = moment.ToOffset(now.Offset);
            TimeSpan ago = now - moment;
            string clock = moment.ToString("t", culture);
            return ago switch
            {
                { TotalMinutes: < 1 } => new VersionAge(VersionAgeKind.JustNow),
                { TotalHours: < 1 } => new VersionAge(VersionAgeKind.Minutes, (int)ago.TotalMinutes),
                { TotalHours: < 2 } => new VersionAge(VersionAgeKind.Hours, 1),
                { TotalDays: < 1 } when moment.Date == now.Date => new VersionAge(VersionAgeKind.Hours, (int)ago.TotalHours),
                _ when moment.Date == now.Date.AddDays(-1) => new VersionAge(VersionAgeKind.Yesterday, Text: clock),
                // "dddd" and "t" separately: inside one custom format, "t" is the AM/PM letter, which many languages lack
                { TotalDays: < 7 } => new VersionAge(VersionAgeKind.Date, Text: moment.ToString("dddd", culture) + ", " + clock),
                _ when moment.Year == now.Year => new VersionAge(VersionAgeKind.Date, Text: moment.ToString("M", culture) + ", " + clock),
                _ => new VersionAge(VersionAgeKind.Date, Text: moment.ToString("d", culture)),
            };
        }
    }

    public static class HistoryText
    {
        /// <summary>Counted like the note's metrics: anything between spaces or line breaks.</summary>
        public static int CountWords(string content)
        {
            return content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        }
    }
}
