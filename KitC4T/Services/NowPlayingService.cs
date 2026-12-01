using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Dalamud.Plugin.Services;

namespace KitC4T.Services;

internal sealed unsafe class NowPlayingService : IDisposable
{
    internal sealed record Snapshot(string App, string Title, string Artist, string Album, int Status, long PositionTicks, long EndTicks, DateTime UpdatedUtc, byte[]? Cover, int CoverVersion,
        IReadOnlyList<string> Sources, bool CanShuffle, bool CanRepeat, bool Shuffle, int Repeat, float? Volume)
    {
        public string Source => FriendlyApp(App);

        public bool IsPlaying => Status == 4;

        public bool IsPaused => Status == 5;
    }

    internal enum Command
    {
        TogglePlayPause,
        Next,
        Previous,
        SetShuffle,
        SetRepeat,
    }

    private const int StatusCompleted = 1;
    private const int MaxCoverBytes = 8 * 1024 * 1024;

    private static readonly Guid IidManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid IidRandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidDataReaderFactory = new("d7527847-57da-4e15-914c-06806699a098");

    private readonly IPluginLog log;
    private readonly object gate = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly ConcurrentQueue<(Command Command, int Value)> commands = new();
    private float pendingVolume = -1f;
    private string[] volumeTargets = Array.Empty<string>();
    private long lastPoll;
    private Thread? thread;
    private volatile bool running;
    private Snapshot? current;
    private string coverKey = string.Empty;
    private byte[]? cover;
    private int coverVersion;
    private int coverAttempts;

    public NowPlayingService(IPluginLog log)
    {
        this.log = log;
    }

    public volatile string PreferredSource = string.Empty;

