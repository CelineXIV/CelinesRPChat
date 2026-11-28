using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class SlidecastPage
{
    private readonly Plugin plugin;

    public SlidecastPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var config = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Running, Loc.T("Nav.Slidecast"), Loc.T("Slidecast.Description"));

        var enabled = config.SlidecastEnabled;
        if (UiKit.Toggle(Loc.T("Slidecast.EnableCheckbox") + "##scEnable", ref enabled))
        {
            config.SlidecastEnabled = enabled;
            plugin.SaveConfiguration();
        }

        using var disabled = ImRaii.Disabled(!enabled);

        var preview = plugin.SlidecastPreviewMode;
        if (UiKit.Toggle(Loc.T("Slidecast.PreviewCheckbox") + "##scPreview", ref preview, Loc.T("Slidecast.PreviewHint")))
        {
            plugin.SlidecastPreviewMode = preview;
        }

        UiKit.Section(Loc.T("Slidecast.TimingHeader"));
        var thresholdMs = config.SlidecastThresholdMs;
        ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
        if (ImGui.SliderFloat(Loc.T("Slidecast.ThresholdSlider"), ref thresholdMs, 100f, 800f, "%.0f ms"))
        {
            config.SlidecastThresholdMs = thresholdMs;
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("Slidecast.CastBarHeader"));
        var showCastBar = config.SlidecastShowCastBar;
        if (UiKit.Toggle(Loc.T("Slidecast.ShowCastBar") + "##scBar", ref showCastBar))
        {
            config.SlidecastShowCastBar = showCastBar;
            plugin.SaveConfiguration();
        }

        using (ImRaii.Disabled(!showCastBar))
        {
            var showName = config.SlidecastShowActionName;
            if (ImGui.Checkbox(Loc.T("Slidecast.ShowActionName"), ref showName))
            {
                config.SlidecastShowActionName = showName;
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
            var showTime = config.SlidecastShowTime;
            if (ImGui.Checkbox(Loc.T("Slidecast.ShowTime"), ref showTime))
            {
                config.SlidecastShowTime = showTime;
                plugin.SaveConfiguration();
            }

            var locked = config.SlidecastLocked;
            if (ImGui.Checkbox(Loc.T("Slidecast.Locked"), ref locked))
            {
                config.SlidecastLocked = locked;
                plugin.SaveConfiguration();
            }

            UiKit.HelpMarker(Loc.T("Slidecast.LockedTooltip"));

            DrawColor(Loc.T("Slidecast.FillColor"), config.SlidecastFillColor, v => config.SlidecastFillColor = v);
            ImGui.SameLine(0, 20f * UiKit.Scale);
            DrawColor(Loc.T("Slidecast.ZoneColor"), config.SlidecastZoneColor, v => config.SlidecastZoneColor = v);
            ImGui.SameLine(0, 20f * UiKit.Scale);
            DrawColor(Loc.T("Slidecast.BackgroundColor"), config.SlidecastBackgroundColor, v => config.SlidecastBackgroundColor = v);
        }

        UiKit.Section(Loc.T("Slidecast.CursorHeader"));
        var showCursorCircle = config.SlidecastShowCursorCircle;
        if (UiKit.Toggle(Loc.T("Slidecast.ShowCursorCircle") + "##scCursor", ref showCursorCircle))
        {
            config.SlidecastShowCursorCircle = showCursorCircle;
            plugin.SaveConfiguration();
        }

        using (ImRaii.Disabled(!showCursorCircle))
        {
            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            var radius = config.SlidecastCursorRadius;
            if (ImGui.SliderFloat(Loc.T("Slidecast.CursorRadius"), ref radius, 6f, 80f, "%.0f px"))
            {
                config.SlidecastCursorRadius = radius;
                plugin.SaveConfiguration();
            }

            ImGui.SetNextItemWidth(UiKit.FieldWidth(240f));
            var thickness = config.SlidecastCursorThickness;
            if (ImGui.SliderFloat(Loc.T("Slidecast.CursorThickness"), ref thickness, 1f, 12f, "%.0f px"))
            {
                config.SlidecastCursorThickness = thickness;
                plugin.SaveConfiguration();
            }
        }

        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, Loc.T("Common.ResetColors")))
        {
            var defaults = new Configuration();
            config.SlidecastFillColor = defaults.SlidecastFillColor;
            config.SlidecastZoneColor = defaults.SlidecastZoneColor;
            config.SlidecastBackgroundColor = defaults.SlidecastBackgroundColor;
            plugin.SaveConfiguration();
        }
    }

    private void DrawColor(string label, Vector4 value, System.Action<Vector4> set)
    {
        if (UiKit.ColorEdit(label + "##" + label, value, out var result))
        {
            set(result);
            plugin.SaveConfiguration();
        }
    }
}
