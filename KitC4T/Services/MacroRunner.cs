using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;

namespace KitC4T.Services;

internal sealed class MacroRunner : IDisposable
{
    private const int MaxWaitMs = 60_000;

    private static readonly Regex WaitCommand = new(@"^/wait\s+(\d+(?:[.,]\d+)?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WaitSuffix = new(@"\s*<wait\.(\d+(?:[.,]\d+)?)>\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Queue<Step> queue = new();
    private DateTime nextSendTime = DateTime.MinValue;

    public MacroRunner(IFramework framework, IPluginLog log)
    {
        this.framework = framework;
        this.log = log;
        this.framework.Update += OnUpdate;
    }

    public bool IsRunning => queue.Count > 0;

    public Guid? RunningMacroId { get; private set; }

    public int RemainingSteps => queue.Count;

    public void Run(MacroSequence macro, int defaultDelayMs)
    {
        queue.Clear();
        EnqueueCommands(macro, defaultDelayMs);
        RunningMacroId = queue.Count > 0 ? macro.Id : null;
        nextSendTime = DateTime.UtcNow;
    }

    public void RunMany(IEnumerable<MacroSequence> macros, int defaultDelayMs, int initialDelayMs)
    {
        queue.Clear();
        foreach (var macro in macros)
        {
            EnqueueCommands(macro, defaultDelayMs);
        }

        RunningMacroId = null;
        nextSendTime = DateTime.UtcNow.AddMilliseconds(Math.Max(0, initialDelayMs));
    }

    public void Stop()
    {
        queue.Clear();
        RunningMacroId = null;
    }

    private void EnqueueCommands(MacroSequence macro, int defaultDelayMs)
    {
        var delay = Math.Max(0, macro.DelayOverrideMs ?? defaultDelayMs);
        foreach (var command in macro.Commands)
        {
            var text = command.Text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            var wait = WaitCommand.Match(text);
            if (wait.Success)
            {
                queue.Enqueue(new Step(null, ParseSeconds(wait.Groups[1].Value)));
                continue;
            }

            var suffix = WaitSuffix.Match(text);
            if (suffix.Success)
            {
                queue.Enqueue(new Step(text[..suffix.Index], ParseSeconds(suffix.Groups[1].Value)));
                continue;
            }

            queue.Enqueue(new Step(text, delay));
        }
    }

    private static int ParseSeconds(string value)
    {
        var seconds = double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return (int)Math.Clamp(seconds * 1000d, 0d, MaxWaitMs);
    }

    private void OnUpdate(IFramework fw)
    {
        if (queue.Count == 0 || DateTime.UtcNow < nextSendTime)
        {
            return;
        }

        var step = queue.Dequeue();
        if (step.Command != null)
        {
            try
            {
                ChatSender.Send(step.Command);
            }
            catch (Exception ex)
            {
                log.Error(ex, Loc.T("Log.SendError", step.Command));
            }
        }

        nextSendTime = DateTime.UtcNow.AddMilliseconds(step.DelayAfterMs);
        if (queue.Count == 0)
        {
            RunningMacroId = null;
        }
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        queue.Clear();
    }

    private readonly record struct Step(string? Command, int DelayAfterMs);
}
