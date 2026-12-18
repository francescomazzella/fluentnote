using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Storage
{
    public sealed class SqliteGhostStore : IGhostStore, IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly string _bucket;

        // Sync writes from its own thread while the app reads (a note's version, for its history). Everything that
        // touches the connection is done under it, creating and disposing statements included: SQLite's native code
        // corrupts memory when one connection is used from two threads at once.
        private readonly object _lock = new();

        public SqliteGhostStore(string databasePath, string bucket)
        {
            _bucket = bucket;
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();


            using (SqliteCommand pragmas = CreateCommand(@"
PRAGMA journal_mode=WAL;
PRAGMA busy_timeout=5000;
"))
            {
                pragmas.ExecuteNonQuery();
            }

            using SqliteCommand create = _connection.CreateCommand();
            create.CommandText = @"
CREATE TABLE IF NOT EXISTS ghosts (
    bucket      TEXT NOT NULL,
    id          TEXT NOT NULL,
    version     INTEGER NOT NULL,
    data        TEXT NOT NULL,
    PRIMARY KEY (bucket, id)
);
CREATE TABLE IF NOT EXISTS buckets (
    name        TEXT PRIMARY KEY,
    cv          TEXT
);
            ";
            create.ExecuteNonQuery();
        }

        public string? ChangeVersion
        {
            get
            {
                lock (_lock)
                {
                    using SqliteCommand command = CreateCommand("SELECT cv FROM buckets WHERE name = $bucket");
                    return command.ExecuteScalar() as string;
                }
            }
            set
            {
                lock (_lock)
                {
                    using SqliteCommand command = CreateCommand(@"
INSERT INTO buckets (name, cv) VALUES ($bucket, $cv)
ON CONFLICT(name) DO UPDATE SET cv = excluded.cv
                    ");
                    command.Parameters.AddWithValue("$cv", (object?)value ?? DBNull.Value);
                    command.ExecuteNonQuery();
                }
            }
        }

        public IReadOnlyCollection<string> Ids
        {
            get
            {
                lock (_lock)
                {
                    using SqliteCommand command = CreateCommand("SELECT id FROM ghosts WHERE bucket = $bucket");
                    using SqliteDataReader reader = command.ExecuteReader();
                    List<string> ids = [];
                    while (reader.Read())
                    {
                        ids.Add(reader.GetString(0));
                    }

                    return ids;
                }
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand(@"
DELETE FROM ghosts WHERE bucket = $bucket;
DELETE FROM buckets WHERE name = $bucket;
");
                command.ExecuteNonQuery();
            }
        }

        public Ghost? Find(string id)
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand("SELECT version, data FROM ghosts WHERE bucket = $bucket AND id = $id");
                command.Parameters.AddWithValue("$id", id);
                using SqliteDataReader reader = command.ExecuteReader();
                return reader.Read() && JsonNode.Parse(reader.GetString(1)) is JsonObject data
                    ? new Ghost(id, reader.GetInt32(0), data)
                    : null;
            }
        }

        public void Put(Ghost ghost)
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand(@"
INSERT INTO ghosts (bucket, id, version, data) VALUES ($bucket, $id, $version, $data)
ON CONFLICT(bucket, id) DO UPDATE SET version = excluded.version, data = excluded.data
                ");
                command.Parameters.AddWithValue("$id", ghost.Id);
                command.Parameters.AddWithValue("$version", ghost.Version);
                command.Parameters.AddWithValue("$data", ghost.Data.ToJsonString());
                command.ExecuteNonQuery();
            }
        }

        public void Remove(string id)
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand("DELETE FROM ghosts WHERE bucket = $bucket AND id = $id");
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _connection.Dispose();
            }
        }
        private SqliteCommand CreateCommand(string commandText)
        {
            SqliteCommand command = _connection.CreateCommand();
            command.CommandText = commandText;
            command.Parameters.AddWithValue("$bucket", _bucket);
            return command;
        }
    }
}
