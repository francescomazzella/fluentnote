using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Storage
{
    public sealed class SqliteVersionStore : IVersionStore, IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly string _bucket;
        private readonly object _lock = new();

        public SqliteVersionStore(string databasePath, string bucket)
        {
            _bucket = bucket;
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();

            using SqliteCommand create = _connection.CreateCommand();
            create.CommandText = @"
PRAGMA busy_timeout=5000;
CREATE TABLE IF NOT EXISTS versions (
    bucket      TEXT NOT NULL,
    id          TEXT NOT NULL,
    version     INTEGER NOT NULL,
    data        TEXT NOT NULL,
    PRIMARY KEY (bucket, id, version)
);
            ";
            create.ExecuteNonQuery();
        }

        public JsonObject? Find(string id, int version)
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand("SELECT data FROM versions WHERE bucket = $bucket AND id = $id AND version = $version");
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$version", version);
                return command.ExecuteScalar() is string data ? JsonNode.Parse(data) as JsonObject : null;
            }
        }

        public void Put(string id, int version, JsonObject data)
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand("INSERT OR REPLACE INTO versions (bucket, id, version, data) VALUES ($bucket, $id, $version, $data)");
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$version", version);
                command.Parameters.AddWithValue("$data", data.ToJsonString());
                command.ExecuteNonQuery();
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                using SqliteCommand command = CreateCommand("DELETE FROM versions WHERE bucket = $bucket");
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

        private SqliteCommand CreateCommand(string sql)
        {
            SqliteCommand command = _connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$bucket", _bucket);
            return command;
        }
    }
}
