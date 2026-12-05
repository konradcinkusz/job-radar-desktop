using Microsoft.Data.Sqlite;

namespace Kariera.Orders;

/// <summary>SQLite persistence (a volume at <c>/data</c>, single machine). One short connection per operation; paying an order and issuing its licence are one transaction.</summary>
public sealed class OrderStore
{
    private readonly string _cs;

    public OrderStore(OrdersOptions options)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(options.DbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _cs = new SqliteConnectionStringBuilder { DataSource = options.DbPath, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, """
            CREATE TABLE IF NOT EXISTS orders (
              id TEXT PRIMARY KEY, email_hash TEXT NOT NULL, email_masked TEXT NOT NULL, product TEXT NOT NULL,
              net INTEGER NOT NULL, vat INTEGER NOT NULL, gross INTEGER NOT NULL, vat_rate INTEGER NOT NULL,
              status TEXT NOT NULL, created_at TEXT NOT NULL, paid_at TEXT, provider_ref TEXT, license_id TEXT);
            CREATE INDEX IF NOT EXISTS orders_email_hash ON orders(email_hash);
            CREATE TABLE IF NOT EXISTS licenses (
              license_id TEXT PRIMARY KEY, order_id TEXT NOT NULL UNIQUE, issued_at TEXT NOT NULL, expires_at TEXT NOT NULL,
              included INTEGER NOT NULL, plan TEXT NOT NULL);
            """);
    }

    public void Insert(OrderRecord o)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO orders (id, email_hash, email_masked, product, net, vat, gross, vat_rate, status, created_at, paid_at, provider_ref, license_id)
            VALUES ($id, $h, $m, $p, $n, $v, $g, $r, $s, $c, NULL, NULL, NULL)
            """;
        cmd.Parameters.AddWithValue("$id", o.Id);
        cmd.Parameters.AddWithValue("$h", o.EmailHash);
        cmd.Parameters.AddWithValue("$m", o.EmailMasked);
        cmd.Parameters.AddWithValue("$p", o.Product);
        cmd.Parameters.AddWithValue("$n", o.NetGrosze);
        cmd.Parameters.AddWithValue("$v", o.VatGrosze);
        cmd.Parameters.AddWithValue("$g", o.GrossGrosze);
        cmd.Parameters.AddWithValue("$r", o.VatRatePercent);
        cmd.Parameters.AddWithValue("$s", o.Status);
        cmd.Parameters.AddWithValue("$c", Iso(o.CreatedAt));
        cmd.ExecuteNonQuery();
    }

    public void SetProviderRef(string orderId, string providerRef)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE orders SET provider_ref = $r WHERE id = $id";
        cmd.Parameters.AddWithValue("$r", providerRef);
        cmd.Parameters.AddWithValue("$id", orderId);
        cmd.ExecuteNonQuery();
    }

    public OrderRecord? Get(string id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    /// <summary>Paid orders (newest first) for an e-mail hash.</summary>
    public IReadOnlyList<OrderRecord> PaidByEmailHash(string hash)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE email_hash = $h AND status = 'paid' ORDER BY paid_at DESC";
        cmd.Parameters.AddWithValue("$h", hash);
        using var r = cmd.ExecuteReader();
        var list = new List<OrderRecord>();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public LicenseRecord? GetLicense(string licenseId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT license_id, order_id, issued_at, expires_at, included, plan FROM licenses WHERE license_id = $id";
        cmd.Parameters.AddWithValue("$id", licenseId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new LicenseRecord(r.GetString(0), r.GetString(1), DateTimeOffset.Parse(r.GetString(2)), DateTimeOffset.Parse(r.GetString(3)), r.GetInt64(4), r.GetString(5)) : null;
    }

    /// <summary>
    /// Marks a pending (or failed) order paid and stores its licence in one transaction. Returns false and changes nothing when the order is already paid
    /// or unknown, so a repeated webhook cannot issue a second licence.
    /// </summary>
    public bool MarkPaid(string orderId, DateTimeOffset paidAt, LicenseRecord license)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var up = c.CreateCommand())
        {
            up.Transaction = tx;
            up.CommandText = "UPDATE orders SET status = 'paid', paid_at = $t, license_id = $l WHERE id = $id AND status IN ('pending', 'failed')";
            up.Parameters.AddWithValue("$t", Iso(paidAt));
            up.Parameters.AddWithValue("$l", license.LicenseId);
            up.Parameters.AddWithValue("$id", orderId);
            if (up.ExecuteNonQuery() != 1) return false;
        }
        using (var ins = c.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO licenses (license_id, order_id, issued_at, expires_at, included, plan) VALUES ($l, $o, $i, $e, $c, $p)";
            ins.Parameters.AddWithValue("$l", license.LicenseId);
            ins.Parameters.AddWithValue("$o", orderId);
            ins.Parameters.AddWithValue("$i", Iso(license.IssuedAt));
            ins.Parameters.AddWithValue("$e", Iso(license.ExpiresAt));
            ins.Parameters.AddWithValue("$c", license.IncludedGrosze);
            ins.Parameters.AddWithValue("$p", license.Plan);
            ins.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    /// <summary>Pending to failed only: a failure notice never undoes a payment.</summary>
    public bool MarkFailed(string orderId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE orders SET status = 'failed' WHERE id = $id AND status = 'pending'";
        cmd.Parameters.AddWithValue("$id", orderId);
        return cmd.ExecuteNonQuery() == 1;
    }

    private const string Select = "SELECT id, email_hash, email_masked, product, net, vat, gross, vat_rate, status, created_at, paid_at, provider_ref, license_id FROM orders";

    private static OrderRecord Read(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetInt64(5), r.GetInt64(6),
        r.GetInt32(7), r.GetString(8), DateTimeOffset.Parse(r.GetString(9)), r.IsDBNull(10) ? null : DateTimeOffset.Parse(r.GetString(10)),
        r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12));

    private static string Iso(DateTimeOffset t) => t.ToUniversalTime().ToString("O");
    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }
    private static void Exec(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
}
