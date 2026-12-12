using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class CompanyDatabaseBinding
{
    public Guid SubscriberId { get; init; }
    public Guid CompanyId { get; init; }
    public Guid OperationId { get; init; }
    public required string DatabaseName { get; init; }
    public required string RequestHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class CompanyStorageUnavailable : Exception;

internal sealed class CompanyDatabases(IConfiguration configuration, ILogger<CompanyDatabases> logger)
{
    internal bool Required => configuration.GetValue("CompanyStorage:Required", true);

    internal static void Configure(ModelBuilder model)
    {
        var bindings = model.Entity<CompanyDatabaseBinding>().ToTable("CompanyDatabaseBindings");
        bindings.HasKey(x => new { x.SubscriberId, x.CompanyId });
        bindings.HasIndex(x => new { x.SubscriberId, x.OperationId }).IsUnique();
        bindings.HasIndex(x => x.DatabaseName).IsUnique();
        bindings.Property(x => x.DatabaseName).HasMaxLength(53);
        bindings.Property(x => x.RequestHash).HasMaxLength(64);
        bindings.HasOne<Company>().WithOne().HasForeignKey<CompanyDatabaseBinding>(x => new { x.SubscriberId, x.CompanyId })
            .HasPrincipalKey<Company>(x => new { x.SubscriberId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }

    internal static string RequestHash(CreateCompanyRequest input) => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));

    internal static CompanyDatabaseBinding Bind(Guid subscriber, Guid operation, string requestHash)
    {
        Span<byte> key = stackalloc byte[32];
        subscriber.TryWriteBytes(key[..16]);
        operation.TryWriteBytes(key[16..]);
        var digest = SHA256.HashData(key);
        var name = "ef_company_" + Convert.ToHexString(digest)[..40].ToLowerInvariant();
        return new() { SubscriberId = subscriber, CompanyId = new Guid(digest.AsSpan(0, 16)), OperationId = operation,
            DatabaseName = name, RequestHash = requestHash, CreatedAt = DateTimeOffset.UtcNow };
    }

    internal async Task Provision(CompanyDatabaseBinding binding, CancellationToken ct)
    {
        try
        {
            var maintenance = Settings("CompanyProvisioning");
            var runtime = Settings("CompanyStorage");
            if (maintenance.Host != runtime.Host || maintenance.Port != runtime.Port ||
                string.IsNullOrWhiteSpace(runtime.Username) || string.IsNullOrWhiteSpace(maintenance.Username) ||
                runtime.Username == maintenance.Username || string.IsNullOrWhiteSpace(maintenance.Database) ||
                string.Equals(maintenance.Database, binding.DatabaseName, StringComparison.Ordinal))
                throw new CompanyStorageUnavailable();
            var database = Identifier(binding.DatabaseName);
            var role = Identifier(runtime.Username);
            await using (var admin = new NpgsqlConnection(maintenance.ConnectionString))
            {
                await admin.OpenAsync(ct);
                try { await Execute(admin, $"CREATE DATABASE {database} TEMPLATE template0 ALLOW_CONNECTIONS false", ct); }
                catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.DuplicateDatabase) { }
                await using var ownership = new NpgsqlCommand(
                    "SELECT datdba = (SELECT oid FROM pg_roles WHERE rolname = current_user) FROM pg_database WHERE datname = $1", admin);
                ownership.Parameters.AddWithValue(binding.DatabaseName);
                if (await ownership.ExecuteScalarAsync(ct) is not true) throw new CompanyStorageUnavailable();
                await Execute(admin, $"REVOKE ALL ON DATABASE {database} FROM PUBLIC", ct);
                await Execute(admin, $"GRANT CONNECT ON DATABASE {database} TO {role}", ct);
                await Execute(admin, $"ALTER DATABASE {database} ALLOW_CONNECTIONS true", ct);
            }

            maintenance.Database = binding.DatabaseName;
            await using (var db = new NpgsqlConnection(maintenance.ConnectionString))
            {
                await db.OpenAsync(ct);
                await using var tx = await db.BeginTransactionAsync(ct);
                await Execute(db, """
                    CREATE SCHEMA IF NOT EXISTS efiscal_company;
                    CREATE TABLE IF NOT EXISTS efiscal_company.workspace (
                        singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
                        subscriber_id uuid NOT NULL,
                        operation_id uuid NOT NULL,
                        company_id uuid NOT NULL UNIQUE
                    );
                    CREATE TABLE IF NOT EXISTS efiscal_company.registration_evidence (
                        id uuid PRIMARY KEY,
                        company_id uuid NOT NULL REFERENCES efiscal_company.workspace(company_id),
                        name varchar(120) NOT NULL,
                        content bytea NOT NULL CHECK (octet_length(content) BETWEEN 6 AND 2097152),
                        uploaded_at timestamptz NOT NULL,
                        uploaded_by uuid NOT NULL
                    );
                    """, ct);
                await using var record = new NpgsqlCommand("""
                    INSERT INTO efiscal_company.workspace (subscriber_id, operation_id, company_id)
                    VALUES ($1, $2, $3) ON CONFLICT (singleton) DO NOTHING
                    """, db);
                record.Parameters.AddWithValue(binding.SubscriberId);
                record.Parameters.AddWithValue(binding.OperationId);
                record.Parameters.AddWithValue(binding.CompanyId);
                await record.ExecuteNonQueryAsync(ct);
                await Verify(db, binding, ct);
                await Execute(db, $"GRANT USAGE ON SCHEMA efiscal_company TO {role}", ct);
                await Execute(db, $"GRANT SELECT ON efiscal_company.workspace TO {role}", ct);
                await Execute(db, $"GRANT SELECT, INSERT ON efiscal_company.registration_evidence TO {role}", ct);
                await tx.CommitAsync(ct);
            }
            await using var verified = await Open(binding, ct);
        }
        catch (Exception error) when (error is NpgsqlException or ArgumentException or TimeoutException)
        {
            logger.LogWarning("Company database provisioning did not complete for operation {Operation}.", binding.OperationId);
            throw new CompanyStorageUnavailable();
        }
    }

    internal async Task<NpgsqlConnection> Open(CompanyDatabaseBinding binding, CancellationToken ct)
    {
        var settings = Settings("CompanyStorage");
        settings.Database = binding.DatabaseName;
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var privileges = new NpgsqlCommand("""
                SELECT NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                FROM pg_roles WHERE rolname = current_user
                """, connection);
            if (await privileges.ExecuteScalarAsync(ct) is not true) throw new CompanyStorageUnavailable();
            await Verify(connection, binding, ct);
            return connection;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or CompanyStorageUnavailable)
        {
            await connection.DisposeAsync();
            throw new CompanyStorageUnavailable();
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private NpgsqlConnectionStringBuilder Settings(string name)
    {
        var raw = configuration.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(raw)) throw new CompanyStorageUnavailable();
        try
        {
            return new NpgsqlConnectionStringBuilder(raw) { SearchPath = "pg_catalog", Pooling = false, Timeout = 5, CommandTimeout = 10 };
        }
        catch (ArgumentException) { throw new CompanyStorageUnavailable(); }
    }

    private static async Task Verify(NpgsqlConnection connection, CompanyDatabaseBinding binding, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM efiscal_company.workspace
                WHERE subscriber_id = $1 AND operation_id = $2 AND company_id = $3)
            """, connection);
        command.Parameters.AddWithValue(binding.SubscriberId);
        command.Parameters.AddWithValue(binding.OperationId);
        command.Parameters.AddWithValue(binding.CompanyId);
        if (await command.ExecuteScalarAsync(ct) is not true) throw new CompanyStorageUnavailable();
    }

    private static string Identifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
