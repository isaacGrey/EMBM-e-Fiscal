using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed record RegistrationEvidenceSummary(Guid Id, string Name, DateTimeOffset UploadedAt);

internal sealed class CompanyRegistrationEvidence(EfiscalDbContext db, CompanyDatabases storage)
{
    private Task<CompanyDatabaseBinding?> Binding(Guid subscriber, Guid company, CancellationToken ct) =>
        db.Set<CompanyDatabaseBinding>().AsNoTracking().SingleOrDefaultAsync(
            x => x.SubscriberId == subscriber && x.CompanyId == company, ct);

    internal async Task<RegistrationEvidenceSummary[]> List(Guid subscriber, Guid company, CancellationToken ct)
    {
        var binding = await Binding(subscriber, company, ct);
        if (binding is null)
            return await db.RegistrationEvidence.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
                .OrderByDescending(x => x.UploadedAt).ThenBy(x => x.Id)
                .Select(x => new RegistrationEvidenceSummary(x.Id, x.Name, x.UploadedAt)).ToArrayAsync(ct);

        try
        {
            await using var connection = await storage.Open(binding, ct);
            await using var command = new NpgsqlCommand("""
                SELECT id, name, uploaded_at FROM efiscal_company.registration_evidence
                WHERE company_id = $1 ORDER BY uploaded_at DESC, id
                """, connection);
            command.Parameters.AddWithValue(company);
            await using var reader = await command.ExecuteReaderAsync(ct);
            var rows = new List<RegistrationEvidenceSummary>();
            while (await reader.ReadAsync(ct))
                rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
            return rows.ToArray();
        }
        catch (NpgsqlException) { throw new CompanyStorageUnavailable(); }
    }

    // The caller holds the subscriber lock for upload validation and concurrency with other uploads.
    internal async Task<bool> Save(RegistrationEvidence evidence, Guid actor, CancellationToken ct)
    {
        var binding = await Binding(evidence.SubscriberId, evidence.CompanyId, ct);
        if (binding is null)
        {
            if (await db.RegistrationEvidence.CountAsync(x => x.SubscriberId == evidence.SubscriberId && x.CompanyId == evidence.CompanyId, ct) >= 10)
                return false;
            db.Add(evidence);
            db.Audit("RegistrationEvidenceAttached", actor, evidence.SubscriberId, evidence.Id, evidence.CompanyId);
            await db.SaveChangesAsync(ct);
            return true;
        }

        try
        {
            await using var connection = await storage.Open(binding, ct);
            await using var command = new NpgsqlCommand("""
                INSERT INTO efiscal_company.registration_evidence (id, company_id, name, content, uploaded_at, uploaded_by)
                SELECT $1, $2, $3, $4, $5, $6
                WHERE (SELECT count(*) FROM efiscal_company.registration_evidence WHERE company_id = $2) < 10
                """, connection);
            command.Parameters.AddWithValue(evidence.Id);
            command.Parameters.AddWithValue(evidence.CompanyId);
            command.Parameters.AddWithValue(evidence.Name);
            command.Parameters.AddWithValue(evidence.Content);
            command.Parameters.AddWithValue(evidence.UploadedAt);
            command.Parameters.AddWithValue(actor);
            return await command.ExecuteNonQueryAsync(ct) == 1;
        }
        catch (NpgsqlException) { throw new CompanyStorageUnavailable(); }
    }
}