    public Snapshot? Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled && thread == null)
        {
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "KitC4T NowPlaying" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            return;
        }

        if (!enabled && thread != null)
        {
            running = false;
            wake.Set();
            thread.Join(3000);
            thread = null;
            lock (gate)
            {
                current = null;
            }

            coverKey = string.Empty;
            cover = null;
        }
    }

    public void Send(Command command, int value = 0)
    {
        commands.Enqueue((command, value));
        wake.Set();
    }

    public void SetVolume(float level)
    {
        Volatile.Write(ref pendingVolume, Math.Clamp(level, 0f, 1f));
        wake.Set();
    }

    public void Dispose()
    {
        SetEnabled(false);
        wake.Dispose();
    }

    private void Loop()
    {
        var init = RoInitialize(1);
        IntPtr manager = 0;
        try
        {
            while (running)
            {
                try
                {
                    if (manager == 0)
                    {
                        manager = RequestManager();
                    }

                    var volume = Interlocked.Exchange(ref pendingVolume, -1f);
                    if (volume >= 0f && volumeTargets.Length > 0)
                    {
                        AppVolume.Set(volumeTargets, volume);
                        if (Environment.TickCount64 - lastPoll < 800 && commands.IsEmpty)
                        {
                            wake.WaitOne(60);
                            continue;
                        }
                    }

                    if (manager != 0)
                    {
                        lastPoll = Environment.TickCount64;
                        Poll(manager);
                    }
                }
                catch (Exception ex)
                {
                    log.Debug(ex, "[KitC4T] Medienanzeige konnte nicht gelesen werden.");
                    if (manager != 0)
                    {
                        Release(manager);
                        manager = 0;
                    }
                }

                wake.WaitOne(manager == 0 ? 5000 : 1000);
            }
        }
        finally
        {
            if (manager != 0)
            {
                Release(manager);
            }

            if (init >= 0)
            {
                RoUninitialize();
            }
        }
    }

    private IntPtr RequestManager()
    {
        var statics = Activate("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", IidManagerStatics);
        if (statics == 0)
        {
            return 0;
        }

        try
        {
            IntPtr op;
            return CallPtr(statics, 6, &op) < 0 ? 0 : AwaitObject(op);
        }
        finally
        {
            Release(statics);
        }
    }

    private void Poll(IntPtr manager)
    {
        var preferred = PreferredSource;
        var sources = new List<string>();
        IntPtr session = 0;
        IntPtr list;
        if (CallPtr(manager, 7, &list) >= 0 && list != 0)
        {
            uint size;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(list, 7))(list, &size) >= 0)
            {
                for (uint i = 0; i < size; i++)
                {
                    IntPtr candidate;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, 6))(list, i, &candidate) < 0 || candidate == 0)
                    {
                        continue;
                    }

                    var name = FriendlyApp(ReadString(candidate, 6));
                    if (!sources.Contains(name))
                    {
                        sources.Add(name);
                    }

                    if (session == 0 && preferred.Length > 0 && string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase))
                    {
                        session = candidate;
                    }
                    else
                    {
                        Release(candidate);
                    }
                }
            }

            Release(list);
        }

        if (session == 0 && CallPtr(manager, 6, &session) < 0)
        {
            session = 0;
        }

        if (session == 0)
        {
            commands.Clear();
            lock (gate)
            {
                current = null;
            }

            return;
        }

        try
        {
            var app = ReadString(session, 6);
            volumeTargets = ProcessNamesFor(app);
            var commanded = false;
            while (commands.TryDequeue(out var entry))
            {
                IntPtr op = 0;
                var hr = entry.Command switch
                {
                    Command.Next => CallPtr(session, 16, &op),
                    Command.Previous => CallPtr(session, 17, &op),
                    Command.SetShuffle => ((delegate* unmanaged[Stdcall]<IntPtr, byte, IntPtr*, int>)Slot(session, 23))(session, (byte)(entry.Value != 0 ? 1 : 0), &op),
                    Command.SetRepeat => ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(session, 21))(session, entry.Value, &op),
                    _ => CallPtr(session, 20, &op),
                };
                if (hr >= 0 && op != 0)
                {
                    Wait(op, 1500);
                    Release(op);
                }

                commanded = true;
            }

            if (commanded)
            {
                Thread.Sleep(250);
            }

            string title = string.Empty, artist = string.Empty, album = string.Empty;
            IntPtr thumbnail = 0;
            IntPtr propsOp;
            if (CallPtr(session, 7, &propsOp) >= 0 && propsOp != 0)
            {
                var props = AwaitObject(propsOp);
                if (props != 0)
                {
                    title = ReadString(props, 6);
                    artist = ReadString(props, 9);
                    album = ReadString(props, 10);
                    CallPtr(props, 15, &thumbnail);
                    Release(props);
                }
            }

            var status = 0;
            byte canShuffle = 0, canRepeat = 0, shuffle = 0;
            var repeat = 0;
            IntPtr playback;
            if (CallPtr(session, 9, &playback) >= 0 && playback != 0)
            {
                CallInt(playback, 7, &status);
                IntPtr controls;
                if (CallPtr(playback, 6, &controls) >= 0 && controls != 0)
                {
                    ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(controls, 17))(controls, &canShuffle);
                    ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(controls, 18))(controls, &canRepeat);
                    Release(controls);
                }

                IntPtr repeatRef;
                if (CallPtr(playback, 9, &repeatRef) >= 0 && repeatRef != 0)
                {
                    CallInt(repeatRef, 6, &repeat);
                    Release(repeatRef);
                }

                IntPtr shuffleRef;
                if (CallPtr(playback, 11, &shuffleRef) >= 0 && shuffleRef != 0)
                {
                    ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(shuffleRef, 6))(shuffleRef, &shuffle);
                    Release(shuffleRef);
                }

                Release(playback);
            }

            long start = 0, end = 0, position = 0, updated = 0;
            IntPtr timeline;
            if (CallPtr(session, 8, &timeline) >= 0 && timeline != 0)
            {
                CallLong(timeline, 6, &start);
                CallLong(timeline, 7, &end);
                CallLong(timeline, 10, &position);
                CallLong(timeline, 11, &updated);
                Release(timeline);
            }

            var key = app + "|" + title + "|" + artist;
            if (key != coverKey)
            {
                coverKey = key;
                cover = null;
                coverAttempts = 0;
                coverVersion++;
            }

            if (cover == null && thumbnail != 0 && coverAttempts < 5)
            {
                coverAttempts++;
                cover = ReadThumbnail(thumbnail);
                if (cover != null)
                {
                    coverVersion++;
                }
            }

            if (thumbnail != 0)
            {
                Release(thumbnail);
            }

            DateTime updatedUtc;
            try
            {
                updatedUtc = updated > 0 ? DateTime.FromFileTimeUtc(updated) : DateTime.UtcNow;
            }
            catch (ArgumentOutOfRangeException)
            {
                updatedUtc = DateTime.UtcNow;
            }

            var volume = volumeTargets.Length > 0 ? AppVolume.Get(volumeTargets) : null;
            var snapshot = new Snapshot(app, title, artist, album, status, Math.Max(0, position - start), Math.Max(0, end - start), updatedUtc, cover, coverVersion,
                sources, canShuffle != 0, canRepeat != 0, shuffle != 0, repeat, volume);
            lock (gate)
            {
                current = snapshot;
            }
        }
        finally
        {
            Release(session);
        }
    }

    internal static string FriendlyApp(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("spotify"))
        {
            return "Spotify";
        }

        if (lower.Contains("firefox") || System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9A-Fa-f]{16}$"))
        {
            return "Firefox";
        }

        if (lower.Contains("chrome"))
        {
            return "Chrome";
        }

        if (lower.Contains("msedge"))
        {
            return "Edge";
        }

        if (lower.Contains("opera"))
        {
            return "Opera";
        }

        if (lower.Contains("zunemusic") || lower.Contains("zunevideo") || lower.Contains("wmplayer") || lower.Contains("mediaplayer"))
        {
            return "Media Player";
        }

        if (lower.Contains("vlc"))
        {
            return "VLC";
        }

        if (lower.Contains("tidal"))
        {
            return "TIDAL";
        }

        if (lower.Contains("deezer"))
        {
            return "Deezer";
        }

        if (lower.Contains("applemusic") || lower.Contains("itunes"))
        {
            return "Apple Music";
        }

        var name = id;
        var bang = name.LastIndexOf('!');
        if (bang >= 0)
        {
            name = name[(bang + 1)..];
        }

        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name.Length > 0 ? name : "Media";
    }

    private static string[] ProcessNamesFor(string id) => FriendlyApp(id) switch
    {
        "Spotify" => new[] { "spotify" },
        "Firefox" => new[] { "firefox" },
        "Chrome" => new[] { "chrome" },
        "Edge" => new[] { "msedge" },
        "Opera" => new[] { "opera", "opera_gx" },
        "Media Player" => new[] { "microsoft.media.player", "wmplayer", "video.ui", "music.ui" },
        "VLC" => new[] { "vlc" },
        "TIDAL" => new[] { "tidal", "tidalplayer" },
        "Deezer" => new[] { "deezer" },
        "Apple Music" => new[] { "applemusic", "amplibraryagent", "itunes" },
        var other => new[] { other.ToLowerInvariant() },
    };

    private byte[]? ReadThumbnail(IntPtr reference)
    {
        IntPtr op;
        if (CallPtr(reference, 6, &op) < 0 || op == 0)
        {
            return null;
        }

        var stream = AwaitObject(op);
        if (stream == 0)
        {
            return null;
        }

        try
        {
            var random = Query(stream, IidRandomAccessStream);
            if (random == 0)
            {
                return null;
            }

            try
            {
                ulong size;
                if (((delegate* unmanaged[Stdcall]<IntPtr, ulong*, int>)Slot(random, 6))(random, &size) < 0 || size == 0 || size > MaxCoverBytes)
                {
                    return null;
                }

                IntPtr input;
                if (((delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr*, int>)Slot(random, 8))(random, 0, &input) < 0 || input == 0)
                {
                    return null;
                }

                try
                {
                    var factory = Activate("Windows.Storage.Streams.DataReader", IidDataReaderFactory);
                    if (factory == 0)
                    {
                        return null;
                    }

                    IntPtr reader;
                    var created = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(factory, 6))(factory, input, &reader);
                    Release(factory);
                    if (created < 0 || reader == 0)
                    {
                        return null;
                    }

                    try
                    {
                        IntPtr load;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(reader, 29))(reader, (uint)size, &load) < 0 || load == 0)
                        {
                            return null;
                        }

                        var loaded = Wait(load, 3000);
                        Release(load);
                        if (!loaded)
                        {
                            return null;
                        }

                        var bytes = new byte[size];
                        fixed (byte* buffer = bytes)
                        {
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, int>)Slot(reader, 14))(reader, (uint)size, buffer) < 0)
                            {
                                return null;
                            }
                        }

                        return bytes;
                    }
                    finally
                    {
                        Release(reader);
                    }
                }
                finally
                {
                    Release(input);
                }
            }
            finally
            {
                Release(random);
            }
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[KitC4T] Cover konnte nicht gelesen werden.");
            return null;
        }
        finally
        {
            Release(stream);
        }
    }

    private bool Wait(IntPtr operation, int timeoutMs = 3000)
    {
        var info = Query(operation, IidAsyncInfo);
        if (info == 0)
        {
            return false;
        }

        try
        {
            var watch = Stopwatch.StartNew();
            while (running && watch.ElapsedMilliseconds < timeoutMs)
            {
                int status;
                if (CallInt(info, 7, &status) < 0)
                {
                    return false;
                }

                if (status == StatusCompleted)
                {
                    return true;
                }

                if (status > StatusCompleted)
                {
                    return false;
                }

                Thread.Sleep(5);
            }

            return false;
        }
        finally
        {
            Release(info);
        }
    }

    private IntPtr AwaitObject(IntPtr operation)
    {
        try
        {
            if (!Wait(operation))
            {
                return 0;
            }

            IntPtr result;
            return CallPtr(operation, 8, &result) < 0 ? 0 : result;
        }
        finally
        {
            Release(operation);
        }
    }

    private static IntPtr Activate(string className, Guid iid)
    {
        if (WindowsCreateString(className, (uint)className.Length, out var name) < 0)
        {
            return 0;
        }

        try
        {
            return RoGetActivationFactory(name, ref iid, out var factory) < 0 ? 0 : factory;
        }
        finally
        {
            WindowsDeleteString(name);
        }
    }

    private static string ReadString(IntPtr obj, int slot)
    {
        IntPtr value;
        if (CallPtr(obj, slot, &value) < 0 || value == 0)
        {
            return string.Empty;
        }

        try
        {
            uint length;
            var chars = WindowsGetStringRawBuffer(value, &length);
            return chars == null ? string.Empty : new string(chars, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(value);
        }
    }

    private static void* Slot(IntPtr obj, int slot) => (*(void***)obj)[slot];

    private static int CallPtr(IntPtr obj, int slot, IntPtr* result) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, result);

    private static int CallInt(IntPtr obj, int slot, int* result) => ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(obj, slot))(obj, result);

    private static int CallLong(IntPtr obj, int slot, long* result) => ((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Slot(obj, slot))(obj, result);

    private static IntPtr Query(IntPtr obj, Guid iid)
    {
        IntPtr result;
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(obj, 0))(obj, &iid, &result) < 0 ? 0 : result;
    }

    private static void Release(IntPtr obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 2))(obj);
        }
    }

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll")]
    private static extern void RoUninitialize();

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, uint* length);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
}
