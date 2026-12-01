using System.Linq;
using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed unsafe class TargetRadarOverlay : Window, IDisposable
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse
        | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse;

    private readonly Plugin plugin;
    private readonly TargetRadarService service;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IObjectTable objectTable;
    private readonly ITargetManager targetManager;
    private readonly IGameGui gameGui;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private IFontHandle? font;
    private float fontSize;
    private ulong? hoveredObject;
    private TargetRadarService.Entry? contextEntry;
    private bool openContext;

    public TargetRadarOverlay(Plugin plugin, TargetRadarService service, IDalamudPluginInterface pluginInterface, IObjectTable objectTable, ITargetManager targetManager, IGameGui gameGui, IClientState clientState, ICondition condition)
        : base("##KitC4TTargetRadar", BaseFlags)
    {
        this.plugin = plugin;
        this.service = service;
        this.pluginInterface = pluginInterface;
        this.objectTable = objectTable;
        this.targetManager = targetManager;
        this.gameGui = gameGui;
        this.clientState = clientState;
        this.condition = condition;
        ShowCloseButton = false;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        IsOpen = true;
    }

    public bool CustomizationMode { get; set; }

    public void Dispose() => font?.Dispose();

    public override bool DrawConditions()
    {
        var config = plugin.Configuration;
        if (!config.TargetRadarEnabled || !config.TargetRadarOverlayVisible || !clientState.IsLoggedIn)
        {
            return false;
        }

        if (CustomizationMode)
        {
            return true;
        }

        return !clientState.IsGPosing
            && !condition[ConditionFlag.WatchingCutscene]
            && !condition[ConditionFlag.WatchingCutscene78]
            && !condition[ConditionFlag.OccupiedInCutSceneEvent]
            && !condition[ConditionFlag.BetweenAreas];
    }

    public override void PreDraw()
    {
        var config = plugin.Configuration;
        Size = new Vector2(config.TargetRadarWidth, config.TargetRadarHeight);
        SizeCondition = ImGuiCond.FirstUseEver;
        var flags = BaseFlags;
        if (config.TargetRadarLockPosition && !CustomizationMode)
        {
            flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        }

        if (config.TargetRadarClickThrough && !CustomizationMode && !BypassHeld())
        {
            flags |= ImGuiWindowFlags.NoInputs;
        }

        Flags = flags;
        if (font == null || MathF.Abs(fontSize - config.TargetRadarFontSize) > 0.1f)
        {
            font?.Dispose();
            fontSize = config.TargetRadarFontSize;
            var size = fontSize;
            font = pluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(size)));
        }
    }

    private bool BypassHeld()
    {
        var config = plugin.Configuration;
        var io = ImGui.GetIO();
        return (config.TargetRadarBypassCtrl && io.KeyCtrl) || (config.TargetRadarBypassShift && io.KeyShift) || (config.TargetRadarBypassAlt && io.KeyAlt);
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var drawList = ImGui.GetWindowDrawList();
        var palette = C4tTheme.Active(config);
        var opacity = MathF.Max(config.TargetRadarBackgroundOpacity, CustomizationMode ? 0.4f : 0f);
        if (palette != null)
        {
            DrawC4tPanel(drawList, pos, size, palette, opacity);
        }
        else if (opacity > 0.01f)
        {
            drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, opacity)), 6f);
        }

        if (CustomizationMode)
        {
            drawList.AddRect(pos, pos + size, ImGui.GetColorU32(UiKit.Warn), 6f, ImDrawFlags.None, 1.5f);
        }

        hoveredObject = null;
        if (palette != null && opacity > 0.05f)
        {
            DrawC4tHeader(palette);
        }

        using (font?.Push())
        {
            ImGui.SetWindowFontScale(Math.Clamp(config.TargetRadarFontScale, 0.5f, 3f));
            var entries = (CustomizationMode && service.Entries.Count == 0 ? SampleEntries() : service.Entries)
                .OrderByDescending(e => e.TargetingMe)
                .ThenByDescending(e => e.TargetingMe ? e.TargetedAt : e.LastTargeting == default ? e.TargetedAt : e.LastTargeting)
                .ToList();
            foreach (var entry in entries)
            {
                if (service.Hidden.Contains(entry.Name) && !CustomizationMode)
                {
                    continue;
                }

                if (config.TargetRadarOnlyNearby && !entry.InRange && !CustomizationMode)
                {
                    continue;
                }

                DrawEntry(entry);
            }

            ImGui.SetWindowFontScale(1f);
        }

        DrawContext();
        DrawMarkers();
    }

    private void DrawEntry(TargetRadarService.Entry entry)
    {
        var config = plugin.Configuration;
        var text = Format(entry.TargetingMe ? config.TargetRadarCurrentFormat : config.TargetRadarPreviousFormat, entry, entry.Name);
        var color = entry.TargetingMe ? config.TargetRadarTargetColour : config.TargetRadarNoTargetColour;
        var outline = entry.TargetingMe ? config.TargetRadarOutlineColour : config.TargetRadarNoTargetOutlineColour;
        var lineStart = ImGui.GetCursorScreenPos();
        var lineHeight = ImGui.GetTextLineHeight();
        var width = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        ImGui.InvisibleButton("##radar" + entry.ObjectId, new Vector2(width, lineHeight));
        var hovered = ImGui.IsItemHovered();
        var rowPalette = C4tTheme.Active(config);
        if (rowPalette != null && entry.TargetingMe)
        {
            var rowDraw = ImGui.GetWindowDrawList();
            var accent = rowPalette.Second;
            rowDraw.AddRectFilledMultiColor(lineStart - new Vector2(4f, 0f), lineStart + new Vector2(width, lineHeight),
                ImGui.GetColorU32(accent with { W = 0.22f }), ImGui.GetColorU32(accent with { W = 0f }), ImGui.GetColorU32(accent with { W = 0f }), ImGui.GetColorU32(accent with { W = 0.22f }));
            rowDraw.AddRectFilled(lineStart - new Vector2(4f, 0f), lineStart + new Vector2(-1.5f, lineHeight), ImGui.GetColorU32(accent), 1.5f);
        }

        if (hovered || ImGui.IsMouseHoveringRect(lineStart, lineStart + new Vector2(width, lineHeight)))
        {
            hoveredObject = entry.ObjectId;
        }

        if (hovered)
        {
            ImGui.GetWindowDrawList().AddRectFilled(lineStart, lineStart + new Vector2(width, lineHeight), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.08f)), 3f);
            HandleClicks(entry);
        }

        DrawLine(lineStart, color, outline, text, entry);

        if (!config.TargetRadarShowTheirTarget)
        {
            return;
        }

        if (entry.TheirTarget != null && !entry.TargetingMe)
        {
            SubLine(entry, entry.Mutual ? "⇔" : "→", entry.TheirTarget, width, lineHeight);
        }

        for (var i = 0; i < entry.Followers.Count; i++)
        {
            SubLine(entry, entry.FollowersMutual[i] ? "⇔" : "←", entry.Followers[i], width, lineHeight);
        }
    }

    private void SubLine(TargetRadarService.Entry entry, string relation, string name, float width, float lineHeight)
    {
        var config = plugin.Configuration;
        var sub = Format(config.TargetRadarTheirTargetFormat, entry, name, relation);
        var subStart = ImGui.GetCursorScreenPos() + new Vector2(config.TargetRadarTheirTargetIndent, 0f);
        ImGui.Dummy(new Vector2(width, lineHeight));
        DrawLine(subStart, config.TargetRadarTheirTargetColour, config.TargetRadarTheirTargetOutlineColour, sub, entry);
    }

    private static void DrawC4tPanel(ImDrawListPtr drawList, Vector2 pos, Vector2 size, C4tTheme.Palette palette, float opacity)
    {
        var max = pos + size;
        var rounding = 8f;
        if (opacity > 0.01f)
        {
            drawList.AddRectFilled(pos, max, ImGui.GetColorU32(palette.Bg with { W = opacity }), rounding);
            drawList.AddRectFilledMultiColor(pos, new Vector2(max.X, pos.Y + size.Y * 0.5f),
                ImGui.GetColorU32(palette.Accent with { W = 0.10f * opacity }), ImGui.GetColorU32(palette.Accent with { W = 0.03f * opacity }),
                ImGui.GetColorU32(palette.Accent with { W = 0f }), ImGui.GetColorU32(palette.Accent with { W = 0f }));
            for (var i = 4; i >= 1; i--)
            {
                ImGui.GetBackgroundDrawList().AddRect(pos - new Vector2(i), max + new Vector2(i), ImGui.GetColorU32(palette.Accent with { W = 0.06f * opacity * (5 - i) / 4f }), rounding + i, ImDrawFlags.None, 2f);
            }

            drawList.AddRect(pos, max, ImGui.GetColorU32(palette.Accent with { W = 0.45f * MathF.Max(opacity, 0.3f) }), rounding);
        }

        var length = 12f;
        var thickness = 2f;
        var bracket = ImGui.GetColorU32(palette.Second with { W = MathF.Max(opacity, 0.5f) });
        drawList.AddRectFilled(pos, pos + new Vector2(length, thickness), bracket);
        drawList.AddRectFilled(pos, pos + new Vector2(thickness, length), bracket);
        drawList.AddRectFilled(max - new Vector2(length, thickness), max, bracket);
        drawList.AddRectFilled(max - new Vector2(thickness, length), max, bracket);
    }

    private void DrawC4tHeader(C4tTheme.Palette palette)
    {
        var current = 0;
        foreach (var entry in service.Entries)
        {
            if (entry.TargetingMe && !service.Hidden.Contains(entry.Name))
            {
                current++;
            }
        }

        var start = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        using (plugin.NavFont?.Push())
        {
            var title = Loc.T("Nav.TargetRadar").ToUpperInvariant();
            drawList.AddText(start, ImGui.GetColorU32(palette.Glow), title);
            var titleSize = ImGui.CalcTextSize(title);
            var badge = current.ToString();
            var badgeSize = ImGui.CalcTextSize(badge);
            var badgePos = new Vector2(start.X + titleSize.X + 8f, start.Y);
            drawList.AddRectFilled(badgePos - new Vector2(6f, 0f), badgePos + badgeSize + new Vector2(6f, 0f), ImGui.GetColorU32((current > 0 ? palette.Second : palette.Muted) with { W = 0.85f }), badgeSize.Y / 2f);
            drawList.AddText(badgePos, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f)), badge);
            var lineY = start.Y + titleSize.Y + 3f;
            var width = ImGui.GetContentRegionAvail().X;
            drawList.AddRectFilledMultiColor(new Vector2(start.X, lineY), new Vector2(start.X + width, lineY + 1.5f),
                ImGui.GetColorU32(palette.Accent with { W = 0.8f }), ImGui.GetColorU32(palette.Accent with { W = 0f }), ImGui.GetColorU32(palette.Accent with { W = 0f }), ImGui.GetColorU32(palette.Accent with { W = 0.8f }));
            ImGui.Dummy(new Vector2(width, titleSize.Y + 8f));
        }
    }

    private void DrawLine(Vector2 at, Vector4 color, Vector4 outline, string text, TargetRadarService.Entry entry)
    {
        var marker = text.IndexOf('\u0001');
        if (marker < 0)
        {
            OutlinedText(at, color, outline, text);
            return;
        }

        var before = text[..marker];
        var after = text[(marker + 1)..];
        OutlinedText(at, color, outline, before);
        var x = at.X + ImGui.CalcTextSize(before).X;
        var lineHeight = ImGui.GetTextLineHeight();
        var radius = lineHeight * 0.2f;
        var slot = lineHeight * 0.95f;
        var direction = CustomizationMode && Find(entry) == null ? new Vector2(-MathF.Sin(entry.Angle), -MathF.Cos(entry.Angle)) : ScreenDirection(entry);
        if (direction is { } dir && entry.InRange)
        {
            var center = new Vector2(x + slot / 2f, at.Y + lineHeight / 2f);
            var withOutline = plugin.Configuration.TargetRadarFontOutline && outline.W > 0.01f;
            var fill = ImGui.GetColorU32(color);
            var edge = ImGui.GetColorU32(outline);
            switch (plugin.Configuration.TargetRadarDirStyle)
            {
                case 1:
                    DrawChevron(ImGui.GetWindowDrawList(), center, lineHeight * 0.36f, dir, fill, edge, withOutline);
                    break;
                case 2:
                    DrawNeedle(ImGui.GetWindowDrawList(), center, lineHeight * 0.4f, dir, fill, edge, withOutline);
                    break;
                default:
                    DrawCompass(ImGui.GetWindowDrawList(), center, lineHeight * 0.3f, dir, color, edge, withOutline);
                    break;
            }
        }

        OutlinedText(new Vector2(x + slot, at.Y), color, outline, after);
    }

    private void OutlinedText(Vector2 at, Vector4 color, Vector4 outline, string text)
    {
        var drawList = ImGui.GetWindowDrawList();
        if (plugin.Configuration.TargetRadarFontOutline && outline.W > 0.01f)
        {
            var o = ImGui.GetColorU32(outline);
            foreach (var offset in new[] { new Vector2(-1, -1), new Vector2(0, -1), new Vector2(1, -1), new Vector2(-1, 0), new Vector2(1, 0), new Vector2(-1, 1), new Vector2(0, 1), new Vector2(1, 1) })
            {
                drawList.AddText(at + offset, o, text);
            }
        }

        drawList.AddText(at, ImGui.GetColorU32(color), text);
    }

    private string Format(string format, TargetRadarService.Entry entry, string name, string relation = "")
    {
        var config = plugin.Configuration;
        var space = name.IndexOf(' ');
        var first = space > 0 ? name[..space] : name;
        var last = space > 0 ? name[(space + 1)..] : string.Empty;
        var time = entry.TargetingMe ? DateTime.Now : entry.LastTargeting == default ? entry.TargetedAt : entry.LastTargeting;
        return format
            .Replace("%h%", time.ToString("HH"))
            .Replace("%m%", time.ToString("mm"))
            .Replace("%s%", time.ToString("ss"))
            .Replace("%dir%", CustomDirection(entry.Angle, config) ?? "\u0001")
            .Replace("%fn%", first)
            .Replace("%sn%", last)
            .Replace("%n%", name)
            .Replace("%w%", entry.World)
            .Replace("%j%", entry.Job)
            .Replace("%dist%", entry.InRange ? $"{entry.Distance:0}y" : "-")
            .Replace("%d%", relation);
    }

    private static string? CustomDirection(float angle, Configuration config)
    {
        if (string.IsNullOrEmpty(config.TargetRadarDirLeft) && string.IsNullOrEmpty(config.TargetRadarDirRight) && string.IsNullOrEmpty(config.TargetRadarDirBoth))
        {
            return null;
        }

        if (MathF.Abs(MathF.Sin(angle)) < 0.38f)
        {
            return config.TargetRadarDirBoth;
        }

        return angle >= 0f ? config.TargetRadarDirLeft : config.TargetRadarDirRight;
    }

    private Vector2? ScreenDirection(TargetRadarService.Entry entry)
    {
        var me = objectTable.LocalPlayer;
        if (me == null || Find(entry) is not { } other)
        {
            return null;
        }

        var flat = other.Position - me.Position;
        flat.Y = 0f;
        if (flat.LengthSquared() < 0.0001f)
        {
            return null;
        }

        flat = Vector3.Normalize(flat);
        var basePoint = me.Position + new Vector3(0f, 1f, 0f);
        if (gameGui.WorldToScreen(basePoint, out var a) && gameGui.WorldToScreen(basePoint + flat * 1.5f, out var b))
        {
            var d = b - a;
            if (d.LengthSquared() > 0.25f)
            {
                return Vector2.Normalize(d);
            }
        }

        return new Vector2(-MathF.Sin(entry.Angle), -MathF.Cos(entry.Angle));
    }

    private static void DrawCompass(ImDrawListPtr drawList, Vector2 center, float radius, Vector2 direction, Vector4 color, uint outline, bool drawOutline)
    {
        var ring = ImGui.GetColorU32(color with { W = color.W * 0.45f });
        if (drawOutline)
        {
            drawList.AddCircle(center, radius, outline, 32, 3.2f);
        }

        drawList.AddCircle(center, radius, ring, 32, 1.6f);
        var start = MathF.Atan2(direction.Y, direction.X);
        drawList.PathArcTo(center, radius, start - 0.55f, start + 0.55f, 12);
        drawList.PathStroke(ImGui.GetColorU32(color), ImDrawFlags.None, 2.6f);
        var dot = center + direction * radius;
        if (drawOutline)
        {
            drawList.AddCircleFilled(dot, radius * 0.42f + 1.2f, outline);
        }

        drawList.AddCircleFilled(dot, radius * 0.42f, ImGui.GetColorU32(color));
    }

    private static void DrawChevron(ImDrawListPtr drawList, Vector2 center, float size, Vector2 direction, uint fill, uint outline, bool drawOutline)
    {
        var side = new Vector2(-direction.Y, direction.X);
        var tip = center + direction * size;
        var left = center - direction * size * 0.8f + side * size * 0.85f;
        var right = center - direction * size * 0.8f - side * size * 0.85f;
        var notch = center - direction * size * 0.25f;
        if (drawOutline)
        {
            drawList.PathLineTo(tip);
            drawList.PathLineTo(left);
            drawList.PathLineTo(notch);
            drawList.PathLineTo(right);
            drawList.PathStroke(outline, ImDrawFlags.Closed, 3f);
        }

        drawList.AddTriangleFilled(tip, left, notch, fill);
        drawList.AddTriangleFilled(tip, notch, right, fill);
    }

    private static void DrawNeedle(ImDrawListPtr drawList, Vector2 center, float size, Vector2 direction, uint fill, uint outline, bool drawOutline)
    {
        var side = new Vector2(-direction.Y, direction.X);
        var tip = center + direction * size;
        var tail = center - direction * size;
        var a = center + side * size * 0.3f;
        var b = center - side * size * 0.3f;
        if (drawOutline)
        {
            drawList.PathLineTo(tip);
            drawList.PathLineTo(a);
            drawList.PathLineTo(tail);
            drawList.PathLineTo(b);
            drawList.PathStroke(outline, ImDrawFlags.Closed, 3f);
        }

        drawList.AddTriangleFilled(tip, a, b, fill);
        var faint = ImGui.ColorConvertFloat4ToU32(ImGui.ColorConvertU32ToFloat4(fill) with { W = 0.35f });
        drawList.AddTriangleFilled(tail, b, a, faint);
    }

    private void HandleClicks(TargetRadarService.Entry entry)
    {
        var config = plugin.Configuration;
        for (var button = 0; button < 3; button++)
        {
            if (!ImGui.IsMouseClicked((ImGuiMouseButton)button))
            {
                continue;
            }

            if (config.TargetRadarContextClick == button)
            {
                contextEntry = entry;
                openContext = true;
            }

            if (config.TargetRadarTargetClick == button)
            {
                Target(entry);
            }

            if (config.TargetRadarRemoveClick == button)
            {
                service.Remove(entry);
            }

            if (config.TargetRadarPlateClick == button)
            {
                Plate(entry);
            }

            if (config.TargetRadarInspectClick == button)
            {
                Examine(entry);
            }
        }
    }

    private void DrawContext()
    {
        if (openContext)
        {
            openContext = false;
            ImGui.OpenPopup("##radarContext");
        }

        var colors = C4tTheme.PushColors(plugin.Configuration);
        using var style = ImRaii.PushStyle(ImGuiStyleVar.PopupRounding, 8f).Push(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f)).Push(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 3f));
        try
        {
            using var popup = ImRaii.Popup("##radarContext");
            if (!popup || contextEntry == null)
            {
                return;
            }

            DrawContextBody(contextEntry);
        }
        finally
        {
            C4tTheme.PopColors(colors);
        }
    }

    private void DrawContextBody(TargetRadarService.Entry entry)
    {
        var palette = C4tTheme.Active(plugin.Configuration);
        var accent = C4tTheme.Marker(plugin.Configuration);
        var start = ImGui.GetCursorScreenPos();
        using (plugin.NavFont?.Push())
        {
            ImGui.TextColored(palette?.Glow ?? new Vector4(1f, 1f, 1f, 1f), entry.Name);
        }

        if (entry.World.Length > 0)
        {
            ImGui.SameLine(0, 6f);
            ImGui.TextDisabled("@" + entry.World);
        }

        if (entry.Level > 0)
        {
            ImGui.TextDisabled("Lv" + entry.Level);
            ImGui.SameLine(0, 6f);
            ImGui.TextColored(RoleColour(entry.Role), entry.Job);
            if (entry.CompanyTag.Length > 0)
            {
                ImGui.SameLine(0, 6f);
                ImGui.TextDisabled("«" + entry.CompanyTag + "»");
            }

            ImGui.SameLine(0, 10f);
        }

        ImGui.TextDisabled(entry.InRange ? Loc.T("TargetRadar.Distance", $"{entry.Distance:0}") : Loc.T("TargetRadar.OutOfRange"));
        var lineY = ImGui.GetCursorScreenPos().Y + 2f;
        var width = MathF.Max(ImGui.GetContentRegionAvail().X, 200f);
        ImGui.GetWindowDrawList().AddRectFilledMultiColor(new Vector2(start.X, lineY), new Vector2(start.X + width, lineY + 1.5f),
            ImGui.GetColorU32(accent with { W = 0.8f }), ImGui.GetColorU32(accent with { W = 0f }), ImGui.GetColorU32(accent with { W = 0f }), ImGui.GetColorU32(accent with { W = 0.8f }));
        ImGui.Dummy(new Vector2(width, 6f));

        var chat = plugin.C4TChat.Available;
        if (Item(Dalamud.Interface.FontAwesomeIcon.Crosshairs, Loc.T("TargetRadar.ActionTarget"), entry.InRange))
        {
            Target(entry);
        }

        var orbiting = plugin.Camera.OrbitTarget == entry.ObjectId;
        if (Item(Dalamud.Interface.FontAwesomeIcon.SyncAlt, orbiting ? Loc.T("TargetRadar.ActionOrbitStop") : Loc.T("TargetRadar.ActionOrbit"), entry.InRange && plugin.Camera.Enabled && plugin.Camera.HooksReady))
        {
            plugin.Camera.SetOrbit(orbiting ? null : entry.ObjectId);
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.Eye, Loc.T("TargetRadar.ActionFocus"), entry.InRange) && Find(entry) is { } focus)
        {
            targetManager.FocusTarget = focus;
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.CommentDots, Loc.T("TargetRadar.ActionTell"), true))
        {
            if (!chat || !plugin.C4TChat.OpenWhisper(FullName(entry)))
            {
                ImGui.SetClipboardText("/tell " + FullName(entry) + " ");
                plugin.PrintNotice(Loc.T("TargetRadar.TellCopied"));
            }
        }

        Separator();
        if (chat && Item(Dalamud.Interface.FontAwesomeIcon.IdCard, Loc.T("TargetRadar.ActionCard"), true))
        {
            plugin.C4TChat.OpenPlayerCard(entry.Name, entry.World, entry.ContentId);
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.AddressCard, Loc.T("TargetRadar.ActionPlate"), entry.InRange))
        {
            Plate(entry);
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.Search, Loc.T("TargetRadar.ActionExamine"), entry.InRange))
        {
            Examine(entry);
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.MapMarkerAlt, Loc.T("TargetRadar.ActionLocate"), entry.InRange))
        {
            Locate(entry);
        }

        Separator();
        if (Item(Dalamud.Interface.FontAwesomeIcon.Globe, Loc.T("TargetRadar.ActionLodestone"), true))
        {
            OpenUrl("https://eu.finalfantasyxiv.com/lodestone/character/?q=" + Uri.EscapeDataString(entry.Name) + "&worldname=" + Uri.EscapeDataString(entry.World));
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.ChartBar, Loc.T("TargetRadar.ActionTomestone"), true))
        {
            OpenUrl("https://tomestone.gg/search?q=" + Uri.EscapeDataString(entry.Name + " " + entry.World));
        }

        Separator();
        var hidden = service.Hidden.Contains(entry.Name);
        if (Item(hidden ? Dalamud.Interface.FontAwesomeIcon.Eye : Dalamud.Interface.FontAwesomeIcon.EyeSlash, hidden ? Loc.T("TargetRadar.ActionShow") : Loc.T("TargetRadar.ActionHide"), true))
        {
            if (hidden)
            {
                service.Hidden.Remove(entry.Name);
                plugin.Configuration.TargetRadarHidden.Remove(entry.Name);
            }
            else
            {
                service.Hidden.Add(entry.Name);
                plugin.Configuration.TargetRadarHidden.Add(entry.Name);
            }

            plugin.SaveConfiguration();
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.Times, Loc.T("TargetRadar.ActionRemove"), true))
        {
            service.Remove(entry);
        }

        if (Item(Dalamud.Interface.FontAwesomeIcon.Ban, Loc.T("TargetRadar.ActionBlacklist"), true, UiKit.Bad))
        {
            ChatSender.Send("/blist add " + FullName(entry));
        }
    }

    private static void Separator()
    {
        ImGui.Dummy(new Vector2(0f, 2f));
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.GetWindowDrawList().AddLine(pos, pos + new Vector2(width, 0f), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.08f)));
        ImGui.Dummy(new Vector2(0f, 3f));
    }

    private bool Item(Dalamud.Interface.FontAwesomeIcon icon, string label, bool enabled, Vector4? colour = null)
    {
        var accent = C4tTheme.Marker(plugin.Configuration);
        var height = ImGui.GetTextLineHeight() + 6f;
        var width = MathF.Max(ImGui.GetContentRegionAvail().X, 200f);
        var pos = ImGui.GetCursorScreenPos();
        bool clicked;
        using (ImRaii.Disabled(!enabled))
        {
            clicked = ImGui.InvisibleButton("##ctx" + label, new Vector2(width, height));
        }

        var hovered = enabled && ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        if (hovered)
        {
            drawList.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(accent with { W = 0.16f }), 4f);
            drawList.AddRect(pos, pos + new Vector2(width, height), ImGui.GetColorU32(accent with { W = 0.85f }), 4f, ImDrawFlags.None, 1.5f);
        }

        var textColour = !enabled ? UiKit.Muted : colour ?? ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        using (ImRaii.PushFont(Dalamud.Interface.UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            var glyphSize = ImGui.CalcTextSize(glyph);
            drawList.AddText(pos + new Vector2(8f + (16f - glyphSize.X) / 2f, (height - glyphSize.Y) / 2f), ImGui.GetColorU32(hovered ? accent : enabled ? UiKit.Muted : UiKit.Muted with { W = 0.4f }), glyph);
        }

        drawList.AddText(pos + new Vector2(32f, (height - ImGui.GetTextLineHeight()) / 2f), ImGui.GetColorU32(textColour), label);
        if (clicked)
        {
            ImGui.CloseCurrentPopup();
        }

        return clicked;
    }

    private static string FullName(TargetRadarService.Entry entry) => entry.World.Length > 0 ? entry.Name + "@" + entry.World : entry.Name;

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }

    private static Vector4 RoleColour(byte role) => role switch
    {
        1 => new Vector4(0.35f, 0.6f, 1f, 1f),
        4 => new Vector4(0.4f, 0.9f, 0.45f, 1f),
        2 or 3 => new Vector4(1f, 0.45f, 0.45f, 1f),
        _ => new Vector4(0.8f, 0.8f, 0.8f, 1f),
    };

    private Dalamud.Game.ClientState.Objects.Types.IGameObject? Find(TargetRadarService.Entry entry) => objectTable.SearchById(entry.ObjectId);

    private void Target(TargetRadarService.Entry entry)
    {
        if (Find(entry) is { } obj)
        {
            targetManager.Target = obj;
        }
    }

    private void Plate(TargetRadarService.Entry entry)
    {
        if (Find(entry) is { } obj)
        {
            AgentCharaCard.Instance()->OpenCharaCard((GameObject*)obj.Address);
        }
    }

    private void Examine(TargetRadarService.Entry entry)
    {
        if (Find(entry) is { } obj)
        {
            AgentInspect.Instance()->ExamineCharacter(obj.EntityId, false);
        }
    }

    private void Locate(TargetRadarService.Entry entry)
    {
        if (Find(entry) is not { } obj)
        {
            return;
        }

        try
        {
            var payload = new MapLinkPayload(clientState.TerritoryType, clientState.MapId, (int)(obj.Position.X * 1000f), (int)(obj.Position.Z * 1000f));
            gameGui.OpenMapWithMapLink(payload);
        }
        catch (Exception)
        {
        }
    }

    private void DrawMarkers()
    {
        var config = plugin.Configuration;
        if (config.TargetRadarMarkerSize <= 0f)
        {
            return;
        }

        var drawList = ImGui.GetBackgroundDrawList();
        foreach (var entry in service.Entries)
        {
            var isHovered = hoveredObject == entry.ObjectId;
            if (!entry.InRange || service.Hidden.Contains(entry.Name) || (!entry.TargetingMe && !isHovered))
            {
                continue;
            }

            if (config.TargetRadarMarkerOnHoverOnly && !isHovered)
            {
                continue;
            }

            if (Find(entry) is not { } obj)
            {
                continue;
            }

            if (!gameGui.WorldToScreen(obj.Position + new Vector3(0f, 2.3f, 0f), out var screen))
            {
                continue;
            }

            var s = config.TargetRadarMarkerSize * 4f;
            var color = ImGui.GetColorU32(config.TargetRadarMarkerColour);
            drawList.AddTriangleFilled(screen + new Vector2(-s, -s * 1.2f), screen + new Vector2(s, -s * 1.2f), screen, color);
            drawList.AddTriangle(screen + new Vector2(-s, -s * 1.2f), screen + new Vector2(s, -s * 1.2f), screen, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.8f)), 1.5f);
        }
    }

    private static List<TargetRadarService.Entry> SampleEntries() => new()
    {
        new TargetRadarService.Entry { Name = "Mira Valen", World = "Shiva", TargetedAt = DateTime.Now, TargetingMe = true, InRange = true, Distance = 6f, Angle = 0.6f, Job = "BRD" },
        new TargetRadarService.Entry { Name = "Kaito Arashi", World = "Odin", TargetedAt = DateTime.Now.AddMinutes(-3), TargetingMe = false, InRange = true, Distance = 18f, Angle = -1.4f, TheirTarget = "Nyx Moonveil", Job = "DRG" },
    };
}
