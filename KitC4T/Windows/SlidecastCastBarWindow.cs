using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed class SlidecastCastBarWindow : Window
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBackground;

    private static readonly Vector4 BorderColor = new(0f, 0f, 0f, 0.6f);
    private static readonly Vector4 TextColor = new(1f, 1f, 1f, 1f);

    private readonly Plugin plugin;
    private readonly SlidecastService slidecastService;

    public SlidecastCastBarWindow(Plugin plugin, SlidecastService slidecastService)
        : base("##KitC4TSlidecastCastBar", BaseFlags)
    {
        this.plugin = plugin;
        this.slidecastService = slidecastService;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;

        Size = new Vector2(260, 46);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override bool DrawConditions()
    {
        if (!plugin.Configuration.SlidecastEnabled || !plugin.Configuration.SlidecastShowCastBar)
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
        Flags = plugin.Configuration.SlidecastLocked && !plugin.SlidecastPreviewMode
            ? BaseFlags | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoInputs
            : BaseFlags;
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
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

        var avail = ImGui.GetContentRegionAvail();
        var size = new Vector2(MathF.Max(avail.X, 40f), MathF.Max(avail.Y, 24f));
        var origin = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();

        drawList.AddRectFilled(origin, origin + size, ImGui.ColorConvertFloat4ToU32(config.SlidecastBackgroundColor), 4f);

        var fillWidth = size.X * state.Progress01;
        if (fillWidth > 0f)
        {
            drawList.AddRectFilled(origin, origin + new Vector2(fillWidth, size.Y), ImGui.ColorConvertFloat4ToU32(config.SlidecastFillColor), 4f);
        }

        var zoneFraction = state.TotalSeconds > 0f ? Math.Clamp(thresholdSeconds / state.TotalSeconds, 0f, 1f) : 0f;
        if (zoneFraction > 0f)
        {
            var zoneX = size.X * (1f - zoneFraction);
            drawList.AddRectFilled(origin + new Vector2(zoneX, 0f), origin + size, ImGui.ColorConvertFloat4ToU32(config.SlidecastZoneColor), 4f);
        }

        drawList.AddRect(origin, origin + size, ImGui.ColorConvertFloat4ToU32(BorderColor), 4f);

        var name = config.SlidecastShowActionName ? state.ActionName : string.Empty;
        var time = config.SlidecastShowTime ? $"{state.RemainingSeconds:0.00}s" : string.Empty;
        var label = (name + "  " + time).Trim();
        if (label.Length > 0)
        {
            var textSize = ImGui.CalcTextSize(label);
            var textPos = origin + new Vector2((size.X - textSize.X) / 2f, (size.Y - textSize.Y) / 2f);
            drawList.AddText(textPos + Vector2.One, ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.7f)), label);
            drawList.AddText(textPos, ImGui.ColorConvertFloat4ToU32(TextColor), label);
        }

        ImGui.Dummy(size);
    }
}
