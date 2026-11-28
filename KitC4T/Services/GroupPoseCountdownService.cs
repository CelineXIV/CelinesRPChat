using System;
using System.Collections.Generic;
using System.Threading;
using Dalamud.Game.Chat;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.FFXIV.Component.Shell;

namespace KitC4T.Services;

internal sealed unsafe class GroupPoseCountdownService : IDisposable
{
    private const string LogPrefix = "[KitC4T][GroupPoseCountdown]";

    public const int MaxDelayMs = 10000;

    private readonly IChatGui chatGui;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration configuration;
    private readonly Dictionary<string, long> lastTriggeredTicks = new(StringComparer.OrdinalIgnoreCase);

    private bool listenerRegistered;

    private CancellationTokenSource pendingCommandsCts = new();

    public GroupPoseCountdownService(IChatGui chatGui, IFramework framework, IPluginLog log, Configuration configuration)
    {
        this.chatGui = chatGui;
        this.framework = framework;
        this.log = log;
        this.configuration = configuration;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled == listenerRegistered)
        {
            return;
        }

        if (enabled)
        {
            chatGui.ChatMessage += OnChatMessage;
            listenerRegistered = true;
            log.Info($"{LogPrefix} Enabled.");
        }
        else
        {
            chatGui.ChatMessage -= OnChatMessage;
            lastTriggeredTicks.Clear();
            pendingCommandsCts.Cancel();
            pendingCommandsCts.Dispose();
            pendingCommandsCts = new CancellationTokenSource();
            listenerRegistered = false;
            log.Info($"{LogPrefix} Disabled.");
        }
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (!configuration.GroupPoseCountdownEnabled)
        {
            return;
        }

        try
        {
            var text = message.Message.TextValue;
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            foreach (var trigger in configuration.GroupPoseCountdownTriggers)
            {
                if (!trigger.Enabled || string.IsNullOrWhiteSpace(trigger.Codeword) || string.IsNullOrWhiteSpace(trigger.Command))
                {
                    continue;
                }

                if (!Matches(text, trigger))
                {
                    continue;
                }

                if (lastTriggeredTicks.TryGetValue(trigger.Codeword, out var lastTicks) && Environment.TickCount64 - lastTicks < Math.Max(0, configuration.GroupPoseCooldownMs))
                {
                    continue;
                }

                lastTriggeredTicks[trigger.Codeword] = Environment.TickCount64;
                var delayMs = Math.Clamp(trigger.DelayMs, 0, MaxDelayMs);
                log.Info($"{LogPrefix} Codeword \"{trigger.Codeword}\" detected - running \"{trigger.Command}\" in {delayMs} ms.");
                if (delayMs == 0)
                {
                    ExecuteChatCommand(trigger.Command);
                }
                else
                {
                    var command = trigger.Command;
                    framework.RunOnTick(() => ExecuteChatCommand(command), TimeSpan.FromMilliseconds(delayMs), cancellationToken: pendingCommandsCts.Token);
                }
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, $"{LogPrefix} Failed while checking a chat message for codewords.");
        }
    }

    private static bool Matches(string text, GroupPoseCountdownTrigger trigger)
    {
        var codeword = trigger.Codeword.Trim();
        if (!trigger.WholeWord)
        {
            return text.Contains(codeword, StringComparison.OrdinalIgnoreCase);
        }

        var index = 0;
        while ((index = text.IndexOf(codeword, index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var before = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var end = index + codeword.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after)
            {
                return true;
            }

            index = end;
        }

        return false;
    }

    public void RunNow(GroupPoseCountdownTrigger trigger)
    {
        var delayMs = Math.Clamp(trigger.DelayMs, 0, MaxDelayMs);
        var command = trigger.Command;
        if (delayMs == 0)
        {
            ExecuteChatCommand(command);
        }
        else
        {
            framework.RunOnTick(() => ExecuteChatCommand(command), TimeSpan.FromMilliseconds(delayMs), cancellationToken: pendingCommandsCts.Token);
        }
    }

    private void ExecuteChatCommand(string command)
    {
        var shellModule = RaptureShellModule.Instance();
        if (shellModule == null)
        {
            log.Warning($"{LogPrefix} RaptureShellModule not available - could not run \"{command}\".");
            return;
        }

        var chatCommand = new Utf8String();
        chatCommand.Ctor();
        try
        {
            chatCommand.SetString(command);
            ((ShellCommandModule*)shellModule)->ExecuteCommandInner(&chatCommand, shellModule->UIModule);
        }
        finally
        {
            chatCommand.Dtor();
        }
    }

    public void Dispose() => SetEnabled(false);
}
