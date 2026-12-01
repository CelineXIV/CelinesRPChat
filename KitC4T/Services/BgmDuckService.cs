using System;
using Dalamud.Game.Config;
using Dalamud.Plugin.Services;

namespace KitC4T.Services;

internal sealed class BgmDuckService : IDisposable
{
    private readonly Plugin plugin;
    private readonly IFramework framework;
    private readonly IGameConfig gameConfig;
    private readonly IPluginLog log;
    private long nextCheck;
    private long quietSince;
    private uint? duckedValue;

    public BgmDuckService(Plugin plugin, IFramework framework, IGameConfig gameConfig, IPluginLog log)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.gameConfig = gameConfig;
        this.log = log;

        var config = plugin.Configuration;
        if (config.BgmDuckOriginal >= 0)
        {
            Write((uint)config.BgmDuckOriginal);
            config.BgmDuckOriginal = -1;
            plugin.SaveConfiguration();
        }

        framework.Update += OnUpdate;
    }

    public bool Ducked => duckedValue != null;

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        Restore();
    }

    public void Refresh() => nextCheck = 0;

    private void OnUpdate(IFramework fw)
    {
        var now = Environment.TickCount64;
        if (now < nextCheck)
        {
            return;
        }

        nextCheck = now + 400;
        var config = plugin.Configuration;
        var snap = plugin.NowPlaying.Current;
        var playing = config.BgmDuckEnabled && config.NowPlayingEnabled && snap != null && snap.IsPlaying && (snap.Title.Length > 0 || snap.Artist.Length > 0);

        if (duckedValue is { } mine && Read() is { } current && current != mine)
        {
            duckedValue = null;
            config.BgmDuckOriginal = -1;
            plugin.SaveConfiguration();
            return;
        }

        if (playing)
        {
            quietSince = 0;
            if (duckedValue == null)
            {
                Duck();
            }
            else
            {
                var target = Target((uint)Math.Max(config.BgmDuckOriginal, 0));
                if (config.BgmDuckOriginal >= 0 && target != duckedValue)
                {
                    duckedValue = target;
                    Write(target);
                }
            }

            return;
        }

        if (duckedValue == null)
        {
            return;
        }

        if (quietSince == 0)
        {
            quietSince = now;
        }

        if (!config.BgmDuckEnabled || !config.NowPlayingEnabled || now - quietSince >= 2000)
        {
            Restore();
        }
    }

    private uint Target(uint original) => (uint)Math.Round(original * Math.Clamp(plugin.Configuration.BgmDuckPercent, 0, 100) / 100f);

    private void Duck()
    {
        if (Read() is not { } original)
        {
            return;
        }

        var target = Target(original);
        if (target == original)
        {
            return;
        }

        plugin.Configuration.BgmDuckOriginal = (int)original;
        plugin.SaveConfiguration();
        duckedValue = target;
        Write(target);
    }

    private void Restore()
    {
        if (duckedValue == null)
        {
            return;
        }

        duckedValue = null;
        var config = plugin.Configuration;
        if (config.BgmDuckOriginal >= 0)
        {
            Write((uint)config.BgmDuckOriginal);
            config.BgmDuckOriginal = -1;
            plugin.SaveConfiguration();
        }
    }

    private uint? Read()
    {
        try
        {
            return gameConfig.TryGet(SystemConfigOption.SoundBgm, out uint value) ? value : null;
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[KitC4T] BGM-Lautstärke nicht lesbar.");
            return null;
        }
    }

    private void Write(uint value)
    {
        try
        {
            gameConfig.Set(SystemConfigOption.SoundBgm, Math.Min(value, 100u));
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[KitC4T] BGM-Lautstärke nicht setzbar.");
        }
    }
}
