using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows;

internal static class UiKit
{
    public static readonly Vector4 Good = new(0.4f, 0.9f, 0.5f, 1f);
    public static readonly Vector4 Warn = new(1f, 0.8f, 0.3f, 1f);
    public static readonly Vector4 Bad = new(1f, 0.45f, 0.45f, 1f);

    private static Plugin? plugin;

    public static void Init(Plugin owner) => plugin = owner;

    public static float Scale => ImGuiHelpers.GlobalScale;

    public static Vector4 Accent => plugin != null ? C4tTheme.Marker(plugin.Configuration) : new Vector4(0.4f, 0.7f, 1f, 1f);

    public static Vector4 Glow => plugin != null && C4tTheme.Active(plugin.Configuration) is { } p ? p.Glow : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];

    public static Vector4 Muted => ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];

    public static void PageHeader(FontAwesomeIcon icon, string title, string? description = null)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Accent, icon.ToIconString());
        }

        ImGui.SameLine(0, 8f * Scale);
        using (plugin?.HeadingFont?.Push())
        {
            var y = ImGui.GetCursorPosY();
            ImGui.SetCursorPosY(y - 4f * Scale);
            ImGui.TextColored(Glow, title);
        }

        if (!string.IsNullOrEmpty(description))
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Muted))
            {
                ImGui.TextWrapped(description);
            }
        }

        AccentLine();
    }

    public static void Section(string title)
    {
        ImGui.Spacing();
        using (plugin?.NavFont?.Push())
        {
            ImGui.TextColored(Accent, title.ToUpperInvariant());
        }

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var y = (min.Y + max.Y) / 2f;
        if (right > max.X + 12f)
        {
            ImGui.GetWindowDrawList().AddLine(new Vector2(max.X + 8f * Scale, y), new Vector2(right, y), ImGui.GetColorU32(Accent with { W = 0.25f }));
        }

        ImGui.Spacing();
    }

    public static void AccentLine()
    {
        ImGui.Spacing();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var drawList = ImGui.GetWindowDrawList();
        var strong = ImGui.GetColorU32(Accent with { W = 0.7f });
        var faint = ImGui.GetColorU32(Accent with { W = 0f });
        drawList.AddRectFilledMultiColor(pos, pos + new Vector2(width, 2f * Scale), strong, faint, faint, strong);
        ImGui.Dummy(new Vector2(width, 2f * Scale));
        ImGui.Spacing();
    }

    public static bool Toggle(string label, ref bool value, string? tooltip = null)
    {
        var height = ImGui.GetFrameHeight() * 0.85f;
        var width = height * 1.9f;
        var pos = ImGui.GetCursorScreenPos();
        var labelSize = ImGui.CalcTextSize(label.Split("##")[0]);
        var clicked = ImGui.InvisibleButton(label, new Vector2(width + 8f * Scale + labelSize.X, MathF.Max(height, labelSize.Y)));
        if (clicked)
        {
            value = !value;
        }

        var hovered = ImGui.IsItemHovered();
        var disabled = ImGui.GetStyle().Alpha < 0.99f;
        var drawList = ImGui.GetWindowDrawList();
        var trackTop = pos + new Vector2(0f, (ImGui.GetItemRectSize().Y - height) / 2f);
        var track = value ? Accent with { W = hovered ? 1f : 0.85f } : ImGui.GetStyle().Colors[(int)(hovered ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg)];
        drawList.AddRectFilled(trackTop, trackTop + new Vector2(width, height), ImGui.GetColorU32(track), height / 2f);
        drawList.AddRect(trackTop, trackTop + new Vector2(width, height), ImGui.GetColorU32(Accent with { W = 0.35f }), height / 2f);
        var radius = height / 2f - 2f * Scale;
        var knobX = value ? trackTop.X + width - height / 2f : trackTop.X + height / 2f;
        drawList.AddCircleFilled(new Vector2(knobX, trackTop.Y + height / 2f), radius, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, disabled ? 0.5f : 1f)));
        var textPos = pos + new Vector2(width + 8f * Scale, (ImGui.GetItemRectSize().Y - labelSize.Y) / 2f);
        drawList.AddText(textPos, ImGui.GetColorU32(ImGuiCol.Text), label.Split("##")[0]);

        if (tooltip != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(tooltip);
        }

        return clicked;
    }

    public static void Hint(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
        {
            ImGui.TextWrapped(text);
        }
    }

    public static void Callout(FontAwesomeIcon icon, Vector4 color, string text)
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var drawList = ImGui.GetWindowDrawList();
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.Indent(10f * Scale);
        ImGui.Dummy(new Vector2(0f, 2f * Scale));
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(color, icon.ToIconString());
        }

        ImGui.SameLine(0, 8f * Scale);
        using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + width - 40f * Scale))
        {
            ImGui.TextUnformatted(text);
        }

        ImGui.Dummy(new Vector2(0f, 2f * Scale));
        ImGui.Unindent(10f * Scale);
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y);
        drawList.ChannelsSetCurrent(0);
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(color with { W = 0.08f }), 6f * Scale);
        drawList.AddRectFilled(start, new Vector2(start.X + 3f * Scale, end.Y), ImGui.GetColorU32(color with { W = 0.8f }), 2f * Scale);
        drawList.ChannelsMerge();
        ImGui.Spacing();
    }

    public static void HelpMarker(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            using (ImRaii.Tooltip())
            {
                using (ImRaii.TextWrapPos(ImGui.GetFontSize() * 30f))
                {
                    ImGui.TextUnformatted(text);
                }
            }
        }
    }

    public static void Status(string? message, bool error)
    {
        if (message == null)
        {
            return;
        }

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(error ? Bad : Good, (error ? FontAwesomeIcon.ExclamationCircle : FontAwesomeIcon.CheckCircle).ToIconString());
        }

        ImGui.SameLine();
        ImGui.TextColored(error ? Bad : Good, message);
    }

    public static bool ColorEdit(string label, Vector4 current, out Vector4 result)
    {
        result = current;
        return ImGui.ColorEdit4(label, ref result, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.AlphaBar);
    }

    public static string Ellipsize(string text, float width)
    {
        if (width <= 0f)
        {
            return string.Empty;
        }

        if (ImGui.CalcTextSize(text).X <= width)
        {
            return text;
        }

        const string ellipsis = "…";
        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid]).X + ImGui.CalcTextSize(ellipsis).X <= width)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return text[..low].TrimEnd() + ellipsis;
    }

    public static void FitText(ImDrawListPtr drawList, Vector2 at, float right, uint color, string text) =>
        drawList.AddText(at, color, Ellipsize(text, right - at.X));

    public static void SameLineIfFits(float width)
    {
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < width)
        {
            ImGui.NewLine();
        }
    }

    public static int Segmented(string id, string[] labels, int active)
    {
        var padding = new Vector2(12f, 5f) * Scale;
        var height = ImGui.GetTextLineHeight() + padding.Y * 2f;
        var widths = new float[labels.Length];
        var total = 4f * Scale;
        for (var i = 0; i < labels.Length; i++)
        {
            widths[i] = ImGui.CalcTextSize(labels[i]).X + padding.X * 2f;
            total += widths[i];
        }

        var start = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var boxMax = start + new Vector2(total, height + 4f * Scale);
        drawList.AddRectFilled(start, boxMax, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.3f)), (height + 4f * Scale) / 2f);
        drawList.AddRect(start, boxMax, ImGui.GetColorU32(Accent with { W = 0.25f }), (height + 4f * Scale) / 2f);
        var clicked = -1;
        var x = start.X + 2f * Scale;
        for (var i = 0; i < labels.Length; i++)
        {
            var min = new Vector2(x, start.Y + 2f * Scale);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton(id + i, new Vector2(widths[i], height)))
            {
                clicked = i;
            }

            var hovered = ImGui.IsItemHovered();
            if (i == active || hovered)
            {
                drawList.AddRectFilled(min, min + new Vector2(widths[i], height), ImGui.GetColorU32(i == active ? Accent with { W = 0.55f } : Accent with { W = 0.15f }), height / 2f);
            }

            drawList.AddText(min + padding, ImGui.GetColorU32(i == active ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted), labels[i]);
            x += widths[i];
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(boxMax - start);
        return clicked;
    }

    public static float FieldWidth(float preferred) => MathF.Min(preferred * Scale, MathF.Max(80f * Scale, ImGui.GetContentRegionAvail().X - 160f * Scale));

    public static bool DangerButton(FontAwesomeIcon icon, string label)
    {
        using (ImRaii.PushColor(ImGuiCol.Button, Bad with { W = 0.18f }))
        using (ImRaii.PushColor(ImGuiCol.ButtonHovered, Bad with { W = 0.35f }))
        using (ImRaii.PushColor(ImGuiCol.ButtonActive, Bad with { W = 0.5f }))
        {
            return Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(icon, label);
        }
    }

    public static bool ConfirmPopup(string id, string text, string confirmLabel)
    {
        var confirmed = false;
        using var popup = ImRaii.Popup(id);
        if (!popup)
        {
            return false;
        }

        ImGui.TextUnformatted(text);
        ImGui.Spacing();
        if (DangerButton(FontAwesomeIcon.TrashAlt, confirmLabel))
        {
            confirmed = true;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("Common.Cancel")))
        {
            ImGui.CloseCurrentPopup();
        }

        return confirmed;
    }
}
