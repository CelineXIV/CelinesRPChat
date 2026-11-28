using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows.Pages;

internal sealed class TargetRadarPage
{
    private readonly Plugin plugin;

    public TargetRadarPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var c = plugin.Configuration;
        UiKit.PageHeader(FontAwesomeIcon.Crosshairs, Loc.T("Nav.TargetRadar"), Loc.T("TargetRadar.Description"));

        var enabled = c.TargetRadarEnabled;
        if (UiKit.Toggle(Loc.T("TargetRadar.Enable") + "##trEnable", ref enabled))
        {
            c.TargetRadarEnabled = enabled;
            plugin.SaveConfiguration();
        }

        using var disabled = ImRaii.Disabled(!enabled);
        var custom = plugin.TargetRadarCustomizing;
        if (UiKit.Toggle(Loc.T("TargetRadar.Customize") + "##trCustom", ref custom, Loc.T("TargetRadar.CustomizeTooltip")))
        {
            plugin.TargetRadarCustomizing = custom;
        }

        UiKit.Section(Loc.T("TargetRadar.OverlayHeader"));
        Check(Loc.T("TargetRadar.OverlayVisible"), () => c.TargetRadarOverlayVisible, v => c.TargetRadarOverlayVisible = v);
        Check(Loc.T("TargetRadar.LockPosition"), () => c.TargetRadarLockPosition, v => c.TargetRadarLockPosition = v);
        Check(Loc.T("TargetRadar.ClickThrough"), () => c.TargetRadarClickThrough, v => c.TargetRadarClickThrough = v);
        if (c.TargetRadarClickThrough)
        {
            using var indent = ImRaii.PushIndent();
            ImGui.TextDisabled(Loc.T("TargetRadar.BypassLabel"));
            ImGui.SameLine();
            Check("Strg", () => c.TargetRadarBypassCtrl, v => c.TargetRadarBypassCtrl = v);
            ImGui.SameLine();
            Check("Shift", () => c.TargetRadarBypassShift, v => c.TargetRadarBypassShift = v);
            ImGui.SameLine();
            Check("Alt", () => c.TargetRadarBypassAlt, v => c.TargetRadarBypassAlt = v);
        }

        SliderF(Loc.T("TargetRadar.BgOpacity"), () => c.TargetRadarBackgroundOpacity, v => c.TargetRadarBackgroundOpacity = v, 0f, 1f, "%.2f");
        SliderF(Loc.T("TargetRadar.FontSize"), () => c.TargetRadarFontSize, v => c.TargetRadarFontSize = v, 10f, 40f, "%.0f px");
        SliderF(Loc.T("TargetRadar.FontScale"), () => c.TargetRadarFontScale, v => c.TargetRadarFontScale = v, 0.5f, 3f, "%.2fx");
        Check(Loc.T("TargetRadar.FontOutline"), () => c.TargetRadarFontOutline, v => c.TargetRadarFontOutline = v);

        UiKit.Section(Loc.T("TargetRadar.ListHeader"));
        Check(Loc.T("TargetRadar.SoftTarget"), () => c.TargetRadarIncludeSoftTarget, v => c.TargetRadarIncludeSoftTarget = v);
        Check(Loc.T("TargetRadar.TheirTarget"), () => c.TargetRadarShowTheirTarget, v => c.TargetRadarShowTheirTarget = v);
        Check(Loc.T("TargetRadar.OnlyNearby"), () => c.TargetRadarOnlyNearby, v => c.TargetRadarOnlyNearby = v);
        SliderI(Loc.T("TargetRadar.MaxPlayers"), () => c.TargetRadarMaxPlayers, v => c.TargetRadarMaxPlayers = v, 1, 50, "%d");
        SliderI(Loc.T("TargetRadar.DisplaySeconds"), () => c.TargetRadarDisplaySeconds, v => c.TargetRadarDisplaySeconds = v, 0, 3600, "%d s");
        UiKit.HelpMarker(Loc.T("TargetRadar.DisplaySecondsTooltip"));
        SliderI(Loc.T("TargetRadar.UpdateMs"), () => c.TargetRadarUpdateMs, v => c.TargetRadarUpdateMs = v, 50, 2000, "%d ms");
        if (plugin.Configuration.TargetRadarHidden.Count > 0 && ImGui.SmallButton(Loc.T("TargetRadar.ShowHidden", c.TargetRadarHidden.Count)))
        {
            c.TargetRadarHidden.Clear();
            plugin.TargetRadarHiddenChanged();
            plugin.SaveConfiguration();
        }

