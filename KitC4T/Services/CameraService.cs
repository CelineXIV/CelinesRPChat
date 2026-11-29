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
        var best = float.MinValue;
        foreach (var ys in new[] { 1f, -1f })
        {
            foreach (var ps in new[] { 1f, -1f })
            {
                var dot = Vector3.Dot(Direction(camera->DirH, camera->DirV, ys, ps), measured);
                if (dot > best)
                {
                    best = dot;
                    yawSign = ys;
                    pitchSign = ps;
                }
            }
        }

        calibrated = best > 0.9f;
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
        lockedRotation = null;
        if (calibrated && Camera() is var cam && cam != null)
        {
            cam->DirH = ownYaw;
            cam->DirV = Math.Clamp(ownPitch, cam->DirVMin, cam->DirVMax);
        }
        ApplyNoClip(plugin.Configuration.CameraNoClip);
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
        if (Held(keys.Forward) || (Held(0x01) && Held(0x02)))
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
            ownYaw = Wrap(ownYaw + Wrap(camera->DirH - frozenH));
            ownPitch = Math.Clamp(ownPitch + (camera->DirV - frozenV), -1.55f, 1.55f);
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
