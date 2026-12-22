using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class TikTokSalesWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<TikTokSalesWorker> logger)
    : BackgroundService
{
    internal static int IntervalMinutes(IConfiguration configuration) =>
        configuration.GetValue<bool>("TikTokSandbox:Enabled")
            ? Math.Clamp(configuration.GetValue("TikTokSandbox:AutoSyncMinutes", 5), 0, 60) : 0;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var minutes = IntervalMinutes(configuration);
        if (minutes == 0) return;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        do
        {
            await RunOnce(ct);
        } while (await timer.WaitForNextTickAsync(ct));
    }

    internal async Task RunOnce(CancellationToken ct)
    {
        await using var bindingScope = scopes.CreateAsyncScope();
        var bindings = bindingScope.ServiceProvider.GetRequiredService<TikTokSandboxClient>().Bindings();
        var through = TenantEndpoints.ManilaDate();
        foreach (var (subscriber, company, shop) in bindings)
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EfiscalDbContext>();
            var sync = scope.ServiceProvider.GetRequiredService<TikTokSalesSync>();

            Task<bool> Authorized(CancellationToken token) =>
                (from account in db.Subscribers
                 join file in db.Companies on account.Id equals file.SubscriberId
                 where account.Id == subscriber && account.DevelopmentFixture && account.Status == CommercialStatus.Active &&
                     file.Id == company
                 select file.Id).AnyAsync(token);

            try
            {
                if (!await Authorized(ct)) continue;
                var result = await sync.Run(subscriber, company, shop, through.AddDays(-6), through, null, Authorized, ct);
                if (result is not null)
                    logger.LogInformation("TikTok scheduled sandbox sync finished with {Imported} new, {Updated} updated and {Current} current orders.",
                        result.Imported, result.Updated, result.AlreadyPresent);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("TikTok scheduled sandbox sync failed ({ErrorType}). The shop will be retried on the next run.",
                    error.GetType().Name);
            }
        }
    }
}
