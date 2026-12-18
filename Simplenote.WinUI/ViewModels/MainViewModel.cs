using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalizationKit;
using Simplenote.Core.Models;
using Simplenote.Sync.Diff;
using Simplenote.Sync.Models;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;
using System.Collections.ObjectModel;

namespace Simplenote.WinUI.ViewModels
{
    public sealed partial class MainViewModel : ObservableObject
    {
        private static readonly TimeSpan _saveDelay = TimeSpan.FromMilliseconds(500);

        private readonly ISettingsService _settings;
        private readonly INoteRepository _repository;
        private readonly ITagRepository _tagRepository;

        private readonly HashSet<string> _remotelyChanged = [];

        private readonly ILocalizer _localizer;

        private int _editVersion;
        private bool _isRefreshing;

        public MainViewModel(INoteRepository repository, ITagRepository tagRepository, ISettingsService settings, ISyncNotifications sync, INoteHistory history, ILocalizer localizer)
        {
            _repository = repository;
            _tagRepository = tagRepository;
            _settings = settings;
            _localizer = localizer;
            History = new NoteHistoryViewModel(history, localizer);
            History.RestoreRequested += (_, text) => EditorText = text;
            History.PropertyChanged += OnHistoryChanged;

            _remotelyChanged.UnionWith(_repository.GetRemotelyChanged());
            _repository.Changed += OnRepositoryChanged;
            _tagRepository.Changed += OnRepositoryChanged;
            sync.NotesChangedRemotely += OnNotesChangedRemotely;
            _settings.SettingChanged += OnSettingChanged;
            RefreshNotes();
        }

        public ObservableCollection<NoteItemViewModel> Notes { get; } = [];

        /// <summary>
        /// Raised around updating <see cref="Notes"/>: moving a note in the list clears the list's selection, so the page
        /// keeps a selection of several notes across it.
        /// </summary>
        public event EventHandler? NotesRefreshing;

        public event EventHandler? NotesRefreshed;

        /// <summary>The open note's history, shown over the editor instead of it.</summary>
        public NoteHistoryViewModel History { get; }

        public bool IsHistoryOpen
        {
            get => History.IsOpen;
            set
            {
                if (value != History.IsOpen)
                {
                    ToggleHistory();
                }
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Search), nameof(EditorSearchTerms))]
        public partial string SearchText { get; set; } = string.Empty;

        /// <summary>The parsed <see cref="SearchText"/>: words to find and highlight, and tag: filters.</summary>
        public SearchQuery Search => SearchQuery.Parse(SearchText);

        /// <summary>Nothing matches the search exactly, so the list shows notes with similar words.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EditorSearchTerms))]
        public partial bool IsShowingNearMatches { get; private set; }

        /// <summary>What the editor highlights: the search's words, or the similar words the open note has.</summary>
        public IReadOnlyList<string> EditorSearchTerms => IsFindOpen ? (FindText.Length > 0 ? [FindText] : [])
            : IsShowingNearMatches ? SelectedNote?.HighlightTerms ?? [] : Search.Terms;

