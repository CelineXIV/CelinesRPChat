using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Glamourer.Api.Enums;
using KitC4T.Services;

namespace KitC4T.Windows;

internal sealed class GlamourerPreviewWindow : Window
{
    private const string AllKey = "\u0001all";
    private const string FavoritesKey = "\u0001fav";
    private const string RecentKey = "\u0001recent";
    private const string MissingKey = "\u0001missing";
    private const string MineKey = "\u0001mine";
    private const string BaseKey = "\u0001base";
    private bool openBaseDialog;
    private string baseName = string.Empty;
    private bool baseDefault = true;
    private List<(WardrobeMod Mod, bool Include)> baseMods = new();
    private string? baseError;
    private const int MaxRecent = 16;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);
    private static readonly Vector4 FavoriteColor = new(1f, 0.8f, 0.3f, 1f);

    private readonly Plugin plugin;
    private readonly GlamourerIpcService glamourerIpc;
    private readonly IObjectTable objectTable;
    private readonly ITargetManager targetManager;
    private readonly PreviewTextureCache textureCache;
    private readonly PreviewImageService imageService;
    private readonly FileDialogManager fileDialogManager;
    private readonly GlamourerZoomWindow zoomWindow;
    private readonly string previewRootDirectory;
    private readonly Dictionary<Guid, string?> previewPathCache = new();
    private readonly HashSet<string> openFolders = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<Guid, (string DisplayName, string FullPath, uint DisplayColor, bool ShownInQdb)> designs = new();
    private GlamourerOrganization organization = new(new Dictionary<string, uint>(), new Dictionary<string, uint>());
    private bool glamourerAvailable;
    private Guid? selected;
    private string drawer = MineKey;
    private OutfitEditor? editor;
    private string searchFilter = string.Empty;
    private string urlInput = string.Empty;
    private string? statusMessage;
    private bool statusIsError;
    private long statusAt;
    private Task<(bool Success, string? Error)>? pendingUrlTask;
    private Guid? pendingUrlDesign;
    private DateTime lastRefresh = DateTime.MinValue;
    private int themeColors;
    private WardrobeTab? wardrobeTab;

    public GlamourerPreviewWindow(Plugin plugin, IDalamudPluginInterface pluginInterface, GlamourerIpcService glamourerIpc, IObjectTable objectTable, ITargetManager targetManager, PreviewTextureCache textureCache, PreviewImageService imageService, FileDialogManager fileDialogManager, GlamourerZoomWindow zoomWindow)
        : base(Loc.T("Wardrobe.Title") + "##KitC4TGlamourerPreview")
    {
        this.plugin = plugin;
        this.glamourerIpc = glamourerIpc;
        this.objectTable = objectTable;
        this.targetManager = targetManager;
        this.textureCache = textureCache;
        this.imageService = imageService;
        this.fileDialogManager = fileDialogManager;
        this.zoomWindow = zoomWindow;
        previewRootDirectory = Path.Combine(pluginInterface.GetPluginConfigDirectory(), "GlamourerPreviews");

        Size = new Vector2(980, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 380), MaximumSize = new Vector2(5000, 5000) };
    }

    private static float S => ImGuiHelpers.GlobalScale;

    private Configuration Config => plugin.Configuration;

    public override void PreDraw() => themeColors = C4tTheme.PushColors(Config);

    public override void PostDraw() => C4tTheme.PopColors(themeColors);

    public override void Draw()
    {
        RefreshIfDue();
        PollPendingUrlTask();
        C4tTheme.DrawDecorations(Config, 1f);

        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 6f * S)
            .Push(ImGuiStyleVar.ChildRounding, 8f * S)
            .Push(ImGuiStyleVar.PopupRounding, 6f * S)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(8f, 5f) * S);

        if (!glamourerAvailable)
        {
            UiKit.Callout(FontAwesomeIcon.ExclamationTriangle, UiKit.Bad, Loc.T("GlamourerPreview.NotFound"));
            return;
        }

        DrawToolbar();
        ImGui.Spacing();

        var footer = ImGui.GetTextLineHeightWithSpacing() + 6f * S;
        if (Config.GlamourerTab == 1)
        {
            wardrobeTab ??= new WardrobeTab(plugin, plugin.Wardrobe, textureCache, zoomWindow, previewRootDirectory);
            wardrobeTab.Draw(searchFilter, ImGui.GetContentRegionAvail().Y - footer);
            wardrobeTab.DrawFooter();
            return;
        }

        editor ??= CreateEditor();
        var detailsWidth = Config.GlamourerShowDetails && !editor.Active ? 300f * S : 0f;
        var height = ImGui.GetContentRegionAvail().Y - footer;

        if (Config.GlamourerShowSidebar)
        {
            using (var sidebar = ImRaii.Child("##wardrobeDrawers", new Vector2(210f * S, height), true))
            {
                if (sidebar)
                {
                    DrawDrawers();
                }
            }

            ImGui.SameLine();
        }
        var gridWidth = ImGui.GetContentRegionAvail().X - (detailsWidth > 0 ? detailsWidth + ImGui.GetStyle().ItemSpacing.X : 0f);
        using (var grid = ImRaii.Child("##wardrobeGrid", new Vector2(gridWidth, height), false))
        {
            if (grid)
            {
                C4tTheme.DrawWatermark(plugin);
                if (editor.Active)
                {
                    editor.Draw(ImGui.GetContentRegionAvail().Y);
                }
                else
                {
                    DrawGrid();
                }
            }
        }

        if (detailsWidth > 0)
        {
            ImGui.SameLine();
            using var details = ImRaii.Child("##wardrobeDetails", new Vector2(detailsWidth, height), true);
            if (details)
            {
                DrawDetails();
            }
        }

        DrawFooter();
    }

    private void DrawToolbar()
    {
        using (plugin.HeadingFont?.Push())
        {
            ImGui.TextColored(UiKit.Glow, Loc.T("Wardrobe.Title"));
        }

        ImGui.SameLine(0, 16f * S);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 4f * S);
        Segment("##managerTab", new[] { Loc.T("Manager.TabDesigns"), Loc.T("Manager.TabWardrobe") }, Config.GlamourerTab, i =>
        {
            Config.GlamourerTab = i;
            plugin.SaveConfiguration();
        });

        ImGui.SameLine(0, 14f * S);
        ImGui.SetNextItemWidth(MathF.Min(240f * S, ImGui.GetContentRegionAvail().X * 0.25f));
        ImGui.InputTextWithHint("##wardrobeSearch", Config.GlamourerTab == 1 ? Loc.T("Pieces.Search") : Loc.T("Wardrobe.Search"), ref searchFilter, 200);

        if (Config.GlamourerTab == 1)
        {
            ToolbarRight(false);
            return;
        }

        ImGui.SameLine(0, 14f * S);
        Segment("##wardrobeTarget", new[] { Loc.T("Wardrobe.ApplySelf"), Loc.T("Wardrobe.ApplyTarget") }, Config.GlamourerApplyToTarget ? 1 : 0, i =>
        {
            Config.GlamourerApplyToTarget = i == 1;
            plugin.SaveConfiguration();
        });
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Wardrobe.ApplyWhoTooltip"));
        }

        ImGui.SameLine(0, 14f * S);
        var sorts = new[] { Loc.T("Wardrobe.SortName"), Loc.T("Wardrobe.SortRecent") };
        ImGui.SetNextItemWidth(140f * S);
        var sort = Config.GlamourerSort;
        if (ImGui.Combo("##wardrobeSort", ref sort, sorts, sorts.Length))
        {
            Config.GlamourerSort = sort;
            plugin.SaveConfiguration();
        }

        ToolbarRight(true);
    }

    private void ToolbarRight(bool refresh)
    {
        var right = ImGui.GetWindowContentRegionMax().X;
        var icons = new List<FontAwesomeIcon> { FontAwesomeIcon.Bars, FontAwesomeIcon.Crop, FontAwesomeIcon.Columns };
        if (refresh)
        {
            icons.Add(FontAwesomeIcon.Sync);
        }

        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttons = 120f * S + spacing;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            foreach (var icon in icons)
            {
                buttons += ImGui.CalcTextSize(icon.ToIconString()).X + ImGui.GetStyle().FramePadding.X * 2f + spacing;
            }
        }

        buttons -= spacing;
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 8f * S, right - buttons - 2f * S));
        ImGui.SetNextItemWidth(120f * S);
        var cardSize = Config.GlamourerCardSize;
        if (ImGui.SliderFloat("##wardrobeSize", ref cardSize, 100f, 260f, string.Empty))
        {
            Config.GlamourerCardSize = cardSize;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Wardrobe.CardSize"));
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Accent, Config.GlamourerShowSidebar))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Bars))
            {
                Config.GlamourerShowSidebar = !Config.GlamourerShowSidebar;
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Wardrobe.ToggleSidebar"));
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Accent, Config.GlamourerCropImages))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Crop))
            {
                Config.GlamourerCropImages = !Config.GlamourerCropImages;
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Config.GlamourerCropImages ? Loc.T("Wardrobe.CropOn") : Loc.T("Wardrobe.CropOff"));
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Accent, Config.GlamourerShowDetails))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Columns))
            {
                Config.GlamourerShowDetails = !Config.GlamourerShowDetails;
                plugin.SaveConfiguration();
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Wardrobe.ToggleDetails"));
        }

        if (!refresh)
        {
            return;
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Sync))
        {
            Refresh();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("GlamourerPreview.Refresh"));
        }
    }

    private static void Segment(string id, string[] labels, int active, Action<int> select)
    {
        var clicked = UiKit.Segmented(id, labels, active);
        if (clicked >= 0 && clicked != active)
        {
            select(clicked);
        }
    }

    private void DrawDrawers()
    {
        var favorites = Config.GlamourerFavorites.Count(designs.ContainsKey);
        var recent = Config.GlamourerRecent.Count(designs.ContainsKey);
        var missing = designs.Keys.Count(g => GetPreviewPath(g) == null);

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Outfit.NewButton"), null, null, null, new Vector2(-1, 0)))
        {
            editor?.OpenNew();
            selected = null;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Outfit.NewTooltip"));
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.UserAlt, Loc.T("Base.Create"), null, null, null, new Vector2(-1, 0)))
        {
            StartBaseDialog();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Base.CreateTooltip"));
        }

        DrawBaseDialog();

        ImGui.Spacing();
        DrawerEntry(MineKey, FontAwesomeIcon.Magic, Loc.T("Outfit.Mine"), designs.Values.Count(d => IsMine(d.FullPath)), UiKit.Accent);
        DrawerEntry(BaseKey, FontAwesomeIcon.UserAlt, Loc.T("Base.Drawer"), designs.Values.Count(d => IsBase(d.FullPath)), UiKit.Accent);
        ImGui.Spacing();
        DrawerEntry(AllKey, FontAwesomeIcon.Tshirt, Loc.T("Wardrobe.All"), designs.Count, null);
        DrawerEntry(FavoritesKey, FontAwesomeIcon.Star, Loc.T("Wardrobe.Favorites"), favorites, FavoriteColor);
        DrawerEntry(RecentKey, FontAwesomeIcon.History, Loc.T("Wardrobe.Recent"), recent, null);
        DrawerEntry(MissingKey, FontAwesomeIcon.Image, Loc.T("Wardrobe.NoImage"), missing, null);

        ImGui.Spacing();
        ImGui.TextDisabled(Loc.T("Wardrobe.Folders").ToUpperInvariant());
        ImGui.Spacing();
        var root = BuildFolders();
        DrawFolderLevel(root, string.Empty, 0);
    }

    private void DrawerEntry(string key, FontAwesomeIcon icon, string label, int count, Vector4? iconColor, int depth = 0, bool? expandable = null, bool expanded = false)
    {
        var active = drawer == key;
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight();
        var clicked = ImGui.InvisibleButton("##drawer" + key, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        if (active || hovered)
        {
            drawList.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(UiKit.Accent with { W = active ? 0.25f : 0.1f }), 6f * S);
        }

        if (active)
        {
            drawList.AddRectFilled(pos, pos + new Vector2(3f * S, height), ImGui.GetColorU32(UiKit.Accent), 2f * S);
        }

        var x = pos.X + 8f * S + depth * 12f * S;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            if (expandable == true)
            {
                var chevron = (expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString();
                var chevronSize = ImGui.CalcTextSize(chevron);
                drawList.AddText(new Vector2(x, pos.Y + (height - chevronSize.Y) / 2f), ImGui.GetColorU32(UiKit.Muted), chevron);
            }

            x += expandable != null ? 14f * S : 0f;
            var text = icon.ToIconString();
            var size = ImGui.CalcTextSize(text);
            drawList.AddText(new Vector2(x, pos.Y + (height - size.Y) / 2f), ImGui.GetColorU32(iconColor ?? (active ? UiKit.Accent : UiKit.Muted)), text);
            x += 20f * S;
        }

        var countText = count.ToString();
        var countWidth = ImGui.CalcTextSize(countText).X;
        var textY = pos.Y + (height - ImGui.GetTextLineHeight()) / 2f;
        UiKit.FitText(drawList, new Vector2(x, textY), pos.X + width - countWidth - 14f * S, ImGui.GetColorU32(ImGuiCol.Text), label);
        if (hovered && ImGui.CalcTextSize(label).X > pos.X + width - countWidth - 14f * S - x)
        {
            ImGui.SetTooltip(label);
        }
        drawList.AddText(new Vector2(pos.X + width - countWidth - 8f * S, textY), ImGui.GetColorU32(UiKit.Muted), countText);

        if (clicked)
        {
            if (expandable == true && ImGui.GetMousePos().X < pos.X + 8f * S + depth * 12f * S + 14f * S)
            {
                ToggleFolder(key);
            }
            else
            {
                drawer = key;
                if (expandable == true && !expanded)
                {
                    openFolders.Add(key);
                }
            }
        }
    }

    private void ToggleFolder(string path)
    {
        if (!openFolders.Remove(path))
        {
            openFolders.Add(path);
        }
    }

    private sealed class FolderNode
    {
        public SortedDictionary<string, FolderNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Count { get; set; }
    }

    private FolderNode BuildFolders()
    {
        var root = new FolderNode();
        foreach (var design in designs.Values)
        {
            var segments = design.FullPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var node = root;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (!node.Children.TryGetValue(segments[i], out var child))
                {
                    child = new FolderNode();
                    node.Children[segments[i]] = child;
                }

                child.Count++;
                node = child;
            }
        }

        return root;
    }

    private void DrawFolderLevel(FolderNode node, string prefix, int depth)
    {
        foreach (var (name, child) in node.Children)
        {
            var path = prefix + name;
            var color = organization.FolderColors.TryGetValue(path, out var folderColor) ? ImGui.ColorConvertU32ToFloat4(folderColor) : (Vector4?)null;
            var open = openFolders.Contains(path);
            var hasChildren = child.Children.Count > 0;
            DrawerEntry(path, open && hasChildren ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder, name, child.Count, color ?? new Vector4(1f, 0.85f, 0.45f, 1f), depth, hasChildren, open);
            if (open && hasChildren)
            {
                DrawFolderLevel(child, path + "/", depth + 1);
            }
        }
    }

    private void DeleteDesign(Guid guid)
    {
        if (!plugin.Designs.Delete(guid))
        {
            SetStatus(Loc.T("Outfit.DeleteFailed"), true);
            return;
        }

        Config.GlamourerFavorites.Remove(guid);
        Config.GlamourerRecent.Remove(guid);
        foreach (var key in Config.DefaultBaseLooks.Where(p => p.Value == guid).Select(p => p.Key).ToList())
        {
            Config.DefaultBaseLooks.Remove(key);
        }

        plugin.SaveConfiguration();
        try
        {
            var folder = Path.Combine(previewRootDirectory, guid.ToString());
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception)
        {
        }

        if (editor?.EditingId == guid)
        {
            editor.Close();
        }

        selected = null;
        Refresh();
        SetStatus(Loc.T("Outfit.Deleted"), false);
    }

    private static bool IsBase(string fullPath) => fullPath.StartsWith(DesignBuilder.BaseFolder + "/", StringComparison.OrdinalIgnoreCase)
        || fullPath.StartsWith(DesignBuilder.LegacyBaseFolder + "/", StringComparison.OrdinalIgnoreCase);

    private static bool IsMine(string fullPath) => fullPath.StartsWith(DesignBuilder.Folder + "/", StringComparison.OrdinalIgnoreCase) && !IsBase(fullPath);

    private IReadOnlyList<(Guid Id, string Name)> BaseLookList() =>
        designs.Where(d => IsBase(d.Value.FullPath)).OrderBy(d => d.Value.DisplayName, StringComparer.OrdinalIgnoreCase).Select(d => (d.Key, d.Value.DisplayName)).ToList();

    private void StartBaseDialog()
    {
        var service = plugin.Wardrobe;
        var names = service.GetModList();
        baseMods = service.EnabledMods()
            .Select(dir => (Dir: dir, Name: names.GetValueOrDefault(dir, dir)))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => (service.CaptureCurrent(m.Dir, m.Name) ?? new WardrobeMod { Directory = m.Dir, Name = m.Name }, service.IsCharacterMod(m.Dir, m.Name)))
            .OrderByDescending(m => m.Item2)
            .ToList();
        baseName = plugin.CharacterKey()?.Split('@')[0] ?? Loc.T("Base.DefaultName");
        baseDefault = true;
        baseError = null;
        openBaseDialog = true;
    }

    private void DrawBaseDialog()
    {
        if (openBaseDialog)
        {
            openBaseDialog = false;
            ImGui.OpenPopup("##baseLookDialog");
        }

        ImGui.SetNextWindowSize(new Vector2(480f * S, 0f));
        using var popup = ImRaii.Popup("##baseLookDialog");
        if (!popup)
        {
            return;
        }

        using (plugin.NavFont?.Push())
        {
            ImGui.TextColored(UiKit.Glow, Loc.T("Base.Create").ToUpperInvariant());
        }

        UiKit.Hint(Loc.T("Base.Hint"));
        ImGui.Spacing();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##baseName", Loc.T("Pieces.DraftNameHint"), ref baseName, 60);
        ImGui.Checkbox(Loc.T("Base.MakeDefault"), ref baseDefault);

        UiKit.Section(Loc.T("Base.Mods"));
        UiKit.Hint(Loc.T("Base.ModsHint"));
        using (var list = ImRaii.Child("##baseModList", new Vector2(-1, MathF.Min(260f * S, baseMods.Count * ImGui.GetFrameHeightWithSpacing() + 6f * S)), false))
        {
            for (var i = 0; i < baseMods.Count; i++)
            {
                var entry = baseMods[i];
                var include = entry.Include;
                if (ImGui.Checkbox(UiKit.Ellipsize(entry.Mod.Name, 400f * S) + "##bm" + i, ref include))
                {
                    baseMods[i] = (entry.Mod, include);
                }
            }
        }

        if (baseError != null)
        {
            UiKit.Status(baseError, true);
        }

        ImGui.Spacing();
        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(baseName)))
        using (ImRaii.PushColor(ImGuiCol.Button, UiKit.Accent with { W = 0.7f }))
        {
            if (ImGui.Button(Loc.T("Base.CreateButton"), new Vector2(-1, ImGui.GetFrameHeight() * 1.2f)))
            {
                if (plugin.Wardrobe.CurrentState() is not { } state)
                {
                    baseError = Loc.T("Pieces.NeedGlamourer");
                }
                else
                {
                    var (id, error) = plugin.Designs.CreateBase(baseName.Trim(), state, baseMods.Where(m => m.Include).Select(m => m.Mod).ToList());
                    if (id is { } created)
                    {
                        if (baseDefault && plugin.CharacterKey() is { } key)
                        {
                            Config.DefaultBaseLooks[key] = created;
                            plugin.SaveConfiguration();
                        }

                        Refresh();
                        drawer = BaseKey;
                        selected = created;
                        SetStatus(Loc.T("Base.Created", baseName.Trim()), false);
                        ImGui.CloseCurrentPopup();
                    }
                    else
                    {
                        baseError = error ?? Loc.T("PreviewManager.Error.Generic");
                    }
                }
            }
        }

        if (ImGui.Button(Loc.T("Common.Cancel"), new Vector2(-1, 0)))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private OutfitEditor CreateEditor()
    {
        var created = new OutfitEditor(plugin, plugin.Wardrobe, textureCache, previewRootDirectory) { BaseLooks = BaseLookList };
        created.Saved += (oldId, newId) =>
        {
            if (oldId is { } from && newId is { } to)
            {
                for (var i = 0; i < Config.GlamourerFavorites.Count; i++)
                {
                    if (Config.GlamourerFavorites[i] == from)
                    {
                        Config.GlamourerFavorites[i] = to;
                    }
                }

                for (var i = 0; i < Config.GlamourerRecent.Count; i++)
                {
                    if (Config.GlamourerRecent[i] == from)
                    {
                        Config.GlamourerRecent[i] = to;
                    }
                }

                try
                {
                    var source = Path.Combine(previewRootDirectory, from.ToString());
                    var target = Path.Combine(previewRootDirectory, to.ToString());
                    if (Directory.Exists(source) && !Directory.Exists(target))
                    {
                        Directory.Move(source, target);
                    }
                }
                catch (Exception)
                {
                }

                plugin.SaveConfiguration();
            }

            selected = newId;
            drawer = MineKey;
            Refresh();
            SetStatus(Loc.T("Outfit.Saved"), false);
        };
        return created;
    }

    private List<Guid> VisibleDesigns()
    {
        IEnumerable<Guid> query = drawer switch
        {
            AllKey => designs.Keys,
            FavoritesKey => Config.GlamourerFavorites.Where(designs.ContainsKey),
            RecentKey => Config.GlamourerRecent.Where(designs.ContainsKey),
            MissingKey => designs.Keys.Where(g => GetPreviewPath(g) == null),
            MineKey => designs.Where(d => IsMine(d.Value.FullPath)).Select(d => d.Key),
            BaseKey => designs.Where(d => IsBase(d.Value.FullPath)).Select(d => d.Key),
            _ => designs.Where(d => d.Value.FullPath.StartsWith(drawer + "/", StringComparison.OrdinalIgnoreCase)).Select(d => d.Key),
        };

        if (!string.IsNullOrWhiteSpace(searchFilter))
        {
            query = designs.Keys.Where(g => designs[g].DisplayName.Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
                || designs[g].FullPath.Contains(searchFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (drawer == RecentKey && string.IsNullOrWhiteSpace(searchFilter))
        {
            return query.ToList();
        }

        if (Config.GlamourerSort == 1)
        {
            return query.OrderBy(g =>
            {
                var index = Config.GlamourerRecent.IndexOf(g);
                return index < 0 ? int.MaxValue : index;
            }).ThenBy(g => designs[g].DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        return query.OrderBy(g => designs[g].DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void DrawGrid()
    {
        var visible = VisibleDesigns();
        if (visible.Count == 0)
        {
            ImGui.Spacing();
            UiKit.Hint(drawer == MineKey ? Loc.T("Outfit.NoneYet") : drawer == FavoritesKey ? Loc.T("Wardrobe.NoFavorites") : drawer == RecentKey ? Loc.T("Wardrobe.NoRecent") : Loc.T("GlamourerPreview.Grid.Empty"));
            return;
        }

        var spacing = 10f * S;
        var width = Math.Clamp(Config.GlamourerCardSize, 100f, 260f) * S;
        var imageHeight = width * 4f / 3f;
        var nameHeight = ImGui.GetTextLineHeight() * 2f + 14f * S;
        var cardSize = new Vector2(width, imageHeight + nameHeight);
        var avail = ImGui.GetContentRegionAvail().X;
        var columns = Math.Max(1, (int)((avail + spacing) / (width + spacing)));
        var extra = (avail - (columns * width + (columns - 1) * spacing)) / columns;
        cardSize.X += MathF.Max(0f, MathF.Min(extra, 40f * S));
        imageHeight = cardSize.X * 4f / 3f;
        cardSize.Y = imageHeight + nameHeight;

        for (var index = 0; index < visible.Count; index++)
        {
            if (index % columns != 0)
            {
                ImGui.SameLine(0, spacing);
            }
            else if (index > 0)
            {
                ImGui.Dummy(new Vector2(0, MathF.Max(0f, spacing - ImGui.GetStyle().ItemSpacing.Y * 2f)));
            }

            DrawCard(visible[index], cardSize, imageHeight);
        }
    }

    private void DrawCard(Guid guid, Vector2 size, float imageHeight)
    {
        var design = designs[guid];
        var pos = ImGui.GetCursorScreenPos();
        var max = pos + size;
        var clicked = ImGui.InvisibleButton("##card" + guid, size);
        if (!ImGui.IsItemVisible())
        {
            return;
        }

        var hovered = ImGui.IsItemHovered();
        var doubleClicked = hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        DrawApplyContextMenu(guid);

        var drawList = ImGui.GetWindowDrawList();
        var rounding = 10f * S;
        var isSelected = selected == guid;
        var isFavorite = Config.GlamourerFavorites.Contains(guid);
        var isWorn = Config.GlamourerRecent.Count > 0 && Config.GlamourerRecent[0] == guid;
        var accent = UiKit.Accent;
        var imageMax = new Vector2(max.X, pos.Y + imageHeight);

        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, hovered ? 0.07f : 0.04f)), rounding);
        drawList.AddRectFilled(pos, imageMax, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f)), rounding, ImDrawFlags.RoundCornersTop);

        var texture = GetPreviewPath(guid) is { } path ? textureCache.GetOrLoad(path) : null;
        if (texture != null && texture.Width > 0 && texture.Height > 0)
        {
            DrawImage(drawList, texture, pos, imageMax, rounding);
        }
        else
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var icon = FontAwesomeIcon.Tshirt.ToIconString();
                var iconScale = 2.4f;
                var iconSize = ImGui.CalcTextSize(icon) * iconScale;
                var center = (pos + imageMax) / 2f;
                drawList.AddText(UiBuilder.IconFont, ImGui.GetFontSize() * iconScale, center - iconSize / 2f - new Vector2(0f, 10f * S), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.12f)), icon);
            }

            var hint = Loc.T("Wardrobe.NoImageShort");
            var hintSize = ImGui.CalcTextSize(hint);
            drawList.AddText(new Vector2((pos.X + max.X - hintSize.X) / 2f, (pos.Y + imageMax.Y) / 2f + 18f * S), ImGui.GetColorU32(UiKit.Muted), hint);
        }

        var gradientTop = imageMax.Y - 40f * S;
        drawList.AddRectFilledMultiColor(new Vector2(pos.X, gradientTop), imageMax, 0, 0, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.55f)), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.55f)));

        var starRect = (Min: new Vector2(max.X - 30f * S, pos.Y + 6f * S), Max: new Vector2(max.X - 6f * S, pos.Y + 30f * S));
        var starHovered = hovered && ImGui.IsMouseHoveringRect(starRect.Min, starRect.Max);
        if (isFavorite || hovered)
        {
            drawList.AddRectFilled(starRect.Min, starRect.Max, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, starHovered ? 0.7f : 0.45f)), 12f * S);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var star = FontAwesomeIcon.Star.ToIconString();
                var starSize = ImGui.CalcTextSize(star);
                var starColor = isFavorite ? FavoriteColor : new Vector4(1f, 1f, 1f, starHovered ? 0.9f : 0.5f);
                drawList.AddText((starRect.Min + starRect.Max - starSize) / 2f, ImGui.GetColorU32(starColor), star);
            }
        }

        if (isWorn)
        {
            var badge = Loc.T("Wardrobe.Worn");
            var badgeSize = ImGui.CalcTextSize(badge);
            var badgePos = pos + new Vector2(8f * S, 8f * S);
            drawList.AddRectFilled(badgePos, badgePos + badgeSize + new Vector2(14f, 6f) * S, ImGui.GetColorU32(UiKit.Good with { W = 0.85f }), 10f * S);
            drawList.AddText(badgePos + new Vector2(7f, 3f) * S, ImGui.GetColorU32(new Vector4(0.05f, 0.1f, 0.05f, 1f)), badge);
        }

        Rect? wearRect = null;
        if (hovered)
        {
            var label = IsBase(design.FullPath) ? Loc.T("Base.Load") : Config.GlamourerApplyToTarget ? Loc.T("Wardrobe.WearTarget") : Loc.T("Wardrobe.Wear");
            var labelSize = ImGui.CalcTextSize(label);
            var buttonSize = new Vector2(MathF.Min(size.X - 20f * S, labelSize.X + 44f * S), labelSize.Y + 12f * S);
            var buttonMin = new Vector2(pos.X + (size.X - buttonSize.X) / 2f, imageMax.Y - buttonSize.Y - 10f * S);
            wearRect = new Rect(buttonMin, buttonMin + buttonSize);
            var wearHovered = ImGui.IsMouseHoveringRect(buttonMin, buttonMin + buttonSize);
            drawList.AddRectFilled(buttonMin, buttonMin + buttonSize, ImGui.GetColorU32(accent with { W = wearHovered ? 1f : 0.85f }), buttonSize.Y / 2f);
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var icon = FontAwesomeIcon.Magic.ToIconString();
                var iconSize = ImGui.CalcTextSize(icon);
                iconWidth = iconSize.X;
                var startX = buttonMin.X + (buttonSize.X - iconWidth - 8f * S - labelSize.X) / 2f;
                drawList.AddText(new Vector2(startX, buttonMin.Y + (buttonSize.Y - iconSize.Y) / 2f), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f)), icon);
            }

            var labelX = buttonMin.X + (buttonSize.X - iconWidth - 8f * S - labelSize.X) / 2f + iconWidth + 8f * S;
            drawList.AddText(new Vector2(labelX, buttonMin.Y + 6f * S), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f)), label);
        }

        var x = pos.X + 10f * S;
        var y = imageMax.Y + 7f * S;
        drawList.AddCircleFilled(new Vector2(x + 3f * S, y + ImGui.GetTextLineHeight() / 2f), 3.5f * S, design.DisplayColor);
        UiKit.FitText(drawList, new Vector2(x + 12f * S, y), max.X - 8f * S, ImGui.GetColorU32(ImGuiCol.Text), design.DisplayName);
        var folder = FolderOf(design.FullPath);
        if (folder.Length > 0)
        {
            UiKit.FitText(drawList, new Vector2(x + 12f * S, y + ImGui.GetTextLineHeight() + 2f * S), max.X - 8f * S, ImGui.GetColorU32(UiKit.Muted), folder);
        }

        var border = isSelected ? accent : hovered ? accent with { W = 0.6f } : new Vector4(1f, 1f, 1f, 0.07f);
        drawList.AddRect(pos, max, ImGui.GetColorU32(border), rounding, ImDrawFlags.None, isSelected ? 2f : 1f);

        if (clicked)
        {
            if (starHovered)
            {
                ToggleFavorite(guid);
            }
            else if (wearRect is { } wear && ImGui.IsMouseHoveringRect(wear.Min, wear.Max))
            {
                Wear(guid, ModifierFlags());
            }
            else
            {
                selected = guid;
            }
        }
        else if (doubleClicked && !starHovered)
        {
            Wear(guid, ModifierFlags());
        }

        if (hovered && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId))
        {
            ImGui.SetTooltip(starHovered ? (isFavorite ? Loc.T("Wardrobe.Unfavorite") : Loc.T("Wardrobe.Favorite")) : design.DisplayName + "\n" + Loc.T("Wardrobe.CardHint"));
        }
    }

    private readonly record struct Rect(Vector2 Min, Vector2 Max);

    private void DrawImage(ImDrawListPtr drawList, IDalamudTextureWrap texture, Vector2 min, Vector2 max, float rounding)
    {
        var box = max - min;
        var imageAspect = (float)texture.Width / texture.Height;
        var boxAspect = box.X / box.Y;
        if (Config.GlamourerCropImages)
        {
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
                uv0 = new Vector2(0f, (1f - visible) / 4f);
                uv1 = new Vector2(1f, (1f - visible) / 4f + visible);
            }

            drawList.AddImageRounded(texture.Handle, min, max, uv0, uv1, 0xFFFFFFFF, rounding, ImDrawFlags.RoundCornersTop);
            return;
        }

        var scale = MathF.Min(box.X / texture.Width, box.Y / texture.Height);
        var size = new Vector2(texture.Width * scale, texture.Height * scale);
        var at = min + (box - size) / 2f;
        drawList.AddImage(texture.Handle, at, at + size);
    }

    private void DrawDetails()
    {
        if (selected is not { } guid || !designs.TryGetValue(guid, out var design))
        {
            ImGui.Spacing();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextDisabled(FontAwesomeIcon.HandPointer.ToIconString());
            }

            UiKit.Hint(Loc.T("Wardrobe.SelectHint"));
            return;
        }

        var width = ImGui.GetContentRegionAvail().X;
        var imageHeight = width * 4f / 3f;
        var pos = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var imageClicked = ImGui.InvisibleButton("##detailImage", new Vector2(width, imageHeight));
        var imageHovered = ImGui.IsItemHovered();
        drawList.AddRectFilled(pos, pos + new Vector2(width, imageHeight), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.35f)), 8f * S);
        var texture = GetPreviewPath(guid) is { } path ? textureCache.GetOrLoad(path) : null;
        if (texture != null && texture.Width > 0 && texture.Height > 0)
        {
            var scale = MathF.Min(width / texture.Width, imageHeight / texture.Height);
            var size = new Vector2(texture.Width * scale, texture.Height * scale);
            var at = pos + (new Vector2(width, imageHeight) - size) / 2f;
            drawList.AddImageRounded(texture.Handle, at, at + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6f * S);
        }
        else
        {
            var hint = Loc.T("Wardrobe.AddImageHint");
            var hintSize = ImGui.CalcTextSize(hint);
            drawList.AddText(pos + new Vector2((width - hintSize.X) / 2f, imageHeight / 2f), ImGui.GetColorU32(UiKit.Muted), hint);
        }

        if (imageHovered)
        {
            drawList.AddRect(pos, pos + new Vector2(width, imageHeight), ImGui.GetColorU32(UiKit.Accent), 8f * S, ImDrawFlags.None, 1.5f);
            ImGui.SetTooltip(Loc.T("Wardrobe.ZoomHint"));
        }

        if (imageClicked)
        {
            zoomWindow.Open(guid, design.DisplayName);
        }

        ImGui.Spacing();
        using (plugin.NavFont?.Push())
        {
            ImGui.TextWrapped(design.DisplayName);
        }

        var folder = FolderOf(design.FullPath);
        if (folder.Length > 0)
        {
            ImGui.TextDisabled(folder);
        }

        ImGui.Spacing();
        var isFavorite = Config.GlamourerFavorites.Contains(guid);
        var full = new Vector2(-1, 0);
        using (ImRaii.PushColor(ImGuiCol.Button, UiKit.Accent with { W = 0.7f }))
        using (ImRaii.PushColor(ImGuiCol.ButtonHovered, UiKit.Accent with { W = 0.9f }))
        {
            var mainLabel = IsBase(design.FullPath) ? Loc.T("Base.Load") : Config.GlamourerApplyToTarget ? Loc.T("Wardrobe.WearTarget") : Loc.T("Wardrobe.Wear");
            if (ImGui.Button(mainLabel + "##wearAll", new Vector2(-1, ImGui.GetFrameHeight() * 1.3f)))
            {
                Wear(guid, ApplyFlagEx.DesignDefault);
            }
        }

        if (IsBase(design.FullPath))
        {
            UiKit.Hint(Loc.T("Base.LoadHint"));
        }
        else
        {
            var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2f;
            if (ImGui.Button(Loc.T("Wardrobe.OnlyEquipment") + "##wearEquip", new Vector2(half, 0)))
            {
                Wear(guid, ApplyFlag.Once | ApplyFlag.Equipment);
            }

            ImGui.SameLine();
            if (ImGui.Button(Loc.T("Wardrobe.OnlyAppearance") + "##wearLook", new Vector2(half, 0)))
            {
                Wear(guid, ApplyFlag.Once | ApplyFlag.Customization);
            }
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Star, isFavorite ? Loc.T("Wardrobe.Unfavorite") : Loc.T("Wardrobe.Favorite"), isFavorite ? FavoriteColor with { W = 0.35f } : null))
        {
            ToggleFavorite(guid);
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ExternalLinkAlt, "Glamourer"))
        {
            glamourerIpc.OpenInGlamourer(guid);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("GlamourerPreview.OpenInGlamourer"));
        }

        ImGui.Spacing();
        if (IsBase(design.FullPath))
        {
            var key = plugin.CharacterKey();
            var isDefault = key != null && Config.DefaultBaseLooks.TryGetValue(key, out var current) && current == guid;
            using (ImRaii.Disabled(key == null || isDefault))
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.UserCheck, isDefault ? Loc.T("Base.IsDefault") : Loc.T("Base.SetDefault"), null, null, null, new Vector2(-1, 0)) && key != null)
                {
                    Config.DefaultBaseLooks[key] = guid;
                    plugin.SaveConfiguration();
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(Loc.T("Base.DefaultTooltip"));
            }
        }
        else if (IsMine(design.FullPath))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Edit, Loc.T("Outfit.EditButton"), null, null, null, new Vector2(-1, 0)))
            {
                if (editor?.OpenExisting(guid, design.DisplayName) != true)
                {
                    SetStatus(Loc.T("Outfit.LoadFailed"), true);
                }
            }
        }
        else if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, Loc.T("Outfit.CopyButton"), null, null, null, new Vector2(-1, 0)))
        {
            if (editor?.OpenExisting(guid, design.DisplayName) == true)
            {
                editor.DetachFromOriginal();
            }
            else
            {
                SetStatus(Loc.T("Outfit.LoadFailed"), true);
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(IsMine(design.FullPath) ? Loc.T("Outfit.EditTooltip") : Loc.T("Outfit.CopyTooltip"));
        }

        if (IsBase(design.FullPath) || IsMine(design.FullPath))
        {
            var deleteLabel = IsBase(design.FullPath) ? Loc.T("Base.Delete") : Loc.T("Outfit.Delete");
            if (UiKit.DangerButton(FontAwesomeIcon.TrashAlt, deleteLabel))
            {
                if (ImGui.GetIO().KeyCtrl)
                {
                    DeleteDesign(guid);
                }
                else
                {
                    ImGui.OpenPopup("##deleteDesign");
                }
            }

            if (UiKit.ConfirmPopup("##deleteDesign", Loc.T("Outfit.DeleteConfirm", design.DisplayName), deleteLabel))
            {
                DeleteDesign(guid);
            }
        }

        UiKit.Section(Loc.T("Wardrobe.ImageHeader"));
        using (ImRaii.Disabled(!PreviewImageService.IsImageInClipboard()))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Paste, Loc.T("Wardrobe.Paste")))
            {
                SaveImage(guid, folderPath => imageService.TrySaveFromClipboard(folderPath, out var error) ? null : error ?? string.Empty);
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FolderOpen, Loc.T("Wardrobe.File")))
        {
            var target = guid;
            fileDialogManager.OpenFileDialog(Loc.T("PreviewManager.Browse"), "Image Files{.png,.jpg,.jpeg,.webp,.bmp,.gif}", (success, file) =>
            {
                if (success)
                {
                    SaveImage(target, folderPath => imageService.TrySaveFromFile(file, folderPath, out var error) ? null : error ?? string.Empty);
                }
            });
        }

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X);
        ImGui.InputTextWithHint("##wardrobeUrl", Loc.T("Wardrobe.UrlHint"), ref urlInput, 512);
        ImGui.SameLine();
        using (ImRaii.Disabled(pendingUrlTask != null || string.IsNullOrWhiteSpace(urlInput)))
        {
            if (ImGuiComponents.IconButton(pendingUrlTask != null ? FontAwesomeIcon.Spinner : FontAwesomeIcon.CloudDownloadAlt))
            {
                var folderPath = Path.Combine(previewRootDirectory, guid.ToString());
                Directory.CreateDirectory(folderPath);
                pendingUrlDesign = guid;
                pendingUrlTask = imageService.SaveFromUrlAsync(urlInput.Trim(), folderPath);
            }
        }
    }

    private void DrawFooter()
    {
        var visible = VisibleDesigns().Count;
        ImGui.TextDisabled(visible == designs.Count ? Loc.T("GlamourerPreview.TotalCount", designs.Count) : Loc.T("GlamourerPreview.FilteredCount", visible, designs.Count));
        ImGui.SameLine();
        ImGui.TextDisabled("·  " + Loc.T("Wardrobe.FooterHint"));
        if (statusMessage != null && Environment.TickCount64 - statusAt < 6000)
        {
            ImGui.SameLine(0, 16f * S);
            ImGui.TextColored(statusIsError ? UiKit.Bad : UiKit.Good, statusMessage);
        }
    }

    private void DrawApplyContextMenu(Guid guid)
    {
        if (!ImGui.BeginPopupContextItem("##wardrobeContext" + guid))
        {
            return;
        }

        DrawContextItems(guid);
        ImGui.EndPopup();
    }

    private void DrawContextItems(Guid guid)
    {
        var target = targetManager.Target;
        if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplySelfAll")))
        {
            Apply(guid, objectTable.LocalPlayer, ApplyFlagEx.DesignDefault);
        }

        if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplySelfEquipment")))
        {
            Apply(guid, objectTable.LocalPlayer, ApplyFlag.Once | ApplyFlag.Equipment);
        }

        if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplySelfCustomization")))
        {
            Apply(guid, objectTable.LocalPlayer, ApplyFlag.Once | ApplyFlag.Customization);
        }

        ImGui.Separator();
        using (ImRaii.Disabled(target == null))
        {
            if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplyTargetAll")))
            {
                Apply(guid, target, ApplyFlagEx.DesignDefault);
            }

            if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplyTargetEquipment")))
            {
                Apply(guid, target, ApplyFlag.Once | ApplyFlag.Equipment);
            }

            if (ImGui.MenuItem(Loc.T("GlamourerPreview.Context.ApplyTargetCustomization")))
            {
                Apply(guid, target, ApplyFlag.Once | ApplyFlag.Customization);
            }
        }

        ImGui.Separator();
        var isFavorite = Config.GlamourerFavorites.Contains(guid);
        if (ImGui.MenuItem(isFavorite ? Loc.T("Wardrobe.Unfavorite") : Loc.T("Wardrobe.Favorite")))
        {
            ToggleFavorite(guid);
        }

        if (ImGui.MenuItem(Loc.T("Wardrobe.SetImage")))
        {
            zoomWindow.Open(guid, designs[guid].DisplayName);
        }

        if (ImGui.MenuItem(Loc.T("GlamourerPreview.OpenInGlamourer")))
        {
            glamourerIpc.OpenInGlamourer(guid);
        }
    }

    private void Wear(Guid guid, ApplyFlag flags)
    {
        if (designs.TryGetValue(guid, out var design) && IsBase(design.FullPath))
        {
            flags = ApplyFlag.Once | ApplyFlag.Customization;
        }

        var actor = Config.GlamourerApplyToTarget ? targetManager.Target : objectTable.LocalPlayer;
        if (actor == null)
        {
            SetStatus(Loc.T("Wardrobe.NoTarget"), true);
            return;
        }

        Apply(guid, actor, flags);
    }

    private void Apply(Guid guid, IGameObject? actor, ApplyFlag flags)
    {
        var result = glamourerIpc.Apply(guid, actor, flags);
        if (result == GlamourerApiEc.Success)
        {
            SetStatus(Loc.T("Wardrobe.Worn.Status", designs.TryGetValue(guid, out var design) ? design.DisplayName : string.Empty), false);
            if (actor != null && actor.Address == objectTable.LocalPlayer?.Address)
            {
                var recent = Config.GlamourerRecent;
                recent.Remove(guid);
                recent.Insert(0, guid);
                if (recent.Count > MaxRecent)
                {
                    recent.RemoveRange(MaxRecent, recent.Count - MaxRecent);
                }

                plugin.SaveConfiguration();
            }
        }
        else
        {
            SetStatus(Loc.T("GlamourerPreview.ApplyError", result), true);
        }
    }

    private void ToggleFavorite(Guid guid)
    {
        if (!Config.GlamourerFavorites.Remove(guid))
        {
            Config.GlamourerFavorites.Add(guid);
        }

        plugin.SaveConfiguration();
    }

    private static ApplyFlag ModifierFlags()
    {
        var io = ImGui.GetIO();
        return io.KeyCtrl
            ? ApplyFlag.Once | ApplyFlag.Equipment
            : io.KeyShift
                ? ApplyFlag.Once | ApplyFlag.Customization
                : ApplyFlagEx.DesignDefault;
    }

    private void SaveImage(Guid guid, Func<string, string?> save)
    {
        var folderPath = Path.Combine(previewRootDirectory, guid.ToString());
        Directory.CreateDirectory(folderPath);
        var error = save(folderPath);
        previewPathCache.Remove(guid);
        if (error == null)
        {
            SetStatus(Loc.T("GlamourerPreview.Saved"), false);
        }
        else
        {
            SetStatus(string.IsNullOrEmpty(error) ? Loc.T("PreviewManager.Error.Generic") : error, true);
        }
    }

    private void SetStatus(string message, bool error)
    {
        statusMessage = message;
        statusIsError = error;
        statusAt = Environment.TickCount64;
    }

    private void PollPendingUrlTask()
    {
        if (pendingUrlTask is not { IsCompleted: true })
        {
            return;
        }

        var task = pendingUrlTask;
        pendingUrlTask = null;
        if (pendingUrlDesign is { } guid)
        {
            previewPathCache.Remove(guid);
        }

        var (success, error) = task.IsCompletedSuccessfully ? task.Result : (false, task.Exception?.GetBaseException().Message);
        if (success)
        {
            urlInput = string.Empty;
            SetStatus(Loc.T("GlamourerPreview.Saved"), false);
        }
        else
        {
            SetStatus(string.IsNullOrEmpty(error) ? Loc.T("PreviewManager.Error.Generic") : error, true);
        }
    }

    private static string FolderOf(string fullPath)
    {
        var slash = fullPath.LastIndexOf('/');
        return slash > 0 ? fullPath[..slash].Replace("/", " › ") : string.Empty;
    }

    private string? GetPreviewPath(Guid guid)
    {
        if (!previewPathCache.TryGetValue(guid, out var path))
        {
            path = ModPreviewScanner.FindPreviewImage(Path.Combine(previewRootDirectory, guid.ToString()));
            previewPathCache[guid] = path;
        }

        return path;
    }

    private void RefreshIfDue()
    {
        if (DateTime.UtcNow - lastRefresh >= RefreshInterval)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var result = glamourerIpc.GetDesignList();
        glamourerAvailable = result != null;
        designs = result ?? designs;
        if (result != null)
        {
            organization = glamourerIpc.GetOrganization();
        }

        lastRefresh = DateTime.UtcNow;
        if (selected is { } guid && !designs.ContainsKey(guid))
        {
            selected = null;
        }

        previewPathCache.Clear();
    }
}
