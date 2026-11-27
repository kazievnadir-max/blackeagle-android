using System.Net;
using System.Net.Sockets;
using BlackEagle.Client.Core;

namespace BlackEagle.Android;

internal sealed class AndroidServerProbe : IServerProbe
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Network, long Time, long Ping)> Cache = new();

    /// <summary>Получает идентификатор текущей сети для повторного использования свежего замера.</summary>
    private static long NetworkId()
    {
        var context = global::Android.App.Application.Context;
        var manager = (global::Android.Net.ConnectivityManager?)context.GetSystemService(global::Android.Content.Context.ConnectivityService);
        using var network = manager?.ActiveNetwork;
        return network?.NetworkHandle ?? 0;
    }

    /// <summary>Выбирает один сервер по задержке либо последний успешно подключенный сервер из каталога.</summary>
    internal static async Task<(Guid Id, long? Ping)> ChooseAsync((Guid Id, string? Host)[] servers, CancellationToken ct)
    {
        var samples = servers.Select(s => (s.Id, Ping: (long?)null)).ToArray();
        var probe = new AndroidServerProbe();
        await Parallel.ForEachAsync(Enumerable.Range(0, servers.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (index, token) =>
            {
                if (servers[index].Host is not { Length: > 0 } host) return;
                var network = NetworkId();
                if (network != 0 && Cache.TryGetValue(host, out var cached) && cached.Network == network &&
                    global::Android.OS.SystemClock.ElapsedRealtime() - cached.Time < 60_000)
                    samples[index] = (servers[index].Id, cached.Ping);
                else samples[index] = (servers[index].Id, await probe.MeasureAsync(host, token));
            });
        ct.ThrowIfCancellationRequested();
        var last = Guid.TryParse(MobilePreferences.Read("successful-server", ""), out var id) ? id : Guid.Empty;
        return ServerSelection.Pick(samples, last);
    }

    internal static bool Automatic => MobilePreferences.SelectedServer == "auto";
    internal static string Failure => MobilePreferences.IsEnglish ? "Connection failed. Select a server manually." : "Не удалось подключиться. Выберите сервер вручную.";
    internal static (Guid Id, long? Ping) Choice { get; set; }
    /// <summary>Измеряет ICMP системной утилитой Android без raw-сокета, root и пользовательского payload.</summary>
    public async Task<long?> MeasureAsync(string host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 ||
            Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        try
        {
            var address = (await Dns.GetHostAddressesAsync(host, timeout.Token))
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (address is null) return null;
            var network = NetworkId();
            var result = await Task.Run(async () =>
            {
                timeout.Token.ThrowIfCancellationRequested();
                // Только числовой IPv4, отдельные аргументы; shell не запускается.
                using var builder = new Java.Lang.ProcessBuilder(new[]
                    { "/system/bin/ping", "-n", "-c", "3", "-W", "1", "-w", "4", address.ToString() });
                builder.RedirectErrorStream(true);
                using var process = builder.Start() ?? throw new IOException("Не удалось запустить ping.");
                using var cancellation = timeout.Token.Register(() => process.Destroy());
                try
                {
                    using var reader = new StreamReader(process.InputStream!);
                    var output = await reader.ReadToEndAsync(timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();
                    return PingOutput.AverageMilliseconds(output);
                }
                finally { process.Destroy(); }
            }, timeout.Token);
            if (network != 0 && result is { } ping && NetworkId() == network)
                Cache[host] = (network, global::Android.OS.SystemClock.ElapsedRealtime(), ping);
            else Cache.TryRemove(host, out _);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is SocketException or IOException or Java.IO.IOException or Java.Lang.SecurityException) { return null; }
    }
}