        /// <summary>The find bar over the note (Ctrl+F); while it's open the editor highlights what it finds.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EditorSearchTerms))]
        public partial bool IsFindOpen { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EditorSearchTerms))]
        public partial string FindText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string ReplaceText { get; set; } = string.Empty;

        /// <summary>Whether the find bar also shows the replace box (Ctrl+H).</summary>
        [ObservableProperty]
        public partial bool IsReplaceOpen { get; set; }

        /// <summary>
        /// What the find bar says: which match is current, how many there are, or that there are
        /// none. The wording comes from the resources; <c>NoteFind.ProgressOf</c> decides which.
        /// </summary>
        [ObservableProperty]
        public partial string FindStatus { get; set; } = string.Empty;

        [ObservableProperty]
        public partial NoteFilter Filter { get; set; } = NoteFilter.All;

        [ObservableProperty]
        public partial IReadOnlyList<string> Tags { get; set; } = [];

        public bool CanReorderTags => !_settings.SortTagsAlphabetically;

        public bool CanEmptyTrash => Filter is TrashFilter && Notes.Count > 0;

        public int TrashCount => _repository.GetAll().Count(note => note.IsTrashed);

        [ObservableProperty]
        [NotifyPropertyChangedFor(
            nameof(HasSelection),
            nameof(IsSelectedNotePinned),
            nameof(IsSelectedNoteMarkdown),
            nameof(IsSelectedNotePublished),
            nameof(SelectedNoteId),
            nameof(SelectedNotePublicLink),
            nameof(HasSelectedNotePublicLink),
            nameof(PublicLinkLabel),
            nameof(IsMarkdownPreviewVisible),
            nameof(IsEditorVisible),
            nameof(Metrics),
            nameof(EditorSearchTerms)
        )]
        [NotifyCanExecuteChangedFor(nameof(TogglePinCommand), nameof(DeleteNoteCommand))]
        public partial NoteItemViewModel? SelectedNote { get; set; }

        public bool IsSelectedNotePinned
        {
            get => SelectedNote?.Note.IsPinned ?? false;
            set
            {
                if (SelectedNote is null || SelectedNote.Note.IsPinned == value)
                {
                    return;
                }

                TogglePin();
            }
        }

        /// <summary>Public pages are Simplenote's: a server of your own has none.</summary>
        public bool CanPublish => _settings.ServerAddress.Length == 0;

        public bool IsSelectedNotePublished
        {
            get => SelectedNote?.Note.IsPublished ?? false;
            set
            {
                if (SelectedNote is null || SelectedNote.Note.IsPublished == value)
                {
                    return;
                }

                Update(SelectedNote, note => note with { IsPublished = value });
                NotifyPublishChanged();
            }
        }

        public string? SelectedNotePublicLink => SelectedNote?.Note.PublicLink;

        public string? SelectedNoteId => SelectedNote?.Note.Id;

        public bool HasSelectedNotePublicLink => SelectedNotePublicLink is not null;

        // Simplenote gives the note its address a moment after it's published, in a change of its own.
        public string PublicLinkLabel => _localizer[IsSelectedNotePublished && !HasSelectedNotePublicLink
            ? LocalizationKeys.Main.PublicLink.Publishing
            : LocalizationKeys.Main.PublicLink.Copy];

        public bool IsSelectedNoteMarkdown
        {
            get => SelectedNote?.Note.IsMarkdown ?? false;
            set
            {
                if (SelectedNote is null || SelectedNote.Note.IsMarkdown == value)
                {
                    return;
                }
                Update(SelectedNote, note => note with { IsMarkdown = value });
                NotifyMarkdownChanged();
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsMarkdownPreviewVisible), nameof(IsEditorVisible))]
        public partial bool IsPreviewing { get; set; }

        public bool IsMarkdownPreviewVisible => IsSingleNoteOpen && IsPreviewing && IsSelectedNoteMarkdown && !History.IsOpen;

        public bool IsEditorVisible => IsSingleNoteOpen && !IsMarkdownPreviewVisible && !History.IsOpen;

        /// <summary>One note is open: with several selected, a panel of actions for them shows instead of the note.</summary>
        public bool IsSingleNoteOpen => IsEditorOpen && !IsMultipleSelected;

        /// <summary>The notes selected in the list (Ctrl or Shift and click); with more than one, actions apply to all.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsMultipleSelected), nameof(IsSingleNoteOpen), nameof(IsEditorVisible), nameof(IsMarkdownPreviewVisible),
            nameof(SelectionSummary), nameof(IsSelectionInTrash), nameof(IsSelectionOutsideTrash), nameof(PinSelectionLabel))]
        public partial IReadOnlyList<NoteItemViewModel> SelectedNotes { get; set; } = [];

        public bool IsMultipleSelected => SelectedNotes.Count > 1;

        public string SelectionSummary => _localizer.Plural(LocalizationKeys.Main.Selection.Summary, SelectedNotes.Count);

        public bool IsSelectionInTrash => SelectedNotes.Count > 0 && SelectedNotes.All(item => item.Note.IsTrashed);

        public bool IsSelectionOutsideTrash => SelectedNotes.Count > 0 && !IsSelectionInTrash;

        // The context menu's own keys, in their single-note form: this label never carries a count.
        public string PinSelectionLabel => _localizer.Plural(
            SelectedNotes.All(item => item.Note.IsPinned)
                ? LocalizationKeys.Main.ContextMenu.Unpin
                : LocalizationKeys.Main.ContextMenu.PinToTop,
            1);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Metrics))]
        public partial string EditorText { get; set; } = string.Empty;

        public NoteMetrics? Metrics => SelectedNote is null ? null : NoteMetrics.From(SelectedNote.Note, EditorText);

        public bool HasSelection => SelectedNote is not null;

        public ObservableCollection<string> SelectedNoteTags { get; } = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsMarkdownPreviewVisible), nameof(IsEditorVisible), nameof(IsSingleNoteOpen))]
        public partial bool IsEditorOpen { get; set; }

        public bool UseNativeMarkdownPreview => !_settings.UseWebViewPreview;

        public bool UseExtendedMarkdown => _settings.UseExtendedMarkdown;

        public bool CheckSpelling => _settings.CheckSpelling;

        public bool IsWritingToolsEnabled => _settings.IsWritingToolsEnabled;

        public double EditorFontSize => _settings.TextSize;

        public double EditorMaxWidth => _settings.LineLength switch
        {
            LineLength.Narrow => 720,
            LineLength.Wide => double.PositiveInfinity,
            _ => 720,
        };

        private int PreviewLines => _settings.NoteListDisplay switch
        {
            NoteListDisplay.TitleOnly => 0,
            NoteListDisplay.TitleAndPreview => 2,
            _ => 3,
        };

        /// <summary>Raised when New Note has opened the note it made, ready to be typed in.</summary>
        public event EventHandler? NoteCreated;

        /// <summary>Opens the note <paramref name="offset"/> places down the list (up when negative), or the first one.</summary>
        public void SelectAdjacentNote(int offset)
        {
            if (Notes.Count == 0)
            {
                return;
            }

            int current = SelectedNote is null ? -1 : Notes.IndexOf(SelectedNote);
            SelectedNote = Notes[current < 0 ? 0 : Math.Clamp(current + offset, 0, Notes.Count - 1)];
        }

        /// <summary>Makes the editor's text larger or smaller, or puts it back to the default.</summary>
        /// <param name="steps">How many steps along the offered sizes, or null for the default.</param>
        public void ChangeTextSize(int? steps)
        {
            // Steps along the same scale the slider offers, so Ctrl+= and the slider cannot disagree
            // about which sizes exist.
            _settings.TextSize = steps is { } change
                ? TextSizes.Step(_settings.TextSize, change)
                : SettingsService.DefaultTextSize;
        }

        /// <summary>Every note outside the trash by its title, most recently changed first (for the command palette).</summary>
        public IReadOnlyList<(string Id, string Title)> NoteTitles()
        {
            return [.. _repository.GetAll()
                .Where(note => !note.IsTrashed)
                .OrderByDescending(note => note.ModifiedAt)
                .Select(note => (note.Id, NoteSummary.Lines(note.Content, note.IsMarkdown).FirstOrDefault() ?? _localizer[LocalizationKeys.Main.Note.Untitled]))];
        }

        /// <summary>The notes that link to the open one, by title (for its details).</summary>
        public IReadOnlyList<(string Id, string Title)> ReferencesToSelectedNote()
        {
            return SelectedNote is not { } selected ? [] : [.. NoteLinks.Referencing(selected.Note.Id, _repository.GetAll())
                .Select(note => (note.Id, NoteSummary.Lines(note.Content, note.IsMarkdown).FirstOrDefault() ?? _localizer[LocalizationKeys.Main.Note.Untitled]))];
        }

        public void OpenNote(string id)
        {
            if (_repository.Find(id) is not { } note)
            {
                return;
            }

            SearchText = string.Empty;
            if (!Filter.Matches(note))
            {
                Filter = note.IsTrashed ? NoteFilter.Trash : NoteFilter.All;
            }
            SelectedNote = Notes.FirstOrDefault(item => item.Note.Id == id);
        }

        /// <summary>Adds a note with the given text, and opens it.</summary>
        public void AddNote(string content, bool isMarkdown)
        {
            Note note = _repository.Create() with { Content = content, IsMarkdown = isMarkdown };
            _repository.Save(note);
            RefreshNotes();
            OpenNote(note.Id);
        }

        public bool AddTag(string noteId, string name)
        {
            name = name.Trim();
            if (!IsValidTagName(name))
            {
                return false;
            }

            NoteItemViewModel? item = Notes.FirstOrDefault(n => n.Note.Id == noteId);
            if (item is null || item.Note.Tags.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            string existing = Tags.FirstOrDefault(tag => string.Equals(tag, name, StringComparison.OrdinalIgnoreCase)) ?? name;

            SavePendingEdit(SelectedNote);
            Update(item, note => note with { Tags = [.. note.Tags, existing], ModifiedAt = DateTimeOffset.Now });

            // Like the other apps, a new tag (collaborators included) also gets an object in the tag bucket
            if (_tagRepository.Find(TagKey.Of(existing)) is null)
            {
                _tagRepository.Save(new NoteTag(TagKey.Of(existing), existing));
            }

            RefreshNotes();

            return true;
        }

        /// <summary>
        /// Moves <paramref name="name"/> before or after <paramref name="target"/> and stores the new order as the
        /// tags' indexes, which the other apps use too.
        /// </summary>
        public void MoveTag(string name, string target, bool after)
        {
            List<string> order = [.. Tags];
            int from = order.FindIndex(tag => TagKey.Of(tag) == TagKey.Of(name));
            if (!CanReorderTags || from < 0 || TagKey.Of(name) == TagKey.Of(target))
            {
                return;
            }

            string moved = order[from];
            order.RemoveAt(from);
            int to = order.FindIndex(tag => TagKey.Of(tag) == TagKey.Of(target));
            if (to < 0)
            {
                return;
            }

            order.Insert(after ? to + 1 : to, moved);

            List<NoteTag> changed = [];
            for (int index = 0; index < order.Count; index++)
            {
                string key = TagKey.Of(order[index]);
                NoteTag tag = _tagRepository.Find(key) ?? new NoteTag(key, order[index]);
                if (tag.Index != index)
                {
                    changed.Add(tag with { Index = index });
                }
            }

            _tagRepository.SaveAll(changed);
        }

        /// <summary>
        /// A change of case only renames the tag object. Any other rename changes the key, so the notes get the
        /// new name and the tag object is replaced.
        /// </summary>
        public bool RenameTag(string oldName, string newName)
        {
            newName = newName.Trim();
            if (!IsValidTagName(newName))
            {
                return false;
            }

            if (newName == oldName)
            {
                return true;
            }

            SavePendingEdit(SelectedNote);
            string oldKey = TagKey.Of(oldName);
            string newKey = TagKey.Of(newName);
            NoteTag? oldTag = _tagRepository.Find(oldKey);

            if (oldKey == newKey)
            {
                _tagRepository.Save((oldTag ?? new NoteTag(oldKey, newName)) with { Name = newName });
            }
            else
            {
                if (_tagRepository.Find(newKey) is null)
                {
                    _tagRepository.Save(new NoteTag(newKey, newName, oldTag?.Index));
                }

                _tagRepository.Delete(oldKey);
                ReplaceTagInNotes(oldKey, newName);
            }

            if (Filter is TagFilter selected && TagKey.Of(selected.Name) == oldKey)
            {
                Filter = new TagFilter(newName);
            }

            RefreshNotes();
            return true;
        }

        public void DeleteTag(string name)
        {
            SavePendingEdit(SelectedNote);
            string key = TagKey.Of(name);
            _tagRepository.Delete(key);
            ReplaceTagInNotes(key, newName: null);

            if (Filter is TagFilter selected && TagKey.Of(selected.Name) == key)
            {
                Filter = NoteFilter.All;
            }

            RefreshNotes();
        }

        private static bool IsValidTagName(string name)
        {
            return name.Length > 0 && !name.Contains(' ') && !name.Contains(',');
        }

        // A null newName removes the tag. Duplicates a rename creates are dropped.
        private void ReplaceTagInNotes(string key, string? newName)
        {
            foreach (Note note in _repository.GetAll())
            {
                if (!note.Tags.Any(tag => TagKey.Of(tag) == key))
                {
                    continue;
                }

                List<string> tags = [];
                HashSet<string> seen = [];
                foreach (string tag in note.Tags)
                {
                    string? name = TagKey.Of(tag) == key ? newName : tag;
                    if (name is not null && seen.Add(TagKey.Of(name)))
                    {
                        tags.Add(name);
                    }
                }

                _repository.Save(note with { Tags = tags });
            }
        }

        public void RemoveTag(string noteId, string name)
        {
            if (Notes.FirstOrDefault(n => n.Note.Id == noteId) is not { } item)
            {
                return;
            }

            SavePendingEdit(SelectedNote);
            Update(item, note => note with
            {
                Tags = [.. note.Tags.Where(tag => !string.Equals(tag, name, StringComparison.OrdinalIgnoreCase))],
                ModifiedAt = DateTimeOffset.Now,
            });
            RefreshNotes();
        }

        /// <summary>Ticks or unticks the task list item whose "[" is at <paramref name="position"/> in the note.</summary>
        public void ToggleTask(int position)
        {
            string text = EditorText;
            if (SelectedNote is null || position < 0 || position + 2 >= text.Length || text[position] != '[' || text[position + 2] != ']')
            {
                return;
            }

            char mark = text[position + 1] == ' ' ? 'x' : ' ';
            EditorText = string.Concat(text.AsSpan(0, position + 1), [mark], text.AsSpan(position + 2));
        }

        private static NoteItemViewModel GetOrCreateItem(Dictionary<string, NoteItemViewModel> existing, Note note, int previewLines, SearchQuery search, bool hasRemoteChanges)
        {
            if (!existing.TryGetValue(note.Id, out NoteItemViewModel? item))
            {
                item = new NoteItemViewModel(note);
            }

            item.Note = note;
            item.PreviewLines = previewLines;
            item.Search = search;
            item.HasRemoteChanges = hasRemoteChanges;
            return item;
        }

        private void OnRepositoryChanged(object? sender, EventArgs e)
        {
            RefreshNotes();
        }

        partial void OnSearchTextChanged(string value)
        {
            RefreshNotes();
        }

        partial void OnFilterChanged(NoteFilter value)
        {
            RefreshNotes();
        }

        partial void OnSelectedNoteChanged(NoteItemViewModel? oldValue, NoteItemViewModel? newValue)
        {
            SyncSelectedNoteTags();
            if (newValue is not null && _remotelyChanged.Remove(newValue.Note.Id))
            {
                newValue.HasRemoteChanges = false;
                _repository.SetRemotelyChanged(newValue.Note.Id, changed: false);
            }
            if (_isRefreshing)
            {
                return;
            }

            if (oldValue?.Note.Id != newValue?.Note.Id)
            {
                History.Close();
            }
            IsEditorOpen = newValue is not null;
            SavePendingEdit(oldValue);
            EditorText = newValue?.Note.Content ?? string.Empty;
        }

        partial void OnEditorTextChanged(string value)
        {
            if (SelectedNote is not null && SelectedNote.Note.Content != value)
            {
                _ = SaveAfterDelayAsync(SelectedNote);
            }
        }

        partial void OnSelectedNotesChanged(IReadOnlyList<NoteItemViewModel> value)
        {
            if (value.Count > 1)
            {
                // They act on one note
                IsFindOpen = false;
                History.Close();
            }
        }

        partial void OnIsFindOpenChanged(bool value)
        {
            if (value)
            {
                History.Close();
            }
        }

        [RelayCommand]
        private void ToggleHistory()
        {
            if (History.IsOpen)
            {
                History.Close();
            }
            else if (SelectedNote is { } item)
            {
                // With the edit being typed, which may not be saved yet
                _ = History.OpenAsync(item.Note with { Content = EditorText });
            }
        }

        private void OnHistoryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(NoteHistoryViewModel.IsOpen))
            {
                if (History.IsOpen)
                {
                    IsFindOpen = false;
                }

                OnPropertyChanged(nameof(IsHistoryOpen));
                OnPropertyChanged(nameof(IsMarkdownPreviewVisible));
                OnPropertyChanged(nameof(IsEditorVisible));
            }
        }

        [RelayCommand]
        private void NewNote()
        {
            SearchText = string.Empty;

            if (Filter is not TagFilter)
            {
                Filter = NoteFilter.All;
            }

            Note created = _repository.Create();
            if (Filter is TagFilter tagFilter)
            {
                created = created with { Tags = [.. created.Tags, tagFilter.Name] };
                _repository.Save(created);
            }
            NoteItemViewModel note = new(created);
            Notes.Insert(Notes.TakeWhile(item => item.Note.IsPinned).Count(), note);
            SelectedNote = note;
            NoteCreated?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void TogglePin()
        {
            TogglePinNote(SelectedNote!);
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void DeleteNote()
        {
            TrashNote(SelectedNote!);
        }

        /// <summary>The notes an action on <paramref name="item"/> applies to: the selection when it's part of one.</summary>
        public IReadOnlyList<NoteItemViewModel> TargetsOf(NoteItemViewModel item)
        {
            return IsMultipleSelected && SelectedNotes.Contains(item) ? SelectedNotes : [item];
        }

        [RelayCommand]
        private void TogglePinNote(NoteItemViewModel item)
        {
            IReadOnlyList<NoteItemViewModel> targets = TargetsOf(item);
            bool pin = !targets.All(target => target.Note.IsPinned);
            UpdateAll(targets, note => note with { IsPinned = pin });
        }

        [RelayCommand]
        private void TrashNote(NoteItemViewModel item)
        {
            UpdateAll(TargetsOf(item), note => note with { IsTrashed = true });
        }

        [RelayCommand]
        private void DeleteNoteForever(NoteItemViewModel item)
        {
            Purge([.. TargetsOf(item).Select(target => target.Note.Id)]);
        }

        /// <summary>Adds the tag to every selected note; returns how many didn't have it.</summary>
        public int AddTagToSelection(string name)
        {
            return SelectedNotes.Select(item => item.Note.Id).ToList().Count(id => AddTag(id, name));
        }

        private void UpdateAll(IReadOnlyList<NoteItemViewModel> items, Func<Note, Note> update)
        {
            SavePendingEdit(SelectedNote);
            foreach (NoteItemViewModel item in items.ToList())
            {
                Update(item, update);
            }

            RefreshNotes();
            OnPropertyChanged(nameof(PinSelectionLabel));
        }

        public void EmptyTrash()
        {
            Purge([.. _repository.GetAll().Where(note => note.IsTrashed).Select(note => note.Id)]);
        }

        private void Purge(IReadOnlyList<string> ids)
        {
            // Closing the note first saves any typing in it, which mustn't happen after it's gone
            if (SelectedNote is { } selected && ids.Contains(selected.Note.Id))
            {
                SelectedNote = null;
            }

            _repository.Purge(ids);
        }

        [RelayCommand]
        private void RestoreNote(NoteItemViewModel item)
        {
            UpdateAll(TargetsOf(item), note => note with { IsTrashed = false });
        }

        [RelayCommand]
        private void DuplicateNote(NoteItemViewModel item)
        {
            string content = ReferenceEquals(item, SelectedNote) ? EditorText : item.Note.Content;
            Note copy = _repository.Create() with
            {
                Content = content,
                ModifiedAt = DateTimeOffset.Now,
                Tags = item.Note.Tags,
                IsMarkdown = item.Note.IsMarkdown,
            };
            _repository.Save(copy);
            RefreshNotes();
            SelectedNote = Notes.FirstOrDefault(n => n.Note.Id == copy.Id);
        }

        private async Task SaveAfterDelayAsync(NoteItemViewModel item)
        {
            int version = ++_editVersion;
            await Task.Delay(_saveDelay);
            if (version == _editVersion)
            {
                SavePendingEdit(item);
                RefreshNotes();
            }
        }

        private void SavePendingEdit(NoteItemViewModel? item)
        {
            _editVersion++;
            if (item is null || item.Note.Content == EditorText)
            {
                return;
            }

            Note latest = _repository.Find(item.Note.Id) ?? item.Note;
            string content = latest.Content == item.Note.Content
                ? EditorText
                : TextMerge.Merge(item.Note.Content, EditorText, latest.Content);

            item.Note = latest;
            Update(item, note => note with { Content = content, ModifiedAt = DateTimeOffset.Now });
        }

        private void Update(NoteItemViewModel item, Func<Note, Note> update)
        {
            item.Note = update(item.Note);
            _repository.Save(item.Note);
        }

        // Ordered like the other apps: by index, then tags without one. Tags only found on notes come last.
        private List<string> BuildTagList()
        {
            IReadOnlyList<NoteTag> known = _tagRepository.GetAll();
            HashSet<string> keys = [.. known.Select(tag => tag.Key)];

            IEnumerable<string> ordered = known
                .Where(tag => !TagNames.IsEmail(tag.Name))
                .OrderBy(tag => tag.Index is null)
                .ThenBy(tag => tag.Index)
                .ThenBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(tag => tag.Name);

            IEnumerable<string> fromNotes = _repository.GetAll()
                .Where(note => !note.IsTrashed)
                .SelectMany(note => note.Tags)
                .Where(tag => !TagNames.IsEmail(tag) && !keys.Contains(TagKey.Of(tag)))
                .DistinctBy(TagKey.Of)
                .Order(StringComparer.CurrentCultureIgnoreCase);

            return _settings.SortTagsAlphabetically
                ? [.. ordered.Concat(fromNotes).Order(StringComparer.CurrentCultureIgnoreCase)]
                : [.. ordered, .. fromNotes];
        }

        private void RefreshNotes()
        {
            List<string> tags = BuildTagList();

            if (!tags.SequenceEqual(Tags))
            {
                Tags = tags;
            }

            if (Filter is TagFilter selected && !tags.Contains(selected.Name, StringComparer.OrdinalIgnoreCase))
            {
                Filter = NoteFilter.All;
                return;
            }

            SavePendingEdit(SelectedNote);
            NoteItemViewModel? selectedNote = SelectedNote;

            Dictionary<string, NoteItemViewModel> existing = Notes.ToDictionary(note => note.Note.Id);
            // When nothing matches exactly, notes with words a typo or two away are shown instead, each highlighting
            // the words it has.
            SearchQuery search = Search;
            List<Note> inFilter = [.. _repository.GetAll().Where(Filter.Matches)];
            Dictionary<Note, SearchQuery> found = inFilter.Where(search.Matches).ToDictionary(note => note, _ => search);
            bool near = false;
            if (found.Count == 0 && search.Terms.Count > 0)
            {
                foreach (Note note in inFilter)
                {
                    if (search.FindNearMatches(note) is { } words)
                    {
                        found[note] = new SearchQuery(words, search.Tags);
                    }
                }

                near = found.Count > 0;
            }

            IsShowingNearMatches = near;
            List<NoteItemViewModel> desired = [.. Sort(found.Keys)
                .Select(note => GetOrCreateItem(existing, note, PreviewLines, found[note],
                _remotelyChanged.Contains(note.Id)))];

            NotesRefreshing?.Invoke(this, EventArgs.Empty);
            _isRefreshing = true;
            try
            {
                HashSet<NoteItemViewModel> keep = [.. desired];
                for (int i = Notes.Count - 1; i >= 0; i--)
                {
                    NoteItemViewModel note = Notes[i];
                    if (!keep.Contains(note))
                    {
                        Notes.RemoveAt(i);
                    }
                }

                for (int i = 0; i < desired.Count; i++)
                {
                    NoteItemViewModel note = desired[i];
                    if (i < Notes.Count && ReferenceEquals(Notes[i], note))
                    {
                        continue;
                    }

                    int current = Notes.IndexOf(note);
                    if (current >= 0)
                    {
                        Notes.Move(current, i);
                    }
                    else
                    {
                        Notes.Insert(i, note);
                    }
                }

                SelectedNote = selectedNote is not null && keep.Contains(selectedNote) ? selectedNote : null;
            }
            finally
            {
                _isRefreshing = false;
            }

            IsEditorOpen = SelectedNote is not null;

            // History is for the note it was opened on. Checked once the list is settled, since moving the open note
            // can drop and restore the selection on the way; this closes it after logging out or the note going away.
            if (History.IsOpen && SelectedNote?.Note.Id != History.NoteId)
            {
                History.Close();
            }

            OnPropertyChanged(nameof(CanEmptyTrash));

            NotifyMarkdownChanged();
            NotifyPublishChanged();
            OnPropertyChanged(nameof(EditorSearchTerms));
            SyncSelectedNoteTags();

            string content = SelectedNote?.Note.Content ?? string.Empty;
            if (EditorText != content)
            {
                EditorText = content;
            }

            NotesRefreshed?.Invoke(this, EventArgs.Empty);
        }

        private void SyncSelectedNoteTags()
        {
            IReadOnlyList<string> tags = SelectedNote?.Note.Tags ?? [];
            if (SelectedNoteTags.SequenceEqual(tags))
            {
                return;
            }

            SelectedNoteTags.Clear();
            foreach (string tag in tags)
            {
                SelectedNoteTags.Add(tag);
            }
        }

        private void NotifyPublishChanged()
        {
            OnPropertyChanged(nameof(IsSelectedNotePublished));
            OnPropertyChanged(nameof(SelectedNotePublicLink));
            OnPropertyChanged(nameof(HasSelectedNotePublicLink));
            OnPropertyChanged(nameof(PublicLinkLabel));
        }

        private void NotifyMarkdownChanged()
        {
            OnPropertyChanged(nameof(IsSelectedNoteMarkdown));
            OnPropertyChanged(nameof(IsMarkdownPreviewVisible));
            OnPropertyChanged(nameof(IsEditorVisible));
        }

        private void OnNotesChangedRemotely(object? sender, IReadOnlyCollection<string> ids)
        {
            foreach (string id in ids)
            {
                if (id != SelectedNote?.Note.Id && _remotelyChanged.Add(id))
                {
                    _repository.SetRemotelyChanged(id, changed: true);
                }
            }

            foreach (NoteItemViewModel item in Notes)
            {
                item.HasRemoteChanges = _remotelyChanged.Contains(item.Note.Id);
            }
        }

        private IOrderedEnumerable<Note> Sort(IEnumerable<Note> notes)
        {
            IOrderedEnumerable<Note> orderedNotes = notes.OrderByDescending(note => note.IsPinned);
            return _settings.SortOrder switch
            {
                NoteSortOrder.NameAscending => orderedNotes.ThenBy(note => note.Content.TrimStart(), StringComparer.CurrentCultureIgnoreCase),
                NoteSortOrder.NameDescending => orderedNotes.ThenByDescending(note => note.Content.TrimStart(), StringComparer.CurrentCultureIgnoreCase),
                NoteSortOrder.CreatedNewest => orderedNotes.ThenByDescending(note => note.CreatedAt),
                NoteSortOrder.CreatedOldest => orderedNotes.ThenBy(note => note.CreatedAt),
                NoteSortOrder.ModifiedNewest => orderedNotes.ThenByDescending(note => note.ModifiedAt),
                NoteSortOrder.ModifiedOldest => orderedNotes.ThenBy(note => note.ModifiedAt),
                _ => orderedNotes.ThenByDescending(note => note.ModifiedAt),
            };
        }

        private void OnSettingChanged(object? sender, string name)
        {
            switch (name)
            {
                case nameof(ISettingsService.SortTagsAlphabetically):
                    OnPropertyChanged(nameof(CanReorderTags));
                    RefreshNotes();
                    break;
                case nameof(ISettingsService.SortOrder):
                case nameof(ISettingsService.NoteListDisplay):
                    RefreshNotes();
                    break;
                case nameof(ISettingsService.TextSize):
                    OnPropertyChanged(nameof(EditorFontSize));
                    break;
                case nameof(ISettingsService.LineLength):
                    OnPropertyChanged(nameof(EditorMaxWidth));
                    break;
                case nameof(ISettingsService.UseWebViewPreview):
                    OnPropertyChanged(nameof(UseNativeMarkdownPreview));
                    break;
                case nameof(ISettingsService.CheckSpelling):
                    OnPropertyChanged(nameof(CheckSpelling));
                    break;
                case nameof(ISettingsService.IsWritingToolsEnabled):
                    OnPropertyChanged(nameof(IsWritingToolsEnabled));
                    break;
                case nameof(ISettingsService.UseExtendedMarkdown):
                    OnPropertyChanged(nameof(UseExtendedMarkdown));
                    break;
                default:
                    break;
            }
        }

    }
}
