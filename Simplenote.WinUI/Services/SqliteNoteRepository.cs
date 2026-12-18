using Microsoft.Data.Sqlite;
using Simplenote.Core.Models;
using System.Text.Json;

namespace Simplenote.WinUI.Services
{
    public sealed class SqliteNoteRepository : INoteRepository, IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly Dictionary<string, Note> _notes = [];
        private readonly HashSet<string> _purged = [];

        public SqliteNoteRepository(StorageOptions options)
        {
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = options.DatabasePath }.ToString());
            _connection.Open();
            using (SqliteCommand pragmas = CreateCommand(@"
PRAGMA journal_mode=WAL;
PRAGMA busy_timeout=5000;
"))
            {
                pragmas.ExecuteNonQuery();
            }

            using (SqliteCommand create = CreateCommand(@"
CREATE TABLE IF NOT EXISTS notes (
    id          TEXT PRIMARY KEY,
    content     TEXT NOT NULL,
    created_at  INTEGER NOT NULL,
    modified_at INTEGER NOT NULL,
    synced_at   INTEGER,
    pinned      INTEGER NOT NULL,
    deleted     INTEGER NOT NULL,
    markdown    INTEGER NOT NULL DEFAULT 0,
    tags        TEXT NOT NULL DEFAULT '[]',
    published   INTEGER NOT NULL DEFAULT 0,
    publish_url TEXT NOT NULL DEFAULT ''
);
CREATE TABLE IF NOT EXISTS removed_notes (
    id          TEXT PRIMARY KEY
);
CREATE TABLE IF NOT EXISTS remote_changes (
    id          TEXT PRIMARY KEY
);
"))
            {
                create.ExecuteNonQuery();
            }

            AddPublishColumns();

            using (SqliteCommand removed = CreateCommand("SELECT id FROM removed_notes"))
            using (SqliteDataReader removedReader = removed.ExecuteReader())
            {
                while (removedReader.Read())
                {
                    _purged.Add(removedReader.GetString(0));
                }
            }

            using SqliteCommand select = CreateCommand("SELECT id, content, created_at, modified_at, synced_at, pinned, deleted, markdown, tags, published, publish_url FROM notes");
            using SqliteDataReader reader = select.ExecuteReader();
            while (reader.Read())
            {
                string id = reader.GetString(0);
                string content = reader.GetString(1);
                DateTimeOffset createdAt = FromUnixMilliseconds(reader.GetInt64(2));
                DateTimeOffset modifiedAt = FromUnixMilliseconds(reader.GetInt64(3));
                DateTimeOffset? syncedAt = reader.IsDBNull(4) ? null : FromUnixMilliseconds(reader.GetInt64(4));
                bool pinned = reader.GetBoolean(5);
                bool deleted = reader.GetBoolean(6);
                bool markdown = reader.GetBoolean(7);
                IReadOnlyList<string> tags = JsonSerializer.Deserialize(reader.GetString(8), StoredJson.Default.IReadOnlyListString) ?? [];
                Note note = new(id, content, createdAt, modifiedAt, syncedAt, pinned, deleted, markdown, tags, reader.GetBoolean(9), reader.GetString(10));
                _notes[id] = note;
            }

        }

        public bool LacksPublishState { get; private set; }

        public event EventHandler? Changed;
        public event EventHandler<Note>? Saved;
        public event EventHandler<IReadOnlyList<string>>? Purged;

        public void Clear()
        {
            _notes.Clear();
            _purged.Clear();
            using SqliteCommand command = CreateCommand("DELETE FROM notes; DELETE FROM removed_notes; DELETE FROM remote_changes;");
            command.ExecuteNonQuery();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public Note Create()
        {
            Note note = new(
                Id: Guid.NewGuid().ToString("N"),
                Content: string.Empty,
                CreatedAt: DateTimeOffset.Now,
                ModifiedAt: DateTimeOffset.Now);
            Save(note);
            return note;
        }

        public IReadOnlyList<Note> GetAll()
        {
            return [.. _notes.Values];
        }

        public void Remove(IReadOnlyList<string> ids)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (string id in ids)
            {
                _notes.Remove(id);
                _purged.Remove(id);
                using SqliteCommand command = CreateCommand("DELETE FROM notes WHERE id = $id; DELETE FROM removed_notes WHERE id = $id;", transaction);
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Purge(IReadOnlyList<string> ids)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (string id in ids)
            {
                _notes.Remove(id);
                _purged.Add(id);
                using SqliteCommand command = CreateCommand("DELETE FROM notes WHERE id = $id; INSERT OR IGNORE INTO removed_notes (id) VALUES ($id);", transaction);
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            Purged?.Invoke(this, ids);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public IReadOnlyList<string> GetPurged()
        {
            return [.. _purged];
        }

        public void Save(Note note)
        {
            _notes[note.Id] = note;
            Write(note, transaction: null);
            Saved?.Invoke(this, note);
        }

        public void SaveAll(IReadOnlyList<Note> notes)
        {
            using (SqliteTransaction transaction = _connection.BeginTransaction())
            {
                foreach (Note note in notes)
                {
                    _notes[note.Id] = note;
                    Write(note, transaction);
                }
                transaction.Commit();
            }

            foreach (Note note in notes)
            {
                Saved?.Invoke(this, note);
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Upsert(IReadOnlyList<Note> notes)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (Note note in notes.Where(note => !_purged.Contains(note.Id)))
            {
                _notes[note.Id] = note;
                Write(note, transaction);
            }
            transaction.Commit();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public Note? Find(string id)
        {
            return _notes.GetValueOrDefault(id);
        }

        public void Dispose()
        {
            _connection.Dispose();
        }

        public IReadOnlyList<string> GetRemotelyChanged()
        {
            List<string> ids = [];
            using SqliteCommand select = CreateCommand("SELECT id FROM remote_changes");
            using SqliteDataReader reader = select.ExecuteReader();
            while (reader.Read())
            {
                ids.Add(reader.GetString(0));
            }

            return ids;
        }

        public void SetRemotelyChanged(string id, bool changed)
        {
            using SqliteCommand command = CreateCommand(changed
                ? "INSERT OR IGNORE INTO remote_changes (id) VALUES ($id)"
                : "DELETE FROM remote_changes WHERE id = $id");
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }

        public void MarkPublishStateKnown()
        {
            LacksPublishState = false;
        }

        // Databases made before publishing was supported get the columns here, and every note reads as unpublished
        // until LacksPublishState is cleared.
        private void AddPublishColumns()
        {
            using (SqliteCommand columns = CreateCommand("SELECT COUNT(*) FROM pragma_table_info('notes') WHERE name = 'published'"))
            {
                if (Convert.ToInt64(columns.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
                {
                    return;
                }
            }

            using SqliteCommand alter = CreateCommand(@"
ALTER TABLE notes ADD COLUMN published INTEGER NOT NULL DEFAULT 0;
ALTER TABLE notes ADD COLUMN publish_url TEXT NOT NULL DEFAULT '';
");
            alter.ExecuteNonQuery();
            LacksPublishState = true;
        }

        private static DateTimeOffset FromUnixMilliseconds(long milliseconds)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime();
        }

        private void Write(Note note, SqliteTransaction? transaction)
        {
            using SqliteCommand command = CreateCommand(@"
INSERT INTO notes (id, content, created_at, modified_at, synced_at, pinned, deleted, markdown, tags)
VALUES ($id, $content, $created_at, $modified_at, $synced_at, $pinned, $deleted, $markdown, $tags)
ON CONFLICT(id) DO UPDATE SET
    content = excluded.content,
    created_at = excluded.created_at,
    modified_at = excluded.modified_at,
    synced_at = excluded.synced_at,
    pinned = excluded.pinned,
    deleted = excluded.deleted,
    markdown = excluded.markdown,
    tags = excluded.tags,
    published = excluded.published,
    publish_url = excluded.publish_url;
", transaction);
            command.Parameters.AddWithValue("$id", note.Id);
            command.Parameters.AddWithValue("$content", note.Content);
            command.Parameters.AddWithValue("$created_at", note.CreatedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$modified_at", note.ModifiedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$synced_at", (object?)note.SyncedAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
            command.Parameters.AddWithValue("$pinned", note.IsPinned);
            command.Parameters.AddWithValue("$deleted", note.IsTrashed);
            command.Parameters.AddWithValue("$markdown", note.IsMarkdown);
            command.Parameters.AddWithValue("$tags", JsonSerializer.Serialize(note.Tags, StoredJson.Default.IReadOnlyListString));
            command.Parameters.AddWithValue("$published", note.IsPublished);
            command.Parameters.AddWithValue("$publish_url", note.PublishUrl);
            command.ExecuteNonQuery();
        }

        private SqliteCommand CreateCommand(string commandText, SqliteTransaction? transaction = null)
        {
            SqliteCommand command = _connection.CreateCommand();
            command.CommandText = commandText;
            command.Transaction = transaction;
            return command;
        }
    }
}
