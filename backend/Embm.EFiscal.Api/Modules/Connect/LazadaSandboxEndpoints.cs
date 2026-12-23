using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record LazadaCodeInput(string? CallbackUrl);

internal static partial class ClientConnectEndpoints
{
    private const string LazadaCode = "lazada";
    private const string LazadaAuthorizationOnly = "Authorization Only";

    private static void MapLazadaSandbox(RouteGroupBuilder connectors)
    {
        var group = connectors.MapGroup("/lazada");
        group.MapGet("/authorization", LazadaStatus).AddEndpointFilter(Access(Manage));
        group.MapGet("/authorization/{seller}/start", StartLazadaAuthorization).AddEndpointFilter(Access(Manage));
        group.MapPost("/authorization/{seller}/exchange", LazadaExchange).AddEndpointFilter(Access(Manage, true)).RequireRateLimiting("connector-operation");
        group.MapPost("/authorization/{seller}/refresh", LazadaRefresh).AddEndpointFilter(Access(Manage, true)).RequireRateLimiting("connector-operation");
        group.MapPost("/authorization/{seller}/disconnect", LazadaDisconnect).AddEndpointFilter(Access(Manage, true));
    }

    private static IQueryable<ExternalConnection> LazadaLinks(ConnectionRuntime runtime, Guid subscriber, Guid company) =>
        runtime.Scoped(subscriber, company).Where(link => link.ExternalAccountId == LazadaSandboxClient.Account && link.Version.Connector.Code == LazadaCode);

    private static Task<ConnectorVersion?> LazadaVersion(ConnectionRuntime runtime, CancellationToken ct) =>
        runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(version => version.Connector.Code == LazadaCode &&
            !version.Connector.Disabled && version.Connector.Lifecycle == null, ct);

