using Embm.EFiscal.Api.Modules.CompanyConfiguration;

namespace Embm.EFiscal.Api.Modules.Identity;

internal sealed class DevelopmentMailPolicy(IWebHostEnvironment environment, IConfiguration configuration)
{
    internal bool Available => environment.IsDevelopment() &&
        !string.IsNullOrWhiteSpace(configuration["Identity:DevelopmentMailbox"]);

    internal bool AllowsRealAddresses => Available && configuration.GetValue<bool>("Identity:AllowRealTrialEmails");

    internal bool AcceptsAddress(string? email) => environment.IsDevelopment() && TemplateRules.Mailbox(email) &&
        (AllowsRealAddresses || email!.EndsWith(".test", StringComparison.OrdinalIgnoreCase));

    internal Uri? PublicOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
        (uri.IsLoopback && uri.Scheme is "http" or "https" || AllowsRealAddresses && uri.Scheme == Uri.UriSchemeHttps)
            ? uri : null;
}
