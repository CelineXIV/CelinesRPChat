using System;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace KitC4T.Services;

internal sealed unsafe class TradeAutoAcceptService : IDisposable
{
    private const string LogPrefix = "[KitC4T][AutoAcceptTrade]";

    private const long DebounceMs = 600;

    private const uint PartnerNameNodeId = 17;

    private const uint PromptTextNodeId = 2;

    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly Configuration configuration;

    private bool listenersRegistered;
    private bool waitingForOwnConfirm;
    private string? lastAcceptedItemsSnapshot;
    private string? pendingItemsSnapshot;
    private long pendingSinceTicks;

    public TradeAutoAcceptService(IFramework framework, IGameGui gameGui, IAddonLifecycle addonLifecycle, IObjectTable objectTable, IPluginLog log, Configuration configuration)
    {
        this.framework = framework;
        this.gameGui = gameGui;
        this.addonLifecycle = addonLifecycle;
        this.objectTable = objectTable;
        this.log = log;
        this.configuration = configuration;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled == listenersRegistered)
        {
            return;
        }

        if (enabled)
        {
            framework.Update += OnFrameworkUpdate;
            addonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesno", OnSelectYesnoOpened);

            ResetTradeState();
            listenersRegistered = true;
            log.Info($"{LogPrefix} Enabled.");
        }
        else
        {
            framework.Update -= OnFrameworkUpdate;
            addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesno", OnSelectYesnoOpened);

            listenersRegistered = false;
            log.Info($"{LogPrefix} Disabled.");
        }
    }

    private void ResetTradeState()
    {
        waitingForOwnConfirm = false;
        lastAcceptedItemsSnapshot = null;
        pendingItemsSnapshot = null;
    }

    private void OnFrameworkUpdate(IFramework frameworkInstance)
    {
        if (!configuration.AutoAcceptTradeEnabled)
        {
            return;
        }

        try
        {
            var addon = gameGui.GetAddonByName<AtkUnitBase>("Trade");
            if (addon == null)
            {
                if (waitingForOwnConfirm || lastAcceptedItemsSnapshot != null || pendingItemsSnapshot != null)
                {
                    ResetTradeState();
                }

                return;
            }

            if (waitingForOwnConfirm)
            {
                return;
            }

            var partnerName = FindTextNode(addon, PartnerNameNodeId)?.Trim();
            if (string.IsNullOrWhiteSpace(partnerName) || !IsWhitelisted(partnerName))
            {
                pendingItemsSnapshot = null;
                return;
            }

            var itemsSnapshot = GetPartnerItemsSnapshot();
            if (itemsSnapshot == null || itemsSnapshot == lastAcceptedItemsSnapshot)
            {
                pendingItemsSnapshot = null;
                return;
            }

            if (itemsSnapshot != pendingItemsSnapshot)
            {
                pendingItemsSnapshot = itemsSnapshot;
                pendingSinceTicks = Environment.TickCount64;
                return;
            }

            if (Environment.TickCount64 - pendingSinceTicks < DebounceMs)
            {
                return;
            }

            log.Info($"{LogPrefix} Whitelisted partner \"{partnerName}\" has items in the trade - auto-accepting.");
            lastAcceptedItemsSnapshot = itemsSnapshot;
            pendingItemsSnapshot = null;
            waitingForOwnConfirm = true;

            var values = stackalloc AtkValue[2];
            values[0].Type = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int;
            values[0].Int = 0;
            addon->FireCallback(2, values, true);
        }
        catch (Exception ex)
        {
            log.Error(ex, $"{LogPrefix} Failed while checking the trade partner.");
        }
    }

    private void OnSelectYesnoOpened(AddonEvent type, AddonArgs args)
    {
        if (!configuration.AutoAcceptTradeEnabled || !waitingForOwnConfirm)
        {
            return;
        }

        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            var prompt = FindTextNode(addon, PromptTextNodeId);

            if (prompt == null || !prompt.Contains("trade", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            log.Info($"{LogPrefix} Confirming trade completion dialog: \"{prompt}\"");
            waitingForOwnConfirm = false;

            var value = stackalloc AtkValue[1];
            value[0].Type = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int;
            value[0].Int = 0;
            addon->FireCallback(1, value, true);
        }
        catch (Exception ex)
        {
            log.Error(ex, $"{LogPrefix} Failed while confirming the trade dialog.");
        }
    }

    private bool IsWhitelisted(string partnerName)
    {
        IPlayerCharacter? match = null;
        foreach (var obj in objectTable)
        {
            if (obj is not IPlayerCharacter character || !string.Equals(character.Name.TextValue, partnerName, StringComparison.Ordinal))
            {
                continue;
            }

            if (match != null)
            {
                log.Warning($"{LogPrefix} Multiple nearby characters named \"{partnerName}\" - refusing to auto-accept (ambiguous identity).");
                return false;
            }

            match = character;
        }

        if (match == null)
        {
            log.Warning($"{LogPrefix} Could not resolve \"{partnerName}\" to a nearby character - refusing to auto-accept.");
            return false;
        }

        var world = match.HomeWorld.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrEmpty(world))
        {
            return false;
        }

        var identity = $"{partnerName}@{world}";
        foreach (var entry in configuration.AutoAcceptTradeWhitelist)
        {
            if (string.Equals(entry.Trim(), identity, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe string? GetPartnerItemsSnapshot()
    {
        var agent = AgentTrade.Instance();
        if (agent == null)
        {
            return null;
        }

        var hasItems = false;
        var snapshot = new StringBuilder();
        foreach (var item in agent->ItemsReviece)
        {
            if (item.Id != 0)
            {
                hasItems = true;
            }

            snapshot.Append(item.Id).Append(':').Append(item.StackSize).Append(',');
        }

        return hasItems ? snapshot.ToString() : null;
    }

    private static string? FindTextNode(AtkUnitBase* addon, uint nodeId)
    {
        if (addon == null)
        {
            return null;
        }

        var nodes = addon->UldManager.Nodes;
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i].Value;
            if (node != null && node->NodeId == nodeId && node->Type == NodeType.Text)
            {
                return ((AtkTextNode*)node)->NodeText.ToString();
            }
        }

        return null;
    }

    public void Dispose() => SetEnabled(false);
}
