using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace C4TChat.Windows;

internal sealed class FriendOnlineToastWindow : Window
{
    private sealed class Toast
    {
        public string Name = string.Empty;
        public string? World;
        public string Shown = string.Empty;
        public bool Favorite;
        public ulong ContentId;
        public long Start;
    }

    private const float FadeMs = 250f;
    private const int MaxToasts = 4;

    private readonly Plugin plugin;
    private readonly List<Toast> toasts = new();

    public FriendOnlineToastWindow(Plugin plugin)
        : base("##c4tFriendToast",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
    }

    internal void Add(string name, string? world, string shown, bool favorite, ulong contentId)
    {
        toasts.RemoveAll(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) && t.World == world);
        toasts.Add(new Toast { Name = name, World = world, Shown = shown, Favorite = favorite, ContentId = contentId, Start = Environment.TickCount64 });
        while (toasts.Count > MaxToasts)
        {
            toasts.RemoveAt(0);
        }

        IsOpen = true;
    }

    private long DurationMs => Math.Clamp(plugin.Configuration.FriendPopupSeconds, 2, 30) * 1000L;

    public override bool DrawConditions()
    {
        var now = Environment.TickCount64;
        toasts.RemoveAll(t => now - t.Start > DurationMs);
        if (toasts.Count == 0)
        {
            IsOpen = false;
            return false;
        }

        return true;
    }

    private float CardHeight => MathF.Round(ImGui.GetTextLineHeight() * 2.6f);

    private float CardWidth => 250f * ImGuiHelpers.GlobalScale;

    public override void PreDraw()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 6f * scale;
        var total = new Vector2(CardWidth, (toasts.Count * (CardHeight + gap)) + gap);
        var chat = plugin.ChatWindowInstance;
        Vector2 pos;
        if (chat.IsOpen && Environment.TickCount64 - chat.LastDrawTick < 1000)
        {
            pos = new Vector2(chat.LastWindowPos.X, chat.LastWindowPos.Y - total.Y);
        }
        else
        {
            var viewport = ImGui.GetMainViewport();
            pos = viewport.WorkPos + new Vector2(20f * scale, viewport.WorkSize.Y * 0.55f);
        }

        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(total, ImGuiCond.Always);
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 6f * scale;
        var now = Environment.TickCount64;
        var drawList = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        var accent = C4tTheme.ActiveMarkerColor(config);
        var height = CardHeight;
        var width = CardWidth;
        var lineHeight = ImGui.GetTextLineHeight();
        var avatarSize = height - (10f * scale);
        var radius = 8f * scale;
        var origin = ImGui.GetWindowPos();

        Toast? dismiss = null;
        for (var i = 0; i < toasts.Count; i++)
        {
            var toast = toasts[i];
            var age = now - toast.Start;
            var alpha = Math.Clamp(MathF.Min(age / FadeMs, (DurationMs - age) / FadeMs), 0f, 1f);
            var slide = (1f - Math.Clamp(age / FadeMs, 0f, 1f)) * 12f * scale;
            var min = origin + new Vector2(slide, gap + (i * (height + gap)));
            var max = min + new Vector2(width, height);

            ImGui.SetCursorScreenPos(min);
            ImGui.InvisibleButton("##toast" + i, new Vector2(width, height));
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                toast.Start = Math.Max(toast.Start, now - DurationMs + 1500);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip(Loc.T("Friends.PopupClickHint"));
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
            {
                plugin.OpenWhisperTab(toast.World != null ? toast.Name + "@" + toast.World : toast.Name);
                dismiss = toast;
            }
            else if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                dismiss = toast;
            }

            var bg = style.Colors[(int)ImGuiCol.WindowBg] with { W = 0.94f * alpha };
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(bg), radius);
            drawList.AddRect(min, max, ImGui.GetColorU32(accent with { W = (hovered ? 0.9f : 0.5f) * alpha }), radius, ImDrawFlags.None, 1.2f * scale);
            drawList.AddRectFilled(min + new Vector2(0f, radius * 0.7f), new Vector2(min.X + (3f * scale), max.Y - (radius * 0.7f)), ImGui.GetColorU32(accent with { W = alpha }));

            var avatarMin = min + new Vector2(9f * scale, (height - avatarSize) / 2f);
            DrawAvatar(drawList, toast, avatarMin, avatarSize, alpha, accent);

            var textX = avatarMin.X + avatarSize + (10f * scale);
            var line1Y = min.Y + (height / 2f) - lineHeight - (1f * scale);
            var line2Y = min.Y + (height / 2f) + (1f * scale);
            drawList.PushClipRect(new Vector2(textX, min.Y), new Vector2(max.X - (8f * scale), max.Y), true);
            var nameColor = toast.Favorite ? config.FavoriteNameColor : style.Colors[(int)ImGuiCol.Text];
            drawList.AddText(new Vector2(textX, line1Y), ImGui.GetColorU32(nameColor with { W = alpha }), toast.Favorite ? "♥ " + toast.Shown : toast.Shown);
            var sub = Loc.T("Friends.PopupOnline") + (toast.World != null ? "  ·  " + toast.World : string.Empty);
            drawList.AddText(new Vector2(textX, line2Y), ImGui.GetColorU32(style.Colors[(int)ImGuiCol.TextDisabled] with { W = alpha }), sub);
            drawList.PopClipRect();
        }

        if (dismiss != null)
        {
            toasts.Remove(dismiss);
        }
    }

    private void DrawAvatar(ImDrawListPtr drawList, Toast toast, Vector2 min, float size, float alpha, Vector4 accent)
    {
        var config = plugin.Configuration;
        var key = toast.World != null ? toast.Name + "@" + toast.World : toast.Name;
        config.CustomAvatars.TryGetValue(key, out var customFile);
        var center = min + new Vector2(size / 2f);
        ImTextureID? texture = null;
        if (toast.World != null || customFile != null)
        {
            texture = plugin.Avatars.Get(key, customFile, config.LodestoneAvatars, toast.Name, toast.World, out _);
        }

        if (texture is { } handle)
        {
            var (uv0, uv1) = plugin.AvatarUv(key, customFile);
            drawList.AddImageRounded(handle, min, min + new Vector2(size), uv0, uv1, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, alpha)), size / 2f);
        }
        else
        {
            drawList.AddCircleFilled(center, size / 2f, ImGui.GetColorU32(accent with { W = 0.25f * alpha }));
            var initial = toast.Name.Length > 0 ? toast.Name[..1].ToUpperInvariant() : "?";
            var textSize = ImGui.CalcTextSize(initial);
            drawList.AddText(center - (textSize / 2f), ImGui.GetColorU32(ImGuiCol.Text, alpha), initial);
        }

        drawList.AddCircle(center, (size / 2f) + 1f, ImGui.GetColorU32(accent with { W = 0.8f * alpha }), 0, 1.5f * ImGuiHelpers.GlobalScale);
    }
}
