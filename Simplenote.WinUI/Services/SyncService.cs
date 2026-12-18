using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Simplenote.Core.Merging;
using Simplenote.Core.Models;
using Simplenote.Sync.Auth;
using Simplenote.Sync.History;
using Simplenote.Sync.Models;
using Simplenote.Sync.Protocol;
using Simplenote.Sync.Storage;
using Simplenote.WinUI.Models;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace Simplenote.WinUI.Services
{
    public sealed partial class SyncService(
        SimperiumOptions options,
        StorageOptions storage,
        INoteRepository repository,
        ITagRepository tagRepository,
        ICredentialService credentials,
        INavigationService navigation,
        ISettingsService settings) : ObservableObject, ISyncNotifications, INoteHistory, IDisposable
    {
        private static readonly TimeSpan _offlineDelay = TimeSpan.FromSeconds(5);

        private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
        private CancellationTokenSource? _cancellation;
        private Task _run = Task.CompletedTask;
        private SqliteGhostStore? _ghosts;
        private SqliteGhostStore? _tagGhosts;
        private SqliteGhostStore? _accountGhosts;
        private string _email = string.Empty;
        private SqliteVersionStore? _versions;
        private VersionHistory? _history;
        private BucketChannel? _notes;
        private BucketChannel? _tags;
        private bool _hasSynced;

        private DispatcherQueueTimer? _offlineTimer;

        // Unsent changes show as syncing only once they've waited a moment, so a quick save doesn't flash it
        private static readonly TimeSpan _syncingDelay = TimeSpan.FromSeconds(1);
        private DispatcherQueueTimer? _syncingTimer;
        private SimperiumClient? _client;

        // Why the last connection attempt failed; shown once the connection has been down for a moment
        private SyncProblem? _lastProblem;

        // How messages name the server: Simplenote, or a self-hosted server's address
        private string _serverName = "Simplenote";

        public event EventHandler<IReadOnlyCollection<string>>? NotesChangedRemotely;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasConnectionProblem), nameof(HasProblem), nameof(ProblemLabel), nameof(ProblemTitle),
            nameof(ProblemMessage), nameof(ProblemDetails), nameof(HasProblemDetails))]
        public partial SyncProblem? ConnectionProblem { get; private set; }

        /// <summary>Changes Simplenote refused, which stay on this PC until they're edited and sent again.</summary>
        public ObservableCollection<UnsyncedChange> UnsyncedChanges { get; } = [];

        public bool HasConnectionProblem => ConnectionProblem is not null;

        public bool HasUnsyncedChanges => UnsyncedChanges.Count > 0;

        public bool HasProblem => HasConnectionProblem || HasUnsyncedChanges;

        public string ProblemLabel => SyncMessages.Label(ConnectionProblem, UnsyncedChanges.Count);

        public string ProblemTitle => ConnectionProblem is { } problem ? SyncMessages.Title(problem, _serverName) : string.Empty;

        public string ProblemMessage => ConnectionProblem is { } problem ? SyncMessages.Message(problem, _serverName) : string.Empty;

        public string ProblemDetails => ConnectionProblem is { } problem ? SyncMessages.Details(problem) : string.Empty;

        public bool HasProblemDetails => ProblemDetails.Length > 0;

        /// <summary>Notes and tags with changes the server hasn't acknowledged yet.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(UnsentText), nameof(HasUnsentText))]
        public partial int UnsentCount { get; private set; }

        /// <summary>Whether all notes are being downloaded, as on the first sync after logging in.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SyncingLabel))]
        public partial bool IsDownloading { get; private set; }

        /// <summary>Whether to show that sync is busy: downloading, or changes waiting to be sent while connected.</summary>
        [ObservableProperty]
        public partial bool IsSyncing { get; private set; }

        /// <summary>Whether the account's email is verified; only known with Simplenote's own server.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsVerificationBannerOpen), nameof(VerificationTitle), nameof(VerificationMessage), nameof(IsVerificationPending))]
        public partial EmailVerificationState EmailVerification { get; private set; }

        // Closing the banner hides it until the next start, as in the other apps
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsVerificationBannerOpen))]
        public partial bool IsVerificationDismissed { get; set; }

        public bool IsVerificationBannerOpen
        {
            get => !IsVerificationDismissed && EmailVerification is EmailVerificationState.Unverified or EmailVerificationState.Pending;
            set => IsVerificationDismissed |= !value;
        }

        public bool IsVerificationPending => EmailVerification == EmailVerificationState.Pending;

        public string VerificationTitle => App.Localizer[IsVerificationPending
            ? LocalizationKeys.Sync.Verify.Title
            : LocalizationKeys.Sync.Verify.Review];

        public string VerificationMessage => App.Localizer.Format(
            IsVerificationPending ? LocalizationKeys.Sync.Verify.Sent : LocalizationKeys.Sync.Verify.Confirm,
            new Dictionary<string, object?> { ["email"] = _email });

        public Uri VerifyEmailUri => Simplenote.Sync.Models.EmailVerification.VerifyUri(_email);

        public string SyncingLabel => App.Localizer[IsDownloading
            ? LocalizationKeys.Sync.Downloading
            : LocalizationKeys.Sync.Syncing];

        public string UnsentText => UnsentCount == 0
            ? string.Empty
            : App.Localizer.Plural(LocalizationKeys.Sync.Unsent, UnsentCount);

        public bool HasUnsentText => UnsentCount > 0;

        public string UnsyncedIntro => App.Localizer.Format(
            LocalizationKeys.Sync.UnsyncedIntro,
            new Dictionary<string, object?> { ["server"] = _serverName });

        public void RetryNow()
        {
            _client?.RetryNow();
        }

        public void Start()
        {
            AuthSession? session = credentials.Load();
            if (_cancellation is not null || session is null)
            {
                return;
            }

            _ = SimperiumServer.TryParse(settings.ServerAddress, settings.ServerAppId, settings.ServerApiKey, out SimperiumServer server);
            string appId = server.AppIdOr(options.AppId);

            _ghosts = new SqliteGhostStore(storage.DatabasePath, "note");
            _hasSynced = _ghosts.ChangeVersion is not null;

            BucketChannel notes = new(0, "note", appId, session.AccessToken, $"windows-{Guid.NewGuid():N}", _ghosts);
            notes.ObjectsReceived += OnNotesReceived;
            notes.ObjectsRemoved += OnNotesRemoved;
            notes.Unauthorized += OnUnauthorized;
            notes.LocalChangeDropped += OnLocalChangeDropped;
            notes.ChangeRejected += (_, change) => _dispatcher.TryEnqueue(() => OnChangeRejected(change, isNote: true));
            notes.IndexCompleted += OnIndexCompleted;
            notes.StateChanged += (_, _) => _dispatcher.TryEnqueue(UpdateSyncing);

            _notes = notes;
            _versions = new SqliteVersionStore(storage.DatabasePath, "note");
            _history = new VersionHistory(_versions, notes.RequestVersionAsync);
            repository.Saved += OnNoteSaved;
            repository.Purged += OnNotesPurged;

            if (repository.LacksPublishState)
            {
                RestorePublishState(_ghosts);
            }

            foreach (Note note in repository.GetAll())
            {
                Queue(note);
            }

            foreach (string id in repository.GetPurged())
            {
                notes.QueueRemove(id);
            }

            _tagGhosts = new SqliteGhostStore(storage.DatabasePath, "tag");
            BucketChannel tags = new(1, "tag", appId, session.AccessToken, $"windows-{Guid.NewGuid():N}", _tagGhosts);
            tags.ObjectsReceived += OnTagsReceived;
            tags.ObjectsRemoved += OnTagsRemoved;
            tags.ChangeRejected += (_, change) => _dispatcher.TryEnqueue(() => OnChangeRejected(change, isNote: false));
            tags.StateChanged += (_, _) => _dispatcher.TryEnqueue(UpdateSyncing);

            _tags = tags;
            tagRepository.Saved += OnTagSaved;
            tagRepository.Deleted += OnTagDeleted;

            // Deletions made offline or before a restart go out now
            foreach (NoteTag tag in tagRepository.GetAll())
            {
                QueueTag(tag);
            }

            foreach (NoteTag tag in tagRepository.GetDeleted())
            {
                tags.QueueRemove(tag.Key);
            }

            List<BucketChannel> channels = [notes, tags];
            _email = session.Email;
            if (server.IsSimplenote)
            {
                channels.Add(StartAccount(appId, session));
            }

            _serverName = server.IsSimplenote ? "Simplenote" : server.AuthUri.Authority;
            SimperiumClient client = new(appId, () => new SimperiumConnection(options.UserAgent), server);
            client.Connected += (_, _) => _dispatcher.TryEnqueue(OnConnected);
            client.Disconnected += (_, _) => _dispatcher.TryEnqueue(StartOfflineTimer);
            client.Failed += (_, problem) => _dispatcher.TryEnqueue(() => OnFailed(problem));
            _client = client;
            StartOfflineTimer();

            _cancellation = new CancellationTokenSource();
            _run = client.RunAsync(channels, _cancellation.Token);
        }

        public async Task StopAsync()
        {
            if (_cancellation is null)
            {
                return;
            }

            repository.Saved -= OnNoteSaved;
            repository.Purged -= OnNotesPurged;
            tagRepository.Saved -= OnTagSaved;
            tagRepository.Deleted -= OnTagDeleted;
            _notes = null;
            _tags = null;

            await _cancellation.CancelAsync();
            await _run;
            _cancellation.Dispose();
            _cancellation = null;
            _ghosts?.Dispose();
            _ghosts = null;
            _tagGhosts?.Dispose();
            _tagGhosts = null;
            _accountGhosts?.Dispose();
            _accountGhosts = null;
            EmailVerification = EmailVerificationState.Unknown;
            IsVerificationDismissed = false;
            _versions?.Dispose();
            _versions = null;
            _history = null;
            _client = null;
            _offlineTimer?.Stop();
            _lastProblem = null;
            ConnectionProblem = null;
            UnsyncedChanges.Clear();
            OnUnsyncedChangesChanged();
            UpdateSyncing();
        }

        /// <summary>Signs out and shows the login page, with <paramref name="reason"/> on it if given.</summary>
        public async Task SignOutAsync(string? reason = null)
        {
            await StopAsync();

            using (SqliteGhostStore ghosts = new(storage.DatabasePath, "note"))
            {
                ghosts.Clear();
            }

            using (SqliteGhostStore tagGhosts = new(storage.DatabasePath, "tag"))
            {
                tagGhosts.Clear();
            }

            using (SqliteGhostStore accountGhosts = new(storage.DatabasePath, Simplenote.Sync.Models.EmailVerification.Bucket))
            {
                accountGhosts.Clear();
            }

            using (SqliteVersionStore versions = new(storage.DatabasePath, "note"))
            {
                versions.Clear();
            }

            credentials.Clear();
            repository.Clear();
            tagRepository.Clear();
            navigation.ShowLogin(reason);
        }

        public int? SyncedVersion(string noteId)
        {
            return _ghosts?.Find(noteId)?.Version;
        }

        public Task<HistoryPage> LoadHistoryAsync(string noteId, int before, CancellationToken cancellationToken)
        {
            // Signed out: nothing to fetch from
            return _history?.LoadAsync(noteId, before, cancellationToken)
                ?? Task.FromResult(new HistoryPage([], before, HasOlder: false, IsIncomplete: true));
        }

        public void Dispose()
        {
            _cancellation?.Cancel();
            _cancellation?.Dispose();
            _ghosts?.Dispose();
            _tagGhosts?.Dispose();
            _accountGhosts?.Dispose();
            _versions?.Dispose();
        }

        private static Note ToNote(RemoteNote remote, DateTimeOffset syncedAt)
        {
            return new Note(
                remote.Id,
                remote.Content,
                remote.CreatedAt,
                remote.ModifiedAt,
                syncedAt,
                remote.IsPinned,
                remote.IsTrashed,
                remote.IsMarkdown,
                remote.Tags,
                remote.IsPublished,
                remote.PublishUrl);
        }

        // Only read: the account bucket holds whether the email is verified. What was last received is shown until the
        // server sends something new, since resuming a sync doesn't send it again.
        private BucketChannel StartAccount(string appId, AuthSession session)
        {
            _accountGhosts = new SqliteGhostStore(storage.DatabasePath, Simplenote.Sync.Models.EmailVerification.Bucket);
            if (_accountGhosts.Find(Simplenote.Sync.Models.EmailVerification.ObjectId) is { } known)
            {
                EmailVerification = Simplenote.Sync.Models.EmailVerification.Read(JsonSerializer.SerializeToElement(known.Data, StoredJson.Default.JsonObject), _email);
            }

            BucketChannel account = new(2, Simplenote.Sync.Models.EmailVerification.Bucket, appId, session.AccessToken, $"windows-{Guid.NewGuid():N}", _accountGhosts);
            account.ObjectsReceived += (_, objects) =>
            {
                if (objects.LastOrDefault(item => item.Id == Simplenote.Sync.Models.EmailVerification.ObjectId) is { } verification)
                {
                    EmailVerificationState state = Simplenote.Sync.Models.EmailVerification.Read(verification.Data, _email);
                    _dispatcher.TryEnqueue(() => EmailVerification = state);
                }
            };
            account.IndexCompleted += (_, _) => _dispatcher.TryEnqueue(() =>
            {
                if (EmailVerification == EmailVerificationState.Unknown)
                {
                    EmailVerification = EmailVerificationState.Unverified;
                }
            });
            return account;
        }

        private void RestorePublishState(SqliteGhostStore ghosts)
        {
            List<Note> published = [];
            foreach (Note note in repository.GetAll())
            {
                if (ghosts.Find(note.Id) is { } ghost)
                {
                    RemoteNote remote = RemoteNote.FromObject(new SimperiumObject(note.Id, ghost.Version, JsonSerializer.SerializeToElement(ghost.Data, StoredJson.Default.JsonObject)));
                    if (remote.IsPublished || remote.PublishUrl.Length > 0)
                    {
                        published.Add(note with { IsPublished = remote.IsPublished, PublishUrl = remote.PublishUrl });
                    }
                }
            }

            repository.Upsert(published);
            repository.MarkPublishStateKnown();
        }

        private void OnNotesReceived(object? sender, IReadOnlyList<SimperiumObject> objects)
        {
            DateTimeOffset syncedAt = DateTimeOffset.Now;
            (Note? Previous, Note Remote, bool IsAcknowledgement)[] received = [.. objects.Select(source => (
                source.Previous is { } previous ? ToNote(RemoteNote.FromObject(source with { Data = previous }), syncedAt) : null,
                ToNote(RemoteNote.FromObject(source), syncedAt),
                source.IsAcknowledgement))];

            _dispatcher.TryEnqueue(() =>
            {
                List<Note> merged = [];
                List<string> changedRemotely = [];
                foreach ((Note? previous, Note remote, bool isAcknowledgement) in received)
                {
                    if (isAcknowledgement)
                    {
                        ForgetUnsynced(remote.Id);
                    }

                    Note? local = repository.Find(remote.Id);
                    Note result = NoteMerger.Resolve(previous, local, remote);
                    merged.Add(result);
                    if (_hasSynced && !isAcknowledgement && (local is null || !NoteMerger.SameContent(local, result)))
                    {
                        changedRemotely.Add(remote.Id);
                    }

                    if (!NoteMerger.SameContent(result, remote))
                    {
                        Queue(result);
                    }
                }

                repository.Upsert(merged);

                if (changedRemotely.Count > 0)
                {
                    NotesChangedRemotely?.Invoke(this, changedRemotely);
                }
            });
        }

        private void OnIndexCompleted(object? sender, EventArgs e)
        {
            _dispatcher.TryEnqueue(() => _hasSynced = true);
        }

        private void OnNotesRemoved(object? sender, IReadOnlyList<string> ids)
        {
            _dispatcher.TryEnqueue(() =>
            {
                repository.Remove(ids);
                foreach (string id in ids)
                {
                    ForgetUnsynced(id);
                }
            });
        }

        private void OnUnauthorized(object? sender, EventArgs e)
        {
            _dispatcher.TryEnqueue(async () => await SignOutAsync(
                App.Localizer[LocalizationKeys.Sync.SignedOut]));
        }

        private void OnChangeRejected(RejectedChange change, bool isNote)
        {
            string title = isNote
                ? (repository.Find(change.Id) is { } note ? NoteSummary.Lines(note.Content, note.IsMarkdown).FirstOrDefault() : null)
                    ?? App.Localizer[LocalizationKeys.Main.Note.Untitled]
                : App.Localizer.Format(
                    LocalizationKeys.Sync.TagTitle,
                    new Dictionary<string, object?>
                    {
                        ["tag"] = tagRepository.GetAll().FirstOrDefault(tag => tag.Key == change.Id)?.Name ?? change.Id,
                    });

            ForgetUnsynced(change.Id);
            UnsyncedChanges.Add(new UnsyncedChange(change.Id, isNote, title, SyncMessages.Rejection(change.Code, _serverName)));
            OnUnsyncedChangesChanged();
        }

        private void ForgetUnsynced(string id)
        {
            if (UnsyncedChanges.FirstOrDefault(change => change.Id == id) is { } unsynced)
            {
                _ = UnsyncedChanges.Remove(unsynced);
                OnUnsyncedChangesChanged();
            }
        }

        private void OnUnsyncedChangesChanged()
        {
            OnPropertyChanged(nameof(HasUnsyncedChanges));
            OnPropertyChanged(nameof(HasProblem));
            OnPropertyChanged(nameof(ProblemLabel));
        }

        private void OnFailed(SyncProblem problem)
        {
            _lastProblem = problem;
            if (ConnectionProblem is not null)
            {
                ConnectionProblem = problem;
            }
        }

        private void OnLocalChangeDropped(object? sender, string id)
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (repository.Find(id) is { } note)
                {
                    Queue(note);
                }
            });
        }

        private void OnNoteSaved(object? sender, Note note)
        {
            Queue(note);
        }

        private void Queue(Note note)
        {
            LocalNoteState state = new(note.Content, note.IsPinned, note.IsTrashed, note.CreatedAt, note.ModifiedAt, note.IsMarkdown, note.Tags, note.IsPublished);
            _notes?.QueueModify(note.Id, current => NoteDocument.Build(current, state));
        }

        private void OnNotesPurged(object? sender, IReadOnlyList<string> ids)
        {
            foreach (string id in ids)
            {
                _notes?.QueueRemove(id);
            }
        }

        private void OnTagsReceived(object? sender, IReadOnlyList<SimperiumObject> objects)
        {
            NoteTag[] received = [.. objects.Select(RemoteTag.FromObject).Select(tag => new NoteTag(tag.Key, tag.Name, tag.Index))];
            string[] acknowledged = [.. objects.Where(source => source.IsAcknowledgement).Select(source => source.Id)];
            _dispatcher.TryEnqueue(() =>
            {
                tagRepository.Upsert(received);
                foreach (string key in acknowledged)
                {
                    ForgetUnsynced(key);
                }
            });
        }

        private void OnTagsRemoved(object? sender, IReadOnlyList<string> keys)
        {
            _dispatcher.TryEnqueue(() =>
            {
                tagRepository.Remove(keys);
                foreach (string key in keys)
                {
                    ForgetUnsynced(key);
                }
            });
        }

        private void OnTagSaved(object? sender, NoteTag tag)
        {
            QueueTag(tag);
        }

        private void OnTagDeleted(object? sender, string key)
        {
            _tags?.QueueRemove(key);
        }

        private void QueueTag(NoteTag tag)
        {
            _tags?.QueueModify(tag.Key, current => TagDocument.Build(current, tag.Name, tag.Index));
        }

        private void StartOfflineTimer()
        {
            _offlineTimer ??= CreateOfflineTimer();
            _offlineTimer.Stop();
            _offlineTimer.Start();
        }

        private DispatcherQueueTimer CreateOfflineTimer()
        {
            DispatcherQueueTimer timer = _dispatcher.CreateTimer();
            timer.Interval = _offlineDelay;
            timer.IsRepeating = false;
            // A connection that closed without an error shows as offline
            timer.Tick += (_, _) => ConnectionProblem = _lastProblem ?? SyncProblem.Offline;
            return timer;
        }

        partial void OnConnectionProblemChanged(SyncProblem? value)
        {
            UpdateSyncing();
        }

        private void UpdateSyncing()
        {
            UnsentCount = (_notes?.UnsentCount ?? 0) + (_tags?.UnsentCount ?? 0);
            IsDownloading = (_notes?.IsDownloading ?? false) || (_tags?.IsDownloading ?? false);

            // A connection problem is shown instead, with what's waiting
            if (ConnectionProblem is not null || (UnsentCount == 0 && !IsDownloading))
            {
                _syncingTimer?.Stop();
                IsSyncing = false;
            }
            else if (IsDownloading)
            {
                IsSyncing = true;
            }
            else if (!IsSyncing && _syncingTimer is not { IsRunning: true })
            {
                _syncingTimer ??= CreateSyncingTimer();
                _syncingTimer.Start();
            }
        }

        private DispatcherQueueTimer CreateSyncingTimer()
        {
            DispatcherQueueTimer timer = _dispatcher.CreateTimer();
            timer.Interval = _syncingDelay;
            timer.IsRepeating = false;
            timer.Tick += (_, _) => IsSyncing = ConnectionProblem is null && (UnsentCount > 0 || IsDownloading);
            return timer;
        }

        private void OnConnected()
        {
            _offlineTimer?.Stop();
            _lastProblem = null;
            ConnectionProblem = null;
        }
    }
}
