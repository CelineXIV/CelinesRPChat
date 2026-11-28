using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed class SlidecastCursorOverlayWindow : Window
{
    private static readonly Vector4 CastingColor = new(0.9f, 0.9f, 0.9f, 0.9f);
    private static readonly Vector4 TrackColor = new(1f, 1f, 1f, 0.25f);

    private readonly Plugin plugin;
    private readonly SlidecastService slidecastService;

    public SlidecastCursorOverlayWindow(Plugin plugin, SlidecastService slidecastService)
        : base(
            "##KitC4TSlidecastCursorOverlay",
            ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDecoration)
    {
        this.plugin = plugin;
        this.slidecastService = slidecastService;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
    }

    public override bool DrawConditions()
    {
        if (!plugin.Configuration.SlidecastEnabled || !plugin.Configuration.SlidecastShowCursorCircle)
        {
            return false;
        }

        if (plugin.SlidecastPreviewMode)
        {
            return true;
        }

        return slidecastService.TryGetState(plugin.Configuration.SlidecastThresholdMs / 1000f, out _);
    }

    public override void PreDraw()
    {
        Position = Vector2.Zero;
        PositionCondition = ImGuiCond.Always;
        Size = ImGui.GetIO().DisplaySize;
        SizeCondition = ImGuiCond.Always;
    }

    public override void Draw()
    {
        var thresholdSeconds = plugin.Configuration.SlidecastThresholdMs / 1000f;
        SlidecastState state;
        if (plugin.SlidecastPreviewMode)
        {
            state = SlidecastService.GetPreviewState(thresholdSeconds);
        }
        else if (!slidecastService.TryGetState(thresholdSeconds, out state))
        {
            return;
        }

        var center = ImGui.GetMousePos();
        var drawList = ImGui.GetWindowDrawList();
        var config = plugin.Configuration;
        var radius = System.Math.Clamp(config.SlidecastCursorRadius, 6f, 80f);
        var thickness = System.Math.Clamp(config.SlidecastCursorThickness, 1f, 12f);
        var ringColor = state.IsInSlidecastWindow ? config.SlidecastZoneColor with { W = 1f } : CastingColor;

        drawList.AddCircle(center, radius, ImGui.ColorConvertFloat4ToU32(TrackColor), 48, thickness);

        const float startAngle = -System.MathF.PI / 2f;
        var endAngle = startAngle + (System.MathF.PI * 2f * state.Progress01);
        if (state.Progress01 > 0f)
        {
            drawList.PathArcTo(center, radius, startAngle, endAngle, 48);
            drawList.PathStroke(ImGui.ColorConvertFloat4ToU32(ringColor), ImDrawFlags.None, thickness);
        }
    }
}
