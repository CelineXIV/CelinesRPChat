using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KitC4T.Services;

internal static unsafe class AppVolume
{
    private static readonly Guid ClsidDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly Guid IidSessionControl2 = new("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d");
    private static readonly Guid IidSimpleVolume = new("87CE5498-68D6-44E5-9215-6DA47EF883D8");
    private static readonly Dictionary<uint, string> ProcessNames = new();
    private static Guid eventContext = Guid.NewGuid();

    public static float? Get(ICollection<string> names)
    {
        float? level = null;
        ForEach(names, volume =>
        {
            float value;
            if (level == null && ((delegate* unmanaged[Stdcall]<IntPtr, float*, int>)Slot(volume, 4))(volume, &value) >= 0)
            {
                level = value;
            }
        });
        return level;
    }

    public static void Set(ICollection<string> names, float level)
    {
        level = Math.Clamp(level, 0f, 1f);
        ForEach(names, volume =>
        {
            fixed (Guid* context = &eventContext)
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, float, Guid*, int>)Slot(volume, 3))(volume, level, context);
            }
        });
    }

    private static void ForEach(ICollection<string> names, Action<IntPtr> action)
    {
        if (names.Count == 0)
        {
            return;
        }

        IntPtr enumerator = 0;
        IntPtr devices = 0;
        try
        {
            var clsid = ClsidDeviceEnumerator;
            var iid = IidDeviceEnumerator;
            if (CoCreateInstance(ref clsid, IntPtr.Zero, 23, ref iid, out enumerator) < 0 || enumerator == 0)
            {
                return;
            }

            if (((delegate* unmanaged[Stdcall]<IntPtr, int, uint, IntPtr*, int>)Slot(enumerator, 3))(enumerator, 0, 1, &devices) < 0 || devices == 0)
            {
                return;
            }

            uint count;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(devices, 3))(devices, &count) < 0)
            {
                return;
            }

            for (uint i = 0; i < count; i++)
            {
                IntPtr device;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(devices, 4))(devices, i, &device) < 0 || device == 0)
                {
                    continue;
                }

                try
                {
                    OnDevice(device, names, action);
                }
                finally
                {
                    Release(device);
                }
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            Release(devices);
            Release(enumerator);
        }
    }

    private static void OnDevice(IntPtr device, ICollection<string> names, Action<IntPtr> action)
    {
        IntPtr manager;
        var iid = IidSessionManager2;
        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)Slot(device, 3))(device, &iid, 23, IntPtr.Zero, &manager) < 0 || manager == 0)
        {
            return;
        }

        IntPtr sessions = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(manager, 5))(manager, &sessions) < 0 || sessions == 0)
            {
                return;
            }

            int count;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(sessions, 3))(sessions, &count) < 0)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                IntPtr session;
                if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(sessions, 4))(sessions, i, &session) < 0 || session == 0)
                {
                    continue;
                }

                try
                {
                    var control = Query(session, IidSessionControl2);
                    if (control == 0)
                    {
                        continue;
                    }

                    uint pid;
                    var matches = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(control, 14))(control, &pid) >= 0 && pid != 0 && names.Contains(NameOf(pid));
                    Release(control);
                    if (!matches)
                    {
                        continue;
                    }

                    var volume = Query(session, IidSimpleVolume);
                    if (volume != 0)
                    {
                        try
                        {
                            action(volume);
                        }
                        finally
                        {
                            Release(volume);
                        }
                    }
                }
                finally
                {
                    Release(session);
                }
            }
        }
        finally
        {
            Release(sessions);
            Release(manager);
        }
    }

    private static string NameOf(uint pid)
    {
        if (ProcessNames.TryGetValue(pid, out var name))
        {
            return name;
        }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName.ToLowerInvariant();
        }
        catch (Exception)
        {
            name = string.Empty;
        }

        if (ProcessNames.Count > 500)
        {
            ProcessNames.Clear();
        }

        ProcessNames[pid] = name;
        return name;
    }

    private static void* Slot(IntPtr obj, int slot) => (*(void***)obj)[slot];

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

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr instance);
}
