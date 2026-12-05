using Kariera.Contracts;
using Microsoft.Data.Sqlite;

namespace Kariera.Proxy;

/// <summary>
/// Credit meter persisted in SQLite. Charges are kept in micro-grosze (1e-6 grosze) so that tiny calls
/// are not rounded to zero; the public values are whole grosze. Only the licence id hash and numbers are stored.
/// </summary>
public sealed class CreditStore
{
    private const long Micro = 1_000_000;
    private readonly string _cs;
    private readonly long _included;

    public CreditStore(ProxyOptions options)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(options.DbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _cs = new SqliteConnectionStringBuilder { DataSource = options.DbPath, Pooling = false }.ToString();
        _included = options.IncludedGrosze;
        using var c = Open();
        Exec(c, "CREATE TABLE IF NOT EXISTS credits (license_id TEXT PRIMARY KEY, charged_micro INTEGER NOT NULL DEFAULT 0)");
    }

    /// <param name="included">Starting balance of this licence (signed licences carry their own); null uses the default.</param>
    public CreditsInfo Get(string licenseId, long? included = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT charged_micro FROM credits WHERE license_id = $id";
        cmd.Parameters.AddWithValue("$id", licenseId);
        return ToInfo(cmd.ExecuteScalar() is long v ? v : 0, included);
    }

    public CreditsInfo Debit(string licenseId, long micro, long? included = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO credits (license_id, charged_micro) VALUES ($id, $m)
            ON CONFLICT(license_id) DO UPDATE SET charged_micro = charged_micro + $m
            RETURNING charged_micro
            """;
        cmd.Parameters.AddWithValue("$id", licenseId);
        cmd.Parameters.AddWithValue("$m", micro);
        return ToInfo((long)cmd.ExecuteScalar()!, included);
    }

    private CreditsInfo ToInfo(long chargedMicro, long? included)
    {
        var total = included ?? _included;
        var charged = (chargedMicro + Micro - 1) / Micro;
        return new CreditsInfo(Math.Max(0, total - charged), total, charged);
    }

    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }
    private static void Exec(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
}

public static class CostModel
{
    /// <summary>Provider cost in micro-grosze, rounded up: tokens x USD per million x USD->PLN x 100 groszy.</summary>
    public static long MicroGrosze(ProxyOptions o, string model, TokenUsage u)
    {
        var p = o.PriceFor(model);
        var micro = (u.InputTokens * p.InputUsdPerMillion + u.OutputTokens * p.OutputUsdPerMillion) * o.UsdPln * 100m;
        return (long)Math.Ceiling(micro);
    }
}
