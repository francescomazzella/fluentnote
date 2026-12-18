using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Controls;
using LocalizationKit;
using Simplenote.Core.History;
using Simplenote.Core.Models;
using Simplenote.Sync.History;
using Simplenote.WinUI.Services;
using System.Globalization;

namespace Simplenote.WinUI.ViewModels
{
    /// <summary>
    /// The history bar over the editor: a slider through the open note's versions, oldest on the left and the note as
    /// it is now on the right. Older versions load as the slider reaches the start. Restoring brings back the text.
    /// </summary>
    public sealed partial class NoteHistoryViewModel(INoteHistory history, ILocalizer localizer) : ObservableObject
    {
        private NoteTimeline? _timeline;
        private int _oldest;
        // What the message says depends on these, and on where the slider is
        private bool _serverKeepsFewer;
        private bool _neverSynced;
        private bool _isIncomplete;
        private bool _hasLoaded;
        private CancellationTokenSource? _loading;

        /// <summary>Raised with the text to put back in the note.</summary>
        public event EventHandler<string>? RestoreRequested;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Message), nameof(HasMessage))]
        public partial bool IsOpen { get; private set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Selected), nameof(CanRestore), nameof(Details), nameof(SelectedContent), nameof(Message), nameof(HasMessage))]
        public partial double Position { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Message), nameof(HasMessage))]
        public partial double Maximum { get; private set; }

        [ObservableProperty]
        public partial bool IsLoading { get; private set; }

        /// <summary>A note on what the history can show: the note never synced, this PC is offline, there are no earlier
        /// versions, or (on the oldest version) the server keeps none older.</summary>
        public string Message =>
            !IsOpen ? string.Empty
            : _neverSynced ? localizer[LocalizationKeys.Main.History.NeverSynced]
            : _isIncomplete ? localizer[LocalizationKeys.Main.History.Incomplete]
            : _hasLoaded && Maximum == 0 ? localizer[LocalizationKeys.Main.History.NoOlderVersions]
            : _serverKeepsFewer && Position <= 0.5 ? localizer[LocalizationKeys.Main.History.ServerKeepsFewer]
            : string.Empty;

        public bool HasMessage => Message.Length > 0;

        public string? NoteId { get; private set; }

        public NoteVersion? Selected => VersionAt(Position);

        public string SelectedContent => Selected?.Content ?? string.Empty;

        public bool CanRestore => Selected is { IsCurrent: false };

        public IReadOnlyList<MetadataItem> Details => Selected is not { } version ? [] :
        [
            new MetadataItem { Label = VersionLabel(version) },
            new MetadataItem { Label = When(version) },
            new MetadataItem { Label = localizer.Plural(LocalizationKeys.Main.History.Words, HistoryText.CountWords(version.Content)) },
        ];

        public NoteVersion? VersionAt(double position)
        {
            int index = (int)Math.Round(position);
            return _timeline is { } timeline && index >= 0 && index < timeline.Versions.Count ? timeline.Versions[index] : null;
        }

        public string When(NoteVersion version)
        {
            VersionAge age = VersionAge.Of(version.ModifiedAt, DateTimeOffset.Now, CultureInfo.CurrentCulture);
            return age.Kind switch
            {
                VersionAgeKind.JustNow => localizer[LocalizationKeys.Main.History.JustNow],
                VersionAgeKind.Minutes => localizer.Plural(LocalizationKeys.Main.History.MinutesAgo, age.Count),
                VersionAgeKind.Hours => localizer.Plural(LocalizationKeys.Main.History.HoursAgo, age.Count),
                VersionAgeKind.Yesterday => localizer.Format(
                    LocalizationKeys.Main.History.YesterdayAt,
                    new Dictionary<string, object?> { ["time"] = age.Text }),
                VersionAgeKind.Date => age.Text,
                _ => localizer[LocalizationKeys.Main.History.UnknownDate],
            };
        }

        /// <summary>Which version this is: the current one, or a numbered older one.</summary>
        /// <param name="version">The version to label.</param>
        /// <returns>The label.</returns>
        public string VersionLabel(NoteVersion version)
        {
            return version.IsCurrent
                ? localizer[LocalizationKeys.Main.History.Now]
                : localizer.Format(
                    LocalizationKeys.Main.History.VersionLabel,
                    new Dictionary<string, object?> { ["version"] = version.Version });
        }

        /// <summary>When this version was made, for the slider's tooltip.</summary>
        /// <param name="version">The version to describe.</param>
        /// <returns>The label.</returns>
        public string WhenLabel(NoteVersion version)
        {
            return version.IsCurrent ? localizer[LocalizationKeys.Main.History.Now] : When(version);
        }

        public async Task OpenAsync(Note note)
        {
            Close();
            NoteId = note.Id;
            NoteTimeline timeline = new(note.Content, note.ModifiedAt);
            _timeline = timeline;
            IsOpen = true;
            ShowTimeline(selectIndex: 0);

            if (history.SyncedVersion(note.Id) is not { } synced)
            {
                _neverSynced = true;
                OnMessageChanged();
                return;
            }

            // The synced version is included: it differs from the note when there are edits not sent yet
            _oldest = synced + 1;
            await LoadOlderAsync();
            if (_timeline != timeline)
            {
                // Closed, or another note opened, while loading
                return;
            }

            _hasLoaded = true;
            OnMessageChanged();
            if (timeline.Versions.Count > 1)
            {
                // Start one step back, on the most recent earlier version
                Position = Maximum - 1;
            }
        }

        [RelayCommand]
        public void Close()
        {
            _loading?.Cancel();
            _loading = null;
            _timeline = null;
            NoteId = null;
            _serverKeepsFewer = false;
            _neverSynced = false;
            _isIncomplete = false;
            _hasLoaded = false;
            IsOpen = false;
            IsLoading = false;
            Maximum = 0;
            Position = 0;
        }

        [RelayCommand]
        private void Restore()
        {
            if (Selected is { IsCurrent: false } version)
            {
                string content = version.Content;
                Close();
                RestoreRequested?.Invoke(this, content);
            }
        }

        partial void OnPositionChanged(double value)
        {
            if (value <= 0.5 && !IsLoading && _oldest > 1 && _timeline is not null)
            {
                _ = LoadOlderAsync();
            }
        }

        private async Task LoadOlderAsync()
        {
            if (NoteId is not { } noteId || _timeline is not { } timeline)
            {
                return;
            }

            CancellationTokenSource loading = new();
            _loading = loading;
            IsLoading = true;
            try
            {
                HistoryPage page = await history.LoadHistoryAsync(noteId, _oldest, loading.Token);
                if (_loading != loading)
                {
                    return;
                }

                int added = timeline.AddOlder(page);
                _oldest = page.HasOlder ? page.Oldest : 1;
                _serverKeepsFewer = !page.HasOlder && page.Oldest > 1;
                _isIncomplete |= page.IsIncomplete;
                OnMessageChanged();

                // Keep the slider on the version it was on
                ShowTimeline((int)Math.Round(Position) + added);
                if (added == 0 && page.HasOlder && Position <= 0.5)
                {
                    // Nothing new in this page (unchanged text): keep going back
                    await LoadOlderAsync();
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (_loading == loading)
                {
                    _loading = null;
                    IsLoading = false;
                }

                loading.Dispose();
            }
        }

        private void OnMessageChanged()
        {
            OnPropertyChanged(nameof(Message));
            OnPropertyChanged(nameof(HasMessage));
        }

        private void ShowTimeline(int selectIndex)
        {
            Maximum = Math.Max(0, (_timeline?.Versions.Count ?? 1) - 1);
            Position = Math.Clamp(selectIndex, 0, (int)Maximum);
            OnPropertyChanged(nameof(Selected));
            OnPropertyChanged(nameof(SelectedContent));
            OnPropertyChanged(nameof(CanRestore));
            OnPropertyChanged(nameof(Details));
        }
    }
}
