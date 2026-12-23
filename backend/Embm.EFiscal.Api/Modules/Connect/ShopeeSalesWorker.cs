using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class ShopeeSalesWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ShopeeSalesWorker> logger)
    : BackgroundService
{
    internal static int IntervalMinutes(IConfiguration configuration) =>
        configuration.GetValue<bool>(ShopeeSandboxClient.Section + ":Enabled")
            ? Math.Clamp(configuration.GetValue(ShopeeSandboxClient.Section + ":AutoSyncMinutes", 5), 0, 60) : 0;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var interval = IntervalMinutes(configuration);
        if (interval == 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(interval));
        do { await RunOnce(ct); } while (await timer.WaitForNextTickAsync(ct));
    }

    internal async Task RunOnce(CancellationToken ct)
    {
        await using var bindingScope = scopes.CreateAsyncScope();
        var client = bindingScope.ServiceProvider.GetRequiredService<ShopeeSandboxClient>();
        var bindings = client.Bindings();
        var through = TenantEndpoints.ManilaDate();
        foreach (var (subscriber, company, shop) in bindings)
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EfiscalDbContext>();
            async Task<bool> Authorized(CancellationToken token) =>
                client.Bindings().Contains((subscriber, company, shop)) && await
                (from account in db.Subscribers
                 join file in db.Companies on account.Id equals file.SubscriberId
                 where account.Id == subscriber && account.DevelopmentFixture && account.Status == CommercialStatus.Active &&
                    file.Id == company
                 select file.Id).AnyAsync(token);
            try
            {
                if (!await Authorized(ct)) continue;
                var sync = scope.ServiceProvider.GetRequiredService<ShopeeSalesSync>();
                await sync.Run(subscriber, company, shop, through.AddDays(-6), through, null, Authorized, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Shopee scheduled sandbox sync failed ({ErrorType}). The shop will be retried on the next run.",
                    error.GetType().Name);
            }
        }
    }
}
