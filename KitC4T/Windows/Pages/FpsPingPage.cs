using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class FpsPingPage
{
    private readonly Plugin plugin;

    public FpsPingPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.TachometerAlt, Loc.T("Nav.FpsPing"), Loc.T("FpsPing.Description"));

        var enabled = config.FpsPingEnabled;
        if (UiKit.Toggle(Loc.T("FpsPing.EnableCheckbox") + "##fpsEnable", ref enabled))
        {
            plugin.SetFpsPingEnabled(enabled);
        }

        using var disabled = ImRaii.Disabled(!enabled);

        UiKit.Section(Loc.T("FpsPing.ShowHeader"));
        var showFps = config.FpsPingShowFps;
        if (ImGui.Checkbox(Loc.T("FpsPing.ShowFps"), ref showFps))
        {
            config.FpsPingShowFps = showFps;
            plugin.SaveConfiguration();
        }

        ImGui.SameLine();
        var showPing = config.FpsPingShowPing;
        if (ImGui.Checkbox(Loc.T("FpsPing.ShowPing"), ref showPing))
        {
            config.FpsPingShowPing = showPing;
            plugin.SaveConfiguration();
        }

        UiKit.HelpMarker(Loc.T("FpsPing.PingHint"));

        var vertical = config.FpsPingVertical;
        if (ImGui.Checkbox(Loc.T("FpsPing.Vertical"), ref vertical))
        {
            config.FpsPingVertical = vertical;
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("FpsPing.LookHeader"));
        var positionLocked = config.FpsPingPositionLocked;
        if (UiKit.Toggle(Loc.T("FpsPing.PositionLocked") + "##fpsLocked", ref positionLocked))
        {
            config.FpsPingPositionLocked = positionLocked;
            plugin.SaveConfiguration();
        }

        var scale = config.FpsPingScale;
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        if (ImGui.SliderFloat(Loc.T("FpsPing.ScaleSlider"), ref scale, 0.5f, 3f, "%.2fx"))
        {
            config.FpsPingScale = scale;
            plugin.SaveConfiguration();
        }

        var backgroundOpacity = config.FpsPingBackgroundOpacity;
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        if (ImGui.SliderFloat(Loc.T("FpsPing.BackgroundOpacity"), ref backgroundOpacity, 0f, 1f, "%.2f"))
        {
            config.FpsPingBackgroundOpacity = backgroundOpacity;
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("FpsPing.ColorsHeader"));
        var colorCode = config.FpsPingColorCodeFps;
        if (UiKit.Toggle(Loc.T("FpsPing.ColorCodeFps") + "##fpsColor", ref colorCode))
        {
            config.FpsPingColorCodeFps = colorCode;
            plugin.SaveConfiguration();
        }

        using (ImRaii.Disabled(!colorCode))
        {
            var green = config.FpsPingGreenThreshold;
            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            if (ImGui.SliderFloat(Loc.T("FpsPing.GreenThreshold"), ref green, 1f, 240f, "%.0f FPS"))
            {
                config.FpsPingGreenThreshold = green;
                plugin.SaveConfiguration();
            }

            var red = config.FpsPingRedThreshold;
            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            if (ImGui.SliderFloat(Loc.T("FpsPing.RedThreshold"), ref red, 1f, 240f, "%.0f FPS"))
            {
                config.FpsPingRedThreshold = red;
                plugin.SaveConfiguration();
            }
        }

        var pingColor = config.FpsPingColorCodePing;
        if (UiKit.Toggle(Loc.T("FpsPing.ColorCodePing") + "##pingColor", ref pingColor))
        {
            config.FpsPingColorCodePing = pingColor;
            plugin.SaveConfiguration();
        }

        using (ImRaii.Disabled(!pingColor))
        {
            var good = config.FpsPingGoodPingMs;
            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            if (ImGui.SliderInt(Loc.T("FpsPing.GoodPing"), ref good, 10, 500, "%d ms"))
            {
                config.FpsPingGoodPingMs = good;
                plugin.SaveConfiguration();
            }

            var bad = config.FpsPingBadPingMs;
            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            if (ImGui.SliderInt(Loc.T("FpsPing.BadPing"), ref bad, 20, 1000, "%d ms"))
            {
                config.FpsPingBadPingMs = bad;
                plugin.SaveConfiguration();
            }
        }

        UiKit.Hint(Loc.T("FpsPing.ColorCodeHint"));
    }
}
