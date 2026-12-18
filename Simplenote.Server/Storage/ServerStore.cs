using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Simplenote.Server.Storage
{
    /// <summary>One user's bucket in one app: the unit that is synced and versioned together.</summary>
    public sealed record BucketKey(string AppId, string User, string Bucket);

    public sealed record StoredObject(string Id, int Version, JsonObject Data);

    /// <summary>A change as it was sent to clients, without its change version (that's its sequence number).</summary>
    public sealed record StoredChange(long Sequence, JsonObject Change);

    /// <summary>
    /// Accounts, sign-in tokens and synced objects in SQLite. Every version of every object is kept, and every
    /// change is logged, so clients can catch up from any change version they saw.
    /// </summary>
    public sealed class ServerStore
    {
        private readonly string _connectionString;

        public ServerStore(string databasePath)
        {
            _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = true }.ToString();

            using SqliteConnection connection = Open();
            using SqliteCommand create = connection.CreateCommand();
            create.CommandText = @"
PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS users (
    email       TEXT PRIMARY KEY,
    password    TEXT NOT NULL,
    created     TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS tokens (
    hash        TEXT PRIMARY KEY,
    email       TEXT NOT NULL REFERENCES users(email) ON DELETE CASCADE,
    created     TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS objects (
    app         TEXT NOT NULL,
    user        TEXT NOT NULL,
    bucket      TEXT NOT NULL,
    id          TEXT NOT NULL,
    version     INTEGER NOT NULL,
    data        TEXT NOT NULL,
    PRIMARY KEY (app, user, bucket, id)
);
CREATE TABLE IF NOT EXISTS versions (
    app         TEXT NOT NULL,
    user        TEXT NOT NULL,
    bucket      TEXT NOT NULL,
    id          TEXT NOT NULL,
    version     INTEGER NOT NULL,
    data        TEXT NOT NULL,
    PRIMARY KEY (app, user, bucket, id, version)
);
CREATE TABLE IF NOT EXISTS changes (
    seq         INTEGER PRIMARY KEY AUTOINCREMENT,
    app         TEXT NOT NULL,
    user        TEXT NOT NULL,
    bucket      TEXT NOT NULL,
    ccid        TEXT NOT NULL,
    change      TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS changes_bucket ON changes (app, user, bucket, seq);
CREATE INDEX IF NOT EXISTS changes_ccid ON changes (app, user, bucket, ccid);
";
            create.ExecuteNonQuery();
        }

        public bool AddUser(string email, string passwordHash)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, "INSERT OR IGNORE INTO users (email, password, created) VALUES ($email, $password, $created)",
                ("$email", email), ("$password", passwordHash), ("$created", Now()));
            return command.ExecuteNonQuery() > 0;
        }

        /// <summary>Changes the password and signs out every device, so a leaked password stops working everywhere.</summary>
        public bool SetPassword(string email, string passwordHash)
        {
            using SqliteConnection connection = Open();
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand update = Command(connection, "UPDATE users SET password = $password WHERE email = $email", ("$email", email), ("$password", passwordHash));
            if (update.ExecuteNonQuery() == 0)
            {
                return false;
            }

            using SqliteCommand revoke = Command(connection, "DELETE FROM tokens WHERE email = $email", ("$email", email));
            revoke.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }

        /// <summary>Removes the account, its tokens and everything it synced.</summary>
        public bool RemoveUser(string email)
        {
            using SqliteConnection connection = Open();
            using SqliteTransaction transaction = connection.BeginTransaction();
            int removed = 0;
            foreach (string table in new[] { "tokens", "objects", "versions", "changes", "users" })
            {
                string column = table is "tokens" or "users" ? "email" : "user";
                using SqliteCommand command = Command(connection, $"DELETE FROM {table} WHERE {column} = $email", ("$email", email));
                removed = command.ExecuteNonQuery();
            }

            transaction.Commit();
            return removed > 0;
        }

        public IReadOnlyList<string> ListUsers()
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, "SELECT email FROM users ORDER BY email");
            using SqliteDataReader reader = command.ExecuteReader();
            List<string> users = [];
            while (reader.Read())
            {
                users.Add(reader.GetString(0));
            }

            return users;
        }

        public string? FindPasswordHash(string email)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, "SELECT password FROM users WHERE email = $email", ("$email", email));
            return command.ExecuteScalar() as string;
        }

        /// <summary>A new sign-in token for <paramref name="email"/>. Only its hash is stored.</summary>
        public string CreateToken(string email)
        {
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, "INSERT INTO tokens (hash, email, created) VALUES ($hash, $email, $created)",
                ("$hash", HashToken(token)), ("$email", email), ("$created", Now()));
            command.ExecuteNonQuery();
            return token;
        }

        public string? FindTokenUser(string token)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, "SELECT email FROM tokens WHERE hash = $hash", ("$hash", HashToken(token)));
            return command.ExecuteScalar() as string;
        }

        public StoredObject? FindObject(BucketKey key, string id)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key, "SELECT id, version, data FROM objects WHERE " + BucketFilter + " AND id = $id", ("$id", id));
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read() ? ReadObject(reader) : null;
        }

        /// <summary>Objects in id order after <paramref name="afterId"/>, for the index pages.</summary>
        public IReadOnlyList<StoredObject> ListObjects(BucketKey key, string? afterId, int limit)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key,
                "SELECT id, version, data FROM objects WHERE " + BucketFilter + " AND id > $after ORDER BY id LIMIT $limit",
                ("$after", afterId ?? string.Empty), ("$limit", limit));
            using SqliteDataReader reader = command.ExecuteReader();
            List<StoredObject> objects = [];
            while (reader.Read())
            {
                objects.Add(ReadObject(reader));
            }

            return objects;
        }

        public JsonObject? FindVersion(BucketKey key, string id, int version)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key,
                "SELECT data FROM versions WHERE " + BucketFilter + " AND id = $id AND version = $version", ("$id", id), ("$version", version));
            return command.ExecuteScalar() is string data ? JsonNode.Parse(data) as JsonObject : null;
        }

        /// <summary>The latest change's sequence number in the bucket, 0 if nothing changed yet.</summary>
        public long CurrentChangeVersion(BucketKey key)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key, "SELECT COALESCE(MAX(seq), 0) FROM changes WHERE " + BucketFilter);
            return (long)command.ExecuteScalar()!;
        }

        public bool HasChange(BucketKey key, string ccid)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key, "SELECT 1 FROM changes WHERE " + BucketFilter + " AND ccid = $ccid", ("$ccid", ccid));
            return command.ExecuteScalar() is not null;
        }

        /// <summary>
        /// Stores the object's new version (null data removes it) and logs the change; returns its sequence number,
        /// which is the bucket's new change version.
        /// </summary>
        public long SaveChange(BucketKey key, string id, int version, JsonObject? data, string ccid, JsonObject change)
        {
            using SqliteConnection connection = Open();
            using SqliteTransaction transaction = connection.BeginTransaction();

            if (data is null)
            {
                using SqliteCommand remove = BucketCommand(connection, key, "DELETE FROM objects WHERE " + BucketFilter + " AND id = $id", ("$id", id));
                remove.ExecuteNonQuery();
            }
            else
            {
                string json = data.ToJsonString();
                using SqliteCommand put = BucketCommand(connection, key, @"
INSERT INTO objects (app, user, bucket, id, version, data) VALUES ($app, $user, $bucket, $id, $version, $data)
ON CONFLICT (app, user, bucket, id) DO UPDATE SET version = excluded.version, data = excluded.data",
                    ("$id", id), ("$version", version), ("$data", json));
                put.ExecuteNonQuery();

                using SqliteCommand history = BucketCommand(connection, key,
                    "INSERT OR REPLACE INTO versions (app, user, bucket, id, version, data) VALUES ($app, $user, $bucket, $id, $version, $data)",
                    ("$id", id), ("$version", version), ("$data", json));
                history.ExecuteNonQuery();
            }

            using SqliteCommand log = BucketCommand(connection, key,
                "INSERT INTO changes (app, user, bucket, ccid, change) VALUES ($app, $user, $bucket, $ccid, $change); SELECT last_insert_rowid();",
                ("$ccid", ccid), ("$change", change.ToJsonString()));
            long sequence = (long)log.ExecuteScalar()!;

            transaction.Commit();
            return sequence;
        }

        public IReadOnlyList<StoredChange> ChangesSince(BucketKey key, long changeVersion)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = BucketCommand(connection, key,
                "SELECT seq, change FROM changes WHERE " + BucketFilter + " AND seq > $since ORDER BY seq", ("$since", changeVersion));
            using SqliteDataReader reader = command.ExecuteReader();
            List<StoredChange> changes = [];
            while (reader.Read())
            {
                changes.Add(new StoredChange(reader.GetInt64(0), (JsonObject)JsonNode.Parse(reader.GetString(1))!));
            }

            return changes;
        }

        private const string BucketFilter = "app = $app AND user = $user AND bucket = $bucket";

        private static string HashToken(string token)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        }

        private static string Now()
        {
            return DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        }

        private static StoredObject ReadObject(SqliteDataReader reader)
        {
            return new StoredObject(reader.GetString(0), reader.GetInt32(1), (JsonObject)JsonNode.Parse(reader.GetString(2))!);
        }

        private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
        {
            SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            foreach ((string name, object value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return command;
        }

        private static SqliteCommand BucketCommand(SqliteConnection connection, BucketKey key, string sql, params (string Name, object Value)[] parameters)
        {
            return Command(connection, sql, [("$app", key.AppId), ("$user", key.User), ("$bucket", key.Bucket), .. parameters]);
        }

        private SqliteConnection Open()
        {
            SqliteConnection connection = new(_connectionString);
            connection.Open();
            using SqliteCommand pragmas = Command(connection, "PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;");
            pragmas.ExecuteNonQuery();
            return connection;
        }
    }
}
