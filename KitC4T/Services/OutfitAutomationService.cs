using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin.Services;
using Glamourer.Api.Enums;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;

namespace KitC4T.Services;

internal enum OutfitTrigger
{
    Login,
    JobChange,
    ZoneChange,
    Manual,
}

internal sealed class OutfitAutomationService : IDisposable
{
    private readonly Plugin plugin;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly IDataManager data;
    private readonly GlamourerIpcService glamourer;
    private readonly IPluginLog log;
    private OutfitTrigger? pending;
    private long pendingAt;
    private long pendingUntil;

    public OutfitAutomationService(Plugin plugin, IFramework framework, IClientState clientState, IObjectTable objectTable, IDataManager data, GlamourerIpcService glamourer, IPluginLog log)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.data = data;
        this.glamourer = glamourer;
        this.log = log;
        clientState.Login += OnLogin;
        clientState.ClassJobChanged += OnJobChanged;
        clientState.TerritoryChanged += OnTerritoryChanged;
        framework.Update += OnUpdate;
    }

    public string LastAction { get; private set; } = string.Empty;

    public void Dispose()
    {
        clientState.Login -= OnLogin;
        clientState.ClassJobChanged -= OnJobChanged;
        clientState.TerritoryChanged -= OnTerritoryChanged;
        framework.Update -= OnUpdate;
    }

    public (string Name, uint World)? CurrentCharacter()
    {
        var me = objectTable.LocalPlayer;
        return me == null ? null : (me.Name.TextValue, me.HomeWorld.RowId);
    }

    public string RaceName(uint race, int gender)
    {
        var row = data.GetExcelSheet<Race>().GetRowOrDefault(race);
        return row == null ? race.ToString() : (gender == 1 ? row.Value.Feminine : row.Value.Masculine).ExtractText();
    }

    public string TribeName(uint tribe, int gender)
    {
        var row = data.GetExcelSheet<Tribe>().GetRowOrDefault(tribe);
        return row == null ? tribe.ToString() : (gender == 1 ? row.Value.Feminine : row.Value.Masculine).ExtractText();
    }

    public string WorldName(uint world) => world == 0 ? string.Empty : data.GetExcelSheet<World>().GetRowOrDefault(world)?.Name.ExtractText() ?? world.ToString();

    public List<(uint Id, string Abbreviation, string Name, int Kind)> Jobs()
    {
        var result = new List<(uint, string, string, int)>();
        foreach (var job in data.GetExcelSheet<ClassJob>())
        {
            var abbreviation = job.Abbreviation.ExtractText();
            if (job.RowId == 0 || abbreviation.Length == 0 || (job.JobIndex == 0 && job.DohDolJobIndex < 0))
            {
                continue;
            }

            var kind = job.DohDolJobIndex < 0 ? 0 : job.RowId <= 15 ? 1 : 2;
            result.Add((job.RowId, abbreviation, job.Name.ExtractText(), kind));
        }

        return result.OrderBy(j => j.Item4).ThenBy(j => j.Item2).ToList();
    }

    private void OnLogin() => Queue(OutfitTrigger.Login, 3500);

    private void OnJobChanged(uint classJobId) => Queue(OutfitTrigger.JobChange, 1500);

    private void OnTerritoryChanged(uint territory)
    {
        if (pending != OutfitTrigger.Login)
        {
            Queue(OutfitTrigger.ZoneChange, 2500);
        }
    }

    private void Queue(OutfitTrigger trigger, int delay)
    {
        if (!plugin.Configuration.OutfitAutomationEnabled)
        {
            return;
        }

        if (pending == OutfitTrigger.Login && trigger != OutfitTrigger.Login)
        {
            return;
        }

        pending = trigger;
        pendingAt = Environment.TickCount64 + delay;
        pendingUntil = Environment.TickCount64 + 30000;
    }

    private void OnUpdate(IFramework fw)
    {
        if (pending is not { } trigger || Environment.TickCount64 < pendingAt)
        {
            return;
        }

        if (objectTable.LocalPlayer == null)
        {
            if (Environment.TickCount64 > pendingUntil)
            {
                pending = null;
            }

            return;
        }

        pending = null;
        Run(trigger);
    }

    public bool Matches(OutfitRule rule, OutfitTrigger trigger)
    {
        if (!rule.Enabled || rule.Designs.Count == 0)
        {
            return false;
        }

        var triggered = trigger switch
        {
            OutfitTrigger.Login => rule.OnLogin,
            OutfitTrigger.JobChange => rule.OnJobChange,
            OutfitTrigger.ZoneChange => rule.OnZoneChange,
            _ => true,
        };

        if (!triggered)
        {
            return false;
        }

        var me = objectTable.LocalPlayer;
        if (me == null)
        {
            return false;
        }

        if (rule.CharacterName.Length > 0 && (!string.Equals(rule.CharacterName, me.Name.TextValue, StringComparison.OrdinalIgnoreCase) || (rule.CharacterWorld != 0 && rule.CharacterWorld != me.HomeWorld.RowId)))
        {
            return false;
        }

        return rule.Jobs.Count == 0 || rule.Jobs.Contains(me.ClassJob.RowId);
    }

    public void Run(OutfitTrigger trigger, OutfitRule? only = null)
    {
        var rules = only != null ? new List<OutfitRule> { only } : plugin.Configuration.OutfitRules.Where(r => Matches(r, trigger)).ToList();
        if (rules.Count == 0)
        {
            return;
        }

        var me = objectTable.LocalPlayer;
        if (me == null)
        {
            return;
        }

        var applied = new List<string>();
        var mods = new List<WardrobeMod>();
        var known = glamourer.GetDesignList();
        Guid? last = null;
        foreach (var guid in rules.SelectMany(r => r.Designs))
        {
            var result = glamourer.Apply(guid, me, ApplyFlagEx.DesignDefault);
            var name = known != null && known.TryGetValue(guid, out var info) ? info.DisplayName : guid.ToString()[..8];
            if (result != GlamourerApiEc.Success)
            {
                log.Warning($"[KitC4T] Outfit-Automatik: {name} konnte nicht angewendet werden ({result}).");
                continue;
            }

            applied.Add(name);
            last = guid;
            if (plugin.Designs.Load(guid)?.Mods is { } designMods)
            {
                foreach (var mod in designMods)
                {
                    mods.RemoveAll(m => string.Equals(m.Directory, mod.Directory, StringComparison.OrdinalIgnoreCase));
                    mods.Add(mod);
                }
            }
        }

        if (mods.Count > 0 && plugin.Wardrobe.PenumbraAvailable)
        {
            plugin.Wardrobe.ApplyOutfitMods(mods);
        }

        if (last is { } worn)
        {
            var recent = plugin.Configuration.GlamourerRecent;
            recent.Remove(worn);
            recent.Insert(0, worn);
            plugin.SaveConfiguration();
        }

        LastAction = $"{DateTime.Now:HH:mm} · {Loc.T("Automation.Trigger." + trigger)} → {string.Join(", ", applied)}";
    }

    public int ImportFromGlamourer()
    {
        var path = plugin.GlamourerConfig.AutomationFilePath;
        if (!File.Exists(path))
        {
            return 0;
        }

        var root = JObject.Parse(File.ReadAllText(path));
        if (root["Data"] is not JArray sets)
        {
            return 0;
        }

        var categories = data.GetExcelSheet<ClassJobCategory>();
        var jobs = Jobs();
        var count = 0;
        foreach (var set in sets.OfType<JObject>())
        {
            if ((bool?)set["Enabled"] == false || set["Designs"] is not JArray designs)
            {
                continue;
            }

            var identifiers = new List<JObject>();
            if (set["Identifier"] is JObject primary)
            {
                identifiers.Add(primary);
            }

            if (set["SecondaryIdentifiers"] is JArray secondary)
            {
                identifiers.AddRange(secondary.OfType<JObject>());
            }

            var characters = identifiers
                .Where(i => string.Equals((string?)i["Type"], "Player", StringComparison.OrdinalIgnoreCase))
                .Select(i => ((string?)i["PlayerName"] ?? string.Empty, (uint?)i["HomeWorld"] ?? 0))
                .Select(c => (c.Item1, c.Item2 == 65535 ? 0u : c.Item2))
                .Distinct()
                .ToList();
            if (characters.Count == 0)
            {
                characters.Add((string.Empty, 0u));
            }

            var byGroup = new Dictionary<uint, List<Guid>>();
            foreach (var entry in designs.OfType<JObject>())
            {
                if (!Guid.TryParse((string?)entry["Design"], out var guid))
                {
                    continue;
                }

                var group = (uint?)entry["Conditions"]?["JobGroup"] ?? 1;
                if (!byGroup.TryGetValue(group, out var list))
                {
                    byGroup[group] = list = new List<Guid>();
                }

                list.Add(guid);
            }

            foreach (var (name, world) in characters)
            {
                foreach (var (group, guids) in byGroup)
                {
                    var rule = new OutfitRule
                    {
                        Name = ((string?)set["Name"] ?? "Glamourer") + (group > 1 ? " · " + (categories.GetRowOrDefault(group)?.Name.ExtractText() ?? group.ToString()) : string.Empty),
                        CharacterName = name,
                        CharacterWorld = world,
                        OnLogin = true,
                        OnJobChange = true,
                        OnZoneChange = false,
                        Designs = guids,
                    };

                    if (group > 1 && categories.GetRowOrDefault(group) is { } category)
                    {
                        foreach (var job in jobs)
                        {
                            var property = typeof(ClassJobCategory).GetProperty(job.Abbreviation);
                            if (property?.GetValue(category) is true)
                            {
                                rule.Jobs.Add(job.Id);
                            }
                        }
                    }

                    plugin.Configuration.OutfitRules.Add(rule);
                    count++;
                }
            }
        }

        plugin.SaveConfiguration();
        return count;
    }
}
