using System;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Hooking;
using Dalamud.Memory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using GameCamera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace KitC4T.Services;

internal sealed unsafe class CameraService : IDisposable
{
    private const string NoClipSignature = "E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ?? F3 0F 10 44 24 ?? 41 B7 01";
    private const string WalkInputSignature = "E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D";
    private const string FlyInputSignature = "E8 ?? ?? ?? ?? 0F B6 0D ?? ?? ?? ?? B8";
    private static readonly byte[] NoClipPatch = { 0x30, 0xC0, 0x90, 0x90, 0x90 };

    private delegate void UpdateDelegate(GameCamera* camera);

    private delegate GameObject* TargetDelegate(GameCamera* camera);

    private delegate void WalkInputDelegate(void* self, float* left, float* forward, float* turn, byte* backwardOrStrafe, byte* a6, byte additive);

    private delegate void FlyInputDelegate(void* self, float* input);

    private readonly Plugin plugin;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IKeyState keyState;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly IGameInteropProvider interop;
    private readonly IGameConfig gameConfig;
    private readonly ICondition condition;
    private Hook<UpdateDelegate>? updateHook;
    private Hook<TargetDelegate>? targetHook;
    private bool hookAttempted;
    private readonly nint noClipAddress;
    private readonly byte[]? noClipOriginal;
    private readonly Hook<WalkInputDelegate>? walkHook;
    private readonly Hook<FlyInputDelegate>? flyHook;
    private bool noClipActive;
    private (float MinDistance, float MaxDistance, float MinFoV, float MaxFoV, float DirVMin, float DirVMax)? defaults;
    private long applyAt;

    public CameraService(Plugin plugin, IFramework framework, IClientState clientState, IKeyState keyState, IObjectTable objectTable, ISigScanner sigScanner, IGameInteropProvider interop, IGameConfig gameConfig, ICondition condition, IPluginLog log)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.clientState = clientState;
        this.keyState = keyState;
        this.objectTable = objectTable;
        this.log = log;
        this.interop = interop;
        this.gameConfig = gameConfig;
        this.condition = condition;
        TryHook();

        try
        {
            var address = sigScanner.ScanModule(NoClipSignature);
            var original = MemoryHelper.ReadRaw(address, NoClipPatch.Length);
            if (original[0] == 0xE8 && MemoryHelper.ReadRaw(address + 5, 2) is [0x84, 0xC0])
            {
                noClipAddress = address;
                noClipOriginal = original;
            }
            else
            {
                log.Warning("[KitC4T] Kamera-Kollision: unerwartete Bytes, Patch deaktiviert.");
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Kamera-Kollision: Stelle nicht gefunden.");
        }

        try
        {
            walkHook = interop.HookFromAddress<WalkInputDelegate>(sigScanner.ScanText(WalkInputSignature), WalkDetour);
            walkHook.Enable();
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Bewegungssperre (Laufen): Stelle nicht gefunden.");
        }

        try
        {
            flyHook = interop.HookFromAddress<FlyInputDelegate>(sigScanner.ScanText(FlyInputSignature), FlyDetour);
            flyHook.Enable();
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Bewegungssperre (Fliegen): Stelle nicht gefunden.");
        }

        framework.Update += OnUpdate;
        clientState.TerritoryChanged += OnTerritoryChanged;
        clientState.Login += OnLogin;
        if (Enabled)
        {
            ApplyNoClip(plugin.Configuration.CameraNoClip);
            applyAt = Environment.TickCount64 + 1000;
        }
    }

    public bool Enabled => plugin.Configuration.CameraEnabled;

    public void SetEnabled(bool enabled)
    {
        plugin.Configuration.CameraEnabled = enabled;
        plugin.SaveConfiguration();
        if (enabled)
        {
            TryHook();
            ApplyNoClip(plugin.Configuration.CameraNoClip);
            ApplyPreset();
        }
        else
        {
            StopFreecam();
            OrbitTarget = null;
            ApplyNoClip(false);
            RestoreDefaults();
        }

        plugin.UpdateFreecamCommand();
    }

    public bool MovementLockAvailable => walkHook != null;

    public bool HooksReady => updateHook != null && targetHook != null;

