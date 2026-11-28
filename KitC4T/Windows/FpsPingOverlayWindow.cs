using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed class FpsPingOverlayWindow : Window
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBackground;

    private static readonly Vector4 BackgroundColor = new(0.08f, 0.08f, 0.08f, 0.85f);
    private static readonly Vector4 TextColor = new(1f, 1f, 1f, 1f);
    private static readonly Vector4 BorderColor = new(0f, 0f, 0f, 0.6f);
    private static readonly Vector4 GoodColor = new(0.3f, 0.9f, 0.3f, 1f);
    private static readonly Vector4 WarnColor = new(0.95f, 0.85f, 0.2f, 1f);
    private static readonly Vector4 BadColor = new(0.95f, 0.3f, 0.3f, 1f);

    private readonly Plugin plugin;
    private readonly FpsPingService fpsPingService;

    public FpsPingOverlayWindow(Plugin plugin, FpsPingService fpsPingService) : base("##KitC4TFpsPing", BaseFlags)
    {
        this.plugin = plugin;
        this.fpsPingService = fpsPingService;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;

        Position = new Vector2(20, 20);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override bool DrawConditions() =>
        plugin.Configuration.FpsPingEnabled && (plugin.Configuration.FpsPingShowFps || plugin.Configuration.FpsPingShowPing);

    public override void PreDraw()
    {
        Flags = plugin.Configuration.FpsPingPositionLocked ? BaseFlags | ImGuiWindowFlags.NoMove : BaseFlags;
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        ImGui.SetWindowFontScale(config.FpsPingScale);

        var fps = ImGui.GetIO().Framerate;
        var fpsColor = config.FpsPingColorCodeFps ? ColorForFps(fps, config) : TextColor;
        var ping = fpsPingService.LastPingMs;

        var segments = new List<(string Text, Vector4 Color)>();
        if (config.FpsPingShowFps)
        {
            segments.Add(($"{fps:0} FPS", fpsColor));
        }

        if (config.FpsPingShowPing)
        {
            var pingColor = config.FpsPingColorCodePing && ping.HasValue ? ColorForPing(ping.Value, config) : TextColor;
            segments.Add((ping.HasValue ? $"{ping.Value} ms" : "-- ms", pingColor));
        }

        const float gap = 16f;
        var padding = new Vector2(10f, 6f);
        var origin = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();

        var vertical = config.FpsPingVertical;
        var lineGap = 2f;
        var contentSize = Vector2.Zero;
        foreach (var (text, _) in segments)
        {
            var textSize = ImGui.CalcTextSize(text);
            if (vertical)
            {
                contentSize.X = System.MathF.Max(contentSize.X, textSize.X);
                contentSize.Y += textSize.Y + (contentSize.Y > 0f ? lineGap : 0f);
            }
            else
            {
                contentSize.X += textSize.X + (contentSize.X > 0f ? gap : 0f);
                contentSize.Y = System.MathF.Max(contentSize.Y, textSize.Y);
            }
        }

        var size = contentSize + padding * 2f;

        var backgroundOpacity = config.FpsPingBackgroundOpacity;
        var background = new Vector4(BackgroundColor.X, BackgroundColor.Y, BackgroundColor.Z, backgroundOpacity);
        var border = new Vector4(BorderColor.X, BorderColor.Y, BorderColor.Z, BorderColor.W * backgroundOpacity);
        drawList.AddRectFilled(origin, origin + size, ImGui.ColorConvertFloat4ToU32(background), 4f);
        drawList.AddRect(origin, origin + size, ImGui.ColorConvertFloat4ToU32(border), 4f);

        var cursor = origin + padding;
        foreach (var (text, color) in segments)
        {
            var textSize = ImGui.CalcTextSize(text);
            if (backgroundOpacity < 0.3f)
            {
                drawList.AddText(cursor + Vector2.One, ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.8f)), text);
            }

            drawList.AddText(cursor, ImGui.ColorConvertFloat4ToU32(color), text);
            if (vertical)
            {
                cursor.Y += textSize.Y + lineGap;
            }
            else
            {
                cursor.X += textSize.X + gap;
            }
        }

        ImGui.Dummy(size);
    }

    private static Vector4 ColorForPing(int ping, Configuration config)
    {
        if (ping >= config.FpsPingBadPingMs)
        {
            return BadColor;
        }

        return ping <= config.FpsPingGoodPingMs ? GoodColor : WarnColor;
    }

    private static Vector4 ColorForFps(float fps, Configuration config)
    {
        if (fps <= config.FpsPingRedThreshold)
        {
            return BadColor;
        }

        return fps >= config.FpsPingGreenThreshold ? GoodColor : WarnColor;
    }
}
