using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace KitC4T.Windows;

internal sealed class ProfilesPanel
{
    private readonly Plugin plugin;
    private bool openManager;
    private string modSearch = string.Empty;
    private List<KeyValuePair<string, string>> modList = new();
    private HashSet<string> enabledMods = new(StringComparer.OrdinalIgnoreCase);

    public ProfilesPanel(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public Func<IReadOnlyList<(Guid Id, string Name)>>? BaseLooks { get; set; }

    private static float S => ImGuiHelpers.GlobalScale;

    private Configuration Config => plugin.Configuration;

    public void DrawSelector()
    {
        var profiles = plugin.Profiles;
        var active = profiles.Active;
        var label = active == null ? Loc.T("Profiles.None") : active.Name + (profiles.ActiveBody is { } activeBody ? "  ·  " + activeBody.Name : string.Empty);
        ImGui.SetNextItemWidth(MathF.Min(220f * S, ImGui.GetContentRegionAvail().X * 0.3f));
        using (var combo = ImRaii.Combo("##profileSelect", label))
        {
            if (combo)
            {
                if (UiKit.MenuItem(FontAwesomeIcon.UserSlash, Loc.T("Profiles.None"), selected: active == null))
                {
                    profiles.Switch(null);
                }

                foreach (var profile in Config.Profiles)
                {
                    var body = profile.Body is { } id ? profiles.Body(id)?.Name : null;
                    if (UiKit.MenuItem(FontAwesomeIcon.UserAlt, profile.Name + (body != null ? "  ·  " + body : string.Empty) + "##" + profile.Id, selected: profile == active))
                    {
                        profiles.Switch(profile);
                    }
                }

                ImGui.Separator();
                if (UiKit.MenuItem(FontAwesomeIcon.Cog, Loc.T("Profiles.Manage")))
                {
                    openManager = true;
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.T("Profiles.SelectorTooltip"));
        }

        DrawManager();
    }

    private void DrawManager()
    {
        if (openManager)
        {
            openManager = false;
            ImGui.OpenPopup("##profileManager");
        }

        ImGui.SetNextWindowSize(new Vector2(620f, 560f) * S);
        using var popup = ImRaii.Popup("##profileManager");
        if (!popup)
        {
            return;
        }

        using (plugin.NavFont?.Push())
        {
            ImGui.TextColored(UiKit.Glow, Loc.T("Profiles.Title").ToUpperInvariant());
        }

        UiKit.Hint(Loc.T("Profiles.Intro"));
        if (plugin.Profiles.LastError is { } error)
        {
            ImGui.TextColored(UiKit.Bad, error);
        }

        using var child = ImRaii.Child("##profileManagerBody", new Vector2(-1, -1));
        UiKit.Section(Loc.T("Profiles.ProfilesHeader"));
        DrawProfiles();
        UiKit.Section(Loc.T("Profiles.BodiesHeader"));
        DrawBodies();
    }

    private void DrawProfiles()
    {
        WardrobeProfile? remove = null;
        var looks = BaseLooks?.Invoke() ?? Array.Empty<(Guid, string)>();
        foreach (var profile in Config.Profiles)
        {
            using var id = ImRaii.PushId(profile.Id.ToString());
            ImGui.SetNextItemWidth(150f * S);
            var name = profile.Name;
            if (ImGui.InputTextWithHint("##name", Loc.T("Profiles.NameHint"), ref name, 40))
            {
                profile.Name = name;
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(130f * S);
            var bodyName = profile.Body is { } bodyId ? plugin.Profiles.Body(bodyId)?.Name ?? "?" : Loc.T("Profiles.NoBody");
            using (var combo = ImRaii.Combo("##body", bodyName))
            {
                if (combo)
                {
                    if (ImGui.Selectable(Loc.T("Profiles.NoBody"), profile.Body == null))
                    {
                        SetBody(profile, null);
                    }

                    foreach (var body in Config.BodyPresets)
                    {
                        if (ImGui.Selectable(body.Name + "##" + body.Id, profile.Body == body.Id))
                        {
                            SetBody(profile, body.Id);
                        }
                    }
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("Profiles.BodyTooltip"));
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(160f * S);
            var lookName = profile.BaseLook is { } lookId ? looks.FirstOrDefault(l => l.Item1 == lookId).Item2 ?? Loc.T("Outfit.BaseMissing") : Loc.T("Outfit.NoBase");
            using (var combo = ImRaii.Combo("##look", lookName))
            {
                if (combo)
                {
                    if (ImGui.Selectable(Loc.T("Outfit.NoBase"), profile.BaseLook == null))
                    {
                        profile.BaseLook = null;
                        plugin.SaveConfiguration();
                    }

                    foreach (var (lookGuid, lookLabel) in looks)
                    {
                        if (ImGui.Selectable(lookLabel + "##" + lookGuid, profile.BaseLook == lookGuid))
                        {
                            profile.BaseLook = lookGuid;
                            plugin.SaveConfiguration();
                        }
                    }
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("Profiles.LookTooltip"));
            }

            ImGui.SameLine();
            var wear = profile.WearLastOutfit;
            if (ImGui.Checkbox("##wear", ref wear))
            {
                profile.WearLastOutfit = wear;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.T("Profiles.WearLastTooltip"));
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.TrashAlt))
            {
                remove = profile;
            }
        }

        if (remove != null)
        {
            Config.Profiles.Remove(remove);
            if (Config.ActiveProfile == remove.Id)
            {
                plugin.Profiles.Switch(null);
            }

            plugin.SaveConfiguration();
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Profiles.Add")))
        {
            Config.Profiles.Add(new WardrobeProfile { Name = Loc.T("Profiles.NewName", Config.Profiles.Count + 1), Body = Config.BodyPresets.FirstOrDefault()?.Id });
            plugin.SaveConfiguration();
        }

        var restore = Config.ProfileRestoreOnLogin;
        if (ImGui.Checkbox(Loc.T("Profiles.RestoreOnLogin"), ref restore))
        {
            Config.ProfileRestoreOnLogin = restore;
            plugin.SaveConfiguration();
        }
    }

    private void SetBody(WardrobeProfile profile, Guid? body)
    {
        profile.Body = body;
        plugin.SaveConfiguration();
        if (Config.ActiveProfile == profile.Id)
        {
            plugin.Profiles.SyncActiveBody();
            plugin.Profiles.ApplyBodyOnly();
        }
    }

    private void DrawBodies()
    {
        UiKit.Hint(Loc.T("Profiles.BodiesHint"));
        BodyPreset? remove = null;
        foreach (var body in Config.BodyPresets)
        {
            using var id = ImRaii.PushId(body.Id.ToString());
            ImGui.Spacing();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiKit.Accent, FontAwesomeIcon.Child.ToIconString());
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(160f * S);
            var name = body.Name;
            if (ImGui.InputTextWithHint("##bodyName", Loc.T("Profiles.BodyNameHint"), ref name, 24))
            {
                body.Name = name;
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
            var users = Config.WardrobePieces.Count(p => p.Bodies.Contains(body.Id));
            ImGui.TextDisabled(Loc.T("Profiles.BodyPieces", users));
            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.TrashAlt))
            {
                remove = body;
            }

            using (ImRaii.PushIndent(26f * S))
            {
                WardrobeMod? removeMod = null;
                foreach (var mod in body.Mods)
                {
                    using var modId = ImRaii.PushId(mod.Directory);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted("• " + mod.Name);
                    ImGui.SameLine();
                    if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
                    {
                        removeMod = mod;
                    }
                }

                if (removeMod != null)
                {
                    body.Mods.Remove(removeMod);
                    plugin.SaveConfiguration();
                }

                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Link, Loc.T("Profiles.AddBodyMod")))
                {
                    modSearch = string.Empty;
                    modList = plugin.Wardrobe.GetModList().OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase).ToList();
                    enabledMods = plugin.Wardrobe.EnabledMods();
                    ImGui.OpenPopup("##bodyMod");
                }

                DrawModPicker(body);
            }
        }

        if (remove != null)
        {
            Config.BodyPresets.Remove(remove);
            foreach (var profile in Config.Profiles.Where(p => p.Body == remove.Id))
            {
                profile.Body = null;
            }

            foreach (var piece in Config.WardrobePieces)
            {
                piece.Bodies.Remove(remove.Id);
                piece.BodyVariants.Remove(remove.Id);
            }

            plugin.Profiles.SyncActiveBody();
            plugin.SaveConfiguration();
        }

        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, Loc.T("Profiles.AddBody")))
        {
            Config.BodyPresets.Add(new BodyPreset { Name = Loc.T("Profiles.NewBody", Config.BodyPresets.Count + 1) });
            plugin.SaveConfiguration();
        }
    }

    private void DrawModPicker(BodyPreset body)
    {
        ImGui.SetNextWindowSize(new Vector2(360f, 380f) * S);
        using var popup = ImRaii.Popup("##bodyMod");
        if (!popup)
        {
            return;
        }

        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##bodyModSearch", Loc.T("Pieces.ModSearch"), ref modSearch, 100);
        UiKit.Hint(Loc.T("Profiles.BodyModHint"));
        using var list = ImRaii.Child("##bodyModList", new Vector2(-1, -1));
        foreach (var group in new[] { true, false })
        {
            foreach (var (directory, name) in modList)
            {
                if (enabledMods.Contains(directory) != group)
                {
                    continue;
                }

                if (modSearch.Length > 0 && !name.Contains(modSearch, StringComparison.OrdinalIgnoreCase) && !directory.Contains(modSearch, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var linked = body.Mods.Any(m => string.Equals(m.Directory, directory, StringComparison.OrdinalIgnoreCase));
                using (ImRaii.PushColor(ImGuiCol.Text, UiKit.Good, group))
                {
                    if (ImGui.Selectable(name + "##" + directory, linked) && !linked)
                    {
                        var mod = plugin.Wardrobe.CaptureCurrent(directory, name) ?? new WardrobeMod { Directory = directory, Name = name };
                        body.Mods.Add(mod);
                        plugin.SaveConfiguration();
                        ImGui.CloseCurrentPopup();
                    }
                }
            }
        }
    }
}
