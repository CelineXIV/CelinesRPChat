using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Glamourer.Api.Enums;

namespace KitC4T.Services;

internal sealed class ProfileService : IDisposable
{
    private readonly Plugin plugin;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private long restoreAt;

    public ProfileService(Plugin plugin, IFramework framework, IClientState clientState, IObjectTable objectTable)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.clientState = clientState;
        this.objectTable = objectTable;
        SyncActiveBody();
        plugin.Wardrobe.SessionChanged = OnSessionChanged;
        clientState.Login += OnLogin;
        framework.Update += OnUpdate;
        if (clientState.IsLoggedIn)
        {
            restoreAt = Environment.TickCount64 + 2500;
        }
    }

    private bool restoring;

    private void OnSessionChanged(List<SessionMod> mods)
    {
        if (restoring)
        {
            return;
        }

        Config.WardrobeSession = mods;
        Config.WardrobeSessionOwner = objectTable.LocalPlayer?.Name.TextValue ?? Config.WardrobeSessionOwner;
        plugin.SaveConfiguration();
    }

    private void RestoreSession()
    {
        var name = objectTable.LocalPlayer?.Name.TextValue;
        if (!Config.WardrobeRestoreSession || Config.WardrobeSession.Count == 0 || name == null || !string.Equals(name, Config.WardrobeSessionOwner, StringComparison.Ordinal) || !plugin.Wardrobe.PenumbraAvailable)
        {
            return;
        }

        var saved = Config.WardrobeSession.ToList();
        restoring = true;
        try
        {
            plugin.Wardrobe.RestoreSession(saved);
        }
        finally
        {
            restoring = false;
        }

        Config.WardrobeSession = saved;
    }

    private Configuration Config => plugin.Configuration;

    public WardrobeProfile? Active => Config.Profiles.Find(p => p.Id == Config.ActiveProfile);

    public BodyPreset? ActiveBody => Active?.Body is { } id ? Config.BodyPresets.Find(b => b.Id == id) : null;

    public bool MultipleBodies => Config.BodyPresets.Count >= 2;

    public string? LastError { get; private set; }

    public void Dispose()
    {
        clientState.Login -= OnLogin;
        framework.Update -= OnUpdate;
    }

    public void SyncActiveBody() => WardrobePiece.ActiveBody = ActiveBody?.Id;

    public BodyPreset? Body(Guid id) => Config.BodyPresets.Find(b => b.Id == id);

    public string BodyNames(WardrobePiece piece) => string.Join(", ", piece.Bodies.Select(Body).Where(b => b != null).Select(b => b!.Name));

    public void AssignDefaultBody(WardrobePiece piece)
    {
        if (MultipleBodies && ActiveBody is { } body && piece.Bodies.Count == 0)
        {
            piece.Bodies.Add(body.Id);
        }
    }

    public bool Fits(WardrobePiece piece) => piece.Bodies.Count == 0 || ActiveBody is not { } body || piece.Bodies.Contains(body.Id);

    private void OnLogin() => restoreAt = Environment.TickCount64 + 2500;

    private void OnUpdate(IFramework fw)
    {
        if (restoreAt == 0 || Environment.TickCount64 < restoreAt || objectTable.LocalPlayer == null)
        {
            return;
        }

        restoreAt = 0;
        RestoreSession();
        if (Config.ProfileRestoreOnLogin && Active is { } profile)
        {
            Apply(profile, false);
        }
    }

    public void Switch(WardrobeProfile? profile)
    {
        Config.ActiveProfile = profile?.Id;
        plugin.SaveConfiguration();
        SyncActiveBody();
        if (profile == null)
        {
            plugin.Wardrobe.ClearBody();
            return;
        }

        Apply(profile, profile.WearLastOutfit);
    }

    public void ApplyBodyOnly()
    {
        var body = ActiveBody;
        var wardrobe = plugin.Wardrobe;
        if (!wardrobe.PenumbraAvailable)
        {
            return;
        }

        if (body == null)
        {
            wardrobe.ClearBody();
            return;
        }

        var others = Config.BodyPresets.Where(b => b.Id != body.Id).SelectMany(b => b.Mods)
            .Where(m => body.Mods.All(own => !string.Equals(own.Directory, m.Directory, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(m => m.Directory, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        LastError = wardrobe.ApplyBody(body.Mods, others);
    }

    private void Apply(WardrobeProfile profile, bool wearOutfit)
    {
        LastError = null;
        ApplyBodyOnly();
        var me = objectTable.LocalPlayer;
        if (me != null && profile.BaseLook is { } look)
        {
            var result = plugin.GlamourerIpc.Apply(look, me, ApplyFlagEx.DesignDefault);
            if (result != GlamourerApiEc.Success)
            {
                LastError ??= "Glamourer: " + result;
            }
        }

        if (me != null && wearOutfit && profile.LastOutfit is { } outfit)
        {
            if (plugin.GlamourerIpc.Apply(outfit, me, ApplyFlag.Once | ApplyFlag.Equipment) == GlamourerApiEc.Success && plugin.Wardrobe.PenumbraAvailable)
            {
                plugin.Wardrobe.ApplyOutfitMods(plugin.Designs.Load(outfit)?.Mods ?? new List<WardrobeMod>());
            }
        }

        foreach (var (_, id) in plugin.Wardrobe.Worn.ToList())
        {
            if (Config.WardrobePieces.Find(p => p.Id == id) is { } piece)
            {
                plugin.Wardrobe.Wear(piece, Array.Empty<WardrobeConflict>(), false);
            }
        }
    }

    public void RememberOutfit(Guid outfit)
    {
        if (Active is { } profile && profile.LastOutfit != outfit)
        {
            profile.LastOutfit = outfit;
            plugin.SaveConfiguration();
        }
    }
}