        UiKit.Section(Loc.T("TargetRadar.FormatHeader"));
        UiKit.Hint(Loc.T("TargetRadar.FormatHint"));
        Text(Loc.T("TargetRadar.FormatCurrent"), () => c.TargetRadarCurrentFormat, v => c.TargetRadarCurrentFormat = v);
        Text(Loc.T("TargetRadar.FormatPrevious"), () => c.TargetRadarPreviousFormat, v => c.TargetRadarPreviousFormat = v);
        Text(Loc.T("TargetRadar.FormatTheirs"), () => c.TargetRadarTheirTargetFormat, v => c.TargetRadarTheirTargetFormat = v);
        SliderF(Loc.T("TargetRadar.Indent"), () => c.TargetRadarTheirTargetIndent, v => c.TargetRadarTheirTargetIndent = v, 0f, 120f, "%.0f px");

        UiKit.Section(Loc.T("TargetRadar.ColoursHeader"));
        Colour(Loc.T("TargetRadar.ColTargeting"), () => c.TargetRadarTargetColour, v => c.TargetRadarTargetColour = v);
        ImGui.SameLine(0, 18f);
        Colour(Loc.T("TargetRadar.ColOutline"), () => c.TargetRadarOutlineColour, v => c.TargetRadarOutlineColour = v);
        Colour(Loc.T("TargetRadar.ColPrevious"), () => c.TargetRadarNoTargetColour, v => c.TargetRadarNoTargetColour = v);
        ImGui.SameLine(0, 18f);
        Colour(Loc.T("TargetRadar.ColOutline") + "##2", () => c.TargetRadarNoTargetOutlineColour, v => c.TargetRadarNoTargetOutlineColour = v);
        Colour(Loc.T("TargetRadar.ColTheirs"), () => c.TargetRadarTheirTargetColour, v => c.TargetRadarTheirTargetColour = v);
        ImGui.SameLine(0, 18f);
        Colour(Loc.T("TargetRadar.ColOutline") + "##3", () => c.TargetRadarTheirTargetOutlineColour, v => c.TargetRadarTheirTargetOutlineColour = v);

        UiKit.Section(Loc.T("TargetRadar.MarkerHeader"));
        SliderF(Loc.T("TargetRadar.MarkerSize"), () => c.TargetRadarMarkerSize, v => c.TargetRadarMarkerSize = v, 0f, 10f, "%.1f");
        Check(Loc.T("TargetRadar.MarkerHover"), () => c.TargetRadarMarkerOnHoverOnly, v => c.TargetRadarMarkerOnHoverOnly = v);
        Colour(Loc.T("TargetRadar.MarkerColour"), () => c.TargetRadarMarkerColour, v => c.TargetRadarMarkerColour = v);

        UiKit.Section(Loc.T("TargetRadar.ClicksHeader"));
        Click(Loc.T("TargetRadar.ActionTarget"), () => c.TargetRadarTargetClick, v => c.TargetRadarTargetClick = v);
        Click(Loc.T("TargetRadar.ActionRemove"), () => c.TargetRadarRemoveClick, v => c.TargetRadarRemoveClick = v);
        Click(Loc.T("TargetRadar.ActionPlate"), () => c.TargetRadarPlateClick, v => c.TargetRadarPlateClick = v);
        Click(Loc.T("TargetRadar.ActionExamine"), () => c.TargetRadarInspectClick, v => c.TargetRadarInspectClick = v);
        Click(Loc.T("TargetRadar.ActionMenu"), () => c.TargetRadarContextClick, v => c.TargetRadarContextClick = v);