    private static async Task<IResult> LazadaStatus(Guid subscriber, Guid company, HttpContext http, ConnectionRuntime runtime,
        EfiscalDbContext db, LazadaSandboxClient client, IDataProtectionProvider protection, CancellationToken ct)
    {
        var sellers = client.Sellers(subscriber, company);
        if (!MockAccess(http) || sellers.Length == 0 || !await IntegrationRequests.Allowed(db, subscriber, company, LazadaCode, ct) ||
            await LazadaVersion(runtime, ct) is null) return TenantAccess.Missing();
        http.Response.Headers.CacheControl = "no-store";
        var links = await LazadaLinks(runtime, subscriber, company).AsNoTracking().Where(row => sellers.Contains(row.ExternalResourceId))
            .ToDictionaryAsync(row => row.ExternalResourceId, ct);
        var references = links.Values.Select(row => row.CredentialReference).ToArray();
        var credentials = await db.ConnectionCredentials.AsNoTracking().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
            references.Contains(row.Id) && row.RevokedAt == null).ToDictionaryAsync(row => row.Id, ct);
        return Results.Ok(new { sellers = sellers.Select(seller =>
        {
            var link = links.GetValueOrDefault(seller);
            var token = link is null ? null : ReadLazadaToken(protection, client, link, credentials.GetValueOrDefault(link.CredentialReference));
            return new { sellerId = seller, authorized = token?.ExpiresAt > DateTimeOffset.UtcNow, expiresAt = token?.ExpiresAt,
                canRefresh = token?.Refresh is not null && token.RefreshExpiresAt > DateTimeOffset.UtcNow,
                canDisconnect = link?.Status == LazadaAuthorizationOnly };
        }) });
    }

    private static async Task<IResult> StartLazadaAuthorization(Guid subscriber, Guid company, string seller, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, LazadaSandboxClient client, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (!MockAccess(http) || !client.Sellers(subscriber, company).Contains(seller) ||
            !await IntegrationRequests.Allowed(db, subscriber, company, LazadaCode, ct) || await LazadaVersion(runtime, ct) is null)
            return TenantAccess.Missing();
        var state = LazadaState(protection, client, subscriber, company, http.UserId(), seller).Protect("authorize", TimeSpan.FromMinutes(30));
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Redirect(client.AuthorizeUrl(state));
    }

    private static async Task<IResult> LazadaExchange(Guid subscriber, Guid company, string seller, LazadaCodeInput input, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, LazadaSandboxClient client, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (!MockAccess(http) || !client.Sellers(subscriber, company).Contains(seller) ||
            !await IntegrationRequests.Allowed(db, subscriber, company, LazadaCode, ct) ||
            await LazadaVersion(runtime, ct) is not { } version) return TenantAccess.Missing();
        if (client.ReadCallback(input.CallbackUrl?.Trim()) is not { } callback ||
            !ValidLazadaState(LazadaState(protection, client, subscriber, company, http.UserId(), seller), callback.State))
            return ApiSupport.Invalid("callbackUrl", "Open Lazada authorization for this seller again and paste the complete registered callback URL.");
        if (await db.ExternalConnections.AsNoTracking().AnyAsync(link => link.ExternalAccountId == LazadaSandboxClient.Account &&
            link.ExternalResourceId == seller && link.Status != "Disconnected" && (link.SubscriberId != subscriber || link.CompanyId != company), ct))
            return Conflict("This Lazada seller is already assigned to another company.");
        LazadaToken token;
        try { token = await client.Exchange(seller, callback.Code, ct); }
        catch (LazadaAuthorizationException error) { return ApiSupport.Problem(502, error.Message); }
        var existing = await LazadaLinks(runtime, subscriber, company).SingleOrDefaultAsync(link => link.ExternalResourceId == seller, ct);
        var link = existing ?? new ExternalConnection
        {
            SubscriberId = subscriber, CompanyId = company, ConnectorId = version.ConnectorId, ConnectorVersionId = version.Id,
            ExternalAccountId = LazadaSandboxClient.Account, ExternalResourceId = seller, ExternalResourceName = "Lazada PH seller " + seller,
            Name = "Lazada PH seller " + seller, ResourceType = "Store", MappingStatus = "Not Required", CreatedBy = http.UserId()
        };
        var credential = existing is null ? new ConnectionCredential { Id = link.CredentialReference, SubscriberId = subscriber, CompanyId = company }
            : await LazadaCredential(db, link, ct);
        if (existing is null)
        {
            db.ConnectionCredentials.Add(credential);
            db.ExternalConnections.Add(link);
        }
        else credential.Revision++;
        link.ConnectorVersionId = version.Id;
        SaveLazadaToken(protection, client, link, credential, token);
        db.Audit("Connections.LazadaSellerAuthorized", http.UserId(), subscriber, link.Id, company);
        return Results.Ok(new { expiresAt = token.ExpiresAt });
    }

    private static async Task<IResult> LazadaRefresh(Guid subscriber, Guid company, string seller, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, LazadaSandboxClient client, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (!MockAccess(http) || !client.Sellers(subscriber, company).Contains(seller) ||
            !await IntegrationRequests.Allowed(db, subscriber, company, LazadaCode, ct) || await LazadaVersion(runtime, ct) is null ||
            await LazadaLinks(runtime, subscriber, company).SingleOrDefaultAsync(row => row.ExternalResourceId == seller && row.Status == LazadaAuthorizationOnly, ct) is not { } link)
            return TenantAccess.Missing();
        var credential = await LazadaCredential(db, link, ct);
        var current = ReadLazadaToken(protection, client, link, credential);
        if (current?.Refresh is not { } refresh || current.RefreshExpiresAt is not { } expiry || expiry <= DateTimeOffset.UtcNow)
            return Conflict("The Lazada refresh authorization expired. Authorize the seller again.");
        LazadaToken token;
        try { token = await client.Refresh(seller, refresh, ct); }
        catch (LazadaAuthorizationException error) { return ApiSupport.Problem(502, error.Message); }
        if (token.Refresh == refresh && token.RefreshExpiresAt > expiry) token = token with { RefreshExpiresAt = expiry };
        credential.Revision++;
        SaveLazadaToken(protection, client, link, credential, token);
        db.Audit("Connections.LazadaSellerTokenRefreshed", http.UserId(), subscriber, link.Id, company);
        return Results.Ok(new { expiresAt = token.ExpiresAt });
    }

    private static async Task<IResult> LazadaDisconnect(Guid subscriber, Guid company, string seller, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http) || await LazadaLinks(runtime, subscriber, company).SingleOrDefaultAsync(row => row.ExternalResourceId == seller, ct) is not { } link)
            return TenantAccess.Missing();
        var credential = await LazadaCredential(db, link, ct);
        credential.ProtectedValue = "";
        credential.RevokedAt = DateTimeOffset.UtcNow;
        link.Authorization = "Revoked";
        link.Status = "Disconnected";
        db.Audit("Connections.LazadaSellerDisconnected", http.UserId(), subscriber, link.Id, company);
        return Results.NoContent();
    }

    private static Task<ConnectionCredential> LazadaCredential(EfiscalDbContext db, ExternalConnection link, CancellationToken ct) =>
        db.ConnectionCredentials.SingleAsync(row => row.SubscriberId == link.SubscriberId && row.CompanyId == link.CompanyId && row.Id == link.CredentialReference, ct);

    private static ITimeLimitedDataProtector LazadaState(IDataProtectionProvider protection, LazadaSandboxClient client,
        Guid subscriber, Guid company, Guid user, string seller) => protection.CreateProtector("EMBM.Connect.LazadaSandbox.State.v1",
            client.AppKey, subscriber.ToString(), company.ToString(), user.ToString(), seller).ToTimeLimitedDataProtector();

    private static bool ValidLazadaState(ITimeLimitedDataProtector protection, string state)
    {
        try { return protection.Unprotect(state) == "authorize"; }
        catch (Exception error) when (error is CryptographicException or FormatException) { return false; }
    }

    private static IDataProtector LazadaProtection(IDataProtectionProvider protection, LazadaSandboxClient client, ExternalConnection link) =>
        protection.CreateProtector("EMBM.Connect.LazadaSandbox.v1", client.AppKey, link.SubscriberId.ToString(), link.CompanyId.ToString(),
            link.Id.ToString(), link.ConnectorVersionId.ToString(), link.ExternalResourceId);

    private static LazadaToken? ReadLazadaToken(IDataProtectionProvider protection, LazadaSandboxClient client, ExternalConnection link, ConnectionCredential? credential)
    {
        if (credential is not { RevokedAt: null } || link.Status != LazadaAuthorizationOnly) return null;
        try { return JsonSerializer.Deserialize<LazadaToken>(LazadaProtection(protection, client, link).Unprotect(credential.ProtectedValue)); }
        catch (Exception error) when (error is CryptographicException or JsonException) { return null; }
    }

    private static void SaveLazadaToken(IDataProtectionProvider protection, LazadaSandboxClient client, ExternalConnection link,
        ConnectionCredential credential, LazadaToken token)
    {
        credential.ProtectedValue = LazadaProtection(protection, client, link).Protect(JsonSerializer.Serialize(token));
        credential.RevokedAt = null;
        link.Status = LazadaAuthorizationOnly;
        link.Authorization = "Authorized";
    }
}
