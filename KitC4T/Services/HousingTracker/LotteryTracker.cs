using System;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace KitC4T.Services.HousingTracker;

internal sealed unsafe class LotteryTracker : IDisposable
{
    public static readonly TimeSpan EntryLength = TimeSpan.FromDays(5);
    public static readonly TimeSpan ResultsLength = TimeSpan.FromDays(4);

    private const long MinimumDeposit = 1_000_000;
    private const long WatchAfterCloseMs = 90_000;

    private readonly Plugin plugin;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly ITargetManager targetManager;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;

    private Pending? pending;
    private long nextReminderCheck;

    public LotteryTracker(Plugin plugin, IAddonLifecycle addonLifecycle, IFramework framework, IClientState clientState, IObjectTable objectTable, ITargetManager targetManager, IChatGui chatGui, IPluginLog log)
    {
        this.plugin = plugin;
        this.addonLifecycle = addonLifecycle;
        this.framework = framework;
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.targetManager = targetManager;
        this.chatGui = chatGui;
        this.log = log;
        addonLifecycle.RegisterListener(AddonEvent.PostSetup, "HousingSignBoard", OnSignBoardOpened);
        addonLifecycle.RegisterListener(AddonEvent.PreFinalize, "HousingSignBoard", OnSignBoardClosed);
        framework.Update += OnUpdate;
    }

    public event Action? EntriesChanged;

    public static DateTimeOffset? ResultsEnd(HousingLotteryEntry entry) => entry.EntryPhaseEnd + ResultsLength;

    public void Dispose()
    {
        addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "HousingSignBoard", OnSignBoardOpened);
        addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, "HousingSignBoard", OnSignBoardClosed);
        framework.Update -= OnUpdate;
    }

    public bool IsEntered(string world, string district, int ward, int plot) =>
        plugin.Configuration.HousingEntries.Exists(e => e.Matches(world, district, ward, plot));

    public void Toggle(string world, string district, int ward, int plot, long price, DateTimeOffset? entryPhaseEnd)
    {
        var entries = plugin.Configuration.HousingEntries;
        if (entries.RemoveAll(e => e.Matches(world, district, ward, plot)) == 0)
        {
            entries.Add(new HousingLotteryEntry
            {
                World = world,
                District = district,
                Ward = ward,
                Plot = plot,
                Price = price,
                EntryPhaseEnd = entryPhaseEnd,
            });
        }

        plugin.SaveConfiguration();
        EntriesChanged?.Invoke();
    }

    public void Remove(HousingLotteryEntry entry)
    {
        plugin.Configuration.HousingEntries.Remove(entry);
        plugin.SaveConfiguration();
        EntriesChanged?.Invoke();
    }

    public void FillPhaseEnds(DateTimeOffset entryPhaseEnd)
    {
        var changed = false;
        foreach (var entry in plugin.Configuration.HousingEntries)
        {
            if (entry.EntryPhaseEnd == null && entry.EnteredAt < entryPhaseEnd.LocalDateTime)
            {
                entry.EntryPhaseEnd = entryPhaseEnd;
                changed = true;
            }
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private void OnSignBoardOpened(AddonEvent type, AddonArgs args)
    {
        if (!plugin.Configuration.HousingDetectEntries)
        {
            return;
        }

        try
        {
            var territory = (uint)clientState.TerritoryType;
            var district = PlotLocator.DistrictNameFor(territory);
            var housing = HousingManager.Instance();
            var target = targetManager.Target;
            if (district == null || housing == null || target == null)
            {
                return;
            }

            var ward = housing->GetCurrentWard();
            var plot = plugin.PlotLocator.NearestPlot(territory, target.Position.X, target.Position.Z, 45f);
            var world = objectTable.LocalPlayer?.CurrentWorld.ValueNullable?.Name.ExtractText();
            if (ward < 0 || plot == null || string.IsNullOrEmpty(world))
            {
                return;
            }

            pending = new Pending(world, district, ward, plot.Value, Gil(), null);
            log.Debug($"[KitC4T] Schild geöffnet: {district} Bezirk {ward + 1} Nr. {plot.Value + 1}");
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[KitC4T] Schild konnte nicht zugeordnet werden.");
        }
    }

    private void OnSignBoardClosed(AddonEvent type, AddonArgs args)
    {
        if (pending is { } open)
        {
            pending = open with { ClosedAt = Environment.TickCount64 };
        }
    }

    private void OnUpdate(IFramework fw)
    {
        if (pending is { } watch)
        {
            if (watch.ClosedAt is { } closed && Environment.TickCount64 - closed > WatchAfterCloseMs)
            {
                pending = null;
            }
            else
            {
                var gil = Gil();
                var spent = watch.GilBefore - gil;
                if (spent >= MinimumDeposit)
                {
                    pending = null;
                    Detected(watch, spent);
                }
                else if (gil > watch.GilBefore)
                {
                    pending = watch with { GilBefore = gil };
                }
            }
        }

        var now = Environment.TickCount64;
        if (now >= nextReminderCheck)
        {
            nextReminderCheck = now + 60_000;
            CheckReminders();
        }
    }

    private void Detected(Pending watch, long spent)
    {
        if (IsEntered(watch.World, watch.District, watch.Ward, watch.Plot))
        {
            return;
        }

        plugin.Configuration.HousingEntries.Add(new HousingLotteryEntry
        {
            World = watch.World,
            District = watch.District,
            Ward = watch.Ward,
            Plot = watch.Plot,
            Price = spent,
            AutoDetected = true,
        });
        plugin.SaveConfiguration();
        EntriesChanged?.Invoke();
        Print(Loc.T("HousingEntries.Detected", Address(watch.District, watch.Ward, watch.Plot)));
    }

    private void CheckReminders()
    {
        if (!clientState.IsLoggedIn || !plugin.Configuration.HousingEntryReminders)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var changed = false;
        var entries = plugin.Configuration.HousingEntries;
        foreach (var entry in entries.ToList())
        {
            if (entry.EntryPhaseEnd is not { } entryEnd)
            {
                continue;
            }

            var resultsEnd = entryEnd + ResultsLength;
            if (now > resultsEnd + TimeSpan.FromDays(2))
            {
                entries.Remove(entry);
                changed = true;
                continue;
            }

            if (now >= entryEnd && now < resultsEnd && !entry.NotifiedResults)
            {
                entry.NotifiedResults = true;
                changed = true;
                Print(Loc.T("HousingEntries.ResultsReady", Address(entry.District, entry.Ward, entry.Plot), resultsEnd.LocalDateTime.ToString("ddd HH:mm", Loc.Culture)));
            }
            else if (now >= resultsEnd - TimeSpan.FromHours(24) && now < resultsEnd && !entry.NotifiedDeadline)
            {
                entry.NotifiedDeadline = true;
                entry.NotifiedResults = true;
                changed = true;
                Print(Loc.T("HousingEntries.DeadlineSoon", Address(entry.District, entry.Ward, entry.Plot), resultsEnd.LocalDateTime.ToString("ddd HH:mm", Loc.Culture)));
            }
        }

        if (changed)
        {
            plugin.SaveConfiguration();
            EntriesChanged?.Invoke();
        }
    }

    public static string Address(string district, int ward, int plot) =>
        $"{district}, {Loc.T("HousingTracker.WardShort")} {ward + 1}, {Loc.T("HousingTracker.PlotShort")} {plot + 1}";

    private void Print(string text)
    {
        chatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = "[KitC4T] " + text });
    }

    private static long Gil()
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetGil();
    }

    private readonly record struct Pending(string World, string District, int Ward, int Plot, long GilBefore, long? ClosedAt);
}
