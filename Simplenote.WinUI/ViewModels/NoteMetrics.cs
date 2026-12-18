using Simplenote.Core.Models;
using System.Globalization;

namespace Simplenote.WinUI.ViewModels
{
    public sealed record NoteMetrics(
        DateTimeOffset CreatedAt,
        DateTimeOffset ModifiedAt,
        DateTimeOffset? SyncedAt,
        int Words,
        int Characters)
    {
        public string CreatedText => Format(CreatedAt);

        public string ModifiedText => Format(ModifiedAt);

        public string SyncedText => SyncedAt is not null
            ? Format(SyncedAt.Value)
            : App.Localizer[LocalizationKeys.Main.Metrics.Never];

        public string WordsText => Words.ToString("N0", CultureInfo.CurrentCulture);

        public string CharactersText => Characters.ToString("N0", CultureInfo.CurrentCulture);

        public static NoteMetrics From(Note note, string text)
        {
            int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            int characters = new StringInfo(text).LengthInTextElements;
            return new NoteMetrics(
                CreatedAt: note.CreatedAt,
                ModifiedAt: note.ModifiedAt,
                SyncedAt: note.SyncedAt,
                Words: words,
                Characters: characters);
        }


        private static string Format(DateTimeOffset dateTime)
        {
            return dateTime.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }
    }
}