        UiKit.Section(Loc.T("TargetRadar.AlertHeader"));
        SliderI(Loc.T("TargetRadar.Sound"), () => c.TargetRadarSoundId, v => c.TargetRadarSoundId = v, 0, 16, "<se.%d>");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Play) && c.TargetRadarSoundId > 0)
        {
            plugin.PlayGameSound(c.TargetRadarSoundId);
        }

        Check(Loc.T("TargetRadar.ChatAlertToggle"), () => c.TargetRadarChatAlert, v => c.TargetRadarChatAlert = v);
        ImGui.TextDisabled(Loc.T("TargetRadar.AlertWhen"));
        Check(Loc.T("TargetRadar.AlertOutside"), () => c.TargetRadarAlertOutsideDuty, v => c.TargetRadarAlertOutsideDuty = v);
        Check(Loc.T("TargetRadar.AlertPvE"), () => c.TargetRadarAlertPvEAlly, v => c.TargetRadarAlertPvEAlly = v);
        Check(Loc.T("TargetRadar.AlertPvPAlly"), () => c.TargetRadarAlertPvPAlly, v => c.TargetRadarAlertPvPAlly = v);
        Check(Loc.T("TargetRadar.AlertPvPEnemy"), () => c.TargetRadarAlertPvPEnemy, v => c.TargetRadarAlertPvPEnemy = v);

        UiKit.Section(Loc.T("TargetRadar.DirectionHeader"));
        var styles = new[] { Loc.T("TargetRadar.StyleCompass"), Loc.T("TargetRadar.StyleChevron"), Loc.T("TargetRadar.StyleNeedle") };
        var style = Math.Clamp(c.TargetRadarDirStyle, 0, styles.Length - 1);
        ImGui.SetNextItemWidth(UiKit.FieldWidth(200f));
        if (ImGui.Combo(Loc.T("TargetRadar.Style"), ref style, styles, styles.Length))
        {
            c.TargetRadarDirStyle = style;
            plugin.SaveConfiguration();
        }

        UiKit.Hint(Loc.T("TargetRadar.DirectionHint"));
        Text(Loc.T("TargetRadar.DirLeft"), () => c.TargetRadarDirLeft, v => c.TargetRadarDirLeft = v);
        Text(Loc.T("TargetRadar.DirRight"), () => c.TargetRadarDirRight, v => c.TargetRadarDirRight = v);
        Text(Loc.T("TargetRadar.DirBoth"), () => c.TargetRadarDirBoth, v => c.TargetRadarDirBoth = v);
    }

    private void Check(string label, Func<bool> get, Action<bool> set)
    {
        var value = get();
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            plugin.SaveConfiguration();
        }
    }

    private void SliderF(string label, Func<float> get, Action<float> set, float min, float max, string format)
    {
        var value = get();
        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        if (ImGui.SliderFloat(label, ref value, min, max, format))
        {
            set(value);
            plugin.SaveConfiguration();
        }
    }

    private void SliderI(string label, Func<int> get, Action<int> set, int min, int max, string format)
    {
        var value = get();
        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        if (ImGui.SliderInt(label, ref value, min, max, format))
        {
            set(value);
            plugin.SaveConfiguration();
        }
    }

    private void Text(string label, Func<string> get, Action<string> set)
    {
        var value = get();
        ImGui.SetNextItemWidth(UiKit.FieldWidth(260f));
        if (ImGui.InputText(label, ref value, 120))
        {
            set(value);
            plugin.SaveConfiguration();
        }
    }

    private void Colour(string label, Func<Vector4> get, Action<Vector4> set)
    {
        if (UiKit.ColorEdit(label, get(), out var result))
        {
            set(result);
            plugin.SaveConfiguration();
        }
    }

    private void Click(string label, Func<int> get, Action<int> set)
    {
        var labels = new[] { Loc.T("TargetRadar.MouseLeft"), Loc.T("TargetRadar.MouseRight"), Loc.T("TargetRadar.MouseMiddle"), Loc.T("TargetRadar.MouseNone") };
        var value = Math.Clamp(get(), 0, 3);
        ImGui.SetNextItemWidth(160f * UiKit.Scale);
        if (ImGui.Combo(label + "##click" + label, ref value, labels, labels.Length))
        {
            set(value);
            plugin.SaveConfiguration();
        }
    }
}
