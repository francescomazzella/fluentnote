using CommunityToolkit.Common.Deferred;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using LocalizationKit;
using Simplenote.Core.Editing;
using Simplenote.Core.Html;
using Simplenote.Core.Models;
using Simplenote.WinUI.Controls;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Simplenote.WinUI.Views
{
    public sealed partial class MainPage : Page
    {
        public const string NoteIdsFormat = "Simplenote.NoteIds";

        private const int MaxLinkSuggestions = 20;

        private NoteItemViewModel? _editorNote;

        private NoteItemViewModel? _contextNote;

        // Where each note opened since the app started was left: the selection, and the text at the top of the editor
        private readonly Dictionary<string, (int Start, int Length, int Top)> _places = [];

        // The notes selected when the list started refreshing, to select again once it's done
        private List<string>? _selectionDuringRefresh;

        // Where the editor or preview was scrolled to when switching between them, as a position in the note's text.
        private Task<int?>? _scrollPosition;

        // Each step of the writing tools' tip waits for one of its buttons (their Tag), or for the tip to close (null)
        private TaskCompletionSource<string?>? _writingStep;

        // Closing the writing tools' tip while a tool works stops it
        private CancellationTokenSource? _writingCancel;

        public MainPage()
        {
            InitializeComponent();

            ScreenReader.AnnounceWhenOpened(HistoryMessageBar);
            SpellCheck.TurnOffIn(TagBox);
            SpellCheck.TurnOffIn(SelectionTagBox);
            NavigationService.PropertyChanged += OnNavigationPropertyChanged;
            ViewModel.PropertyChanging += OnViewModelPropertyChanging;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.History.PropertyChanged += OnHistoryPropertyChanged;
            ViewModel.NotesRefreshing += (_, _) => _selectionDuringRefresh = ViewModel.IsMultipleSelected ? SelectedIds() : null;
            ViewModel.NotesRefreshed += OnNotesRefreshed;
            ViewModel.NoteCreated += (_, _) => FocusEditor();
            Editor.ToHtml = markdown => MarkdownHtml.Fragment(markdown, ViewModel.UseExtendedMarkdown);
            Editor.LinkSuggestionsHost = LinkSuggestions;
            Editor.FindNotesToLink = query => [.. CommandSearch
                .Filter(ViewModel.NoteTitles().Where(note => note.Id != ViewModel.SelectedNoteId), note => note.Title, query)
                .Take(MaxLinkSuggestions)];
            HistorySlider.ThumbToolTipValueConverter = new HistoryDateConverter(ViewModel.History);
            SliderTicks.Attach(HistorySlider, HistoryTicks);
            MarkdownView.ShortcutPressed += (_, shortcut) => _ = (App.Window as MainWindow)?.RunShortcut(shortcut.Key, shortcut.Control, shortcut.Shift);

            ISettingsService settings = App.Services.GetRequiredService<ISettingsService>();
            SplitView.OpenPaneLength = settings.NotesPaneWidth;
            NotesPaneSizer.ManipulationCompleted += (_, _) => settings.NotesPaneWidth = SplitView.OpenPaneLength;

            // The sizer takes the arrow keys as well as a drag, and those end with a key coming up
            // rather than with a manipulation: without this, a pane resized from the keyboard goes
            // back to its old width on the next start.
            NotesPaneSizer.KeyUp += (_, _) => settings.NotesPaneWidth = SplitView.OpenPaneLength;
        }

        public MainViewModel ViewModel { get; } = App.Services.GetRequiredService<MainViewModel>();

        private NavigationService NavigationService { get; } = App.Services.GetRequiredService<NavigationService>();

        private IWritingTools WritingTools { get; } = App.Services.GetRequiredService<IWritingTools>();

        private ISettingsService Settings { get; } = App.Services.GetRequiredService<ISettingsService>();

        private ILocalizer Localizer { get; } = App.Services.GetRequiredService<ILocalizer>();

        private static string ToNoteLineEndings(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n");
        }

        // Switching between the editor and the preview keeps the same part of the note in view: where the view being
        // left is scrolled to is read just before the switch, and the other one scrolled there just after.
        private void OnViewModelPropertyChanging(object? _, System.ComponentModel.PropertyChangingEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedNote) && ViewModel.IsEditorVisible
                && _editorNote is { } note && ReferenceEquals(note, ViewModel.SelectedNote))
            {
                // Focusing the editor scrolls to its caret, so one that was out of view comes back at the top of what was
                // in view instead.
                int top = Editor.TopNotePosition();
                (int start, int length) = Editor.IsSelectionInView ? Editor.NoteSelection : (top, 0);
                _places[note.Note.Id] = (start, length, top);
            }

            if (e.PropertyName != nameof(MainViewModel.IsPreviewing))
            {
                return;
            }

            _scrollPosition = ViewModel.IsEditorVisible ? Task.FromResult<int?>(ToEditorTextPosition(Editor.TopNotePosition()))
                : ViewModel.IsMarkdownPreviewVisible ? MarkdownView.GetTopSourcePositionAsync()
                : null;
        }

        // The version chosen in the history is shown read-only, in a text block rather than an editor. Focus moves once
        // the layout has caught up with history being shown or hidden.
        private void OnHistoryPropertyChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(NoteHistoryViewModel.SelectedContent) when ViewModel.History.IsOpen:
                    NoteVersionText.Show(HistoryText, ViewModel.History.SelectedContent, ViewModel.IsSelectedNoteMarkdown);
                    break;
                case nameof(NoteHistoryViewModel.Maximum):
                    // Older versions go in at the start; a drag still going would carry the thumb onto them.
                    (SliderTicks.Find(HistorySlider, "HorizontalThumb") as Thumb)?.CancelDrag();
                    HistorySlider.ReleasePointerCaptures();
                    break;
                case nameof(NoteHistoryViewModel.IsOpen):
                    _ = DispatcherQueue.TryEnqueue(() =>
                    {
                        if (ViewModel.History.IsOpen)
                        {
                            _ = HistorySlider.Focus(FocusState.Programmatic);
                        }
                        else if (ViewModel.IsEditorVisible)
                        {
                            _ = Editor.Focus(FocusState.Programmatic);
                        }
                    });
                    break;
                default:
                    break;
            }
        }

        private void OnViewModelPropertyChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.EditorText))
            {
                ShowEditorText();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsPreviewing))
            {
                _ = KeepScrollPositionAsync();
            }
        }

        private async Task KeepScrollPositionAsync()
        {
            Task<int?>? pending = _scrollPosition;
            _scrollPosition = null;
            if (pending is null || await pending is not { } position)
            {
                return;
            }

            if (ViewModel.IsMarkdownPreviewVisible)
            {
                MarkdownView.ScrollToSourcePosition(position);
            }
            else if (ViewModel.IsEditorVisible)
            {
                // Once the editor, just shown, has been laid out.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    Editor.UpdateLayout();
                    Editor.ScrollToNotePosition(ToNotePosition(position));
                });
            }
        }

        // The editor's text has "\n" line endings, the note's (which the preview shows) may have "\r\n".
        private int ToEditorTextPosition(int notePosition)
        {
            string text = ViewModel.EditorText;
            int note = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (note == notePosition)
                {
                    return i;
                }

                if (!IsCarriageReturnBeforeNewline(text, i))
                {
                    note++;
                }
            }

            return text.Length;
        }

        private int ToNotePosition(int editorTextPosition)
        {
            string text = ViewModel.EditorText;
            int note = 0;
            for (int i = 0; i < Math.Min(editorTextPosition, text.Length); i++)
            {
                if (!IsCarriageReturnBeforeNewline(text, i))
                {
                    note++;
                }
            }

            return note;
        }

        private static bool IsCarriageReturnBeforeNewline(string text, int index)
        {
            return text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n';
        }

        private void OnEditorTextChanged(object? _, EventArgs __)
        {
            string text = Editor.NoteText;
            if (text == ToNoteLineEndings(ViewModel.EditorText))
            {
                return;
            }

            // Going from one empty note to another doesn't change EditorText, so ShowEditorText hasn't seen the new one:
            // it would take the first letter typed for a note being opened, and put the caret back at the start.
            _editorNote = ViewModel.SelectedNote;
            ViewModel.EditorText = ViewModel.EditorText.Contains("\r\n", StringComparison.Ordinal)
                ? text.Replace("\n", "\r\n", StringComparison.Ordinal)
                : text;
            UpdateFindStatus();
        }

        private void ShowEditorText()
        {
            bool sameNote = ReferenceEquals(_editorNote, ViewModel.SelectedNote);
            _editorNote = ViewModel.SelectedNote;
            if (!sameNote)
            {
                WritingTip.IsOpen = false;
            }

            Editor.SetNoteText(ToNoteLineEndings(ViewModel.EditorText), keepCaret: sameNote);
            UpdateFindStatus();

            // A note opened while searching shows where it matches.
            if (!sameNote && ViewModel.Search.Terms.Count > 0 && ViewModel.IsEditorVisible)
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    Editor.UpdateLayout();
                    Editor.ScrollToFirstMatch();
                });
            }
            else if (!sameNote && _editorNote is { } opened && _places.TryGetValue(opened.Note.Id, out (int Start, int Length, int Top) place))
            {
                Editor.RestoreSelection(place.Start, place.Length);
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (place.Top > 0 && ReferenceEquals(opened, _editorNote) && ViewModel.IsEditorVisible)
                    {
                        Editor.UpdateLayout();
                        Editor.ScrollToNotePosition(place.Top);
                    }
                });
            }
        }

        /// <summary>
        /// Opens the find bar (Ctrl+F), with the replace box too (Ctrl+H), starting from the selected text if it's on
        /// one line. Find works in the editor, so the preview is closed.
        /// </summary>
        public void OpenFind(bool replace)
        {
            if (!ViewModel.IsEditorOpen)
            {
                return;
            }

            ViewModel.IsPreviewing = false;
            (int start, int length) = Editor.NoteSelection;
            string selected = Editor.NoteText.Substring(start, Math.Min(length, Editor.NoteText.Length - start));
            if (selected.Length > 0 && !selected.Contains('\n', StringComparison.Ordinal))
            {
                ViewModel.FindText = selected;
            }

            ViewModel.IsReplaceOpen |= replace;
            ViewModel.IsFindOpen = true;
            UpdateFindStatus();
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                _ = FindBox.Focus(FocusState.Programmatic);
                FindBox.SelectAll();
            });
        }

        public void FindNext(bool forward)
        {
            if (!ViewModel.IsFindOpen)
            {
                OpenFind(replace: false);
                return;
            }

            GoToMatch(forward, includeCurrent: false);
        }

        private void GoToMatch(bool forward, bool includeCurrent)
        {
            if (!ViewModel.IsFindOpen || !ViewModel.IsEditorVisible)
            {
                return;
            }

            IReadOnlyList<(int Start, int Length)> matches = NoteFind.Matches(Editor.NoteText, ViewModel.FindText);
            (int start, int length) = Editor.NoteSelection;
            int index = NoteFind.Next(matches, start, length, forward, includeCurrent);
            if (index >= 0)
            {
                Editor.SelectNoteRange(matches[index].Start, matches[index].Length);
            }

            UpdateFindStatus(matches);
        }

        private void UpdateFindStatus(IReadOnlyList<(int Start, int Length)>? matches = null)
        {
            if (!ViewModel.IsFindOpen)
            {
                return;
            }

            matches ??= NoteFind.Matches(Editor.NoteText, ViewModel.FindText);
            (int start, int length) = Editor.NoteSelection;
            (FindProgress progress, int count, int position) = NoteFind.ProgressOf(
                ViewModel.FindText,
                matches.Count,
                NoteFind.IndexOf(matches, start, length));

            ViewModel.FindStatus = progress switch
            {
                FindProgress.NoMatches => Localizer[LocalizationKeys.Main.FindReplace.NoResults],
                FindProgress.Matches => Localizer.Plural(LocalizationKeys.Main.FindReplace.ResultCount, count),
                FindProgress.Position => Localizer.Format(
                    LocalizationKeys.Main.FindReplace.CurrentOfTotal,
                    new Dictionary<string, object?> { ["current"] = position, ["total"] = count }),
                _ => string.Empty,
            };
        }

        private void CloseFind()
        {
            ViewModel.IsFindOpen = false;
            if (ViewModel.IsEditorVisible)
            {
                _ = Editor.Focus(FocusState.Programmatic);
            }
        }

        private void OnFindTextChanged(object _, TextChangedEventArgs __)
        {
            GoToMatch(forward: true, includeCurrent: true);
        }

        private void OnFindBoxKeyDown(object _, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                GoToMatch(forward: !IsShiftDown(), includeCurrent: false);
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                CloseFind();
            }
        }

        private void OnReplaceBoxKeyDown(object _, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                ReplaceCurrent();
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                CloseFind();
            }
        }

        private void OnFindNextClick(object _, RoutedEventArgs __)
        {
            GoToMatch(forward: true, includeCurrent: false);
        }

        private void OnFindPreviousClick(object _, RoutedEventArgs __)
        {
            GoToMatch(forward: false, includeCurrent: false);
        }

        private void OnFindCloseClick(object _, RoutedEventArgs __)
        {
            CloseFind();
        }

        private void OnReplaceClick(object _, RoutedEventArgs __)
        {
            ReplaceCurrent();
        }

        // Replaces the selected match and goes to the next one; with no match selected, first goes to one
        private void ReplaceCurrent()
        {
            IReadOnlyList<(int Start, int Length)> matches = NoteFind.Matches(Editor.NoteText, ViewModel.FindText);
            (int start, int length) = Editor.NoteSelection;
            if (NoteFind.IndexOf(matches, start, length) < 0)
            {
                GoToMatch(forward: true, includeCurrent: true);
                return;
            }

            Editor.ReplaceNoteRange(start, length, ViewModel.ReplaceText);

            // From after the replacement, so text it contains isn't found again
            Editor.SelectNoteRange(start + ViewModel.ReplaceText.Length, 0);
            GoToMatch(forward: true, includeCurrent: true);
        }

        private void OnReplaceAllClick(object _, RoutedEventArgs __)
        {
            IReadOnlyList<(int Start, int Length)> matches = NoteFind.Matches(Editor.NoteText, ViewModel.FindText);
            if (matches.Count == 0)
            {
                return;
            }

            Editor.ReplaceNoteText(NoteFind.ReplaceAll(Editor.NoteText, matches, ViewModel.ReplaceText));
            ViewModel.FindStatus = Localizer.Plural(LocalizationKeys.Main.FindReplace.Replaced, matches.Count);
        }

        private static bool IsShiftDown()
        {
            return Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        }

        /// <summary>Selects the next (or previous) search match in the open note (Ctrl+G, Ctrl+Shift+G).</summary>
        public void SelectSearchMatch(bool forward)
        {
            if (ViewModel.IsEditorVisible)
            {
                _ = Editor.SelectMatch(forward);
            }
        }

        // Once the editor, which may have just been shown, has been laid out.
        private void FocusEditor()
        {
            _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ViewModel.IsSingleNoteOpen && ViewModel.IsEditorVisible)
                {
                    Editor.UpdateLayout();
                    _ = Editor.Focus(FocusState.Programmatic);
                }
            });
        }

        // Only a plain click: the arrow keys go on moving through the list, Ctrl and Shift go on selecting, and touch
        // would bring up the on-screen keyboard over a note that may only be being read.
        private void FocusEditorAfterClick(object source, Microsoft.UI.Input.PointerDeviceType device)
        {
            if (device != Microsoft.UI.Input.PointerDeviceType.Touch
                && (source as FrameworkElement)?.DataContext is NoteItemViewModel
                && !IsKeyDown(Windows.System.VirtualKey.Control)
                && !IsKeyDown(Windows.System.VirtualKey.Shift))
            {
                FocusEditor();
            }
        }

        private void OnNotesTapped(object _, TappedRoutedEventArgs e)
        {
            FocusEditorAfterClick(e.OriginalSource, e.PointerDeviceType);
        }

        // The second click of a double-click puts the focus back on the list, and isn't a tap of its own.
        private void OnNotesDoubleTapped(object _, DoubleTappedRoutedEventArgs e)
        {
            FocusEditorAfterClick(e.OriginalSource, e.PointerDeviceType);
        }

        private static bool IsKeyDown(Windows.System.VirtualKey key)
        {
            return Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        }

        /// <summary>Moves the focus between the note's text and its tags (Ctrl+Shift+Y).</summary>
        public void ToggleTagsFocus()
        {
            if (!ViewModel.IsEditorOpen)
            {
                return;
            }

            if (!IsFocusInside(TagBox))
            {
                _ = TagBox.Focus(FocusState.Keyboard);
            }
            else if (ViewModel.IsEditorVisible)
            {
                _ = Editor.Focus(FocusState.Keyboard);
            }
        }

        /// <summary>Preview on or off (Ctrl+Shift+P), for a Markdown note.</summary>
        public void TogglePreview()
        {
            if (ViewModel.IsSingleNoteOpen && ViewModel.IsSelectedNoteMarkdown)
            {
                ViewModel.IsPreviewing = !ViewModel.IsPreviewing;
            }
        }

        /// <summary>Opens or closes the open note's history (Ctrl+Shift+H).</summary>
        public void ToggleHistory()
        {
            if (ViewModel.IsSingleNoteOpen)
            {
                ViewModel.ToggleHistoryCommand.Execute(null);
            }
        }

        /// <summary>Adds or removes checkboxes on the selected lines (Ctrl+Shift+C).</summary>
        public void InsertChecklist()
        {
            if (ViewModel.IsEditorVisible)
            {
                OnInsertChecklistClick(this, new RoutedEventArgs());
            }
        }

        /// <summary>Shows the note's metrics (Ctrl+Shift+M), from the "…" menu when its button has moved there.</summary>
        public void ShowMetrics()
        {
            if (!ViewModel.IsSingleNoteOpen)
            {
                return;
            }

            FrameworkElement anchor = MetricsButton.IsInOverflow ? NoteCommandBar : MetricsButton;
            MetricsFlyout.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        }
        private void OnInsertChecklistClick(object _, RoutedEventArgs __)
        {
            Editor.ToggleChecklist();
            Editor.Focus(FocusState.Programmatic);
        }

        private void OnNotesContextRequested(UIElement _, ContextRequestedEventArgs args)
        {
            if (args.OriginalSource is not FrameworkElement { DataContext: NoteItemViewModel note } element)
            {
                return;
            }

            _contextNote = note;
            IReadOnlyList<NoteItemViewModel> targets = ViewModel.TargetsOf(note);
            bool several = targets.Count > 1;
            bool pinned = targets.All(target => target.Note.IsPinned);

            // One resource per label, holding both the single and the counted form as a plural
            // message, rather than a sentence with " 3 notes" spliced into the middle of it: which
            // categories a language needs, and where the number goes, are the translator's decisions.
            PinMenuItem.Text = Localizer.Plural(
                pinned ? LocalizationKeys.Main.ContextMenu.Unpin : LocalizationKeys.Main.ContextMenu.PinToTop,
                targets.Count);

            TrashMenuItem.Text = Localizer.Plural(LocalizationKeys.Main.ContextMenu.MoveToTrash, targets.Count);
            RestoreMenuItem.Text = Localizer.Plural(LocalizationKeys.Main.ContextMenu.Restore, targets.Count);
            DeleteForeverMenuItem.Text = Localizer.Plural(LocalizationKeys.Main.ContextMenu.DeleteForever, targets.Count);
            TrashMenuItem.Visibility = note.Note.IsTrashed ? Visibility.Collapsed : Visibility.Visible;
            RestoreMenuItem.Visibility = note.Note.IsTrashed ? Visibility.Visible : Visibility.Collapsed;
            DeleteForeverMenuItem.Visibility = note.Note.IsTrashed ? Visibility.Visible : Visibility.Collapsed;

            // These are about one note
            CopyLinkMenuItem.Visibility = several ? Visibility.Collapsed : Visibility.Visible;
            DuplicateMenuItem.Visibility = several ? Visibility.Collapsed : Visibility.Visible;

            FlyoutShowOptions options = new() { ShowMode = FlyoutShowMode.Standard };
            if (args.TryGetPosition(element, out Point position))
            {
                options.Position = position;
            }

            NoteContextFlyout.ShowAt(element, options);
            args.Handled = true;
        }

        private void OnPinMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is null)
            {
                return;
            }
            List<string> ids = [.. ViewModel.TargetsOf(_contextNote).Select(item => item.Note.Id)];
            ViewModel.TogglePinNoteCommand.Execute(_contextNote);
            if (ids.Count > 1)
            {
                Reselect(ids);
            }
        }

        private void OnCopyLinkMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is null)
            {
                return;
            }

            DataPackage package = new();
            package.SetText(NoteLinks.ToMarkdown(_contextNote.Note.Id, _contextNote.Title));
            Clipboard.SetContent(package);
        }

        /// <summary>Prints the open note (Ctrl+P), as it is in the editor.</summary>
        public void PrintNote()
        {
            if (!ViewModel.IsSingleNoteOpen || ViewModel.SelectedNote is not { } note || App.Window is not { } window)
            {
                return;
            }

            _ = NotePrinter.PrintAsync(window, PrintCanvas, note.Title, ViewModel.EditorText, ViewModel.IsSelectedNoteMarkdown, ViewModel.UseExtendedMarkdown);
        }

        private void OnPrintClick(object _, RoutedEventArgs __)
        {
            PrintNote();
        }

        private void OnMetricsFlyoutOpening(object? _, object __)
        {
            // Everything after the header
            while (ReferencesPanel.Children.Count > 1)
            {
                ReferencesPanel.Children.RemoveAt(1);
            }

            IReadOnlyList<(string Id, string Title)> references = ViewModel.ReferencesToSelectedNote();
            foreach ((string id, string title) in references)
            {
                HyperlinkButton link = new() { Content = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis }, Padding = new Thickness(0, 2, 0, 2) };
                link.Click += (_, _) =>
                {
                    MetricsFlyout.Hide();
                    ViewModel.OpenNote(id);
                };
                ReferencesPanel.Children.Add(link);
            }

            ReferencesPanel.Visibility = references.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnCopyPublicLinkClick(object _, RoutedEventArgs __)
        {
            if (ViewModel.SelectedNotePublicLink is not { } link)
            {
                return;
            }

            DataPackage package = new();
            package.SetText(link);
            Clipboard.SetContent(package);
        }

        private void OnDuplicateMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is null)
            {
                return;
            }
            ViewModel.DuplicateNoteCommand.Execute(_contextNote);
        }

        private void OnTrashMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is null)
            {
                return;
            }
            ViewModel.TrashNoteCommand.Execute(_contextNote);
        }

        private void OnRestoreMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is null)
            {
                return;
            }
            ViewModel.RestoreNoteCommand.Execute(_contextNote);
        }

        private async void OnDeleteForeverMenuItemClick(object _, RoutedEventArgs __)
        {
            if (_contextNote is not { } note)
            {
                return;
            }

            await DeleteForeverAsync(note);

        }

        private void OnNoteLinkClicked(object? _, string id)
        {
            ViewModel.OpenNote(id);
        }

        private void OnTaskToggled(object? _, int position)
        {
            ViewModel.ToggleTask(position);
        }

        private void OnTagBoxTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            string text = sender.Text.Trim();
            List<string> suggestions = text.Length == 0 ? [] : [.. ViewModel.Tags
                .Where(tag => tag.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .Except(ViewModel.SelectedNoteTags, StringComparer.OrdinalIgnoreCase)];
            TagBox.SuggestedItemsSource = suggestions;
        }

        private async void OnTagItemAdding(TokenizingTextBox _, TokenItemAddingEventArgs e)
        {
            using EventDeferral deferral = e.GetDeferral();

            string name = e.TokenText.Trim().Trim(',');
            if (name.Length == 0 || name.Contains(',') || ViewModel.SelectedNote is not { } note
                || note.Note.Tags.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                return;
            }

            if (TagNames.IsEmail(name)
                && !await ConfirmAsync(
                    Localizer.Plural(LocalizationKeys.Main.Dialog.Share.Title, 1),
                    Localizer.Format(
                        LocalizationKeys.Main.Dialog.Share.Message,
                        new Dictionary<string, object?> { ["count"] = 1, ["tag"] = name }),
                    Localizer[LocalizationKeys.Main.Dialog.Share.Confirm]))
            {
                e.Cancel = true;
                return;
            }

            e.Item = ViewModel.Tags.FirstOrDefault(tag => string.Equals(tag, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        }

        private void OnTagItemAdded(TokenizingTextBox _, object data)
        {
            if (data is string name && ViewModel.SelectedNote is { } note)
            {
                ViewModel.AddTag(note.Note.Id, name);
            }
        }

        private async void OnTagItemRemoving(TokenizingTextBox _, TokenItemRemovingEventArgs e)
        {
            if (e.Item is string name && TagNames.IsEmail(name))
            {
                using EventDeferral deferral = e.GetDeferral();
                e.Cancel = !await ConfirmAsync(
                    Localizer[LocalizationKeys.Main.Dialog.StopSharing.Title],
                    Localizer.Format(
                        LocalizationKeys.Main.Dialog.StopSharing.Message,
                        new Dictionary<string, object?> { ["tag"] = name }),
                    Localizer[LocalizationKeys.Main.Dialog.StopSharing.Confirm]);
            }
        }

        private void OnTagItemRemoved(TokenizingTextBox _, object data)
        {
            if (data is string name && ViewModel.SelectedNote is { } note)
            {
                ViewModel.RemoveTag(note.Note.Id, name);
            }
        }

        private async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                Title = title,
                Content = message,
                PrimaryButtonText = primaryButtonText,
                CloseButtonText = Localizer[LocalizationKeys.Common.Cancel],
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ActualTheme,
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private void OnNotesRefreshed(object? _, EventArgs __)
        {
            if (_selectionDuringRefresh is { } ids)
            {
                _selectionDuringRefresh = null;
                Reselect(ids);
            }

            ViewModel.SelectedNotes = [.. NotesList.SelectedItems.OfType<NoteItemViewModel>()];
        }

        private void OnNotesSelectionChanged(object _, SelectionChangedEventArgs __)
        {
            if (_selectionDuringRefresh is not null)
            {
                // Settled once the list has refreshed
                return;
            }

            ViewModel.SelectedNotes = [.. NotesList.SelectedItems.OfType<NoteItemViewModel>()];
            if (!ViewModel.IsMultipleSelected)
            {
                SelectionResult.Text = string.Empty;
            }
        }

        // Delete moves the selected notes to the trash (in the trash, deletes them forever); Esc keeps only one selected
        private async void OnNotesKeyDown(object _, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Delete && ViewModel.SelectedNotes is [var first, ..])
            {
                e.Handled = true;
                if (ViewModel.IsSelectionInTrash)
                {
                    await DeleteForeverAsync(first);
                }
                else
                {
                    ViewModel.TrashNoteCommand.Execute(first);
                }
            }
            else if (e.Key == Windows.System.VirtualKey.Escape && ViewModel.IsMultipleSelected)
            {
                e.Handled = true;
                NoteItemViewModel keep = ViewModel.SelectedNote ?? ViewModel.SelectedNotes[0];
                foreach (NoteItemViewModel other in NotesList.SelectedItems.OfType<NoteItemViewModel>().Where(item => item != keep).ToList())
                {
                    _ = NotesList.SelectedItems.Remove(other);
                }
            }
        }

        private void OnPinSelectionClick(object _, RoutedEventArgs __)
        {
            if (ViewModel.SelectedNotes is [var first, ..])
            {
                List<string> ids = SelectedIds();
                ViewModel.TogglePinNoteCommand.Execute(first);
                Reselect(ids);
            }
        }

        private void OnTrashSelectionClick(object _, RoutedEventArgs __)
        {
            if (ViewModel.SelectedNotes is [var first, ..])
            {
                ViewModel.TrashNoteCommand.Execute(first);
            }
        }

        private void OnRestoreSelectionClick(object _, RoutedEventArgs __)
        {
            if (ViewModel.SelectedNotes is [var first, ..])
            {
                ViewModel.RestoreNoteCommand.Execute(first);
            }
        }

        private async void OnDeleteSelectionClick(object _, RoutedEventArgs __)
        {
            if (ViewModel.SelectedNotes is [var first, ..])
            {
                await DeleteForeverAsync(first);
            }
        }

        // The note, or the selection it's in, after asking
        private async Task DeleteForeverAsync(NoteItemViewModel note)
        {
            IReadOnlyList<NoteItemViewModel> targets = ViewModel.TargetsOf(note);
            // Title and message are each one resource holding both forms, rather than a sentence
            // with the count or the note's title spliced into the middle of it.
            if (await ConfirmAsync(
                Localizer.Plural(LocalizationKeys.Main.Dialog.DeleteForever.Title, targets.Count),
                Localizer.Format(
                    LocalizationKeys.Main.Dialog.DeleteForever.Message,
                    new Dictionary<string, object?> { ["count"] = targets.Count, ["title"] = note.Title }),
                Localizer[LocalizationKeys.Main.Dialog.DeleteForever.Confirm]))
            {
                ViewModel.DeleteNoteForeverCommand.Execute(note);
            }
        }

        private void OnAddTagFlyoutOpened(object? _, object __)
        {
            SelectionTagBox.Text = string.Empty;
            _ = SelectionTagBox.Focus(FocusState.Programmatic);
        }

        private void OnSelectionTagTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                string typed = sender.Text.Trim();
                sender.ItemsSource = typed.Length == 0 ? null
                    : ViewModel.Tags.Where(tag => tag.Contains(typed, StringComparison.CurrentCultureIgnoreCase)).Take(8).ToList();
            }
        }

        private async void OnSelectionTagSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            await AddTagToSelectionAsync(args.ChosenSuggestion as string ?? sender.Text);
        }

        private async void OnAddSelectionTagClick(object _, RoutedEventArgs __)
        {
            await AddTagToSelectionAsync(SelectionTagBox.Text);
        }

        private async Task AddTagToSelectionAsync(string text)
        {
            string name = text.Trim().Trim(',');
            if (name.Length == 0 || name.Contains(',', StringComparison.Ordinal) || ViewModel.SelectedNotes.Count == 0)
            {
                return;
            }

            int count = ViewModel.SelectedNotes.Count;
            AddTagFlyout.Hide();
            if (TagNames.IsEmail(name)
                && !await ConfirmAsync(
                    Localizer.Plural(LocalizationKeys.Main.Dialog.Share.Title, count),
                    Localizer.Format(
                        LocalizationKeys.Main.Dialog.Share.Message,
                        new Dictionary<string, object?> { ["count"] = count, ["tag"] = name }),
                    Localizer[LocalizationKeys.Main.Dialog.Share.Confirm]))
            {
                return;
            }

            List<string> ids = SelectedIds();
            int added = ViewModel.AddTagToSelection(name);
            Reselect(ids);
            // Both counts: how many the tag reached, and how many were asked. With none added, the
            // second one is what decides between "it already has the tag" and "they all do".
            SelectionResult.Text = Localizer.Format(
                LocalizationKeys.Main.Selection.TagAdded,
                new Dictionary<string, object?> { ["count"] = added, ["total"] = count, ["tag"] = name });
        }

        private List<string> SelectedIds()
        {
            return [.. ViewModel.SelectedNotes.Select(item => item.Note.Id)];
        }

        // Selects the notes again after a change that may have moved them in the list (pinning, tagging)
        private void Reselect(IReadOnlyCollection<string> ids)
        {
            foreach (NoteItemViewModel item in ViewModel.Notes.Where(item => ids.Contains(item.Note.Id)).ToList())
            {
                if (!NotesList.SelectedItems.Contains(item))
                {
                    NotesList.SelectedItems.Add(item);
                }
            }
        }
        private void OnNotesDragItemsStarting(object _, DragItemsStartingEventArgs e)
        {
            e.Data.Properties[NoteIdsFormat] = string.Join(",", e.Items.OfType<NoteItemViewModel>().Select(item => item.Note.Id));
            e.Data.RequestedOperation = DataPackageOperation.Copy;
        }

        private async void OnWritingToolClick(object sender, RoutedEventArgs __)
        {
            if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse(tag, out WritingTool tool))
            {
                await RunWritingToolAsync(tool);
            }
        }

        private async void OnSetUpWritingToolsClick(object _, RoutedEventArgs __)
        {
            await ModelsManagerDialogContent.ShowAsync(XamlRoot, ActualTheme);
        }

        // Until a model is chosen, the menu offers only to set one up
        private void OnWritingToolsMenuOpening(object sender, object e)
        {
            bool ready = Settings.WritingModelId.Length > 0;
            foreach (MenuFlyoutItemBase item in ((MenuFlyout)sender).Items)
            {
                item.Visibility = item == SetUpWritingToolsItem != ready ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>Opens the writing tools menu (Ctrl+Shift+W).</summary>
        public void ShowWritingTools()
        {
            if (WritingToolsButton.Visibility != Visibility.Visible || !WritingToolsButton.IsEnabled)
            {
                return;
            }

            FrameworkElement anchor = WritingToolsButton.IsInOverflow ? NoteCommandBar : WritingToolsButton;
            WritingToolsButton.Flyout.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        }

        /// <summary>
        /// Runs a writing tool on the selection, or the whole note, in a tip on the text; its result goes in as one undo
        /// step. Write asks what to write, and puts it at the caret.
        /// </summary>
        public async Task RunWritingToolAsync(WritingTool tool)
        {
            if (!Settings.IsWritingToolsEnabled || !ViewModel.IsEditorVisible || WritingTip.IsOpen)
            {
                return;
            }

            // The tools' keyboard shortcuts get here without a model too
            if (Settings.WritingModelId.Length == 0)
            {
                await ModelsManagerDialogContent.ShowAsync(XamlRoot, ActualTheme);
                return;
            }

            (int start, int length) = Editor.NoteSelection;
            PointWritingTipAt(length > 0 ? start + length - 1 : start);
            string text = string.Empty;
            if (tool != WritingTool.Write)
            {
                if (length == 0)
                {
                    (start, length) = (0, Editor.NoteText.Length);
                }

                text = Editor.NoteText.Substring(start, length);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }
            }

            WritingTip.Title = tool == WritingTool.Write
                ? Localizer[LocalizationKeys.Main.WritingTools.WhatToWrite]
                : WritingToolNames.Name(tool);
            WritingTip.RequestedTheme = ActualTheme;
            WritingTip.IsOpen = true;
            try
            {
                if (tool == WritingTool.Write)
                {
                    if (await AskWhatToWriteAsync() is not { } request)
                    {
                        return;
                    }

                    text = request;
                    WritingTip.Title = WritingToolNames.Name(tool);
                }

                string? result;
                try
                {
                    result = (await RunWithProgressAsync(tool, text))?.Trim();
                }
                catch (Exception e)
                {
                    await ShowWritingErrorAsync(e.Message);
                    return;
                }

                if (string.IsNullOrEmpty(result))
                {
                    return;
                }

                await ReviewResultAsync(tool, start, text, result);
            }
            finally
            {
                WritingTip.IsOpen = false;
            }
        }

        // Under the last line of the selection, or the caret's line, as wide as the editor
        private void PointWritingTipAt(int position)
        {
            Rect line = Editor.NoteLineBounds(position);
            Point topLeft = Editor.TransformToVisual((UIElement)WritingAnchor.Parent).TransformPoint(new Point(line.X, line.Y));
            Canvas.SetLeft(WritingAnchor, topLeft.X);
            Canvas.SetTop(WritingAnchor, topLeft.Y);
            WritingAnchor.Width = line.Width;
            WritingAnchor.Height = line.Height;
            WritingTip.Target = WritingAnchor;
        }

        private Task<string?> NextWritingStepAsync()
        {
            _writingStep = new();
            return _writingStep.Task;
        }

        private void ShowWritingPanel(FrameworkElement panel, Control? focus)
        {
            foreach (FrameworkElement each in new[] { WritingAskPanel, WritingWorkingPanel, WritingResultPanel })
            {
                each.Visibility = each == panel ? Visibility.Visible : Visibility.Collapsed;
            }

            // Once the tip, just opened, has its content in the tree
            if (focus is not null)
            {
                _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => focus.Focus(FocusState.Programmatic));
            }
        }

        private void OnWritingTipButtonClick(object sender, RoutedEventArgs _)
        {
            _writingStep?.TrySetResult((string)((FrameworkElement)sender).Tag);
        }

        private void OnWritingTipCloseClick(object _, RoutedEventArgs __)
        {
            WritingTip.IsOpen = false;
        }

        // A closed pane is out of sight but still holds the focus it had, so the keyboard would go on
        // typing into a note list nobody can see. The note takes the focus over.
        private void OnNavigationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Services.NavigationService.IsNotesPaneOpen)
                && !NavigationService.IsNotesPaneOpen
                && ViewModel.IsEditorVisible
                && IsFocusInside(NotesList))
            {
                Editor.Focus(FocusState.Programmatic);
            }
        }

        /// <summary>Whether what has the focus is <paramref name="element"/> or something inside it.</summary>
        private bool IsFocusInside(DependencyObject element)
        {
            DependencyObject? focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            while (focused is not null && focused != element)
            {
                focused = VisualTreeHelper.GetParent(focused);
            }

            return focused is not null;
        }

        // Escape, Cancel and Discard leave the tip's buttons gone and the focus with them. The note takes
        // it back, unless the focus had already been moved elsewhere: the tip doesn't hold on to it.
        private void OnWritingTipClosing(TeachingTip _, TeachingTipClosingEventArgs __)
        {
            _writingCancel?.Cancel();
            _writingStep?.TrySetResult(null);
            if (ViewModel.IsEditorVisible && IsFocusInside(WritingTip))
            {
                DispatcherQueue.TryEnqueue(() => Editor.Focus(FocusState.Programmatic));
            }
        }

        private void OnWritingTipKeyDown(object _, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                WritingTip.IsOpen = false;
                e.Handled = true;
            }
        }

        private void OnWritingRequestBoxKeyDown(object _, KeyRoutedEventArgs e)
        {
            bool control = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (e.Key == Windows.System.VirtualKey.Enter && control)
            {
                _writingStep?.TrySetResult("Write");
                e.Handled = true;
            }
        }

        private async Task<string?> AskWhatToWriteAsync()
        {
            WritingRequestBox.Text = string.Empty;
            ShowWritingPanel(WritingAskPanel, WritingRequestBox);
            while (await NextWritingStepAsync() is not null)
            {
                if (WritingRequestBox.Text.Trim() is { Length: > 0 } request)
                {
                    return request;
                }
            }

            return null;
        }

        // The first run starts Foundry Local and loads the model, which takes a while
        private async Task<string?> RunWithProgressAsync(WritingTool tool, string text)
        {
            using CancellationTokenSource cancel = new();
            WritingStatus.Text = Localizer[LocalizationKeys.WritingTools.Working];
            WritingProgress.IsActive = true;
            WritingProgress.Visibility = Visibility.Visible;
            WritingWorkingCloseButton.Content = Localizer[LocalizationKeys.Common.Cancel];
            ShowWritingPanel(WritingWorkingPanel, WritingWorkingCloseButton);
            _writingCancel = cancel;
            try
            {
                string? result = await WritingTools.RunAsync(tool, text, new Progress<string>(message => WritingStatus.Text = message), cancel.Token);
                return cancel.IsCancellationRequested ? null : result;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            finally
            {
                _writingCancel = null;
                WritingProgress.IsActive = false;
            }
        }

        private async Task ShowWritingErrorAsync(string message)
        {
            WritingTip.Title = Localizer[LocalizationKeys.WritingTools.Failed];
            WritingStatus.Text = message;
            WritingProgress.Visibility = Visibility.Collapsed;
            WritingWorkingCloseButton.Content = Localizer[LocalizationKeys.Common.Close];
            ShowWritingPanel(WritingWorkingPanel, WritingWorkingCloseButton);
            _ = await NextWritingStepAsync();
        }

        // Replace puts it in place of the text it came from, as long as that's still there (the note stays editable
        // meanwhile); Write's result goes wherever the caret is by then.
        private async Task ReviewResultAsync(WritingTool tool, int start, string source, string result)
        {
            bool write = tool == WritingTool.Write;
            WritingResultText.Text = result;
            WritingResultChanged.Visibility = Visibility.Collapsed;
            WritingReplaceButton.Content = Localizer[write
                ? LocalizationKeys.Main.WritingTools.Insert
                : LocalizationKeys.Main.WritingTools.Replace];
            WritingReplaceButton.IsEnabled = true;
            WritingInsertBelowButton.IsEnabled = true;
            WritingInsertBelowButton.Visibility = write ? Visibility.Collapsed : Visibility.Visible;
            ShowWritingPanel(WritingResultPanel, WritingReplaceButton);

            while (await NextWritingStepAsync() is { } choice)
            {
                if (write)
                {
                    (int caret, int selected) = Editor.NoteSelection;
                    Editor.ReplaceNoteRange(caret, selected, result);
                }
                else if (start + source.Length > Editor.NoteText.Length
                    || string.CompareOrdinal(Editor.NoteText, start, source, 0, source.Length) != 0)
                {
                    WritingResultChanged.Visibility = Visibility.Visible;
                    WritingReplaceButton.IsEnabled = false;
                    WritingInsertBelowButton.IsEnabled = false;
                    continue;
                }
                else if (choice == "Replace")
                {
                    Editor.ReplaceNoteRange(start, source.Length, result);
                }
                else
                {
                    Editor.ReplaceNoteRange(start + source.Length, 0, "\n\n" + result);
                }

                _ = Editor.Focus(FocusState.Programmatic);
                return;
            }
        }
    }
}
