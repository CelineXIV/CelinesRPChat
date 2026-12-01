using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace KitC4T.Services;

internal sealed unsafe class TargetRadarService : IDisposable
{
    private readonly Plugin plugin;
    private readonly IFramework framework;
    private readonly IObjectTable objectTable;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IChatGui chatGui;
    private long nextUpdate;

    public TargetRadarService(Plugin plugin, IFramework framework, IObjectTable objectTable, IClientState clientState, ICondition condition, IChatGui chatGui)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.objectTable = objectTable;
        this.clientState = clientState;
        this.condition = condition;
        this.chatGui = chatGui;
        framework.Update += OnUpdate;
    }

    public sealed class Entry
    {
        public ulong ObjectId;
        public string Name = string.Empty;
        public string World = string.Empty;
        public DateTime TargetedAt;
        public DateTime LastTargeting;
        public bool TargetingMe;
        public string? TheirTarget;
        public float Distance;
        public float Angle;
        public bool InRange;
        public string Job = string.Empty;
        public byte Role;
        public int Level;
        public string CompanyTag = string.Empty;
        public ulong ContentId;
        public bool Mutual;
        public List<string> Followers = new();
        public List<bool> FollowersMutual = new();
    }

    public List<Entry> Entries { get; } = new();

    public HashSet<string> Hidden { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        framework.Update -= OnUpdate;
    }

    public void Remove(Entry entry) => Entries.Remove(entry);

    public void Clear() => Entries.Clear();

    private void OnUpdate(IFramework fw)
    {
        var config = plugin.Configuration;
        if (!config.TargetRadarEnabled)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now < nextUpdate)
        {
            return;
        }

        nextUpdate = now + Math.Clamp(config.TargetRadarUpdateMs, 50, 2000);
        var me = objectTable.LocalPlayer;
        if (me == null)
        {
            return;
        }

        var myId = me.GameObjectId;
        var seen = new HashSet<ulong>();
        var targetsOf = new Dictionary<ulong, List<(ulong Id, string Name)>>();
        var targetOfPlayer = new Dictionary<ulong, ulong>();
        foreach (var obj in objectTable)
        {
            if (obj is not IPlayerCharacter other || other.GameObjectId == myId)
            {
                continue;
            }

            var target = (ulong)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)other.Address)->GetTargetId();
            if (target == 0)
            {
                continue;
            }

            targetOfPlayer[other.GameObjectId] = target;
            if (!targetsOf.TryGetValue(target, out var list))
            {
                list = new List<(ulong, string)>();
                targetsOf[target] = list;
            }

            list.Add((other.GameObjectId, other.Name.TextValue));
        }

        foreach (var obj in objectTable)
        {
            if (obj is not IPlayerCharacter player || player.GameObjectId == myId)
            {
                continue;
            }

            var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)player.Address;
            var hard = (ulong)native->GetTargetId();
            var soft = (ulong)native->SoftTargetId;
            var targetingMe = hard == myId || (config.TargetRadarIncludeSoftTarget && soft == myId);
            var playerName = player.Name.TextValue;
            var playerWorld = player.HomeWorld.ValueNullable?.Name.ExtractText() ?? string.Empty;
            var existing = Entries.Find(e => e.ObjectId == player.GameObjectId)
                ?? Entries.Find(e => !seen.Contains(e.ObjectId) && e.Name == playerName && e.World == playerWorld);
            if (existing != null)
            {
                existing.ObjectId = player.GameObjectId;
            }

            if (!targetingMe && existing == null)
            {
                continue;
            }

            seen.Add(player.GameObjectId);
            if (existing == null)
            {
                existing = new Entry
                {
                    ObjectId = player.GameObjectId,
                    Name = player.Name.TextValue,
                    World = player.HomeWorld.ValueNullable?.Name.ExtractText() ?? string.Empty,
                    TargetedAt = DateTime.Now,
                };
                Entries.Insert(0, existing);
                if (!Hidden.Contains(existing.Name))
                {
                    Alert(player, existing);
                }
            }
            else if (targetingMe && !existing.TargetingMe)
            {
                existing.TargetedAt = DateTime.Now;
                Entries.Remove(existing);
                Entries.Insert(0, existing);
                if (!Hidden.Contains(existing.Name))
                {
                    Alert(player, existing);
                }
            }

            existing.TargetingMe = targetingMe;
            if (targetingMe)
            {
                existing.LastTargeting = DateTime.Now;
            }

            if (targetingMe)
            {
                existing.TheirTarget = null;
            }
            else if (hard != 0 && objectTable.SearchById(hard) is IPlayerCharacter theirTarget)
            {
                existing.TheirTarget = theirTarget.Name.TextValue;
            }
            else
            {
                existing.TheirTarget = null;
            }
            existing.Distance = Vector3.Distance(me.Position, player.Position);
            existing.Angle = RelativeAngle(me, player.Position);
            existing.InRange = true;
            existing.Job = player.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? string.Empty;
            existing.Role = player.ClassJob.ValueNullable?.Role ?? 0;
            existing.Level = player.Level;
            existing.CompanyTag = player.CompanyTag.TextValue;
            existing.ContentId = native->ContentId;
            existing.Mutual = hard != 0 && targetOfPlayer.TryGetValue(hard, out var back) && back == player.GameObjectId;
            existing.Followers.Clear();
            existing.FollowersMutual.Clear();
            if (targetsOf.TryGetValue(player.GameObjectId, out var followers))
            {
                foreach (var (followerId, followerName) in followers)
                {
                    if (followerId == hard)
                    {
                        continue;
                    }

                    existing.Followers.Add(followerName);
                    existing.FollowersMutual.Add(targetOfPlayer.TryGetValue(player.GameObjectId, out var mine) && mine == followerId);
                }
            }
        }

        foreach (var entry in Entries)
        {
            if (!seen.Contains(entry.ObjectId))
            {
                entry.InRange = false;
                entry.TargetingMe = false;
                entry.TheirTarget = null;
                entry.Followers.Clear();
                entry.FollowersMutual.Clear();
            }
        }

        if (config.TargetRadarDisplaySeconds > 0)
        {
            var cutoff = DateTime.Now.AddSeconds(-config.TargetRadarDisplaySeconds);
            Entries.RemoveAll(e => !e.TargetingMe && e.LastTargeting < cutoff);
        }

        var max = Math.Max(1, config.TargetRadarMaxPlayers);
        if (Entries.Count > max)
        {
            var keep = Entries.Where(e => e.TargetingMe).Concat(Entries.Where(e => !e.TargetingMe)).Take(max).ToHashSet();
            Entries.RemoveAll(e => !keep.Contains(e));
        }
    }

    private static float RelativeAngle(IPlayerCharacter me, Vector3 other)
    {
        var delta = other - me.Position;
        var worldAngle = MathF.Atan2(delta.X, delta.Z);
        var relative = worldAngle - me.Rotation;
        while (relative > MathF.PI)
        {
            relative -= MathF.PI * 2f;
        }

        while (relative < -MathF.PI)
        {
            relative += MathF.PI * 2f;
        }

        return relative;
    }

    private void Alert(IPlayerCharacter player, Entry entry)
    {
        var config = plugin.Configuration;
        if (!AlertAllowed(player))
        {
            return;
        }

        if (config.TargetRadarSoundId > 0)
        {
            try
            {
                UIGlobals.PlaySoundEffect((uint)(36 + config.TargetRadarSoundId), null, null, 0);
            }
            catch (Exception)
            {
            }
        }

        if (config.TargetRadarChatAlert)
        {
            chatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = "[KitC4T] " + Loc.T("TargetRadar.ChatAlert", entry.Name) });
        }
    }

    private bool AlertAllowed(IPlayerCharacter player)
    {
        var config = plugin.Configuration;
        var inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
        if (clientState.IsPvP)
        {
            var enemy = player.StatusFlags.HasFlag(StatusFlags.Hostile);
            return enemy ? config.TargetRadarAlertPvPEnemy : config.TargetRadarAlertPvPAlly;
        }

        return inDuty ? config.TargetRadarAlertPvEAlly : config.TargetRadarAlertOutsideDuty;
    }
}