    private void TryHook()
    {
        if (hookAttempted || !Enabled)
        {
            return;
        }

        try
        {
            var manager = CameraManager.Instance();
            if (manager == null || manager->Camera == null || manager->Camera->VirtualTable == null)
            {
                return;
            }

            hookAttempted = true;
            var vtable = (nint*)manager->Camera->VirtualTable;
            updateHook = interop.HookFromAddress<UpdateDelegate>(vtable[3], UpdateDetour);
            targetHook = interop.HookFromAddress<TargetDelegate>(vtable[18], TargetDetour);
            updateHook.Enable();
            targetHook.Enable();
            log.Information("[KitC4T] Kamera-Hooks gesetzt.");
        }
        catch (Exception ex)
        {
            hookAttempted = true;
            log.Warning(ex, "[KitC4T] Kamera-Hooks konnten nicht gesetzt werden.");
        }
    }

    public bool NoClipAvailable => noClipAddress != 0 && noClipOriginal != null;

    public bool FreecamAvailable => Enabled && updateHook != null;

    public bool FreecamActive { get; private set; }

    public ulong? OrbitTarget { get; private set; }

    public Vector3 FreecamPosition { get; private set; }

    private Vector3 freecamForward = Vector3.UnitZ;
    private Vector3 freecamInput;
    private float freecamSpeedFactor = 1f;
    private Vector3 freecamVelocity;
    private long freecamLastTick;
    private float yawSign = 1f;
    private float pitchSign = 1f;
    private bool calibrated;
    private float? lockedRotation;
    private float ownYaw;
    private float ownPitch;
    private float frozenH;
    private float frozenV;

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        clientState.TerritoryChanged -= OnTerritoryChanged;
        clientState.Login -= OnLogin;
        StopFreecam();
        ApplyNoClip(false);
        RestoreDefaults();
        if (legacySwitched)
        {
            SetMoveMode(1);
            legacySwitched = false;
        }

        if (combatSwitched)
        {
            SetMoveMode(0);
            combatSwitched = false;
        }

