using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Connect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Embm.EFiscal.Api.Modules.Identity;

internal static class VendorMfa
{
    private static IDataProtector Protector(IServiceProvider services, Guid userId) =>
        services.GetRequiredService<IDataProtectionProvider>().CreateProtector("VendorMfa.v1", userId.ToString("N"));

    internal static long? Verify(IServiceProvider services, UserIdentity identity, string? code, DateTimeOffset now)
    {
        if (identity.VendorMfaSecret is null || !ValidCode(code)) return null;
        try
        {
            var secret = Protector(services, identity.UserId).Unprotect(identity.VendorMfaSecret);
            return Match(Convert.FromBase64String(secret), code, now, identity.VendorMfaLastStep);
        }
        catch (CryptographicException) { return null; }
    }

    private static bool ValidCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    internal static long? Match(byte[] secret, string? code, DateTimeOffset now, long? lastStep)
    {
        if (!ValidCode(code)) return null;
        var supplied = Encoding.ASCII.GetBytes(code!);
        var current = now.ToUnixTimeSeconds() / 30;
        foreach (var step in new[] { current, current - 1 })
        {
            if (lastStep.HasValue && step <= lastStep.Value) continue;
            if (CryptographicOperations.FixedTimeEquals(supplied, Encoding.ASCII.GetBytes(Code(secret, step)))) return step;
        }
        return null;
    }

    internal static string Code(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var digest = HMACSHA1.HashData(secret, counter);
        var offset = digest[^1] & 15;
        var number = BinaryPrimitives.ReadUInt32BigEndian(digest.AsSpan(offset, 4)) & 0x7fffffff;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    internal static async Task EnrollAsync(WebApplication app, string[] args)
    {
        var connection = new NpgsqlConnectionStringBuilder(app.Configuration.GetConnectionString("Efiscal"));
        var localSocket = connection.Host?.StartsWith('/') == true;
        if (!app.Environment.IsProduction() || !app.Configuration.GetValue<bool>("Identity:EnableProductionVendorMfa") ||
            !localSocket && connection.Host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException("Enrollment requires the local production database and enabled vendor MFA.");
        if (Console.IsInputRedirected || Console.IsOutputRedirected || args.Length != 2 || !ApiSupport.Email(args[1]))
            throw new InvalidOperationException("Run from a private interactive server terminal with the administrator's email.");
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<EfiscalDbContext>();
        var email = args[1].Trim();
        var normalized = ApiSupport.NormalizeEmail(email);
        var existing = await db.UserIdentities.AsNoTracking().Include(x => x.User)
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalized);
        var hasher = services.GetRequiredService<IPasswordHasher<User>>();
        if (existing is not null)
        {
            if (!CanReenroll(existing))
                throw new InvalidOperationException("This account is already registered. An operator must reset its authenticator before re-enrollment.");
            var currentPassword = ReadHidden("Current eFiscal administrator password: ");
            if (hasher.VerifyHashedPassword(existing.User, existing.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
                throw new InvalidOperationException("The administrator password is incorrect.");

            var (replacement, replacementStep) = ReadAuthenticator();
            await ReenrollAsync(db, services, existing.UserId, existing.SecurityStamp, replacement, replacementStep);
            Console.WriteLine("Platform administrator re-enrolled. Use the next authenticator code to sign in.");
            return;
        }

        var password = ReadHidden("New administrator password: ");
        if (!IdentitySecurity.ValidPassword(password) || password != ReadHidden("Confirm password: "))
            throw new InvalidOperationException("Use a matching password of 12 to 128 characters.");
        var (secret, step) = ReadAuthenticator();

        var user = IdentitySecurity.CreateUser(hasher,
            email, "Platform Administrator", "", password, verified: true);
        user.Kind = IdentityKind.Vendor;
        user.Identity.VendorMfaSecret = Protector(services, user.Id).Protect(Convert.ToBase64String(secret));
        user.Identity.VendorMfaLastStep = step;
        db.Users.Add(user);
        string[] permissions = [Tenants.TenantEndpoints.OnboardClients, Tenants.OfficialEmail.Manage,
            Billing.VendorBillingEndpoints.Manage, MasterData.FiscalDefaults.Manage];
        db.VendorConnectorGrants.AddRange(permissions.Select(permission => new VendorConnectorGrant { UserId = user.Id, Permission = permission }));
        db.Audit("PlatformAdministratorEnrolled", user.Id);
        await db.SaveChangesAsync();
        Console.WriteLine("Platform administrator enrolled. Use the next authenticator code to sign in.");
    }

    internal static async Task ReenrollAsync(EfiscalDbContext db, IServiceProvider services, Guid userId,
        Guid expectedStamp, byte[] secret, long step)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var identity = await IdentitySecurity.LockAsync(db, userId, CancellationToken.None);
        if (identity is null || identity.SecurityStamp != expectedStamp || !CanReenroll(identity))
            throw new InvalidOperationException("The account changed during enrollment. Run the command again.");
        identity.VendorMfaSecret = Protector(services, userId).Protect(Convert.ToBase64String(secret));
        identity.VendorMfaLastStep = step;
        identity.SecurityStamp = Guid.NewGuid();
        identity.FailedAttempts = 0;
        identity.LockedUntil = null;
        db.Audit("PlatformAdministratorMfaReenrolled", userId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private static bool CanReenroll(UserIdentity identity) => identity.VendorMfaSecret is null &&
        identity.User is { Kind: IdentityKind.Vendor, Status: IdentityStatus.Verified, DevelopmentFixture: false };

    private static (byte[] Secret, long Step) ReadAuthenticator()
    {
        var secret = RandomNumberGenerator.GetBytes(20);
        Console.WriteLine("Add a time-based account in your authenticator and enter this setup key:");
        Console.WriteLine(Base32(secret));
        var step = Match(secret, ReadHidden("Authenticator code: "), DateTimeOffset.UtcNow, null);
        return step.HasValue ? (secret, step.Value) :
            throw new InvalidOperationException("The code was invalid or expired. Run enrollment again.");
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        var text = new StringBuilder();
        for (var key = Console.ReadKey(intercept: true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(intercept: true))
        {
            if (key.Key == ConsoleKey.Backspace && text.Length > 0) text.Length--;
            else if (!char.IsControl(key.KeyChar) && text.Length < 129) text.Append(key.KeyChar);
        }
        Console.WriteLine();
        return text.ToString();
    }

    private static string Base32(byte[] secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var value in secret)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                output.Append(alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0) output.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return output.ToString();
    }
}
