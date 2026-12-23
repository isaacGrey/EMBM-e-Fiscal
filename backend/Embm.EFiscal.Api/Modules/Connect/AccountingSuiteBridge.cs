using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Reconciliation;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static class AccountingSuiteBridge
{
    private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(2);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup(BridgeProtocol.Route + "/{id:guid}").WithTags("AccountingSuite Bridge")
            .AllowAnonymous()
            .RequireRateLimiting("connector-operation").WithMetadata(new RequestSizeLimitAttribute(48_000))
            .AddEndpointFilter((context, next) =>
            {
                var http = context.HttpContext;
                http.Response.Headers.CacheControl = "no-store";
                if (!http.Request.IsHttps &&
                    !(http.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote)
                      && http.Connection.LocalIpAddress is { } local && IPAddress.IsLoopback(local)))
                    return ValueTask.FromResult<object?>(TenantAccess.Missing());
                if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Efiscal")))
                    return ValueTask.FromResult<object?>(ApiSupport.Problem(503, "Account database is unavailable"));
                return next(context);
            });
        api.MapPost("/challenge", Challenge);
        api.MapPost("/enroll", (Guid id, BridgeProof input, EfiscalDbContext db, ConnectionRuntime runtime,
            IDataProtectionProvider protection, ReconciliationEngine reconciliation, CancellationToken ct) =>
            Accept(id, input, db, runtime, protection, reconciliation, BridgeProtocol.Enroll, ct));
        api.MapPost("/heartbeat", (Guid id, BridgeProof input, EfiscalDbContext db, ConnectionRuntime runtime,
            IDataProtectionProvider protection, ReconciliationEngine reconciliation, CancellationToken ct) =>
            Accept(id, input, db, runtime, protection, reconciliation, BridgeProtocol.Heartbeat, ct));
        foreach (var (route, operation) in new[] { ("claim", BridgeProtocol.Claim), ("permit", BridgeProtocol.Permit), ("result", BridgeProtocol.Result) })
            api.MapPost("/" + route, (Guid id, BridgeProof input, EfiscalDbContext db, ConnectionRuntime runtime,
                IDataProtectionProvider protection, ReconciliationEngine reconciliation, CancellationToken ct) =>
                Accept(id, input, db, runtime, protection, reconciliation, operation, ct));
    }

    public static bool Installed(DesktopAgentRegistration row) => row.InstalledAdapters.EnumerateArray()
        .Any(x => SpecImport.Str(x, "code") == AccountingSuiteRegistration.Code);

    public static bool Fresh(DesktopAgentRegistration row) => row.LastHeartbeatAt >= DateTimeOffset.UtcNow - Freshness;

    public static SuiteReferenceObservation? References(DesktopAgentRegistration row) =>
        row.ObservedInvoiceReferences?.Deserialize<SuiteReferenceObservation>(BridgeProtocol.Json);

    public static string Status(DesktopAgentRegistration row)
    {
        if (row.RevokedAt is not null) return "Revoked";
        if (row.EnrolledPublicKey is null) return "Pending Agent Approval";
        if (row.LastHeartbeatAt is null) return "Awaiting Heartbeat";
        if (!Fresh(row)) return "Agent Offline";
        if (row.BoundAt is null) return row.ObservedResourceId is null ? "Awaiting Resource" : "Awaiting Binding";
        if (row.ObservedResourceId is null) return "Resource Unavailable";
        return row.BoundResourceId == row.ObservedResourceId && row.BoundSchema == row.ObservedSchema
            ? "Bound Read Only" : "Resource Changed";
    }

    private static async Task<IResult> Challenge(Guid id, EfiscalDbContext db, ConnectionRuntime runtime,
        IDataProtectionProvider protection, CancellationToken ct)
    {
        var row = await db.DesktopAgentRegistrations.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == id && x.RevokedAt == null && x.EnrolledPublicKey == null, ct);
        if (row is null || !Installed(row) || !await Allowed(row, db, runtime, ct)) return TenantAccess.Missing();
        return Results.Ok(new { challenge = Protector(protection, id).Protect(id.ToString("N"), Freshness) });
    }

    private static async Task<IResult> Accept(Guid id, BridgeProof input, EfiscalDbContext db, ConnectionRuntime runtime,
        IDataProtectionProvider protection, ReconciliationEngine reconciliation, string operation, CancellationToken ct)
    {
        var enroll = operation == BridgeProtocol.Enroll;
        var heartbeat = operation == BridgeProtocol.Heartbeat;
        if (input.Payload is not { Length: > 0 and <= 44000 } || input.Signature is not { Length: 88 })
            return Results.Unauthorized();
        try
        {
            var data = Convert.FromBase64String(input.Payload);
            var message = JsonSerializer.Deserialize<BridgeMessage>(data, BridgeProtocol.Json);
            var now = DateTimeOffset.UtcNow;
            var timestamp = now.ToUnixTimeSeconds();
            if (message is null || message.RegistrationId != id || message.Sequence < 1 ||
                message.AgentVersion != BridgeProtocol.AgentVersion || message.AdapterVersion != BridgeProtocol.AdapterVersion ||
                message.Timestamp < timestamp - (long)Freshness.TotalSeconds || message.Timestamp > timestamp + 30 ||
                message.Operation != operation ||
                (!enroll && (message.Challenge is not null || message.PublicKey is not null)) ||
                (!heartbeat && (message.Resource is not null || message.InvoiceReferences is not null)) ||
                (message.CreditPostingVerified && (!heartbeat || message.InvoiceReferences is null)) ||
                ((operation is BridgeProtocol.Permit or BridgeProtocol.Result) != (message.Action is not null)) ||
                (message.InvoiceReferences is not null && (message.Resource is null || !message.InvoiceReferences.Complete)) ||
                (message.Resource is { } resource && (resource.ResourceId == Guid.Empty ||
                    resource.Schema is not { Length: 64 } || !resource.Schema.All(char.IsAsciiHexDigit))))
                return Results.Unauthorized();

            var registration = await db.DesktopAgentRegistrations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.RevokedAt == null, ct);
            if (registration is null || !Installed(registration) || registration.AgentVersion != message.AgentVersion ||
                !registration.InstalledAdapters.EnumerateArray().Any(x => SpecImport.Str(x, "code") == AccountingSuiteRegistration.Code &&
                    SpecImport.Str(x, "version") == message.AdapterVersion))
                return Results.Unauthorized();

            var key = registration.EnrolledPublicKey;
            if (enroll)
            {
                if (key is not null || message.PublicKey is not { Length: <= 200 } ||
                    message.Challenge is not { Length: > 0 and <= 512 } ||
                    Protector(protection, id).Unprotect(message.Challenge) != id.ToString("N"))
                    return Results.Unauthorized();
                key = Convert.FromBase64String(message.PublicKey);
                if (BridgeProtocol.Fingerprint(key) != registration.PublicKeyFingerprint) return Results.Unauthorized();
            }
            if (key is null) return Results.Unauthorized();
            using var signer = ECDsa.Create();
            signer.ImportSubjectPublicKeyInfo(key, out var read);
            if (read != key.Length || signer.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7" ||
                !signer.VerifyData(data, Convert.FromBase64String(input.Signature), HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return Results.Unauthorized();

            await using var tx = await db.LockSubscriberAsync(registration.SubscriberId, ct);
            var row = await db.DesktopAgentRegistrations.SingleOrDefaultAsync(x => x.Id == id && x.RevokedAt == null, ct);
            if (row is null || enroll != (row.EnrolledPublicKey is null) ||
                message.Sequence <= row.LastSequence || !await Allowed(row, db, runtime, ct))
                return Results.Unauthorized();
            row.LastSequence = message.Sequence;
            IResult result;
            if (enroll)
            {
                row.EnrolledPublicKey = key;
                db.Audit("Connections.BridgeEnrolled", subscriber: row.SubscriberId, target: row.Id, company: row.CompanyId);
            }
            else if (heartbeat)
            {
                row.LastHeartbeatAt = now;
                row.ObservedResourceId = message.Resource?.ResourceId;
                row.ObservedSchema = message.Resource?.Schema.ToUpperInvariant();
                row.ObservedInvoiceReferences = message.InvoiceReferences is { } references
                    ? JsonSerializer.SerializeToElement(new SuiteReferenceObservation(references, message.CreditPostingVerified), BridgeProtocol.Json) : null;
            }
            if (enroll || heartbeat) result = Results.Ok(new { status = Status(row), row.LastHeartbeatAt });
            else if (Status(row) != "Bound Read Only") result = ApiSupport.Problem(409, "The bridge resource is unavailable");
            else result = await AccountingSuiteJobs.Run(db, row, message, reconciliation, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            return Results.Unauthorized();
        }
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection, Guid registration) =>
        protection.CreateProtector("EMBM.Connect.AccountingSuite.Enrollment.v1", registration.ToString("N")).ToTimeLimitedDataProtector();

    private static async Task<bool> Allowed(DesktopAgentRegistration row, EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        var subscriber = await db.Subscribers.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == row.SubscriberId && x.DevelopmentFixture && x.Status == CommercialStatus.Active, ct);
        return subscriber is not null && await runtime.AccountingSuiteAllowed(subscriber, row.CompanyId, await runtime.Plan(row.SubscriberId, ct), ct);
    }
}
