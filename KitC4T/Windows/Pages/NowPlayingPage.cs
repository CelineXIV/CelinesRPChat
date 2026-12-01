using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class NowPlayingPage
{
    private readonly Plugin plugin;

    public NowPlayingPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Headphones, Loc.T("Nav.NowPlaying"), Loc.T("NowPlaying.Description"));

        var enabled = config.NowPlayingEnabled;
        if (UiKit.Toggle(Loc.T("NowPlaying.Enable") + "##npEnable", ref enabled))
        {
            plugin.SetNowPlayingEnabled(enabled);
        }

        UiKit.Hint(Loc.T("NowPlaying.Privacy"));

        using var disabled = ImRaii.Disabled(!enabled);

        UiKit.Section(Loc.T("NowPlaying.DetectedHeader"));
        var snap = plugin.NowPlaying.Current;
        if (!enabled)
        {
            UiKit.Hint(Loc.T("NowPlaying.Off"));
        }
        else if (snap == null || (snap.Title.Length == 0 && snap.Artist.Length == 0))
        {
            UiKit.Hint(Loc.T("NowPlaying.Nothing"));
        }
        else
        {
            ImGui.TextColored(UiKit.Accent, NowPlayingWindow.FriendlyApp(snap.App) + (snap.IsPaused ? "  ·  " + Loc.T("NowPlaying.Paused") : string.Empty));
            ImGui.TextUnformatted(snap.Title);
            if (snap.Artist.Length > 0)
            {
                ImGui.TextDisabled(snap.Artist);
            }
        }

        UiKit.Section(Loc.T("NowPlaying.SourceHeader"));
        var sources = new System.Collections.Generic.List<string>(snap?.Sources ?? System.Array.Empty<string>());
        if (config.NowPlayingSource.Length > 0 && !sources.Contains(config.NowPlayingSource))
        {
            sources.Add(config.NowPlayingSource);
        }

        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        using (var combo = ImRaii.Combo("##npSource", config.NowPlayingSource.Length == 0 ? Loc.T("NowPlaying.SourceAuto") : config.NowPlayingSource))
        {
            if (combo)
            {
                if (ImGui.Selectable(Loc.T("NowPlaying.SourceAuto"), config.NowPlayingSource.Length == 0))
                {
                    plugin.SetNowPlayingSource(string.Empty);
                }

                foreach (var source in sources)
                {
                    if (ImGui.Selectable(source, source == config.NowPlayingSource))
                    {
                        plugin.SetNowPlayingSource(source);
                    }
                }
            }
        }

        UiKit.Hint(Loc.T("NowPlaying.SourceHint"));

        UiKit.Section(Loc.T("NowPlaying.ShowHeader"));
        var controls = config.NowPlayingControls;
        if (UiKit.Toggle(Loc.T("NowPlaying.Controls") + "##npControls", ref controls))
        {
            config.NowPlayingControls = controls;
            plugin.SaveConfiguration();
        }

        var cover = config.NowPlayingShowCover;
        if (UiKit.Toggle(Loc.T("NowPlaying.ShowCover") + "##npCover", ref cover))
        {
            config.NowPlayingShowCover = cover;
            plugin.SaveConfiguration();
        }

        var showVolume = config.NowPlayingShowVolume;
        if (UiKit.Toggle(Loc.T("NowPlaying.ShowVolume") + "##npVolume", ref showVolume))
        {
            config.NowPlayingShowVolume = showVolume;
            plugin.SaveConfiguration();
        }

        var showToggles = config.NowPlayingShowShuffleRepeat;
        if (UiKit.Toggle(Loc.T("NowPlaying.ShowShuffleRepeat") + "##npToggles", ref showToggles))
        {
            config.NowPlayingShowShuffleRepeat = showToggles;
            plugin.SaveConfiguration();
        }

        var hideIdle = config.NowPlayingHideIdle;
        if (UiKit.Toggle(Loc.T("NowPlaying.HideIdle") + "##npHide", ref hideIdle))
        {
            config.NowPlayingHideIdle = hideIdle;
            plugin.SaveConfiguration();
        }

        if (hideIdle)
        {
            using (ImRaii.PushIndent(24f * UiKit.Scale))
            {
                var whenPaused = config.NowPlayingHideWhenPaused;
                if (ImGui.Checkbox(Loc.T("NowPlaying.HideWhenPaused") + "##npHidePaused", ref whenPaused))
                {
                    config.NowPlayingHideWhenPaused = whenPaused;
                    plugin.SaveConfiguration();
                }

                var delay = config.NowPlayingHideDelay;
                ImGui.SetNextItemWidth(UiKit.FieldWidth(200f));
                if (ImGui.SliderInt(Loc.T("NowPlaying.HideDelay") + "##npHideDelay", ref delay, 0, 60, Loc.T("NowPlaying.HideDelayFormat")))
                {
                    config.NowPlayingHideDelay = delay;
                    plugin.SaveConfiguration();
                }

                UiKit.Hint(Loc.T("NowPlaying.HideHint"));
            }
        }

        UiKit.Section(Loc.T("NowPlaying.BgmHeader"));
        var duck = config.BgmDuckEnabled;
        if (UiKit.Toggle(Loc.T("NowPlaying.BgmDuck") + "##npDuck", ref duck))
        {
            config.BgmDuckEnabled = duck;
            plugin.SaveConfiguration();
            plugin.BgmDuck.Refresh();
        }

        if (duck)
        {
            using (ImRaii.PushIndent(24f * UiKit.Scale))
            {
                var percent = config.BgmDuckPercent;
                ImGui.SetNextItemWidth(UiKit.FieldWidth(200f));
                if (ImGui.SliderInt(Loc.T("NowPlaying.BgmPercent") + "##npDuckPct", ref percent, 0, 90, "%d %%"))
                {
                    config.BgmDuckPercent = percent;
                    plugin.SaveConfiguration();
                    plugin.BgmDuck.Refresh();
                }

                if (plugin.BgmDuck.Ducked)
                {
                    ImGui.TextColored(UiKit.Accent, Loc.T("NowPlaying.BgmActive"));
                }
            }
        }

        UiKit.Hint(Loc.T("NowPlaying.BgmHint"));

        UiKit.Section(Loc.T("NowPlaying.LookHeader"));
        var mini = config.NowPlayingMini;
        if (UiKit.Toggle(Loc.T("NowPlaying.Mini") + "##npMini", ref mini))
        {
            config.NowPlayingMini = mini;
            plugin.SaveConfiguration();
        }

        var locked = config.NowPlayingLocked;
        if (UiKit.Toggle(Loc.T("NowPlaying.Locked") + "##npLocked", ref locked))
        {
            config.NowPlayingLocked = locked;
            plugin.SaveConfiguration();
        }

        var scale = config.NowPlayingScale;
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        if (ImGui.SliderFloat(Loc.T("NowPlaying.Scale"), ref scale, 0.6f, 2f, "%.2fx"))
        {
            config.NowPlayingScale = scale;
            plugin.SaveConfiguration();
        }

        var opacity = config.NowPlayingOpacity;
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        if (ImGui.SliderFloat(Loc.T("NowPlaying.Opacity"), ref opacity, 0.1f, 1f, "%.2f"))
        {
            config.NowPlayingOpacity = opacity;
            plugin.SaveConfiguration();
        }
    }
}
