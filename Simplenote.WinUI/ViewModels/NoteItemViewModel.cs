using CommunityToolkit.Mvvm.ComponentModel;
using Simplenote.Core.Models;
using System.Globalization;

namespace Simplenote.WinUI.ViewModels
{
    public sealed partial class NoteItemViewModel(Note note) : ObservableObject
    {
        // How much of a long line to keep before a match, when the preview starts at it.
        private const int ExcerptLead = 20;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Title), nameof(Preview), nameof(ShowPreview), nameof(ModifiedText))]
        public partial Note Note { get; set; } = note;

        // App.Localizer rather than a constructor dependency: one of these exists per note in the
        // list, created in bulk from the repository rather than by the container.
        public string Title => Lines().FirstOrDefault() ?? App.Localizer[LocalizationKeys.Main.Note.New];

        // The note's row in the list is a ListViewItem whose Content is this object, and a ContentControl
        // peer with no AutomationProperties.Name of its own falls back to ToString(). Without this, a
        // screen reader reads out the type name. UI Automation asks every time, so the title stays current.
        public override string ToString()
        {
            return Title;
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Preview), nameof(ShowPreview))]
        public partial int PreviewLines { get; set; } = 2;

        /// <summary>What the list is searching for; the preview then shows where it first matches.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Preview), nameof(ShowPreview), nameof(HighlightTerms))]
        public partial SearchQuery Search { get; set; } = SearchQuery.Empty;

        public IReadOnlyList<string> HighlightTerms => Search.Terms;

        public string Preview => PreviewText();

        public bool ShowPreview => PreviewLines > 0 && !string.IsNullOrEmpty(Preview);

        public string ModifiedText => NoteDates.ListDate(
            Note.ModifiedAt, DateTimeOffset.Now, CultureInfo.CurrentCulture, App.Localizer[LocalizationKeys.Main.Note.Yesterday]);

        [ObservableProperty]
        public partial bool HasRemoteChanges { get; set; }

        private IEnumerable<string> Lines()
        {
            return NoteSummary.Lines(Note.Content, Note.IsMarkdown);
        }

        // The lines after the title; while searching, from the first line with a match if none would show otherwise.
        private string PreviewText()
        {
            if (PreviewLines == 0)
            {
                return string.Empty;
            }

            List<string> lines = [.. Lines().Skip(1)];
            List<string> shown = [.. lines.Take(PreviewLines)];
            if (Search.Terms.Count > 0 && !shown.Prepend(Title).Any(Contains) && lines.FindIndex(Contains) is >= 0 and var first)
            {
                shown = [Excerpt(lines[first]), .. lines.Skip(first + 1).Take(PreviewLines - 1)];
            }

            return string.Join(" ", shown);
        }

        private bool Contains(string line)
        {
            return Search.FindMatches(line).Count > 0;
        }

        // A long line from shortly before its first match, at the start of a word.
        private string Excerpt(string line)
        {
            int match = Search.FindMatches(line)[0].Start;
            if (match <= ExcerptLead * 2)
            {
                return line;
            }

            int start = line.LastIndexOf(' ', match - ExcerptLead) + 1;
            return "…" + line[start..];
        }
    }
}
