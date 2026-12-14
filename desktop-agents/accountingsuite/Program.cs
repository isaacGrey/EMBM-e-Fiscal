using System.Net;
using System.Security.Cryptography;
using Embm.EFiscal.AccountingSuite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

try
{
    if (args.Length < 2 || !OperatingSystem.IsWindows())
        throw new BridgeError("Use key, configure, enroll, set-invoice-control, once or run with an absolute local state directory.");
    using var state = new BridgeState(args[1]);
    if (args is ["key", _])
    {
        Console.WriteLine(BridgeProtocol.Fingerprint(state.Key.ExportSubjectPublicKeyInfo()));
        return 0;
    }
    if (args is ["configure", _, var server, var registration, var root, var anchor, ..] && args.Length <= 7)
    {
        if (!Guid.TryParse(registration, out var registrationId) || registrationId == Guid.Empty ||
            !Guid.TryParse(anchor, out var anchorId) || anchorId == Guid.Empty)
            throw new BridgeError("Supply the registration ID and synthetic Sales Invoice reference key.");
        var api = BridgeState.Address(server, provider: false);
        var provider = BridgeState.Address(root, provider: true);
        Guid? creditAnchor = null;
        if (args.Length == 7)
        {
            if (!Guid.TryParse(args[6], out var key) || key == Guid.Empty)
                throw new BridgeError("Supply a valid posted synthetic Credit Memo reference key.");
            creditAnchor = key;
        }
        if (state.Configured) throw new BridgeError("Use a new state directory and registration to replace the resource.");
        Console.Write("Provider username: ");
        var username = Console.ReadLine();
        Console.Write("Provider password: ");
        using var password = new System.Security.SecureString();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && password.Length > 0) password.RemoveAt(password.Length - 1);
            if (!char.IsControl(key.KeyChar)) password.AppendChar(key.KeyChar);
        }
        Console.WriteLine();
        if (string.IsNullOrWhiteSpace(username) || username.Contains(':') || password.Length == 0)
            throw new BridgeError("Supply an approved provider account.");
        state.Configure(new(api, registrationId, provider, Guid.NewGuid(), anchorId, username,
            new NetworkCredential("", password).Password, creditAnchor));
        Console.WriteLine("Protected local settings saved.");
        return 0;
    }
    if (args is ["set-invoice-control", _, var anchorKey])
    {
        if (!Guid.TryParse(anchorKey, out var control) || control == Guid.Empty)
            throw new BridgeError("Supply a valid posted synthetic Sales Invoice reference key.");
        state.SetInvoiceControl(control);
        Console.WriteLine("Protected control invoice updated.");
        return 0;
    }
    using var agent = new ReadOnlyBridge(state);
    if (args is ["enroll", _])
        await agent.Enroll(CancellationToken.None);
    else if (args is ["once", _])
        await agent.Heartbeat(CancellationToken.None);
    else if (args is ["run", _])
    {
        var host = Host.CreateApplicationBuilder([]);
        host.Services.AddWindowsService(options => options.ServiceName = "EMBM eFiscal AccountingSuite Bridge");
        host.Services.AddSingleton(agent);
        host.Services.AddHostedService<BridgeWorker>();
        using var app = host.Build();
        await app.RunAsync();
    }
    else
        throw new BridgeError("Unknown bridge command.");
    return 0;
}
catch (BridgeError error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Bridge stopped ({error.GetType().Name}).");
    return 1;
}

internal sealed class BridgeWorker(ReadOnlyBridge bridge, ILogger<BridgeWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try { await bridge.Heartbeat(stoppingToken); }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("AccountingSuite heartbeat failed ({Category}).",
                    error is BridgeError ? error.Message : error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal sealed class BridgeError(string message) : Exception(message);
