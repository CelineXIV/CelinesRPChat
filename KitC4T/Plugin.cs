using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KitC4T.Services;
using KitC4T.Services.HousingTracker;
using KitC4T.Services.ShoppingList;
using KitC4T.Windows;

namespace KitC4T;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/kitc4t";
    private const string LegacyCommandName = "/celinestoolkit";
    private const string RunCommandName = "/ctrun";
    private const string GlamourerPreviewCommandName = "/ctglamourer";
    private const string FreecamCommandName = "/freecam";
    private bool freecamCommandRegistered;

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IPluginLog log;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly ITargetManager targetManager;
    private bool configDirty;
    private long configDirtySince;
    private readonly IChatGui chatGui;
    private readonly ITextureProvider textureProvider;
    private readonly Dictionary<string, ISharedImmediateTexture> assetTextures = new();
    private readonly MacroRunner runner;
    private readonly OrchestrionMuteService orchestrionMuteService;
    private readonly WindowSystem windowSystem = new("KitC4T");
    private readonly MainWindow mainWindow;
    private readonly QuickBarWindow quickBarWindow;
    private readonly CommandInfo openCommandInfo;
    private readonly CommandInfo runCommandInfo;
    private readonly CommandInfo glamourerPreviewCommandInfo;
    private readonly PenumbraPanelIntegration penumbraPanelIntegration;
    private readonly UniversalisClient universalisClient;
    private readonly PaissaClient paissaClient;
    private readonly GlamourerIpcService glamourerIpcService;
    private readonly GlamourerZoomWindow glamourerZoomWindow;
    private readonly GlamourerPreviewWindow glamourerPreviewWindow;
    private readonly SlidecastCastBarWindow slidecastCastBarWindow;
    private readonly SlidecastCursorOverlayWindow slidecastCursorOverlayWindow;
    private readonly TradeAutoAcceptService tradeAutoAcceptService;
    private readonly GroupPoseCountdownService groupPoseCountdownService;
    private readonly FpsPingService fpsPingService;
    private readonly FpsPingOverlayWindow fpsPingOverlayWindow;
    private readonly NowPlayingWindow nowPlayingWindow;

    internal NowPlayingService NowPlaying { get; private set; } = null!;

    internal BgmDuckService BgmDuck { get; private set; } = null!;

    internal ScreenshotService Screenshots { get; private set; } = null!;

    internal GlamourerConfigFile GlamourerConfig { get; private set; } = null!;

    internal ModRepair ModRepair { get; private set; } = null!;

    internal OutfitAutomationService OutfitAutomation { get; private set; } = null!;

    internal ProfileService Profiles { get; private set; } = null!;

    internal GlamourerIpcService GlamourerIpc => glamourerIpcService;

    internal IGameGui GameGui { get; private set; } = null!;

    internal CustomizeData CustomizeData { get; private set; } = null!;

    internal Guid? WornDesign { get; set; }

    private Guid? wornModsFor;
    private string[] wornMods = Array.Empty<string>();
    private long wornModsAt;

    private IEnumerable<string> WornDesignMods()
    {
        if (WornDesign is not { } worn)
        {
            return Array.Empty<string>();
        }

        var now = Environment.TickCount64;
        if (wornModsFor != worn || now - wornModsAt > 10000)
        {
            wornModsFor = worn;
            wornModsAt = now;
            wornMods = Designs.Load(worn)?.Mods.Select(m => m.Directory).ToArray() ?? Array.Empty<string>();
        }

        return wornMods;
    }

    internal string PluginConfigDirectory => pluginInterface.ConfigDirectory.FullName;

    internal ITextureProvider TextureProvider => textureProvider;
    private readonly TargetRadarService targetRadar;
    private readonly TargetRadarOverlay targetRadarOverlay;

    private const int LoginInitialDelayMs = 3000;

    public Configuration Configuration { get; }

    public ModPreviewScanner ModPreviewScanner { get; }

    public PreviewImageService PreviewImageService { get; }

    public PreviewTextureCache PreviewTextureCache { get; }

    public ItemLookupService ItemLookupService { get; }

    public ShoppingListPricingService ShoppingListPricingService { get; }

    public HousingTrackerService HousingTrackerService { get; }

    public PlotLocator PlotLocator { get; }

    internal LifestreamIpc Lifestream { get; }

    internal LotteryTracker Lottery { get; }

    internal C4TChatIpc C4TChat { get; private set; } = null!;

    internal CameraService Camera { get; private set; } = null!;

    internal void PrintNotice(string text) => chatGui.Print(new Dalamud.Game.Text.XivChatEntry { Type = Dalamud.Game.Text.XivChatType.Echo, Message = "[KitC4T] " + text });

    internal bool TargetRadarCustomizing
    {
        get => targetRadarOverlay.CustomizationMode;
        set => targetRadarOverlay.CustomizationMode = value;
    }

    internal void TargetRadarHiddenChanged()
    {
        targetRadar.Hidden.Clear();
        foreach (var name in Configuration.TargetRadarHidden)
        {
            targetRadar.Hidden.Add(name);
        }
    }

    internal unsafe void PlayGameSound(int seNumber)
    {
        if (seNumber is > 0 and <= 16)
        {
            FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlaySoundEffect((uint)(36 + seNumber), null, null, 0);
        }
    }

    private readonly IObjectTable objectTable;

    internal string? CharacterKey()
    {
        var player = objectTable.LocalPlayer;
        var world = player?.HomeWorld.ValueNullable?.Name.ExtractText();
        return player == null || string.IsNullOrEmpty(world) ? null : player.Name.TextValue + "@" + world;
    }

    internal Guid? DefaultBaseLook()
    {
        var key = CharacterKey();
        return key != null && Configuration.DefaultBaseLooks.TryGetValue(key, out var id) ? id : null;
    }

    internal WardrobeService Wardrobe { get; private set; } = null!;

    internal DesignBuilder Designs { get; private set; } = null!;

    public FileDialogManager FileDialogManager { get; } = new();

    public bool SlidecastPreviewMode { get; set; }

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IPluginLog log,
        IClientState clientState,
        IFramework framework,
        ITextureProvider textureProvider,
        ICondition condition,
        IDataManager dataManager,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IAddonLifecycle addonLifecycle,
        IGameGui gameGui,
        IChatGui chatGui,
        ISigScanner sigScanner,
        IGameInteropProvider gameInterop,
        IKeyState keyState,
        IGameConfig gameConfig)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.log = log;
        this.clientState = clientState;
        this.chatGui = chatGui;
        this.textureProvider = textureProvider;
        this.framework = framework;
        this.targetManager = targetManager;
        UiKit.Init(this);

        Loc.SetLanguage(this.pluginInterface.UiLanguage);

        migratedFromLegacy = LegacyMigration.Run(this.pluginInterface, log);
        Configuration = this.pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Configuration.QuickBarSelectedMacroId == null && Configuration.QuickBarSelectedMacroName is { } legacyName)
        {
            Configuration.QuickBarSelectedMacroId = Configuration.Macros.Find(m => m.Name == legacyName)?.Id;
        }

        this.framework.Update += FlushConfiguration;
        SaveConfiguration();

        var fontPath = Path.Combine(this.pluginInterface.AssemblyLocation.DirectoryName ?? string.Empty, "Fonts", "Rajdhani-SemiBold.ttf");
        if (File.Exists(fontPath))
        {
            HeadingFont = this.pluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddFontFromFile(fontPath, new SafeFontConfig { SizePx = 26f })));
            NavFont = this.pluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddFontFromFile(fontPath, new SafeFontConfig { SizePx = 19f })));
        }

        runner = new MacroRunner(framework, log);
        orchestrionMuteService = new OrchestrionMuteService(clientState, framework, Configuration);
        var penumbraIpc = new PenumbraIpcService(this.pluginInterface);
        ModPreviewScanner = new ModPreviewScanner(penumbraIpc);
        PreviewImageService = new PreviewImageService();
        PreviewTextureCache = new PreviewTextureCache(textureProvider);
        penumbraPanelIntegration = new PenumbraPanelIntegration(this.pluginInterface, penumbraIpc, PreviewTextureCache, Configuration);
        ItemLookupService = new ItemLookupService(dataManager, log);
        universalisClient = new UniversalisClient(log);
        ShoppingListPricingService = new ShoppingListPricingService(ItemLookupService, universalisClient, objectTable);
        paissaClient = new PaissaClient(log);
        HousingTrackerService = new HousingTrackerService(paissaClient, objectTable, universalisClient);
        PlotLocator = new PlotLocator(dataManager, gameGui, log);
        Lifestream = new LifestreamIpc(this.pluginInterface, log);
        this.objectTable = objectTable;
        Lottery = new LotteryTracker(this, addonLifecycle, framework, clientState, objectTable, targetManager, chatGui, log);
        glamourerIpcService = new GlamourerIpcService(this.pluginInterface);

        mainWindow = new MainWindow(this, clientState);
        windowSystem.AddWindow(mainWindow);

        quickBarWindow = new QuickBarWindow(this, this.pluginInterface, clientState, condition);
        windowSystem.AddWindow(quickBarWindow);
        quickBarWindow.IsOpen = Configuration.QuickBarEnabled;

        glamourerZoomWindow = new GlamourerZoomWindow(this.pluginInterface, Configuration, glamourerIpcService, PreviewTextureCache, PreviewImageService, FileDialogManager);
        windowSystem.AddWindow(glamourerZoomWindow);

        Wardrobe = new WardrobeService(this.pluginInterface, dataManager, log);
        Wardrobe.ExtraActiveMods = WornDesignMods;
        Designs = new DesignBuilder(this.pluginInterface, log);
        GlamourerConfig = new GlamourerConfigFile(this.pluginInterface);
        GameGui = gameGui;
        CustomizeData = new CustomizeData(dataManager);
        ModRepair = new ModRepair(this);
        glamourerPreviewWindow = new GlamourerPreviewWindow(this, this.pluginInterface, glamourerIpcService, objectTable, targetManager, PreviewTextureCache, PreviewImageService, FileDialogManager, glamourerZoomWindow);
        windowSystem.AddWindow(glamourerPreviewWindow);

        var slidecastService = new SlidecastService(objectTable, dataManager);
        slidecastCastBarWindow = new SlidecastCastBarWindow(this, slidecastService);
        windowSystem.AddWindow(slidecastCastBarWindow);
        slidecastCastBarWindow.IsOpen = true;

        slidecastCursorOverlayWindow = new SlidecastCursorOverlayWindow(this, slidecastService);
        windowSystem.AddWindow(slidecastCursorOverlayWindow);
        slidecastCursorOverlayWindow.IsOpen = true;

        tradeAutoAcceptService = new TradeAutoAcceptService(framework, gameGui, addonLifecycle, objectTable, log, Configuration);
        tradeAutoAcceptService.SetEnabled(Configuration.AutoAcceptTradeEnabled);

        groupPoseCountdownService = new GroupPoseCountdownService(chatGui, framework, log, Configuration);
        groupPoseCountdownService.SetEnabled(Configuration.GroupPoseCountdownEnabled);

        fpsPingService = new FpsPingService(framework, log);
        fpsPingService.SetEnabled(Configuration.FpsPingEnabled);
        fpsPingOverlayWindow = new FpsPingOverlayWindow(this, fpsPingService);
        windowSystem.AddWindow(fpsPingOverlayWindow);
        fpsPingOverlayWindow.IsOpen = true;
        NowPlaying = new NowPlayingService(log);
        NowPlaying.PreferredSource = Configuration.NowPlayingSource;
        NowPlaying.SetEnabled(Configuration.NowPlayingEnabled);
        nowPlayingWindow = new NowPlayingWindow(this, NowPlaying);
        windowSystem.AddWindow(nowPlayingWindow);
        nowPlayingWindow.IsOpen = true;
        windowSystem.AddWindow(new MouseControlOverlay(this));
        BgmDuck = new BgmDuckService(this, framework, gameConfig, log);
        Screenshots = new ScreenshotService(framework, gameGui, objectTable, log) { HideHud = () => Configuration.ScreenshotHideHud };
        OutfitAutomation = new OutfitAutomationService(this, framework, clientState, objectTable, dataManager, glamourerIpcService, log);
        Profiles = new ProfileService(this, framework, clientState, objectTable);

        C4TChat = new C4TChatIpc(this.pluginInterface);
        if (!Configuration.CameraImportOffered)
        {
            Configuration.CameraImportOffered = true;
            try
            {
                SettingsImport.ImportCamera(this.pluginInterface, Configuration);
                SaveConfiguration();
            }
            catch (Exception ex)
            {
                log.Warning(ex, "[KitC4T] Ältere Kamera-Einstellungen konnten nicht übernommen werden.");
            }
        }

        if (!Configuration.CameraKeysUpdated)
        {
            Configuration.CameraKeysUpdated = true;
            if (Configuration.CameraKeys.Down == 81 && Configuration.CameraKeys.Slow == 17)
            {
                Configuration.CameraKeys.Down = 17;
                Configuration.CameraKeys.Slow = 18;
            }

            SaveConfiguration();
        }

        Camera = new CameraService(this, framework, clientState, keyState, objectTable, sigScanner, gameInterop, gameConfig, condition, log);
        UpdateFreecamCommand();
        targetRadar = new TargetRadarService(this, framework, objectTable, clientState, condition, chatGui);
        targetRadarOverlay = new TargetRadarOverlay(this, targetRadar, this.pluginInterface, objectTable, targetManager, gameGui, clientState, condition);
        windowSystem.AddWindow(targetRadarOverlay);
        TargetRadarHiddenChanged();
        if (!Configuration.TargetRadarImportOffered && SettingsImport.RadarSourceFile(this.pluginInterface) != null)
        {
            Configuration.TargetRadarImportOffered = true;
            try
            {
                SettingsImport.ImportRadar(this.pluginInterface, Configuration);
                TargetRadarHiddenChanged();
                SaveConfiguration();
            }
            catch (Exception ex)
            {
                log.Warning(ex, "[KitC4T] Ältere Ziel-Radar-Einstellungen konnten nicht übernommen werden.");
            }
        }

        openCommandInfo = new CommandInfo(OnOpenCommand) { HelpMessage = Loc.T("Command.Help.Open") };
        runCommandInfo = new CommandInfo(OnRunCommand) { HelpMessage = Loc.T("Command.Help.Run") };
        glamourerPreviewCommandInfo = new CommandInfo(OnGlamourerPreviewCommand) { HelpMessage = Loc.T("Command.Help.GlamourerPreview") };
        this.commandManager.AddHandler(CommandName, openCommandInfo);
        if (LegacyMigration.Check(this.pluginInterface) != LegacyMigration.LegacyState.RunningOld)
        {
            this.commandManager.AddHandler(LegacyCommandName, new CommandInfo(OnOpenCommand) { ShowInHelp = false });
            this.commandManager.AddHandler(RunCommandName, runCommandInfo);
            this.commandManager.AddHandler(GlamourerPreviewCommandName, glamourerPreviewCommandInfo);
            sharedCommandsRegistered = true;
        }

        this.pluginInterface.UiBuilder.DisableGposeUiHide = true;

        this.pluginInterface.UiBuilder.Draw += DrawUi;
        this.pluginInterface.UiBuilder.Draw += FileDialogManager.Draw;
        this.pluginInterface.UiBuilder.OpenMainUi += ToggleMainWindow;
        this.pluginInterface.UiBuilder.OpenConfigUi += ToggleMainWindow;
        this.clientState.Login += OnLogin;
        this.pluginInterface.LanguageChanged += OnLanguageChanged;

        if (clientState.IsLoggedIn)
        {
            ShowLegacyNoticeOnce();
        }
    }

    private bool migratedFromLegacy;
    private bool sharedCommandsRegistered;
    private bool legacyNoticeShown;

    private void ShowLegacyNoticeOnce()
    {
        if (legacyNoticeShown)
        {
            return;
        }

        legacyNoticeShown = true;
        var state = LegacyMigration.Check(pluginInterface);
        string? text = null;
        if (migratedFromLegacy)
        {
            text = Loc.T("Rebrand.Migrated");
        }

        if (state == LegacyMigration.LegacyState.RunningOld)
        {
            text = (text != null ? text + " " : string.Empty) + Loc.T("Rebrand.OldStillRunning");
        }
        else if (state != LegacyMigration.LegacyState.None)
        {
            text = (text != null ? text + " " : string.Empty) + Loc.T("Rebrand.UninstallOld");
        }

        if (text != null)
        {
            chatGui.Print(new Dalamud.Game.Text.XivChatEntry { Type = Dalamud.Game.Text.XivChatType.Echo, Message = "[KitC4T] " + text });
        }
    }

    internal IDalamudPluginInterface PluginInterface => pluginInterface;

    internal ImTextureID? GameIcon(uint iconId)
    {
        if (iconId == 0)
        {
            return null;
        }

        return textureProvider.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(iconId)).GetWrapOrDefault()?.Handle;
    }

    internal bool IsLoggedIn => clientState.IsLoggedIn;

    public IFontHandle? HeadingFont { get; }

    public IFontHandle? NavFont { get; }

    internal ImTextureID? GetAssetTexture(string folder, string fileName)
    {
        var key = folder + "/" + fileName;
        if (!assetTextures.TryGetValue(key, out var texture))
        {
            var path = Path.Combine(pluginInterface.AssemblyLocation.DirectoryName ?? string.Empty, folder, fileName);
            if (!File.Exists(path))
            {
                return null;
            }

            texture = textureProvider.GetFromFile(new FileInfo(path));
            assetTextures[key] = texture;
        }

        return texture.GetWrapOrDefault()?.Handle;
    }

    public void RunMacro(MacroSequence macro) => runner.Run(macro, Configuration.DelayMs);

    public void StopMacros() => runner.Stop();

    internal void TestGroupPose(GroupPoseCountdownTrigger trigger) => groupPoseCountdownService.RunNow(trigger);

    public bool MacroRunning => runner.IsRunning;

    public Guid? RunningMacroId => runner.RunningMacroId;

    public int MacroStepsLeft => runner.RemainingSteps;

    internal string? TargetPlayerKey()
    {
        if (targetManager.Target is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
        {
            var world = player.HomeWorld.ValueNullable?.Name.ExtractText();
            return string.IsNullOrEmpty(world) ? null : player.Name.TextValue + "@" + world;
        }

        return null;
    }

    public void SetOrchestrionMute(bool muted) => orchestrionMuteService.ApplyNow(muted);

    public void SetQuickBarEnabled(bool enabled)
    {
        Configuration.QuickBarEnabled = enabled;
        SaveConfiguration();
        quickBarWindow.IsOpen = enabled;
    }

    public void SetGlamourerPreviewEnabled(bool enabled)
    {
        Configuration.GlamourerPreviewEnabled = enabled;
        SaveConfiguration();
        glamourerPreviewWindow.IsOpen = enabled;
    }

    public void ToggleGlamourerPreviewWindow() => glamourerPreviewWindow.Toggle();

    public void SetAutoAcceptTradeEnabled(bool enabled)
    {
        Configuration.AutoAcceptTradeEnabled = enabled;
        SaveConfiguration();
        tradeAutoAcceptService.SetEnabled(enabled);
    }

    public void SetGroupPoseCountdownEnabled(bool enabled)
    {
        Configuration.GroupPoseCountdownEnabled = enabled;
        SaveConfiguration();
        groupPoseCountdownService.SetEnabled(enabled);
    }

    public void SetNowPlayingSource(string source)
    {
        Configuration.NowPlayingSource = source;
        SaveConfiguration();
        NowPlaying.PreferredSource = source;
    }

    public void SetNowPlayingEnabled(bool enabled)
    {
        Configuration.NowPlayingEnabled = enabled;
        SaveConfiguration();
        NowPlaying.SetEnabled(enabled);
    }

    public void SetFpsPingEnabled(bool enabled)
    {
        Configuration.FpsPingEnabled = enabled;
        SaveConfiguration();
        fpsPingService.SetEnabled(enabled);
    }

    public void SaveConfiguration()
    {
        if (!configDirty)
        {
            configDirtySince = Environment.TickCount64;
        }

        configDirty = true;
    }

    public void SaveConfigurationNow()
    {
        configDirty = false;
        pluginInterface.SavePluginConfig(Configuration);
    }

    private void FlushConfiguration(IFramework fw)
    {
        if (configDirty && Environment.TickCount64 - configDirtySince > 750)
        {
            SaveConfigurationNow();
        }
    }

    private static readonly string[] CameraPluginHints = { "cammy", "brio", "ktisis", "freecam", "camera" };
    private IReadOnlyList<string> cameraConflicts = Array.Empty<string>();
    private long cameraConflictsAt;

    internal IReadOnlyList<string> CameraConflicts()
    {
        var now = Environment.TickCount64;
        if (now - cameraConflictsAt < 5000)
        {
            return cameraConflicts;
        }

        cameraConflictsAt = now;
        var found = new List<string>();
        try
        {
            foreach (var other in pluginInterface.InstalledPlugins)
            {
                if (!other.IsLoaded || string.Equals(other.InternalName, pluginInterface.InternalName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = (other.InternalName + " " + other.Name).ToLowerInvariant();
                if (CameraPluginHints.Any(key.Contains))
                {
                    found.Add(other.Name);
                }
            }
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[KitC4T] Plugin-Liste konnte nicht gelesen werden.");
        }

        cameraConflicts = found;
        return cameraConflicts;
    }

    internal void UpdateFreecamCommand()
    {
        var want = Configuration.CameraEnabled;
        if (want == freecamCommandRegistered)
        {
            return;
        }

        if (want)
        {
            freecamCommandRegistered = commandManager.AddHandler(FreecamCommandName, new CommandInfo((_, _) => ToggleFreecamCommand()) { HelpMessage = Loc.T("Command.Help.Freecam") });
            if (!freecamCommandRegistered)
            {
                log.Warning("[KitC4T] /freecam ist bereits von einem anderen Plugin belegt.");
            }
        }
        else
        {
            commandManager.RemoveHandler(FreecamCommandName);
            freecamCommandRegistered = false;
        }
    }

    internal bool FreecamCommandRegistered => freecamCommandRegistered;

    private void ToggleFreecamCommand()
    {
        if (Camera.Enabled)
        {
            Camera.ToggleFreecam();
        }
    }

    private void OnOpenCommand(string command, string args)
    {
        var arg = args.Trim();
        if (arg.Equals("nocollide", StringComparison.OrdinalIgnoreCase))
        {
            if (!Camera.Enabled)
            {
                PrintNotice(Loc.T("Camera.ModuleOff"));
                return;
            }

            Configuration.CameraNoClip = !Configuration.CameraNoClip;
            Camera.ApplyNoClip(Configuration.CameraNoClip);
            SaveConfiguration();
            return;
        }

        mainWindow.Toggle();
    }

    private void OnGlamourerPreviewCommand(string command, string args) => glamourerPreviewWindow.Toggle();

    private void OnRunCommand(string command, string args)
    {
        var name = args.Trim();
        if (string.IsNullOrEmpty(name))
        {
            log.Warning(Loc.T("Log.NoNameGiven"));
            return;
        }

        var macro = Configuration.Macros.Find(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (macro == null)
        {
            log.Warning(Loc.T("Log.MacroNotFound", name));
            return;
        }

        RunMacro(macro);
    }

    private void OnLogin()
    {
        ShowLegacyNoticeOnce();

        var loginMacros = Configuration.Macros.FindAll(m => m.RunOnLogin);
        if (loginMacros.Count > 0)
        {
            runner.RunMany(loginMacros, Configuration.DelayMs, LoginInitialDelayMs);
        }

        if (Configuration.QuickBarEnabled)
        {
            quickBarWindow.IsOpen = true;
        }
    }

    private void OnLanguageChanged(string langCode)
    {
        Loc.SetLanguage(langCode);
        openCommandInfo.HelpMessage = Loc.T("Command.Help.Open");
        runCommandInfo.HelpMessage = Loc.T("Command.Help.Run");
        glamourerPreviewCommandInfo.HelpMessage = Loc.T("Command.Help.GlamourerPreview");
    }

    private void DrawUi()
    {
        if (Screenshots.HideUi)
        {
            return;
        }

        windowSystem.Draw();
    }

    private void ToggleMainWindow() => mainWindow.Toggle();

    public void ToggleMainUi() => mainWindow.Toggle();

    internal void OpenMainPage(ToolkitPage page) => mainWindow.OpenPage(page);

    internal void RemapDesign(Guid from, Guid to)
    {
        var c = Configuration;
        for (var i = 0; i < c.GlamourerFavorites.Count; i++)
        {
            if (c.GlamourerFavorites[i] == from)
            {
                c.GlamourerFavorites[i] = to;
            }
        }

        for (var i = 0; i < c.GlamourerRecent.Count; i++)
        {
            if (c.GlamourerRecent[i] == from)
            {
                c.GlamourerRecent[i] = to;
            }
        }

        if (c.OutfitTags.Remove(from, out var tags))
        {
            c.OutfitTags[to] = tags;
        }

        foreach (var rule in c.OutfitRules)
        {
            for (var i = 0; i < rule.Designs.Count; i++)
            {
                if (rule.Designs[i] == from)
                {
                    rule.Designs[i] = to;
                }
            }
        }

        foreach (var profile in c.Profiles)
        {
            if (profile.BaseLook == from)
            {
                profile.BaseLook = to;
            }

            if (profile.LastOutfit == from)
            {
                profile.LastOutfit = to;
            }
        }

        foreach (var key in c.DefaultBaseLooks.Where(p => p.Value == from).Select(p => p.Key).ToList())
        {
            c.DefaultBaseLooks[key] = to;
        }

        SaveConfiguration();
    }

    public void Dispose()
    {
        framework.Update -= FlushConfiguration;
        if (configDirty)
        {
            SaveConfigurationNow();
        }

        pluginInterface.UiBuilder.Draw -= DrawUi;
        pluginInterface.UiBuilder.Draw -= FileDialogManager.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= ToggleMainWindow;
        pluginInterface.UiBuilder.OpenConfigUi -= ToggleMainWindow;
        clientState.Login -= OnLogin;
        pluginInterface.LanguageChanged -= OnLanguageChanged;

        windowSystem.RemoveAllWindows();

        commandManager.RemoveHandler(CommandName);
        if (freecamCommandRegistered)
        {
            commandManager.RemoveHandler(FreecamCommandName);
            freecamCommandRegistered = false;
        }
        if (sharedCommandsRegistered)
        {
            commandManager.RemoveHandler(LegacyCommandName);
            commandManager.RemoveHandler(RunCommandName);
            commandManager.RemoveHandler(GlamourerPreviewCommandName);
        }

        runner.Dispose();
        orchestrionMuteService.Dispose();
        PreviewImageService.Dispose();
        PreviewTextureCache.Dispose();
        penumbraPanelIntegration.Dispose();
        universalisClient.Dispose();
        paissaClient.Dispose();
        tradeAutoAcceptService.Dispose();
        groupPoseCountdownService.Dispose();
        fpsPingService.Dispose();
        BgmDuck.Dispose();
        OutfitAutomation.Dispose();
        Profiles.Dispose();
        Screenshots.Dispose();
        NowPlaying.Dispose();
        nowPlayingWindow.Dispose();
        Lottery.Dispose();
        targetRadar.Dispose();
        Camera.Dispose();
        targetRadarOverlay.Dispose();
        Wardrobe.ResetModsKeepSession();
        HeadingFont?.Dispose();
        NavFont?.Dispose();
    }
}