        updateHook?.Dispose();
        targetHook?.Dispose();
        walkHook?.Dispose();
        flyHook?.Dispose();
    }

    public void ApplyNoClip(bool enable)
    {
        enable &= Enabled;
        if (!NoClipAvailable || enable == noClipActive)
        {
            return;
        }

        try
        {
            MemoryHelper.ChangePermission(noClipAddress, NoClipPatch.Length, MemoryProtection.ExecuteReadWrite, out var old);
            MemoryHelper.WriteRaw(noClipAddress, enable ? NoClipPatch : noClipOriginal!);
            MemoryHelper.ChangePermission(noClipAddress, NoClipPatch.Length, old);
            noClipActive = enable;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Kamera-Kollision konnte nicht umgeschaltet werden.");
        }
    }

    public void ToggleFreecam()
    {
        if (FreecamActive)
        {
            StopFreecam();
        }
        else
        {
            StartFreecam();
        }
    }

    public void StartFreecam()
    {
        if (!FreecamAvailable || FreecamActive)
        {
            return;
        }

        var camera = Camera();
        if (camera == null)
        {
            return;
        }

        var start = camera->CameraBase.SceneCamera.Object.Position;
        FreecamPosition = new Vector3(start.X, start.Y, start.Z);
        var look = camera->CameraBase.SceneCamera.LookAtVector;
        Calibrate(camera, new Vector3(look.X - start.X, look.Y - start.Y, look.Z - start.Z));
        freecamVelocity = Vector3.Zero;
        freecamInput = Vector3.Zero;
        freecamLastTick = System.Diagnostics.Stopwatch.GetTimestamp();
        lockedRotation = Player() is var me && me != null ? me->Rotation : null;
        ownYaw = camera->DirH;
        ownPitch = camera->DirV;
        frozenH = lockedRotation is { } r ? Wrap(r + MathF.PI) : camera->DirH;
        frozenV = 0f;
        FreecamActive = true;
        ApplyNoClip(true);
    }

    private void Calibrate(GameCamera* camera, Vector3 measured)
    {
        if (measured.LengthSquared() < 0.0001f)
        {
            calibrated = false;
            return;
        }

        measured = Vector3.Normalize(measured);
        var config = plugin.Configuration;
        var dirty = false;
        var yawKnown = false;
        var flat = new Vector2(measured.X, measured.Z);
        if (flat.Length() > 0.2f)
        {
            flat = Vector2.Normalize(flat);
            var match = Vector2.Dot(new Vector2(MathF.Sin(camera->DirH), MathF.Cos(camera->DirH)), flat);
            if (MathF.Abs(match) > 0.9f)
            {
                yawSign = match >= 0f ? 1f : -1f;
                yawKnown = true;
                if (config.CameraYawSign != (int)yawSign)
                {
                    config.CameraYawSign = (int)yawSign;
                    dirty = true;
                }
            }
        }

        if (!yawKnown && config.CameraYawSign != 0)
        {
            yawSign = config.CameraYawSign;
            yawKnown = true;
        }

        var sinV = MathF.Sin(camera->DirV);
        if (MathF.Abs(sinV) > 0.15f && MathF.Abs(measured.Y) > 0.15f)
        {
            pitchSign = MathF.Sign(measured.Y) == MathF.Sign(sinV) ? 1f : -1f;
            if (config.CameraPitchSign != (int)pitchSign)
            {
                config.CameraPitchSign = (int)pitchSign;
                dirty = true;
            }
        }
        else
        {
            pitchSign = config.CameraPitchSign != 0 ? config.CameraPitchSign : 1f;
        }

        if (dirty)
        {
            plugin.SaveConfiguration();
        }

        calibrated = yawKnown;
    }

    private static float Wrap(float angle)
    {
        while (angle > MathF.PI)
        {
            angle -= MathF.Tau;
        }

        while (angle < -MathF.PI)
        {
            angle += MathF.Tau;
        }

        return angle;
    }

    private static Vector3 Direction(float h, float v, float ys, float ps)
    {
        var cos = MathF.Cos(v);
        return new Vector3(ys * MathF.Sin(h) * cos, ps * MathF.Sin(v), ys * MathF.Cos(h) * cos);
    }

    public void StopFreecam()
    {
        if (!FreecamActive)
        {
            return;
        }

        FreecamActive = false;
        flight = null;
        focusOwnsFreecam = false;
        orbitReady = false;
        lockedRotation = null;
        if (calibrated && Camera() is var cam && cam != null)
        {
            cam->DirH = ownYaw;
            cam->DirV = Math.Clamp(ownPitch, cam->DirVMin, cam->DirVMax);
        }
        ApplyNoClip(plugin.Configuration.CameraNoClip);
    }

    private sealed record Flight(Vector3 FromPos, float FromYaw, float FromPitch, Vector3 ToPos, float ToYaw, float ToPitch, float Seconds, bool Loop, long Start);

    private Flight? flight;

    public bool FlightActive => flight != null;

    public float FlightProgress => flight is { } f ? Math.Clamp((float)((System.Diagnostics.Stopwatch.GetTimestamp() - f.Start) / (double)System.Diagnostics.Stopwatch.Frequency) / f.Seconds, 0f, 1f) : 0f;

    public bool CanCaptureShot => FreecamActive && calibrated;

    public uint Territory => clientState.TerritoryType;

    public CameraShot? CaptureShot(string name)
    {
        if (!CanCaptureShot)
        {
            return null;
        }

        return new CameraShot
        {
            Name = name,
            Territory = clientState.TerritoryType,
            X = FreecamPosition.X,
            Y = FreecamPosition.Y,
            Z = FreecamPosition.Z,
            Yaw = ownYaw,
            Pitch = ownPitch,
        };
    }

    public bool FlyTo(CameraShot to, float seconds) => StartFlight(null, to, seconds, false);

    public bool StartFlight(CameraShot? from, CameraShot to, float seconds, bool loop)
    {
        if (!FreecamActive)
        {
            StartFreecam();
        }

        if (!FreecamActive || !calibrated)
        {
            return false;
        }

        var fromPos = from != null ? new Vector3(from.X, from.Y, from.Z) : FreecamPosition;
        var fromYaw = from?.Yaw ?? ownYaw;
        var fromPitch = from?.Pitch ?? ownPitch;
        flight = new Flight(fromPos, fromYaw, fromPitch, new Vector3(to.X, to.Y, to.Z), to.Yaw, to.Pitch, Math.Max(seconds, 0.1f), loop && from != null, System.Diagnostics.Stopwatch.GetTimestamp());
        return true;
    }

    public void StopFlight() => flight = null;

    private bool focusOwnsFreecam;

    public bool FocusAvailable => FreecamAvailable;

    private (float Height, float Distance, float Lift, bool Back, bool Relative, float Shift)? lastFocus;
    private Vector3 framingTarget;
    private float framingShift;
    private bool framingCheck;

    public bool FocusSlot(byte slot, float shift = 0f)
    {
        framingShift = shift;
        var (height, distance, lift) = slot switch
        {
            3 => (0.93f, 0.55f, 0.02f),
            9 => (0.92f, 0.55f, 0.02f),
            10 => (0.84f, 0.6f, 0.05f),
            4 => (0.70f, 1.05f, 0.08f),
            5 or 11 or 12 or 14 => (0.50f, 0.85f, 0.1f),
            7 => (0.38f, 1.35f, 0.1f),
            8 => (0.07f, 0.9f, 0.35f),
            _ => (-1f, 0f, 0f),
        };

        return height >= 0f && Focus(height, distance, lift, false, false);
    }

    public bool FocusFullBody(bool back)
    {
        framingShift = 0f;
        return Focus(0.52f, 1.5f, 0.1f, back, true);
    }

    private void CheckFraming()
    {
        if (!framingCheck || flight != null || !FreecamActive)
        {
            return;
        }

        framingCheck = false;
        if (MathF.Abs(framingShift) < 0.05f || lastFocus is not { } last || !plugin.GameGui.WorldToScreen(framingTarget, out var screen))
        {
            return;
        }

        var viewport = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        var desired = viewport.Pos.X + (framingShift + 1f) / 2f * viewport.Size.X;
        var mirrored = viewport.Pos.X + (-framingShift + 1f) / 2f * viewport.Size.X;
        if (MathF.Abs(screen.X - mirrored) < MathF.Abs(screen.X - desired))
        {
            var config = plugin.Configuration;
            config.CameraFrameSide = config.CameraFrameSide >= 0 ? -1 : 1;
            plugin.SaveConfiguration();
            Focus(last.Height, last.Distance, last.Lift, last.Back, last.Relative);
        }
    }

    private bool Focus(float height, float distance, float lift, bool back, bool relativeToHeight)
    {
        if (!FreecamAvailable)
        {
            return false;
        }

        var me = Player();
        if (me == null)
        {
            return false;
        }

        var tall = objectTable.LocalPlayer is { } player && player.Customize.Length > 0
            ? player.Customize[0] switch { 3 => 0.95f, 5 or 7 => 2.1f, 8 => 1.9f, _ => 1.72f }
            : 1.72f;
        try
        {
            var measured = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)me)->ModelContainer.CalculateHeight();
            if (measured is > 0.3f and < 5f)
            {
                tall = measured;
            }
        }
        catch (Exception)
        {
        }

        var scale = relativeToHeight ? tall : tall / 1.72f;
        var position = new Vector3(me->Position.X, me->Position.Y, me->Position.Z);
        var forward = new Vector3(MathF.Sin(me->Rotation), 0f, MathF.Cos(me->Rotation));
        if (back)
        {
            forward = -forward;
        }

        var target = position + new Vector3(0f, tall * height, 0f);
        var eye = target + forward * (distance * scale) + new Vector3(0f, lift * scale, 0f);
        lastFocus = (height, distance, lift, back, relativeToHeight, framingShift);
        framingTarget = target;
        if (MathF.Abs(framingShift) >= 0.05f)
        {
            var viewport = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
            var aspect = viewport.Size.Y > 0f ? viewport.Size.X / viewport.Size.Y : 16f / 9f;
            var camera = Camera();
            var fov = camera != null && camera->FoV is > 0.2f and < 2.5f ? camera->FoV : 0.78f;
            var halfWidth = MathF.Tan(fov / 2f) * aspect * Vector3.Distance(eye, target);
            var side = plugin.Configuration.CameraFrameSide >= 0 ? 1f : -1f;
            var right = Vector3.Normalize(new Vector3(-forward.Z, 0f, forward.X)) * side;
            eye -= right * (framingShift * halfWidth);
            target -= right * (framingShift * halfWidth);
            framingCheck = true;
        }

        var wasActive = FreecamActive;
        if (!wasActive)
        {
            StartFreecam();
        }

        if (!FreecamActive || !calibrated)
        {
            return false;
        }

        if (!wasActive)
        {
            focusOwnsFreecam = true;
        }

        var dir = Vector3.Normalize(target - eye);
        var pitch = MathF.Asin(Math.Clamp(dir.Y * pitchSign, -1f, 1f));
        var yaw = MathF.Atan2(dir.X * yawSign, dir.Z * yawSign);
        var shot = new CameraShot { X = eye.X, Y = eye.Y, Z = eye.Z, Yaw = yaw, Pitch = pitch };
        var offset = eye - target;
        orbitCenter = framingTarget;
        orbitDistance = MathF.Max(0.2f, offset.Length());
        orbitYaw = MathF.Atan2(offset.X, offset.Z);
        orbitPitch = MathF.Asin(Math.Clamp(offset.Y / orbitDistance, -1f, 1f));
        orbitShift = framingShift;
        orbitReady = true;
        return StartFlight(null, shot, 0.8f, false);
    }

    private Vector3 orbitCenter;
    private float orbitDistance;
    private float orbitYaw;
    private float orbitPitch;
    private float orbitShift;
    private bool orbitReady;

    private bool MouseOrbitActive => focusOwnsFreecam && orbitReady && flight == null && plugin.Configuration.EditorMouseControl;

    public bool MouseControlAvailable => MouseOrbitActive;

    public void OrbitBy(float yaw, float pitch)
    {
        if (!MouseOrbitActive)
        {
            return;
        }

        orbitYaw = Wrap(orbitYaw - yaw);
        orbitPitch = Math.Clamp(orbitPitch + pitch, -1.3f, 1.3f);
        ApplyOrbit();
    }

    public void ZoomBy(float wheel)
    {
        if (!MouseOrbitActive)
        {
            return;
        }

        orbitDistance = Math.Clamp(orbitDistance * MathF.Pow(0.88f, wheel), 0.25f, 12f);
        ApplyOrbit();
    }

    public void RotateCharacterBy(float angle)
    {
        if (MouseOrbitActive && lockedRotation is { } rotation)
        {
            lockedRotation = Wrap(rotation + angle);
            HoldRotation();
        }
    }

    private void ApplyOrbit()
    {
        var cos = MathF.Cos(orbitPitch);
        var offsetDir = new Vector3(MathF.Sin(orbitYaw) * cos, MathF.Sin(orbitPitch), MathF.Cos(orbitYaw) * cos);
        var eye = orbitCenter + offsetDir * orbitDistance;
        var look = orbitCenter;
        if (MathF.Abs(orbitShift) >= 0.05f)
        {
            var flat = new Vector3(offsetDir.X, 0f, offsetDir.Z);
            if (flat.LengthSquared() > 0.0001f)
            {
                flat = Vector3.Normalize(flat);
                var side = plugin.Configuration.CameraFrameSide >= 0 ? 1f : -1f;
                var right = Vector3.Normalize(new Vector3(-flat.Z, 0f, flat.X)) * side;
                var shift = right * (orbitShift * HalfWidth(orbitDistance));
                eye -= shift;
                look -= shift;
            }
        }

        var dir = Vector3.Normalize(look - eye);
        FreecamPosition = eye;
        freecamVelocity = Vector3.Zero;
        ownPitch = MathF.Asin(Math.Clamp(dir.Y * pitchSign, -1f, 1f));
        ownYaw = MathF.Atan2(dir.X * yawSign, dir.Z * yawSign);
    }

    private float HalfWidth(float distance)
    {
        var viewport = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        var aspect = viewport.Size.Y > 0f ? viewport.Size.X / viewport.Size.Y : 16f / 9f;
        var camera = Camera();
        var fov = camera != null && camera->FoV is > 0.2f and < 2.5f ? camera->FoV : 0.78f;
        return MathF.Tan(fov / 2f) * aspect * distance;
    }

    public void EndFocus()
    {
        if (!focusOwnsFreecam)
        {
            return;
        }

        focusOwnsFreecam = false;
        StopFreecam();
    }

    private bool StepFlight()
    {
        if (flight is not { } f)
        {
            return false;
        }

        var elapsed = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - f.Start) / (double)System.Diagnostics.Stopwatch.Frequency);
        var t = elapsed / f.Seconds;
        if (f.Loop)
        {
            var cycle = t % 2f;
            t = cycle > 1f ? 2f - cycle : cycle;
        }
        else if (t >= 1f)
        {
            t = 1f;
            flight = null;
        }

        var e = t * t * (3f - 2f * t);
        FreecamPosition = Vector3.Lerp(f.FromPos, f.ToPos, e);
        ownYaw = Wrap(f.FromYaw + Wrap(f.ToYaw - f.FromYaw) * e);
        ownPitch = f.FromPitch + (f.ToPitch - f.FromPitch) * e;
        freecamVelocity = Vector3.Zero;
        return true;
    }

    public void SetOrbit(ulong? objectId) => OrbitTarget = Enabled ? objectId : null;

    public void ApplyPreset()
    {
        var camera = Camera();
        if (camera == null)
        {
            return;
        }

        if (!Enabled)
        {
            return;
        }

        defaults ??= (camera->MinDistance, camera->MaxDistance, camera->MinFoV, camera->MaxFoV, camera->DirVMin, camera->DirVMax);
        var preset = plugin.Configuration.CameraPresets.Find(p => p.Id == plugin.Configuration.CameraPresetId);
        if (preset == null)
        {
            RestoreDefaults();
            return;
        }

        camera->MinDistance = preset.MinZoom;
        camera->MaxDistance = preset.MaxZoom;
        camera->MinFoV = preset.MinFoV;
        camera->MaxFoV = preset.MaxFoV;
        camera->DirVMin = preset.MinAngle;
        camera->DirVMax = preset.MaxAngle;
        camera->Distance = Math.Clamp(camera->Distance, preset.MinZoom, preset.MaxZoom);
        camera->FoV = Math.Clamp(camera->FoV, preset.MinFoV, preset.MaxFoV);
    }

    public (float MinDistance, float MaxDistance, float MinFoV, float MaxFoV, float DirVMin, float DirVMax)? CurrentValues()
    {
        var camera = Camera();
        return camera == null ? null : (camera->MinDistance, camera->MaxDistance, camera->MinFoV, camera->MaxFoV, camera->DirVMin, camera->DirVMax);
    }

    private void RestoreDefaults()
    {
        var camera = Camera();
        if (camera == null || defaults is not { } d)
        {
            return;
        }

        camera->MinDistance = d.MinDistance;
        camera->MaxDistance = d.MaxDistance;
        camera->MinFoV = d.MinFoV;
        camera->MaxFoV = d.MaxFoV;
        camera->DirVMin = d.DirVMin;
        camera->DirVMax = d.DirVMax;
        camera->Distance = Math.Clamp(camera->Distance, d.MinDistance, d.MaxDistance);
        camera->FoV = Math.Clamp(camera->FoV, d.MinFoV, d.MaxFoV);
    }

    private void OnTerritoryChanged(uint territory) => applyAt = Environment.TickCount64 + 1500;

    private void OnLogin() => applyAt = Environment.TickCount64 + 2000;

    private static GameCamera* Camera()
    {
        var manager = CameraManager.Instance();
        return manager == null ? null : manager->Camera;
    }

    private void WalkDetour(void* self, float* left, float* forward, float* turn, byte* backwardOrStrafe, byte* a6, byte additive)
    {
        walkHook!.Original(self, left, forward, turn, backwardOrStrafe, a6, additive);

        if (FreecamActive)
        {
            *left = 0f;
            *forward = 0f;
            *turn = 0f;
            *backwardOrStrafe = 0;
            HoldRotation();
        }
    }

    private static GameObject* Player() => (GameObject*)FFXIVClientStructs.FFXIV.Client.Game.Control.Control.GetLocalPlayer();

    private void HoldRotation()
    {
        if (lockedRotation is not { } rotation)
        {
            return;
        }

        var me = Player();
        if (me != null && MathF.Abs(me->Rotation - rotation) > 0.0001f)
        {
            me->SetRotation(rotation);
        }
    }

    private void FlyDetour(void* self, float* input)
    {
        flyHook!.Original(self, input);
        if (FreecamActive)
        {
            input[0] = 0f;
            input[1] = 0f;
            input[2] = 0f;
            input[3] = 0f;
            HoldRotation();
        }
    }

    public bool LegacyModeActive => legacySwitched || (gameConfig.TryGet(Dalamud.Game.Config.UiControlOption.MoveMode, out uint mode) && mode == 1);

    private bool legacySwitched;
    private bool combatSwitched;

    public bool StandardModeActive => combatSwitched || (gameConfig.TryGet(Dalamud.Game.Config.UiControlOption.MoveMode, out uint mode) && mode == 0);

    private void UpdateCombatLegacy()
    {
        var loggedIn = clientState.IsLoggedIn;
        var want = plugin.Configuration.CombatLegacyEnabled && loggedIn && condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        if (want && !combatSwitched)
        {
            if (gameConfig.TryGet(Dalamud.Game.Config.UiControlOption.MoveMode, out uint mode) && mode == 0)
            {
                SetMoveMode(1);
                combatSwitched = true;
            }
        }
        else if (!want && combatSwitched)
        {
            if (loggedIn)
            {
                SetMoveMode(0);
            }

            combatSwitched = false;
        }
    }

    private void UpdateLegacyTurn()
    {
        var want = false;
        try
        {
            if (plugin.Configuration.LegacyTurnEnabled && !FreecamActive && clientState.IsLoggedIn && LegacyModeActive)
            {
                var input = FFXIVClientStructs.FFXIV.Client.UI.UIInputData.Instance();
                want = input != null && ((int)input->CurrentMouseDragButtons & (int)FFXIVClientStructs.FFXIV.Client.System.Input.MouseButtonFlags.RBUTTON) != 0;
            }
        }
        catch (Exception)
        {
            want = false;
        }

        if (want != legacySwitched)
        {
            SetMoveMode(want ? 0u : 1u);
            legacySwitched = want;
        }
    }

    private void SetMoveMode(uint mode)
    {
        try
        {
            gameConfig.Set(Dalamud.Game.Config.UiControlOption.MoveMode, mode);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[KitC4T] Steuerungsmodus konnte nicht umgeschaltet werden.");
        }
    }

    private void OnUpdate(IFramework fw)
    {
        TryHook();
        CheckFraming();
        UpdateLegacyTurn();
        UpdateCombatLegacy();
        if (applyAt != 0 && Environment.TickCount64 >= applyAt)
        {
            applyAt = 0;
            ApplyPreset();
        }

        if (OrbitTarget is { } orbit && objectTable.SearchById(orbit) == null)
        {
            OrbitTarget = null;
        }

        var escapeDown = OrbitTarget != null && Held(0x1B);
        if (escapeDown && !wasEscapeDown)
        {
            OrbitTarget = null;
            keyState[VirtualKey.ESCAPE] = false;
        }

        wasEscapeDown = escapeDown;

        if (!FreecamActive)
        {
            return;
        }

        if (!clientState.IsLoggedIn)
        {
            StopFreecam();
            return;
        }

        var keys = plugin.Configuration.CameraKeys;
        if (keys.Exit != 0 && Pressed(keys.Exit))
        {
            StopFreecam();
            return;
        }

        var factor = 1f;
        if (Held(keys.Fast))
        {
            factor *= 4f;
        }

        if (Held(keys.Slow))
        {
            factor *= 0.25f;
        }

        var input = Vector3.Zero;
        if (Held(keys.Forward) || (!MouseOrbitActive && Held(0x01) && Held(0x02)))
        {
            input.Z += 1f;
        }

        if (Held(keys.Back))
        {
            input.Z -= 1f;
        }

        if (Held(keys.Right))
        {
            input.X += 1f;
        }

        if (Held(keys.Left))
        {
            input.X -= 1f;
        }

        if (Held(keys.Up))
        {
            input.Y += 1f;
        }

        if (Held(keys.Down))
        {
            input.Y -= 1f;
        }

        freecamInput = input;
        if (input != Vector3.Zero && flight != null)
        {
            flight = null;
        }

        HoldRotation();
        freecamSpeedFactor = factor;

        foreach (var key in new[] { keys.Forward, keys.Back, keys.Left, keys.Right, keys.Up, keys.Down })
        {
            if (key is > 0 and <= ushort.MaxValue && Enum.IsDefined((VirtualKey)key))
            {
                keyState[(VirtualKey)key] = false;
            }
        }
    }

    private bool Held(int key) => key is > 0 and < 256 && GameFocused() && (GetAsyncKeyState(key) & 0x8000) != 0;

    private static bool GameFocused()
    {
        var window = GetForegroundWindow();
        if (window == 0)
        {
            return false;
        }

        GetWindowThreadProcessId(window, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    private bool wasExitDown;
    private bool wasEscapeDown;

    private bool Pressed(int key)
    {
        var down = Held(key);
        var pressed = down && !wasExitDown;
        wasExitDown = down;
        return pressed;
    }

    private void UpdateDetour(GameCamera* camera)
    {
        var steering = FreecamActive && calibrated && camera == Camera();
        if (steering)
        {
            camera->DirH = frozenH;
            camera->DirV = frozenV;
            HoldRotation();
        }

        updateHook!.Original(camera);
        if (steering)
        {
            var dh = Wrap(camera->DirH - frozenH);
            var dv = camera->DirV - frozenV;
            if (!MouseOrbitActive)
            {
                ownYaw = Wrap(ownYaw + dh);
                ownPitch = Math.Clamp(ownPitch + dv, -1.55f, 1.55f);
            }

            camera->DirH = frozenH;
            camera->DirV = frozenV;
        }
        try
        {
            if (!FreecamActive || camera != Camera())
            {
                return;
            }

            HoldRotation();
            ref var scene = ref camera->CameraBase.SceneCamera;
            var flying = calibrated && StepFlight();
            if (calibrated)
            {
                freecamForward = Vector3.Normalize(Direction(ownYaw, ownPitch, yawSign, pitchSign));
            }
            else
            {
                var lookAt = scene.LookAtVector;
                var position = scene.Object.Position;
                var direction = new Vector3(lookAt.X - position.X, lookAt.Y - position.Y, lookAt.Z - position.Z);
                if (direction.LengthSquared() > 0.0001f)
                {
                    freecamForward = Vector3.Normalize(direction);
                    Calibrate(camera, freecamForward);
                }
            }

            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var delta = Math.Clamp((float)(now - freecamLastTick) / System.Diagnostics.Stopwatch.Frequency, 0f, 0.1f);
            freecamLastTick = now;

            var flatForward = new Vector3(freecamForward.X, 0f, freecamForward.Z);
            flatForward = flatForward.LengthSquared() > 0.0001f ? Vector3.Normalize(flatForward) : Vector3.UnitZ;
            var right = Vector3.Normalize(new Vector3(-flatForward.Z, 0f, flatForward.X));
            var wish = freecamForward * freecamInput.Z + right * freecamInput.X + Vector3.UnitY * freecamInput.Y;
            if (wish.LengthSquared() > 1f)
            {
                wish = Vector3.Normalize(wish);
            }

            if (flying)
            {
                wish = Vector3.Zero;
            }

            var targetVelocity = wish * plugin.Configuration.FreecamSpeed * freecamSpeedFactor;
            var blend = 1f - MathF.Exp(-10f * delta);
            freecamVelocity = Vector3.Lerp(freecamVelocity, targetVelocity, blend);
            if (freecamVelocity.LengthSquared() < 0.000001f)
            {
                freecamVelocity = Vector3.Zero;
            }

            FreecamPosition += freecamVelocity * delta;
            var target = FreecamPosition + freecamForward;
            scene.Object.Position = new FFXIVClientStructs.FFXIV.Common.Math.Vector3(FreecamPosition.X, FreecamPosition.Y, FreecamPosition.Z);
            scene.LookAtVector = new FFXIVClientStructs.FFXIV.Common.Math.Vector3(target.X, target.Y, target.Z);
        }

        catch (Exception)
        {
        }
    }

    private GameObject* TargetDetour(GameCamera* camera)
    {
        try
        {
            if (OrbitTarget is { } id && camera == Camera() && objectTable.SearchById(id) is { } obj)
            {
                return (GameObject*)obj.Address;
            }
        }
        catch (Exception)
        {
        }

        return targetHook!.Original(camera);
    }
}
