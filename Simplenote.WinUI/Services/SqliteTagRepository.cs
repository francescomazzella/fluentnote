using Microsoft.Data.Sqlite;
using Simplenote.Core.Models;

namespace Simplenote.WinUI.Services
{
    public sealed class SqliteTagRepository : ITagRepository, IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly Dictionary<string, NoteTag> _tags = [];

        public SqliteTagRepository(StorageOptions options)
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
CREATE TABLE IF NOT EXISTS tags (
    key         TEXT PRIMARY KEY,
    name        TEXT NOT NULL,
    sort_index  INTEGER,
    deleted     INTEGER NOT NULL DEFAULT 0
);
"))
            {
                create.ExecuteNonQuery();
            }

            using SqliteCommand select = CreateCommand("SELECT key, name, sort_index, deleted FROM tags");
            using SqliteDataReader reader = select.ExecuteReader();
            while (reader.Read())
            {
                NoteTag tag = new(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    reader.GetBoolean(3));
                _tags[tag.Key] = tag;
            }
        }

        public event EventHandler? Changed;
        public event EventHandler<NoteTag>? Saved;
        public event EventHandler<string>? Deleted;

        public IReadOnlyList<NoteTag> GetAll()
        {
            return [.. _tags.Values.Where(tag => !tag.IsDeleted)];
        }

        public IReadOnlyList<NoteTag> GetDeleted()
        {
            return [.. _tags.Values.Where(tag => tag.IsDeleted)];
        }

        public NoteTag? Find(string key)
        {
            return _tags.TryGetValue(key, out NoteTag? tag) && !tag.IsDeleted ? tag : null;
        }

        public void Save(NoteTag tag)
        {
            tag = tag with { IsDeleted = false };
            _tags[tag.Key] = tag;
            Write(tag, transaction: null);
            Saved?.Invoke(this, tag);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void SaveAll(IReadOnlyList<NoteTag> tags)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (NoteTag tag in tags)
            {
                _tags[tag.Key] = tag with { IsDeleted = false };
                Write(_tags[tag.Key], transaction);
            }

            transaction.Commit();
            foreach (NoteTag tag in tags)
            {
                Saved?.Invoke(this, _tags[tag.Key]);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Delete(string key)
        {
            if (!_tags.TryGetValue(key, out NoteTag? tag) || tag.IsDeleted)
            {
                return;
            }

            tag = tag with { IsDeleted = true };
            _tags[key] = tag;
            Write(tag, transaction: null);
            Deleted?.Invoke(this, key);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Upsert(IReadOnlyList<NoteTag> tags)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (NoteTag tag in tags)
            {
                if (_tags.TryGetValue(tag.Key, out NoteTag? existing) && existing.IsDeleted)
                {
                    continue;
                }

                _tags[tag.Key] = tag;
                Write(tag, transaction);
            }

            transaction.Commit();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Remove(IReadOnlyList<string> keys)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            foreach (string key in keys)
            {
                _tags.Remove(key);
                using SqliteCommand command = CreateCommand("DELETE FROM tags WHERE key = $key", transaction);
                command.Parameters.AddWithValue("$key", key);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Clear()
        {
            _tags.Clear();
            using SqliteCommand command = CreateCommand("DELETE FROM tags");
            command.ExecuteNonQuery();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _connection.Dispose();
        }

        private void Write(NoteTag tag, SqliteTransaction? transaction)
        {
            using SqliteCommand command = CreateCommand(@"
INSERT INTO tags (key, name, sort_index, deleted)
VALUES ($key, $name, $sort_index, $deleted)
ON CONFLICT(key) DO UPDATE SET
    name = excluded.name,
    sort_index = excluded.sort_index,
    deleted = excluded.deleted;
", transaction);
            command.Parameters.AddWithValue("$key", tag.Key);
            command.Parameters.AddWithValue("$name", tag.Name);
            command.Parameters.AddWithValue("$sort_index", (object?)tag.Index ?? DBNull.Value);
            command.Parameters.AddWithValue("$deleted", tag.IsDeleted);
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
