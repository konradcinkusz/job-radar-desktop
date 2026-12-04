using Microsoft.Data.Sqlite;

namespace Kariera.Storage;

/// <summary>Ordered, append-only schema migrations. Never edit an applied entry; add a new version.</summary>
internal static class Migrations
{
    internal static readonly (int Version, string Sql)[] All =
    [
        (1, """
            CREATE TABLE documents (
                collection TEXT NOT NULL,
                id TEXT NOT NULL,
                nonce BLOB NOT NULL,
                ciphertext BLOB NOT NULL,
                PRIMARY KEY (collection, id)
            ) WITHOUT ROWID;
            """),
    ];

    internal static void Apply(SqliteConnection c, DateTimeOffset now)
    {
        Exec(c, "CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL)");
        int current;
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations";
            current = Convert.ToInt32(q.ExecuteScalar());
        }
        if (current > All[^1].Version)
            throw new InvalidOperationException($"Database schema version {current} is newer than this application supports ({All[^1].Version}).");
        foreach (var (version, sql) in All.Where(m => m.Version > current))
        {
            using var tx = c.BeginTransaction();
            Exec(c, sql, tx);
            using var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO schema_migrations (version, applied_at) VALUES ($v, $t)";
            ins.Parameters.AddWithValue("$v", version);
            ins.Parameters.AddWithValue("$t", now.ToString("O"));
            ins.ExecuteNonQuery();
            tx.Commit();
        }
    }

    private static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
