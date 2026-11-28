using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed class OutfitEditor
{
    private static readonly byte[] LeftSlots = { 1, 3, 4, 5, 7, 8 };
    private static readonly byte[] RightSlots = { 2, 9, 10, 11, 12, 14 };

    private readonly Plugin plugin;
    private readonly WardrobeService service;
    private readonly PreviewTextureCache textureCache;
    private readonly string previewRoot;
    private readonly Dictionary<Guid, string?> previewCache = new();

    private Draft? draft;
    private string pieceSearch = string.Empty;
    private byte pickSlot;
    private bool openPicker;
    private bool confirmClose;

    public OutfitEditor(Plugin plugin, WardrobeService service, PreviewTextureCache textureCache, string previewRoot)
    {
        this.plugin = plugin;
        this.service = service;
        this.textureCache = textureCache;
        this.previewRoot = previewRoot;
    }

    public event Action<Guid?, Guid?>? Saved;

    public Func<IReadOnlyList<(Guid Id, string Name)>>? BaseLooks { get; set; }

    private static float S => ImGuiHelpers.GlobalScale;

    public bool Active => draft != null;

    public Guid? EditingId => draft?.Original;

    private sealed class Draft
    {
        public Guid? Original;
        public string Name = string.Empty;
        public readonly Dictionary<byte, DesignBuilder.DesignItem> Items = new();
        public readonly List<WardrobeMod> Mods = new();
        public Guid? BaseLook;
        public bool Dirty;
        public string? Error;
    }

    public void OpenNew()
    {
        draft = new Draft { Name = Loc.T("Pieces.DraftName"), Dirty = true, BaseLook = plugin.DefaultBaseLook() };
    }

    public bool OpenExisting(Guid id, string displayName)
    {
        var loaded = plugin.Designs.Load(id);
        if (loaded == null)
        {
            return false;
        }

        var next = new Draft { Original = id, Name = displayName, BaseLook = loaded.BaseLook };
        foreach (var item in loaded.Items)
        {
            next.Items[item.Slot] = item;
        }

        next.Mods.AddRange(loaded.Mods);
        draft = next;
        return true;
    }

    public void Close() => draft = null;

    public void DetachFromOriginal()
    {
        if (draft != null)
        {
            draft.Original = null;
            draft.Dirty = true;
        }
    }

    public void Draw(float height)
    {
        if (draft == null)
        {
            return;
        }

        previewCache.Clear();
        var frameMin = ImGui.GetCursorScreenPos();
        var frameMax = frameMin + new Vector2(ImGui.GetContentRegionAvail().X, height);
        var edit = UiKit.Warn;
        var outer = ImGui.GetWindowDrawList();
        outer.AddRectFilled(frameMin, frameMax, ImGui.GetColorU32(edit with { W = 0.04f }), 10f * S);
        outer.AddRect(frameMin, frameMax, ImGui.GetColorU32(edit with { W = 0.55f }), 10f * S, ImDrawFlags.None, 1.5f);
        var bannerMax = new Vector2(frameMax.X, frameMin.Y + ImGui.GetTextLineHeight() + 10f * S);
        outer.AddRectFilled(frameMin, bannerMax, ImGui.GetColorU32(edit with { W = 0.18f }), 10f * S, ImDrawFlags.RoundCornersTop);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            outer.AddText(frameMin + new Vector2(12f * S, 5f * S), ImGui.GetColorU32(edit), FontAwesomeIcon.PencilAlt.ToIconString());
        }

        outer.AddText(frameMin + new Vector2(34f * S, 5f * S), ImGui.GetColorU32(edit), Loc.T("Outfit.EditMode").ToUpperInvariant());
        ImGui.SetCursorScreenPos(new Vector2(frameMin.X + 12f * S, bannerMax.Y + 10f * S));
        using var child = ImRaii.Child("##outfitEditor", new Vector2(frameMax.X - frameMin.X - 24f * S, frameMax.Y - bannerMax.Y - 20f * S), false);
        if (!child)
        {
            return;
        }

        DrawHeader();
        ImGui.Spacing();
        DrawSlots();
        UiKit.Section(Loc.T("Outfit.ModsHeader"));
        DrawMods();
        ImGui.Spacing();
        UiKit.Hint(Loc.T("Outfit.Hint"));
        DrawPiecePicker();
        DrawCloseConfirm();
    }

    private void DrawHeader()
    {
        var d = draft!;
        using (plugin.NavFont?.Push())
        {
            ImGui.TextColored(UiKit.Glow, (d.Original == null ? Loc.T("Outfit.New") : Loc.T("Outfit.Edit")).ToUpperInvariant());
        }

        if (d.Dirty)
        {
            ImGui.SameLine(0, 12f * S);
            ImGui.TextColored(UiKit.Warn, "● " + Loc.T("Outfit.Unsaved"));
        }

        ImGui.SetNextItemWidth(MathF.Min(360f * S, ImGui.GetContentRegionAvail().X));
        if (ImGui.InputTextWithHint("##outfitName", Loc.T("Pieces.DraftNameHint"), ref d.Name, 80))
        {
            d.Dirty = true;
        }

        var canSave = d.Dirty && !string.IsNullOrWhiteSpace(d.Name) && d.Items.Count > 0;
        using (ImRaii.Disabled(!canSave))
        using (ImRaii.PushColor(ImGuiCol.Button, UiKit.Accent with { W = 0.7f }))
        using (ImRaii.PushColor(ImGuiCol.ButtonHovered, UiKit.Accent with { W = 0.9f }))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Save, Loc.T("Outfit.Save")))
            {
                Save();
            }
        }

        UiKit.SameLineIfFits(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Magic, Loc.T("Outfit.TryOn")));
        using (ImRaii.Disabled(d.Items.Count == 0))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Magic, Loc.T("Outfit.TryOn")))
            {
                TryOn();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(Loc.T("Outfit.TryOnTooltip"));
        }

        UiKit.SameLineIfFits(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Times, Loc.T("Outfit.Close")));
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Times, d.Dirty ? Loc.T("Outfit.Discard") : Loc.T("Outfit.Close")))
        {
            if (d.Dirty && d.Original != null)
            {
                confirmClose = true;
            }
            else
            {
                draft = null;
                return;
            }
        }

        if (d.Error != null)
        {
            UiKit.Status(d.Error, true);
        }

        ImGui.Spacing();
        var looks = BaseLooks?.Invoke() ?? Array.Empty<(Guid, string)>();
        var current = d.BaseLook is { } chosen ? looks.FirstOrDefault(l => l.Id == chosen).Name ?? Loc.T("Outfit.BaseMissing") : Loc.T("Outfit.NoBase");
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiKit.Accent, FontAwesomeIcon.UserAlt.ToIconString());
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Loc.T("Outfit.BaseLabel"));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(MathF.Min(260f * S, ImGui.GetContentRegionAvail().X));
        using (var combo = ImRaii.Combo("##outfitBase", current))
        {
            if (combo)
            {
                if (ImGui.Selectable(Loc.T("Outfit.NoBase"), d.BaseLook == null))
                {
                    d.BaseLook = null;
                    d.Dirty = true;
                }

                foreach (var (lookId, lookName) in looks)
                {
                    if (ImGui.Selectable(lookName + "##base" + lookId, d.BaseLook == lookId))
                    {
                        d.BaseLook = lookId;
                        d.Dirty = true;
                    }
                }
            }
        }

        UiKit.HelpMarker(Loc.T("Outfit.BaseTooltip"));
    }

    private void DrawSlots()
    {
        var spacing = 10f * S;
        var width = (ImGui.GetContentRegionAvail().X - spacing) / 2f;
        var height = ImGui.GetTextLineHeight() * 2f + 26f * S;
        for (var row = 0; row < LeftSlots.Length; row++)
        {
            SlotRow(LeftSlots[row], new Vector2(width, height));
            ImGui.SameLine(0, spacing);
            SlotRow(RightSlots[row], new Vector2(width, height));
            if (row == 0)
            {
                ImGui.Dummy(new Vector2(0, 6f * S));
            }
        }
    }

    private void SlotRow(byte slot, Vector2 size)
    {
        var d = draft!;
        var has = d.Items.TryGetValue(slot, out var item);
        var piece = has ? FindPiece(item!) : null;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##outfitSlot" + slot, size);
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        var rounding = 8f * S;
        var accent = has ? piece != null ? UiKit.Good : UiKit.Accent : UiKit.Muted with { W = 0.4f };
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, hovered ? 0.07f : 0.035f)), rounding);
        drawList.AddRectFilled(pos, new Vector2(pos.X + 3f * S, pos.Y + size.Y), ImGui.GetColorU32(accent), rounding, ImDrawFlags.RoundCornersLeft);

        var iconSize = size.Y - 14f * S;
        var iconPos = pos + new Vector2(10f * S, 7f * S);
        drawList.AddRectFilled(iconPos, iconPos + new Vector2(iconSize), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.4f)), 6f * S);
        if (piece != null && Texture(piece.Id) is { } own)
        {
            var aspect = (float)own.Width / own.Height;
            var uv0 = aspect > 1f ? new Vector2((1f - 1f / aspect) / 2f, 0f) : new Vector2(0f, (1f - aspect) / 2f);
            drawList.AddImageRounded(own.Handle, iconPos, iconPos + new Vector2(iconSize), uv0, Vector2.One - uv0, 0xFFFFFFFF, 6f * S);
        }
        else if (has && plugin.GameIcon(service.ItemIcon(slot, item!.ItemId)) is { } icon)
        {
            drawList.AddImageRounded(icon, iconPos, iconPos + new Vector2(iconSize), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6f * S);
        }
        else
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = WardrobeTab.SlotIcon(slot).ToIconString();
                var glyphSize = ImGui.CalcTextSize(glyph);
                drawList.AddText(iconPos + (new Vector2(iconSize) - glyphSize) / 2f, ImGui.GetColorU32(UiKit.Muted with { W = 0.5f }), glyph);
            }
        }

        var x = iconPos.X + iconSize + 10f * S;
        var right = pos.X + size.X - 10f * S - (has ? ImGui.GetFrameHeight() + 6f * S : 0f);
        var y = pos.Y + 8f * S;
        UiKit.FitText(drawList, new Vector2(x, y), right, ImGui.GetColorU32(UiKit.Muted), WardrobeTab.SlotName(slot).ToUpperInvariant());
        y += ImGui.GetTextLineHeight() + 2f * S;
        var title = !has ? Loc.T("Outfit.NotIncluded") : piece?.Name ?? service.ItemName(slot, item!.ItemId);
        UiKit.FitText(drawList, new Vector2(x, y), right, ImGui.GetColorU32(!has ? UiKit.Muted : piece != null ? UiKit.Good : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), title);

        var removeHovered = false;
        if (has)
        {
            var buttonMin = new Vector2(pos.X + size.X - 10f * S - ImGui.GetFrameHeight(), pos.Y + (size.Y - ImGui.GetFrameHeight()) / 2f);
            removeHovered = hovered && ImGui.IsMouseHoveringRect(buttonMin, buttonMin + new Vector2(ImGui.GetFrameHeight()));
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = FontAwesomeIcon.Times.ToIconString();
                var glyphSize = ImGui.CalcTextSize(glyph);
                drawList.AddText(buttonMin + (new Vector2(ImGui.GetFrameHeight()) - glyphSize) / 2f, ImGui.GetColorU32(removeHovered ? UiKit.Bad : UiKit.Muted), glyph);
            }
        }

        if (hovered)
        {
            ImGui.SetTooltip(removeHovered ? Loc.T("Outfit.RemoveSlot") : Loc.T("Outfit.PickTooltip"));
        }

        if (!clicked)
        {
            return;
        }

        if (removeHovered)
        {
            RemoveSlot(slot);
            return;
        }

        pickSlot = slot;
        pieceSearch = string.Empty;
        openPicker = true;
    }

    private void DrawPiecePicker()
    {
        if (openPicker)
        {
            openPicker = false;
            ImGui.OpenPopup("##outfitPicker");
        }

        ImGui.SetNextWindowSize(new Vector2(560f * S, 0f));
        using var popup = ImRaii.Popup("##outfitPicker");
        if (!popup || draft == null)
        {
            return;
        }

        using (plugin.NavFont?.Push())
        {
            ImGui.TextColored(UiKit.Glow, WardrobeTab.SlotName(pickSlot).ToUpperInvariant());
        }

        var pieces = plugin.Configuration.WardrobePieces.Where(p => p.Slot == pickSlot && p.ItemId != 0).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (pieces.Count > 6)
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing())
            {
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.InputTextWithHint("##outfitPieceSearch", Loc.T("Pieces.Search"), ref pieceSearch, 60);
        }

        var worn = service.CurrentItem(pickSlot);
        if (worn is { ItemId: not 0 } now)
        {
            ImGui.TextDisabled(Loc.T("Pieces.WearingNow").ToUpperInvariant());
            using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Good))
            {
                if (ImGui.Selectable(service.ItemName(pickSlot, now.ItemId) + "##pickWorn"))
                {
                    SetSlot(new DesignBuilder.DesignItem(pickSlot, now.ItemId, now.Stain1, now.Stain2), null);
                    ImGui.CloseCurrentPopup();
                }
            }

            ImGui.Separator();
        }

        ImGui.TextDisabled(Loc.T("Outfit.FromWardrobe").ToUpperInvariant());
        if (pieces.Count == 0)
        {
            UiKit.Hint(Loc.T("Outfit.NoPieces"));
        }

        var visible = pieces.Where(p => pieceSearch.Length == 0 || p.Name.Contains(pieceSearch, StringComparison.OrdinalIgnoreCase)).ToList();
        var cardWidth = 120f * S;
        var cardHeight = cardWidth * 4f / 3f + ImGui.GetTextLineHeight() + 14f * S;
        var spacing = 8f * S;
        var columns = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + spacing) / (cardWidth + spacing)));
        var rows = (visible.Count + columns - 1) / columns;
        var listHeight = MathF.Min(2.2f * (cardHeight + spacing), rows * (cardHeight + spacing) + 4f * S);
        using (var list = ImRaii.Child("##outfitPieceList", new Vector2(-1, MathF.Max(listHeight, 1f)), false))
        {
            var current = draft.Items.TryGetValue(pickSlot, out var chosen) ? FindPiece(chosen) : null;
            for (var i = 0; i < visible.Count; i++)
            {
                if (i % columns != 0)
                {
                    ImGui.SameLine(0, spacing);
                }

                if (PieceCard(visible[i], new Vector2(cardWidth, cardHeight), visible[i] == current))
                {
                    SetSlot(new DesignBuilder.DesignItem(visible[i].Slot, visible[i].ItemId, visible[i].Stain1, visible[i].Stain2), visible[i]);
                    ImGui.CloseCurrentPopup();
                }
            }
        }
    }

    private bool PieceCard(WardrobePiece piece, Vector2 size, bool chosen)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##pickCard" + piece.Id, size);
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        var imageMax = new Vector2(pos.X + size.X, pos.Y + size.X * 4f / 3f);
        var rounding = 8f * S;
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, hovered ? 0.08f : 0.04f)), rounding);
        drawList.AddRectFilled(pos, imageMax, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f)), rounding, ImDrawFlags.RoundCornersTop);
        if (Texture(piece.Id) is { } texture)
        {
            var box = imageMax - pos;
            var imageAspect = (float)texture.Width / texture.Height;
            var boxAspect = box.X / box.Y;
            Vector2 uv0;
            Vector2 uv1;
            if (imageAspect > boxAspect)
            {
                var visible = boxAspect / imageAspect;
                uv0 = new Vector2((1f - visible) / 2f, 0f);
                uv1 = new Vector2(1f - (1f - visible) / 2f, 1f);
            }
            else
            {
                var visible = imageAspect / boxAspect;
                uv0 = new Vector2(0f, (1f - visible) / 2f);
                uv1 = new Vector2(1f, (1f - visible) / 2f + visible);
            }

            drawList.AddImageRounded(texture.Handle, pos, imageMax, uv0, uv1, 0xFFFFFFFF, rounding, ImDrawFlags.RoundCornersTop);
        }
        else if (plugin.GameIcon(service.ItemIcon(piece.Slot, piece.ItemId)) is { } icon)
        {
            var side = MathF.Min(size.X * 0.55f, 64f * S);
            var at = (pos + imageMax) / 2f - new Vector2(side / 2f);
            drawList.AddImageRounded(icon, at, at + new Vector2(side), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6f * S);
        }

        if (piece.Mods.Count > 0)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var puzzle = FontAwesomeIcon.PuzzlePiece.ToIconString();
                var puzzleSize = ImGui.CalcTextSize(puzzle);
                var badge = new Vector2(pos.X + size.X - puzzleSize.X - 12f * S, pos.Y + 6f * S);
                drawList.AddRectFilled(badge - new Vector2(4f) * S, badge + puzzleSize + new Vector2(4f) * S, ImGui.GetColorU32(UiKit.Accent with { W = 0.8f }), 6f * S);
                drawList.AddText(badge, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f)), puzzle);
            }
        }

        UiKit.FitText(drawList, new Vector2(pos.X + 8f * S, imageMax.Y + 6f * S), pos.X + size.X - 6f * S, ImGui.GetColorU32(chosen ? UiKit.Good : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), piece.Name);
        var border = chosen ? UiKit.Good : hovered ? UiKit.Warn : new Vector4(1f, 1f, 1f, 0.08f);
        drawList.AddRect(pos, pos + size, ImGui.GetColorU32(border), rounding, ImDrawFlags.None, chosen || hovered ? 2f : 1f);
        if (hovered)
        {
            ImGui.SetTooltip(piece.Name + "\n" + service.ItemName(piece.Slot, piece.ItemId) + (piece.Mods.Count > 0 ? "\n" + string.Join("\n", piece.Mods.Select(m => "• " + m.Name)) : string.Empty));
        }

        return clicked;
    }

    private void SetSlot(DesignBuilder.DesignItem item, WardrobePiece? piece)
    {
        var d = draft!;
        RemoveSlot(item.Slot);
        d.Items[item.Slot] = item;
        if (piece != null)
        {
            foreach (var mod in piece.Mods)
            {
                if (d.Mods.All(m => !string.Equals(m.Directory, mod.Directory, StringComparison.OrdinalIgnoreCase)))
                {
                    d.Mods.Add(new WardrobeMod { Directory = mod.Directory, Name = mod.Name, Priority = mod.Priority, Settings = mod.Settings.ToDictionary(k => k.Key, v => new List<string>(v.Value)) });
                }
            }
        }

        d.Dirty = true;
    }

    private void RemoveSlot(byte slot)
    {
        var d = draft!;
        if (!d.Items.Remove(slot, out var old))
        {
            return;
        }

        if (FindPiece(old) is { } piece)
        {
            var stillUsed = d.Items.Values.Select(FindPiece).Where(p => p != null).SelectMany(p => p!.Mods).Select(m => m.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);
            d.Mods.RemoveAll(m => piece.Mods.Any(pm => string.Equals(pm.Directory, m.Directory, StringComparison.OrdinalIgnoreCase)) && !stillUsed.Contains(m.Directory));
        }

        d.Dirty = true;
    }

    private void DrawMods()
    {
        var d = draft!;
        if (d.Mods.Count == 0)
        {
            UiKit.Hint(Loc.T("Pieces.DraftNoMods"));
            return;
        }

        WardrobeMod? remove = null;
        foreach (var mod in d.Mods)
        {
            using var id = ImRaii.PushId(mod.Directory);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiKit.Accent, FontAwesomeIcon.PuzzlePiece.ToIconString());
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(UiKit.Ellipsize(mod.Name, ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - 12f * S));
            if (ImGui.IsItemHovered())
            {
                var options = mod.Settings.Where(o => o.Value.Count > 0).Select(o => o.Key + ": " + string.Join(", ", o.Value));
                ImGui.SetTooltip(mod.Name + "\n" + string.Join("\n", options));
            }

            ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
            {
                remove = mod;
            }
        }

        if (remove != null)
        {
            d.Mods.Remove(remove);
            d.Dirty = true;
        }
    }

    private void DrawCloseConfirm()
    {
        if (confirmClose)
        {
            confirmClose = false;
            ImGui.OpenPopup("##outfitDiscard");
        }

        using var popup = ImRaii.Popup("##outfitDiscard");
        if (!popup)
        {
            return;
        }

        ImGui.TextUnformatted(Loc.T("Outfit.DiscardConfirm"));
        ImGui.Spacing();
        if (UiKit.DangerButton(FontAwesomeIcon.Times, Loc.T("Outfit.Discard")))
        {
            draft = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("Common.Cancel")))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private void Save()
    {
        var d = draft!;
        var (id, error) = plugin.Designs.Create(d.Name.Trim(), d.Items.Values.ToList(), d.Mods, d.BaseLook);
        if (id == null)
        {
            d.Error = error ?? Loc.T("PreviewManager.Error.Generic");
            return;
        }

        var old = d.Original;
        if (old != null && old != id)
        {
            plugin.Designs.Delete(old.Value);
        }

        Saved?.Invoke(old, id);
        d.Original = id;
        d.Dirty = false;
        d.Error = null;
    }

    private void TryOn()
    {
        var d = draft!;
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var temps = new List<WardrobePiece>();
        foreach (var item in d.Items.Values)
        {
            var source = FindPiece(item);
            var temp = new WardrobePiece { Id = source?.Id ?? Guid.NewGuid(), Slot = item.Slot, ItemId = item.ItemId, Stain1 = item.Stain1, Stain2 = item.Stain2, IgnoreConflicts = true };
            foreach (var mod in d.Mods)
            {
                if (source != null && source.Mods.Any(m => string.Equals(m.Directory, mod.Directory, StringComparison.OrdinalIgnoreCase)) && assigned.Add(mod.Directory))
                {
                    temp.Mods.Add(mod);
                }
            }

            temps.Add(temp);
        }

        if (temps.Count > 0)
        {
            temps[0].Mods.AddRange(d.Mods.Where(m => !assigned.Contains(m.Directory)));
        }

        foreach (var temp in temps)
        {
            service.Wear(temp, Array.Empty<WardrobeConflict>(), false);
        }
    }

    private WardrobePiece? FindPiece(DesignBuilder.DesignItem item) =>
        plugin.Configuration.WardrobePieces.Find(p => p.Slot == item.Slot && p.ItemId == item.ItemId && p.Stain1 == item.Stain1 && p.Stain2 == item.Stain2)
        ?? plugin.Configuration.WardrobePieces.Find(p => p.Slot == item.Slot && p.ItemId == item.ItemId);

    private IDalamudTextureWrap? Texture(Guid id)
    {
        if (!previewCache.TryGetValue(id, out var path))
        {
            path = ModPreviewScanner.FindPreviewImage(Path.Combine(previewRoot, id.ToString()));
            previewCache[id] = path;
        }

        var texture = path != null ? textureCache.GetOrLoad(path) : null;
        return texture is { Width: > 0, Height: > 0 } ? texture : null;
    }
}
