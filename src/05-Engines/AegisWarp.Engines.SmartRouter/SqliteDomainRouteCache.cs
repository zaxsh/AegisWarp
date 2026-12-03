using System.Globalization;
using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;
using Microsoft.Data.Sqlite;

namespace AegisWarp.Engines.SmartRouter;

public sealed class SqliteDomainRouteCache : IDomainRouteCache, IDisposable
{
    private readonly string _connectionString;
    private readonly bool _keepAliveMemoryConnection;
    private readonly SqliteConnection? _memoryConnection;
    private readonly object _sync = new();
    private bool _schemaInitialized;

    public SqliteDomainRouteCache(string? databasePath = null)
    {
        if (string.Equals(databasePath, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            _connectionString = "Data Source=:memory:";
            _keepAliveMemoryConnection = true;
            _memoryConnection = new SqliteConnection(_connectionString);
            _memoryConnection.Open();
        }
        else
        {
            string resolvedPath = string.IsNullOrWhiteSpace(databasePath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "AegisWarp",
                    "domain_routes.db")
                : databasePath;

            string? dir = Path.GetDirectoryName(resolvedPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _connectionString = $"Data Source={resolvedPath}";
        }

        EnsureSchema();
    }

    public Task<DomainRoutingDecision?> GetAsync(string domain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string normalized = NormalizeDomain(domain);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.FromResult<DomainRoutingDecision?>(null);
        }

        lock (_sync)
        {
            using ConnectionLease lease = AcquireConnection();
            using SqliteCommand cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                SELECT domain, engine, reason, is_user_override, updated_utc, expires_utc
                FROM domain_routes
                WHERE domain = $domain;
                """;
            cmd.Parameters.AddWithValue("$domain", normalized);

            using SqliteDataReader reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return Task.FromResult<DomainRoutingDecision?>(null);
            }

            var engine = (RoutingEngineKind)reader.GetInt32(1);
            string reason = reader.GetString(2);
            bool isUserOverride = reader.GetInt32(3) != 0;
            DateTime updatedUtc = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            DateTime? expiresUtc = reader.IsDBNull(5)
                ? null
                : DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

            if (!isUserOverride && expiresUtc.HasValue && expiresUtc.Value <= DateTime.UtcNow)
            {
                reader.Close();
                DeleteDomainInternal(lease.Connection, normalized);
                return Task.FromResult<DomainRoutingDecision?>(null);
            }

            return Task.FromResult<DomainRoutingDecision?>(
                new DomainRoutingDecision(normalized, engine, reason, isUserOverride, updatedUtc, expiresUtc));
        }
    }

    public Task UpsertAsync(DomainRoutingDecision decision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ct.ThrowIfCancellationRequested();

        string normalized = NormalizeDomain(decision.Domain);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.CompletedTask;
        }

        lock (_sync)
        {
            using ConnectionLease lease = AcquireConnection();
            using SqliteCommand cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO domain_routes (domain, engine, reason, is_user_override, updated_utc, expires_utc, hit_count)
                VALUES ($domain, $engine, $reason, $override, $updated, $expires, 1)
                ON CONFLICT(domain) DO UPDATE SET
                    engine = excluded.engine,
                    reason = excluded.reason,
                    is_user_override = excluded.is_user_override,
                    updated_utc = excluded.updated_utc,
                    expires_utc = excluded.expires_utc,
                    hit_count = domain_routes.hit_count + 1;
                """;
            cmd.Parameters.AddWithValue("$domain", normalized);
            cmd.Parameters.AddWithValue("$engine", (int)decision.Engine);
            cmd.Parameters.AddWithValue("$reason", decision.Reason);
            cmd.Parameters.AddWithValue("$override", decision.IsUserOverride ? 1 : 0);
            cmd.Parameters.AddWithValue("$updated", decision.UtcTimestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$expires", decision.ExpiresAtUtc.HasValue
                ? decision.ExpiresAtUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        return Task.CompletedTask;
    }

    public async Task SetUserOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default)
    {
        string normalized = NormalizeDomain(domain);
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        if (routeOverride == DomainRouteOverride.Auto)
        {
            lock (_sync)
            {
                using ConnectionLease lease = AcquireConnection();
                DeleteDomainInternal(lease.Connection, normalized);
            }

            return;
        }

        RoutingEngineKind engine = routeOverride switch
        {
            DomainRouteOverride.Direct => RoutingEngineKind.Direct,
            DomainRouteOverride.DpiBypass => RoutingEngineKind.DpiBypass,
            DomainRouteOverride.AnycastTunnel => RoutingEngineKind.AnycastTunnel,
            _ => RoutingEngineKind.Direct,
        };

        await UpsertAsync(new DomainRoutingDecision(
            normalized,
            engine,
            $"User override ({routeOverride})",
            IsUserOverride: true,
            DateTime.UtcNow,
            ExpiresAtUtc: null), ct);
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            using ConnectionLease lease = AcquireConnection();
            using SqliteCommand cmd = lease.Connection.CreateCommand();
            cmd.CommandText = "DELETE FROM domain_routes;";
            cmd.ExecuteNonQuery();
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<DomainRoutingDecision> GetRecentDecisions(int limit = 100)
    {
        lock (_sync)
        {
            using ConnectionLease lease = AcquireConnection();
            using SqliteCommand cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                SELECT domain, engine, reason, is_user_override, updated_utc, expires_utc
                FROM domain_routes
                ORDER BY updated_utc DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", limit);

            var list = new List<DomainRoutingDecision>();
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new DomainRoutingDecision(
                    reader.GetString(0),
                    (RoutingEngineKind)reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetInt32(3) != 0,
                    DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    reader.IsDBNull(5) ? null : DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
            }

            return list;
        }
    }

    private void EnsureSchema()
    {
        if (_schemaInitialized)
        {
            return;
        }

        lock (_sync)
        {
            using ConnectionLease lease = AcquireConnection();
            using SqliteCommand cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS domain_routes (
                    domain TEXT PRIMARY KEY,
                    engine INTEGER NOT NULL,
                    reason TEXT NOT NULL,
                    is_user_override INTEGER NOT NULL,
                    updated_utc TEXT NOT NULL,
                    expires_utc TEXT NULL,
                    hit_count INTEGER NOT NULL DEFAULT 1
                );
                """;
            cmd.ExecuteNonQuery();
            _schemaInitialized = true;
        }
    }

    private static void DeleteDomainInternal(SqliteConnection conn, string normalized)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM domain_routes WHERE domain = $domain;";
        cmd.Parameters.AddWithValue("$domain", normalized);
        cmd.ExecuteNonQuery();
    }

    private static string NormalizeDomain(string domain) =>
        string.IsNullOrWhiteSpace(domain) ? string.Empty : domain.Trim().TrimEnd('.').ToLowerInvariant();

    private ConnectionLease AcquireConnection()
    {
        if (_keepAliveMemoryConnection && _memoryConnection is not null)
        {
            return new ConnectionLease(_memoryConnection, disposeOnExit: false);
        }

        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return new ConnectionLease(conn, disposeOnExit: true);
    }

    public void Dispose()
    {
        _memoryConnection?.Dispose();
    }

    private readonly struct ConnectionLease(SqliteConnection connection, bool disposeOnExit) : IDisposable
    {
        public SqliteConnection Connection { get; } = connection;

        public void Dispose()
        {
            if (disposeOnExit)
            {
                Connection.Dispose();
            }
        }
    }
}
