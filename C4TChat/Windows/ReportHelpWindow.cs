using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace C4TChat.Windows;

internal sealed class ReportHelpWindow : Window
{
    private readonly Plugin plugin;
    private string name = string.Empty;
    private string? world;
    private string? message;
    private int pushedColors;

    public ReportHelpWindow(Plugin plugin)
        : base(Loc.T("Report.Title") + "###c4tchatReportHelp", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
    }

    internal void Open(string playerName, string? playerWorld, string? text)
    {
        name = playerName;
        world = playerWorld;
        message = text;
        plugin.ShowNativeChatTemporarily = true;
        var viewport = ImGui.GetMainViewport();
        Position = viewport.Pos + (viewport.Size * 0.5f) - (new Vector2(230f, 120f) * ImGuiHelpers.GlobalScale);
        PositionCondition = ImGuiCond.Appearing;
        IsOpen = true;
        BringToFront();
    }

    public override void PreDraw()
    {
        pushedColors = C4tTheme.PushColors(plugin.Configuration);
    }

    public override void PostDraw()
    {
        C4tTheme.PopColors(pushedColors);
        pushedColors = 0;
    }

    public override void OnClose()
    {
        plugin.ShowNativeChatTemporarily = false;
    }

    public override void Draw()
    {
        var full = world != null ? name + "@" + world : name;
        var width = 460f * ImGuiHelpers.GlobalScale;
        using (ImRaii.PushColor(ImGuiCol.Text, ColoredTextRenderer.LinkDangerColor))
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextUnformatted(FontAwesomeIcon.Flag.ToIconString());
            }

            ImGui.SameLine();
            ImGui.TextUnformatted(Loc.T("Report.Header", full));
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextDisabled(Loc.T("Report.Why"));
        ImGui.Spacing();
        ImGui.TextWrapped(Loc.T("Report.Step1"));
        ImGui.TextWrapped(Loc.T("Report.Step2", name));
        ImGui.TextWrapped(Loc.T("Report.Step3"));
        ImGui.PopTextWrapPos();
        ImGui.Spacing();

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Ban, Loc.T("Report.Blacklist")))
        {
            plugin.AddToBlacklist(name, world);
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, Loc.T("Report.CopyEvidence")))
        {
            ImGui.SetClipboardText(message != null ? full + ": " + message : full);
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Check, Loc.T("Report.Done")) || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            IsOpen = false;
        }
    }
}
