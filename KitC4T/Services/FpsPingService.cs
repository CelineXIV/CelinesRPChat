using System;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network;

namespace KitC4T.Services;

internal sealed class FpsPingService : IDisposable
{
    private const int PingIntervalMs = 2000;
    private const int IcmpTimeoutMs = 1000;
    private const int PingTimeoutMs = 2000;

    private readonly IFramework framework;
    private readonly IPluginLog log;

    private bool enabled;
    private bool pingInFlight;
    private long lastPingSentTicks;

    public int? LastPingMs { get; private set; }

    public FpsPingService(IFramework framework, IPluginLog log)
    {
        this.framework = framework;
        this.log = log;
    }

    public void SetEnabled(bool value)
    {
        if (value == enabled)
        {
            return;
        }

        enabled = value;
        if (enabled)
        {
            framework.Update += OnFrameworkUpdate;
        }
        else
        {
            framework.Update -= OnFrameworkUpdate;
            LastPingMs = null;
        }
    }

    private void OnFrameworkUpdate(IFramework frameworkInstance)
    {
        if (pingInFlight || Environment.TickCount64 - lastPingSentTicks < PingIntervalMs)
        {
            return;
        }

        var (host, port) = GetCurrentZoneEndpoint();
        if (string.IsNullOrEmpty(host) || port == 0)
        {
            return;
        }

        lastPingSentTicks = Environment.TickCount64;
        pingInFlight = true;
        _ = MeasureAndStoreAsync(host, port);
    }

    private async Task MeasureAndStoreAsync(string host, int port)
    {
        try
        {
            LastPingMs = await MeasureIcmpMs(host) ?? await MeasureTcpConnectMs(host, port);
        }
        catch (Exception ex)
        {
            log.Debug($"[KitC4T][FpsPing] Ping measurement failed: {ex.Message}");
            LastPingMs = null;
        }
        finally
        {
            pingInFlight = false;
        }
    }

    private static async Task<int?> MeasureIcmpMs(string host)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, IcmpTimeoutMs);
            return reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<int?> MeasureTcpConnectMs(string host, int port)
    {
        using var client = new TcpClient();

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var connectTask = client.ConnectAsync(host, port);
        var timeoutTask = Task.Delay(PingTimeoutMs);
        var completed = await Task.WhenAny(connectTask, timeoutTask);

        if (completed != connectTask || !client.Connected)
        {
            return null;
        }

        await connectTask;
        stopwatch.Stop();
        return (int)stopwatch.ElapsedMilliseconds;
    }

    private static unsafe (string? Host, int Port) GetCurrentZoneEndpoint()
    {
        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        if (framework == null)
        {
            return (null, 0);
        }

        var proxy = framework->GetNetworkModuleProxy();
        var module = proxy != null ? proxy->NetworkModule : null;
        if (module == null)
        {
            return (null, 0);
        }

        const int zoneClientOffset = 0xA70;
        var zoneClient = *(ZoneClient**)((byte*)module + zoneClientOffset);
        if (zoneClient == null)
        {
            return (null, 0);
        }

        var host = zoneClient->Host.ToString();
        return string.IsNullOrWhiteSpace(host) ? (null, 0) : (host, zoneClient->Port);
    }

    public void Dispose() => SetEnabled(false);
}
