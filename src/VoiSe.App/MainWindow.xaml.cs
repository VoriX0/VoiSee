using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using XamlLine = Microsoft.UI.Xaml.Shapes.Line;
using XamlRectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using VoiSe.Audio;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using WinRT.Interop;

namespace VoiSe.App;

public sealed partial class MainWindow : Window
{
    private readonly AudioDeviceService _devices = new();
    private readonly DiscordCableSessionIsolationService _discordCableSessionIsolationService = new();
    private readonly DispatcherTimer _discordCableSessionIsolationTimer;
    private string? _lastDiscordCableSessionIsolationError;
    private readonly DispatcherTimer _routeRestartTimer;
    private readonly DispatcherTimer _timelineTimer;
    private readonly SettingsStore _settingsStore = new();
    private readonly SoundBoardLibraryStore _libraryStore;
    private readonly VoicePresetStore _voicePresetStore;
    private readonly SceneStore _sceneStore;
    private readonly ThemeManager _themeManager;
    private readonly DispatcherTimer _themeReloadTimer;
    private VoiSeUserSettings _settings;
    private SoundBoardLibrary _library;
    private IReadOnlyList<VoicePreset> _voicePresets = Array.Empty<VoicePreset>();
    private IReadOnlyList<VoiSeScene> _scenes = Array.Empty<VoiSeScene>();
    private VoiSeScene? _selectedScene;
    private string? _activeSceneId;
    private string? _lastAppliedVoicePresetName;
    private VoicePreset? _voicePresetBeforeActiveScene;
    private string? _lastAppliedVoicePresetNameBeforeActiveScene;
    private bool _loadingVoicePreset;
    private bool _syncingVoiceControls;
    private readonly StringBuilder _logBuffer = new();
    private readonly DispatcherTimer _voiceSettingsApplyTimer;
    private readonly AudioSessionController<Gate2UnifiedAudioEngine> _audioSession;
    private Gate2UnifiedAudioEngine? _engine => _audioSession.Current;
    private string? _soundFilePath;
    private SoundBoardSound? _selectedSound;
    private bool _loadingLibrary;
    private bool _refreshingDevices;
    private bool _manualStopRequested;
    private string _pendingRestartReason = "settings changed";
    private bool _voiceMonitorEnabled;
    private bool _virtualMicMuted;
    private bool _loadingSettings = true;
    private bool _loadedOnce;
    private bool _timelineUserDragging;
    private Slider? _previewEffectSlider;
    private string? _previewEffectKey;
    private double _previewEffectValue;
    private readonly VoiceChainState _voiceState = new();
    private Dictionary<string, double> _activeEffectValues => _voiceState.Values;
    private List<string> _effectChainOrder => _voiceState.Order;
    private readonly Dictionary<string, Slider> _activeEffectSliders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBox> _activeEffectTextBoxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Slider> _activeEffectParameterSliders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ComboBox> _activeEffectParameterChoices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToggleSwitch> _activeEffectParameterToggles = new(StringComparer.OrdinalIgnoreCase);
    private bool _syncingEffectCardControls;
    private HashSet<string> _bypassedEffectKeys => _voiceState.BypassedEffects;
    private bool _effectChainBypassed { get => _voiceState.Bypassed; set => _voiceState.Bypassed = value; }
    private string _effectLibraryFilter = "All";
    private string _voicePresetSearchText = string.Empty;
    private string? _pendingEffectChainAttentionKey;
    private double _pendingEffectChainAttentionOffsetY = 14.0;
    private Dictionary<string, double>? _pendingEffectChainPreviousYPositions;

    private double _timelineMaximumSeconds = 1.0;
    private string _trackSearchText = string.Empty;
    private List<SoundBoardSound> _visibleSounds = new();
    private string? _lastSoundRowClickSoundId;
    private string? _currentSoundDisplayName;
    private DateTime _lastSoundRowClickUtc = DateTime.MinValue;
    private LowLevelMouseProc? _lowLevelMouseProc;
    private LowLevelKeyboardProc? _lowLevelKeyboardProc;
    private IntPtr _mouseHookHandle;
    private IntPtr _keyboardHookHandle;
    private IntPtr _windowHandle;
    private VoicePreset? _pushToTalkPreviousVoicePreset;
    private HotkeyGesture? _activePushToTalkGesture;
    private bool _capturingHotkey;
    private bool _loadingThemeChoices;
    private FileSystemWatcher? _themeFileWatcher;
    private string? _watchedThemePath;
    private VoiSeeXamlTheme? _activeTheme;
    private const int WhMouseLl = 14;
    private const int WhKeyboardLl = 13;
    private const int WmMouseWheel = 0x020A;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const double SoundWheelZoneExpandUpRatio = 0.25;
    private const double SoundWheelZoneExpandRightRatio = 2.00;
    private const double SoundWheelZoneExpandBottomRatio = 1.60;
    private const double SceneListWheelZoneExpandDownRatio = 0.65;
    // Voice Changer buildfix 3 calibration. Kept in one place so future tuning does not spread magic numbers.
    private const double ModalWheelZoneExpandLeftRatio = 0.50;
    private const double ModalWheelZoneExpandRightRatio = 0.50;
    private const double ModalWheelZoneExpandBottomRatio = 1.00;
    private const double SceneSoundButtonsWheelZoneExpandRightRatio = 0.50;
    private const double SceneListWheelZoneExpandRightRatio = 0.15;
    private const double IconPickerWheelZoneShiftRightRatio = 0.15;
    private const double SceneSoundButtonWidth = 252.0;
    private const double SceneSoundButtonHeight = 112.0;
    private const double SceneSoundButtonContentWidth = 220.0;
    private const double SceneLoopIconHeight = 42.0;
    private const double VoiceValueMin = VoiceEffectCatalog.ExperimentalMinimum;
    private const double VoiceValueMax = VoiceEffectCatalog.ExperimentalMaximum;
    private const string DefaultVoicePresetIcon = "\uE720";
    private const double SoundBoardWheelPixelsPerNotch = 56.0;
    private const string VBCableDownloadUrl = "https://vb-audio.com/Cable/";
    private const string MuteOnCueRelativePath = "Assets\\Audio\\mute_on.wav";
    private const string MuteOffCueRelativePath = "Assets\\Audio\\mute_off.wav";
    private const string SoundEditorPreviewPlaybackKey = "__voisee_sound_editor_preview";
    private static readonly IReadOnlyList<string> KnownVoiceEffectKeys = VoiceEffectCatalog.Ids;
    private bool _suppressSoundBoardTimelineForEditorPreview;
    private bool _soundEditorActive;
    private Action? _soundEditorPlayPauseAction;
    private Action? _soundEditorStopAction;
    private readonly Dictionary<string, SceneTimelineBinding> _sceneTimelineBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly AudioMetadataCache _soundDurationSecondsCache = new();
    private readonly System.Threading.CancellationTokenSource _windowLifetime = new();
    private bool _loadingSceneUi;
    private bool _soundBoardLoopEnabled;
    private string? _lastSoundBoardDropSignature;
    private DateTime _lastSoundBoardDropUtc = DateTime.MinValue;
    private readonly AutostartService _autostartService = new();
    private TrayIconService? _trayIconService;
    private bool _exitRequested;
    private bool _windowHiddenToTray;
    private bool _updatingAutostartUi;
    private bool _suppressMainTabWheelRouting;
    private ScrollViewer? _activeIconPickerScrollViewer;
    private FrameworkElement? _activeIconPickerWheelZoneElement;
    private double _activeModalWheelZoneLeftExtensionRatio;
    private double _activeModalWheelZoneRightExtensionRatio;
    private double _activeModalWheelZoneHorizontalShiftRatio;
    private TextBlock? _advancedEngineStatusTextBlock;
    private TextBlock? _advancedRouteStatusTextBlock;
    private TextBlock? _advancedLogTextBlock;
    private ScrollViewer? _advancedLogScrollViewer;
    private readonly WindowCaptureService _windowCaptureService = new();
    private readonly DispatcherTimer _mediaBridgeUiTimer;
    private CapturableWindowInfo? _mediaBridgeWindow;
    private DateTimeOffset? _mediaBridgeStartedAt;
    private bool _mediaBridgeStarting;
    private bool _mediaBridgePreviewUpdating;
    private long _lastStatusRefresh;
    private int _mediaBridgePreviewTick;
    private string? _sceneOwnedMediaBridgeSceneId;

    public MainWindow()
    {
        StartupLog.Write("MainWindow constructor started.");
        _audioSession = new(action => DispatcherQueue.TryEnqueue(() => action()),
            error => StartupLog.Write("Audio session cleanup: " + error));
        _audioSession.Faulted += OnAudioSessionFaulted;
        _settings = _settingsStore.Load();
        UiText.Initialize(_settings.InterfaceLanguage);
        _settings.MediaBridgeProfiles ??= new List<MediaBridgeProfile>();
        MigrateLegacyMediaBridgeProfile();
        _libraryStore = new SoundBoardLibraryStore(_settingsStore.DataDirectory);
        _voicePresetStore = new VoicePresetStore(_settingsStore.DataDirectory);
        _sceneStore = new SceneStore(_settingsStore.DataDirectory);
        _themeManager = new ThemeManager(_settingsStore.DataDirectory);
        _library = _libraryStore.Load();
        InitializeComponent();
        Title = AppVersionInfo.ProductName;
        TitleBarVersionTextBlock.Text = AppVersionInfo.ProductName;
        MainTitle.Text = AppVersionInfo.ProductName;
        _persistence.Changed += UpdatePersistenceStatus;
        _settingsSaveTimer.Tick += OnSettingsSaveTimerTick;
        InitializeLanguageSelection();
        InitializeEqualizer();
        InitializeMicrophoneCleanup();
        InitializeEffectDrag();
        BuildEffectLibraryList();

        if (ThemeFolderPathTextBlock is not null)
        {
            ThemeFolderPathTextBlock.Text = _themeManager.ThemesDirectory;
        }

        _windowHandle = WindowNative.GetWindowHandle(this);
        ConfigureTitleBar();
        AppWindow.Closing += OnAppWindowClosing;
        InitializeTrayIcon();

        _themeReloadTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(180)
        };
        _themeReloadTimer.Tick += OnThemeReloadTimerTick;
        InitializeThemeSystem();
        MainTabView.SelectionChanged += OnMainTabSelectionChanged;
        // 12.3.3: native ListView / ScrollView controls own mouse-wheel input.
        // The legacy WH_MOUSE_LL wheel hook is intentionally not installed.
        InstallGlobalKeyboardHook();
        Closed += OnClosed;
        Activated += OnActivated;

        _routeRestartTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _routeRestartTimer.Tick += OnRouteRestartTimerTick;
        InitializeDeviceLifecycle();

        _voiceSettingsApplyTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(180)
        };
        _voiceSettingsApplyTimer.Tick += OnVoiceSettingsApplyTimerTick;

        _timelineTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _timelineTimer.Tick += OnTimelineTimerTick;
        _timelineTimer.Start();

        _mediaBridgeUiTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _mediaBridgeUiTimer.Tick += OnMediaBridgeUiTimerTick;
        _mediaBridgeUiTimer.Start();

        _discordCableSessionIsolationTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(750)
        };
        _discordCableSessionIsolationTimer.Tick += OnDiscordCableSessionIsolationTimerTick;

        AppendLog($"{AppVersionInfo.ProductName} UI started.");
        AppendLog($"Settings path: {_settingsStore.SettingsPath}");

        var isolationResult = _discordCableSessionIsolationService.Enable();
        AppendLog("Discord screen-share voice isolation is enabled.");
        LogDiscordCableSessionIsolationResult(isolationResult);
        _discordCableSessionIsolationTimer.Start();

        StartupLog.Write("MainWindow initialized; waiting for first activation.");
    }

    private void OnDiscordCableSessionIsolationTimerTick(object? sender, object e)
    {
        var result = _discordCableSessionIsolationService.Refresh();
        LogDiscordCableSessionIsolationResult(result);
    }

    private void LogDiscordCableSessionIsolationResult(DiscordCableSessionIsolationResult result)
    {
        if (result.ChangedSessions > 0)
        {
            AppendLog($"Discord screen-share voice isolation muted {result.ChangedSessions} CABLE Input session(s).");
        }

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            if (!string.Equals(_lastDiscordCableSessionIsolationError, result.Error, StringComparison.Ordinal))
            {
                _lastDiscordCableSessionIsolationError = result.Error;
                AppendLog($"Discord screen-share voice isolation warning: {result.Error}");
            }
        }
        else
        {
            _lastDiscordCableSessionIsolationError = null;
        }
    }


    private void ConfigureTitleBar()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(CustomTitleBar);

            var titleBar = AppWindow.TitleBar;
            var black = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x00, 0x00, 0x00);
            var darkHover = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x20, 0x20, 0x20);
            var darkPressed = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x10, 0x10, 0x10);
            var white = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
            var muted = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xDD, 0xDD, 0xDD);

            titleBar.BackgroundColor = black;
            titleBar.ForegroundColor = white;
            titleBar.InactiveBackgroundColor = black;
            titleBar.InactiveForegroundColor = muted;
            titleBar.ButtonBackgroundColor = black;
            titleBar.ButtonForegroundColor = white;
            titleBar.ButtonHoverBackgroundColor = darkHover;
            titleBar.ButtonHoverForegroundColor = white;
            titleBar.ButtonPressedBackgroundColor = darkPressed;
            titleBar.ButtonPressedForegroundColor = white;
            titleBar.ButtonInactiveBackgroundColor = black;
            titleBar.ButtonInactiveForegroundColor = muted;

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Title bar color setup skipped: {ex.Message}");
        }
    }



    private void InitializeThemeSystem()
    {
        try
        {
            _themeManager.EnsureThemesDirectory();
            var migration = _themeManager.MigrateLegacyCssThemes(_settings.ThemeFilePath);
            if (migration.ActiveThemeWasLegacyCss)
            {
                _settings.ThemeFilePath = null;
                try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
            }

            PopulateThemeComboBox();
            ApplyThemeFromSettings(log: false);
            WatchActiveThemeFile();

            if (migration.MovedFileCount > 0)
            {
                AppendLog($"Legacy CSS themes archived: {migration.MovedFileCount}; folder: {migration.LegacyDirectory}");
                RootGrid.Loaded += async (_, _) =>
                {
                    await ShowMessageDialogAsync(
                        UiText.L("Themes_migrated_4d99c269"),
                        UiText.L("VoiSee_10_now_uses_native_WinUI_XAML_themes_0__48cb7a0f", migration.MovedFileCount, migration.LegacyDirectory));
                };
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Theme system init skipped: {ex.Message}");
        }
    }

    private void PopulateThemeComboBox()
    {
        if (ThemeComboBox is null)
        {
            return;
        }

        _loadingThemeChoices = true;
        try
        {
            ThemeComboBox.DisplayMemberPath = nameof(ThemeComboItem.DisplayName);
            ThemeComboBox.Items.Clear();
            ThemeComboBox.Items.Add(new ThemeComboItem(UiText.L("Default_Dark_bcc7eea0"), null, true));

            foreach (var path in _themeManager.GetThemeFiles())
            {
                var name = ThemeManager.GetDisplayName(path);
                ThemeComboBox.Items.Add(new ThemeComboItem(name, path, false));
            }

            SelectThemeComboItem(_settings.ThemeFilePath);
        }
        finally
        {
            _loadingThemeChoices = false;
            UpdateThemeControls();
        }
    }

    private void UpdateThemeControls()
    {
        var userThemeSelected = ThemeComboBox?.SelectedItem is ThemeComboItem item
            && !item.IsDefault
            && !string.IsNullOrWhiteSpace(item.FilePath)
            && File.Exists(item.FilePath);

        if (OpenThemeFileButton is not null)
        {
            OpenThemeFileButton.IsEnabled = userThemeSelected;
        }

        if (RenameThemeButton is not null)
        {
            RenameThemeButton.IsEnabled = userThemeSelected;
        }

        if (DeleteThemeButton is not null)
        {
            DeleteThemeButton.IsEnabled = userThemeSelected;
        }
    }

    private void SelectThemeComboItem(string? themePath)
    {
        if (ThemeComboBox is null)
        {
            return;
        }

        var normalized = string.IsNullOrWhiteSpace(themePath) ? null : Path.GetFullPath(themePath);
        foreach (var item in ThemeComboBox.Items.OfType<ThemeComboItem>())
        {
            if ((normalized is null && item.IsDefault) ||
                (normalized is not null && item.FilePath is not null && Path.GetFullPath(item.FilePath).Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            {
                ThemeComboBox.SelectedItem = item;
                return;
            }
        }

        ThemeComboBox.SelectedIndex = 0;
    }

    private void ApplyThemeFromSettings(bool log = true)
    {
        var previousTheme = _activeTheme ?? VoiSeeXamlTheme.DefaultDark;
        try
        {
            if (!string.IsNullOrWhiteSpace(_settings.ThemeFilePath) && !File.Exists(_settings.ThemeFilePath))
            {
                _settings.ThemeFilePath = null;
                try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
                PopulateThemeComboBox();
                WatchActiveThemeFile();
            }

            var theme = _themeManager.LoadTheme(_settings.ThemeFilePath);
            var resourceCount = _themeManager.ApplyTheme(RootGrid, theme);
            _activeTheme = theme;
            ApplyTitleBarTheme();
            RefreshDynamicThemeVisuals();
            if (ThemeStatusTextBlock is not null)
            {
                ThemeStatusTextBlock.Text = string.IsNullOrWhiteSpace(theme.SourcePath)
                    ? UiText.L("Theme_Default_Dark_b5d50e27")
                    : UiText.L("Theme_0_1_ff2f20fc", theme.Name, theme.SourcePath);
            }

            if (log)
            {
                AppendLog($"Native XAML theme applied: {theme.Name}; resources: {resourceCount}.");
            }
        }
        catch (Exception ex)
        {
            // LoadTheme validates the candidate before ThemeManager replaces the
            // active dictionary, so the previous working theme is still visible.
            _activeTheme = previousTheme;
            _settings.ThemeFilePath = previousTheme.SourcePath;
            try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
            SelectThemeComboItem(previousTheme.SourcePath);
            WatchActiveThemeFile();

            if (ThemeStatusTextBlock is not null)
            {
                ThemeStatusTextBlock.Text = UiText.L("Theme_error_kept_0_1_b8cab5b9", previousTheme.Name, ex.Message);
            }
            AppendLog($"XAML theme apply error; previous theme kept: {ex.Message}");
        }
    }

    private void RefreshDynamicThemeVisuals()
    {
        if (!_equalizerLoading)
        {
            DrawEqualizerGrid();
            RenderEqualizerCurve();
        }
        // Programmatically created Voice Changer controls intentionally take explicit
        // Style/Brush objects from Application.Current.Resources. Unlike XAML
        // ThemeResource expressions, those are snapshots of the dictionary that was
        // active when the control was created. Recreate only those dynamic surfaces
        // after every successful dictionary swap so they cannot retain a previous
        // user theme. The backing preset/effect data is not modified.
        try
        {
            BuildEffectLibraryList();
        }
        catch (Exception ex)
        {
            AppendLog($"Theme refresh warning (Effect Library): {ex.Message}");
        }

        try
        {
            RebuildVoicePresetButtons();
        }
        catch (Exception ex)
        {
            AppendLog($"Theme refresh warning (Voice Presets): {ex.Message}");
        }

        try
        {
            // A theme change is not a chain edit, so suppress insertion/reorder
            // animations while materializing the same cards with fresh resources.
            _pendingEffectChainPreviousYPositions = null;
            _pendingEffectChainAttentionKey = null;
            _pendingEffectChainAttentionOffsetY = 0.0;
            RebuildEffectChainCards();
        }
        catch (Exception ex)
        {
            AppendLog($"Theme refresh warning (Processing Chain): {ex.Message}");
        }
    }

    private void ApplyTitleBarTheme()
    {
        try
        {
            var titleBar = AppWindow.TitleBar;
            var background = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x00, 0x00, 0x00);
            var foreground = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
            var hover = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x20, 0x20, 0x20);
            var pressed = Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x10, 0x10, 0x10);

            if (_themeManager.TryGetColor("VoiSee.TitleBarBackgroundBrush", out var themedBackground)) background = themedBackground;
            if (_themeManager.TryGetColor("VoiSee.TitleBarForegroundBrush", out var themedForeground)) foreground = themedForeground;
            if (_themeManager.TryGetColor("VoiSee.TitleBarHoverBrush", out var themedHover)) hover = themedHover;
            if (_themeManager.TryGetColor("VoiSee.TitleBarPressedBrush", out var themedPressed)) pressed = themedPressed;

            titleBar.BackgroundColor = background;
            titleBar.ForegroundColor = foreground;
            titleBar.InactiveBackgroundColor = background;
            titleBar.InactiveForegroundColor = foreground;
            titleBar.ButtonBackgroundColor = background;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverBackgroundColor = hover;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedBackgroundColor = pressed;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonInactiveBackgroundColor = background;
            titleBar.ButtonInactiveForegroundColor = foreground;
        }
        catch (Exception ex)
        {
            AppendLog($"Theme title bar apply skipped: {ex.Message}");
        }
    }

    private void WatchActiveThemeFile()
    {
        _themeFileWatcher?.Dispose();
        _themeFileWatcher = null;
        _watchedThemePath = null;

        var path = _settings.ThemeFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            _watchedThemePath = Path.GetFullPath(path);
            _themeFileWatcher = new FileSystemWatcher(Path.GetDirectoryName(_watchedThemePath)!, Path.GetFileName(_watchedThemePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };
            _themeFileWatcher.Changed += OnThemeFileChanged;
            _themeFileWatcher.Created += OnThemeFileChanged;
            _themeFileWatcher.Renamed += OnThemeFileChanged;
            _themeFileWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            AppendLog($"Theme live reload watcher error: {ex.Message}");
        }
    }

    private void OnThemeFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_watchedThemePath is null)
        {
            return;
        }

        var changedPath = e is RenamedEventArgs renamed ? renamed.FullPath : e.FullPath;
        if (!Path.GetFullPath(changedPath).Equals(_watchedThemePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            _themeReloadTimer.Stop();
            _themeReloadTimer.Start();
        });
    }

    private void OnThemeReloadTimerTick(object? sender, object e)
    {
        _themeReloadTimer.Stop();
        ApplyThemeFromSettings();
    }


    private void ReapplyThemeAfterVisualTreeChange()
    {
        // Native WinUI resources are resolved by each control when its template
        // is materialized. Unlike the removed CSS engine, tab switching needs no
        // visual-tree traversal or theme repaint.
    }

    private void OnMainTabViewSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(MainTabView.SelectedItem, VoiceChangerTab)) EndEffectPointerDrag();
        ReapplyThemeAfterVisualTreeChange();
    }

    private void OnThemeComboBoxDropDownOpened(object sender, object e)
    {
        PopulateThemeComboBox();
    }

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingThemeChoices)
        {
            return;
        }

        if (ThemeComboBox.SelectedItem is not ThemeComboItem item)
        {
            return;
        }

        UpdateThemeControls();

        _settings.ThemeFilePath = item.IsDefault ? null : item.FilePath;
        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        ApplyThemeFromSettings();
        WatchActiveThemeFile();
    }

    private async void OnCreateNewThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _themeManager.CreateNewThemeFile();
            _settings.ThemeFilePath = path;
            try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
            PopulateThemeComboBox();
            ApplyThemeFromSettings();
            WatchActiveThemeFile();
            OpenFileWithShell(path);
            AppendLog($"Theme created: {path}");
        }
        catch (Exception ex)
        {
            AppendLog($"Create theme error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private async void OnOpenThemeFileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ThemeComboBox?.SelectedItem is not ThemeComboItem item ||
                item.IsDefault ||
                string.IsNullOrWhiteSpace(item.FilePath))
            {
                await ShowMessageDialogAsync(
                    UiText.L("Open_theme_file_3478f38b"),
                    UiText.L("Select_a_user_theme_first_Default_Dark_is_buil_312726f9"));
                UpdateThemeControls();
                return;
            }

            var path = item.FilePath;
            if (!File.Exists(path))
            {
                await ShowMessageDialogAsync(
                    UiText.L("Open_theme_file_3478f38b"),
                    UiText.L("The_selected_theme_file_no_longer_exists_The_t_8896da85"));
                PopulateThemeComboBox();
                return;
            }

            OpenFileWithShell(path);
            AppendLog($"Theme file opened: {path}");
        }
        catch (Exception ex)
        {
            AppendLog($"Open theme file error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private async void OnOpenThemeFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _themeManager.EnsureThemesDirectory();
            OpenFolderWithShell(_themeManager.ThemesDirectory);
            AppendLog($"Theme folder opened: {_themeManager.ThemesDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"Open theme folder error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private async void OnRenameThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ThemeComboBox?.SelectedItem is not ThemeComboItem item || item.IsDefault || string.IsNullOrWhiteSpace(item.FilePath))
            {
                await ShowMessageDialogAsync(UiText.L("Rename_theme_f0b0dbfe"), UiText.L("Select_a_user_theme_first_The_built_in_Default_dcb7a023"));
                return;
            }

            var oldPath = item.FilePath;
            if (!File.Exists(oldPath))
            {
                await ShowMessageDialogAsync(UiText.L("Rename_theme_f0b0dbfe"), UiText.L("The_selected_theme_file_does_not_exist_anymore_c5d5fe32"));
                PopulateThemeComboBox();
                return;
            }

            var fullOldPath = Path.GetFullPath(oldPath);
            var themesDirectory = Path.GetFullPath(_themeManager.ThemesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fullOldPath.StartsWith(themesDirectory, StringComparison.OrdinalIgnoreCase))
            {
                await ShowMessageDialogAsync(UiText.L("Rename_theme_f0b0dbfe"), UiText.L("Only_themes_from_the_VoiSee_themes_folder_can__85cf8a2a"));
                return;
            }

            var currentName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(oldPath));
            var nameBox = new TextBox
            {
                Text = currentName,
                PlaceholderText = UiText.L("Theme_name_e41991da"),
                MinWidth = 320,
                SelectionStart = 0,
                SelectionLength = currentName.Length
            };

            var dialog = new ContentDialog
            {
                Title = UiText.L("Rename_theme_f0b0dbfe"),
                Content = nameBox,
                PrimaryButtonText = UiText.L("Rename_3064d79a"),
                CloseButtonText = UiText.L("Cancel_19766ed6"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = ((FrameworkElement)Content).XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            var requestedName = SanitizeThemeFileName(nameBox.Text);
            if (string.IsNullOrWhiteSpace(requestedName))
            {
                await ShowMessageDialogAsync(UiText.L("Rename_theme_f0b0dbfe"), UiText.L("Enter_a_theme_name_2636e3cf"));
                return;
            }

            var newPath = Path.Combine(_themeManager.ThemesDirectory, requestedName + ThemeManager.ThemeExtension);
            if (Path.GetFullPath(newPath).Equals(fullOldPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(newPath))
            {
                await ShowMessageDialogAsync(UiText.L("Rename_theme_f0b0dbfe"), UiText.L("A_theme_named_0_already_exists_bd926081", requestedName));
                return;
            }

            var activeThemePath = _settings.ThemeFilePath;
            var wasActive = !string.IsNullOrWhiteSpace(activeThemePath)
                && Path.GetFullPath(activeThemePath).Equals(fullOldPath, StringComparison.OrdinalIgnoreCase);

            if (wasActive)
            {
                _themeFileWatcher?.Dispose();
                _themeFileWatcher = null;
                _watchedThemePath = null;
            }

            File.Move(fullOldPath, newPath);

            if (wasActive)
            {
                _settings.ThemeFilePath = newPath;
                try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
            }

            PopulateThemeComboBox();
            SelectThemeComboItem(wasActive ? newPath : _settings.ThemeFilePath);
            ApplyThemeFromSettings();
            WatchActiveThemeFile();
            AppendLog($"Theme renamed: {fullOldPath} -> {newPath}");
        }
        catch (Exception ex)
        {
            AppendLog($"Rename theme error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private static string SanitizeThemeFileName(string? value)
    {
        var name = (value ?? string.Empty).Trim();
        if (name.EndsWith(ThemeManager.ThemeExtension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^ThemeManager.ThemeExtension.Length];
        }
        else if (name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^".xaml".Length];
        }

        name = name.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        while (name.Contains("..", StringComparison.Ordinal))
        {
            name = name.Replace("..", ".", StringComparison.Ordinal);
        }

        return name.Trim(' ', '.');
    }

    private async void OnDeleteThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ThemeComboBox?.SelectedItem is not ThemeComboItem item || item.IsDefault || string.IsNullOrWhiteSpace(item.FilePath))
            {
                await ShowMessageDialogAsync(UiText.L("Delete_theme_e29a2b87"), UiText.L("Select_a_user_theme_first_The_built_in_Default_c6ebff63"));
                return;
            }

            var path = item.FilePath;
            if (!File.Exists(path))
            {
                await ShowMessageDialogAsync(UiText.L("Delete_theme_e29a2b87"), UiText.L("The_selected_theme_file_does_not_exist_anymore_c5d5fe32"));
                PopulateThemeComboBox();
                return;
            }

            var fullPath = Path.GetFullPath(path);
            var themesDirectory = Path.GetFullPath(_themeManager.ThemesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(themesDirectory, StringComparison.OrdinalIgnoreCase))
            {
                await ShowMessageDialogAsync(UiText.L("Delete_theme_e29a2b87"), UiText.L("Only_themes_from_the_VoiSee_themes_folder_can__de54e829"));
                return;
            }

            var fileName = Path.GetFileName(path);
            var dialog = new ContentDialog
            {
                Title = UiText.L("Delete_theme_25231c61"),
                Content = UiText.L("Delete_0_This_will_remove_the_voiseetheme_xaml_fbb257af", fileName),
                PrimaryButtonText = UiText.L("Delete_e2d0a549"),
                CloseButtonText = UiText.L("Cancel_19766ed6"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = ((FrameworkElement)Content).XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            var activeThemePath = _settings.ThemeFilePath;
            var wasActive = !string.IsNullOrWhiteSpace(activeThemePath)
                && Path.GetFullPath(activeThemePath).Equals(fullPath, StringComparison.OrdinalIgnoreCase);

            if (wasActive)
            {
                _settings.ThemeFilePath = null;
                try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
                _themeFileWatcher?.Dispose();
                _themeFileWatcher = null;
                _watchedThemePath = null;
            }

            File.Delete(fullPath);
            PopulateThemeComboBox();
            ApplyThemeFromSettings();
            WatchActiveThemeFile();
            AppendLog($"Theme deleted: {fullPath}");
        }
        catch (Exception ex)
        {
            AppendLog($"Delete theme error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private async void OnImportThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".xaml");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var path = _themeManager.ImportTheme(file.Path);
            _settings.ThemeFilePath = path;
            try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
            PopulateThemeComboBox();
            ApplyThemeFromSettings();
            WatchActiveThemeFile();
            AppendLog($"Theme imported: {path}");
        }
        catch (Exception ex)
        {
            AppendLog($"Import theme error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private async void OnExportThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = string.IsNullOrWhiteSpace(_settings.ThemeFilePath)
                    ? "DefaultDark.voiseetheme.xaml"
                    : Path.GetFileName(_settings.ThemeFilePath)
            };
            picker.FileTypeChoices.Add(UiText.L("VoiSee_XAML_theme_696c0ccd"), new List<string> { ".xaml" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            _themeManager.ExportTheme(_settings.ThemeFilePath, file.Path);
            AppendLog($"Theme exported: {file.Path}");
        }
        catch (Exception ex)
        {
            AppendLog($"Export theme error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Theme_error_58da37ef"), ex.Message);
        }
    }

    private void OnResetThemeClick(object sender, RoutedEventArgs e)
    {
        _settings.ThemeFilePath = null;
        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        PopulateThemeComboBox();
        ApplyThemeFromSettings();
        WatchActiveThemeFile();
        AppendLog("Theme reset to Default Dark.");
    }

    private static void OpenFileWithShell(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }


    private static void OpenFolderWithShell(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true
        });
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) EndEffectPointerDrag();
        if (_loadedOnce)
        {
            return;
        }

        _loadedOnce = true;
        RestoreSettingsAfterWindowActivation();
    }

    private void RestoreSettingsAfterWindowActivation()
    {
        _loadingSettings = true;
        try
        {
            AppendLog("Restoring saved settings...");
            StartupLog.Write("Gate 7.1 restore started.");

            ApplyStoredScalarSettingsToControls();
            AppendLog("Saved scalar settings applied.");
            StartupLog.Write("Gate 7.1 scalar settings applied.");

            RefreshDevices(saveAfterRefresh: false);
            LoadSoundBoardLibraryIntoUi();
            LoadVoicePresetsIntoUi();
            LoadScenesIntoUi();
            AppendLog("Settings restored.");
            StartupLog.Write("Gate 7.1 restore completed.");
        }
        catch (Exception ex)
        {
            StartupLog.Write("Gate 7.1 restore error: " + ex);
            AppendLog($"Settings restore error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _loadingSettings = false;
            RefreshAutostartState();
            UpdateAllLabels();
            UpdateTransportHotkeySummary();
            UpdateVirtualMicMuteUi();
            AutoStartEngineAfterRestore();
        }
    }


    private void AutoStartEngineAfterRestore()
    {
        if (_engine is not null)
        {
            return;
        }

        _manualStopRequested = false;
        if (StartEngine(logAlreadyRunning: false))
        {
            AppendLog("Engine auto-started on application launch.");
        }
        else
        {
            AppendLog("Engine auto-start skipped. Check selected audio devices in Settings, then use manual Start Engine if needed.");
        }
    }

    private static bool IsLikelyVBCableDevice(AudioDeviceInfo? device) => AudioDeviceSelectionPolicy.IsVirtualCable(device);

    private bool IsVBCableReady()
    {
        return IsLikelyVBCableDevice(VirtualOutputComboBox?.SelectedItem as AudioDeviceInfo);
    }

    private void UpdateVBCableUiState()
    {
        var virtualOutput = VirtualOutputComboBox?.SelectedItem as AudioDeviceInfo;
        var hasCable = IsLikelyVBCableDevice(virtualOutput);
        var cableConfiguration = TryInspectVirtualCable();
        var hasVoiSeeNames = cableConfiguration?.RequiredEndpointsNamed == true;
        var isFullyConfigured = cableConfiguration?.FullyConfigured == true;

        if (VBCableNoticeBorder is not null)
        {
            VBCableNoticeBorder.Visibility = Visibility.Visible;
            VBCableNoticeBorder.BorderBrush = new SolidColorBrush(hasCable
                ? Microsoft.UI.ColorHelper.FromArgb(0x88, 0x32, 0xD7, 0x4B)
                : Microsoft.UI.ColorHelper.FromArgb(0x88, 0xD6, 0x8B, 0x00));
        }

        if (VBCableStatusTextBlock is not null)
        {
            VBCableStatusTextBlock.Text = hasVoiSeeNames
                ? UiText.L("VoiSee_Mic_is_ready_15_1_1")
                : hasCable
                ? UiText.L("VB_CABLE_needs_VoiSee_names_15_1_1")
                : UiText.L("VB_CABLE_is_not_installed_63685107");
        }

        if (VBCableBridgeInfoTextBlock is not null)
        {
            VBCableBridgeInfoTextBlock.Text = hasVoiSeeNames
                ? UiText.L("Select_VoiSee_Mic_in_voice_apps_15_1_1")
                : hasCable
                ? UiText.L("Configure_VB_CABLE_as_VoiSee_Mic_15_1_1")
                : UiText.L("Install_VB_CABLE_to_create_the_virtual_microph_537b5cd9");
        }

        if (InstallVBCableButton is not null)
        {
            InstallVBCableButton.IsEnabled = true;
            InstallVBCableButton.Visibility = isFullyConfigured ? Visibility.Collapsed : Visibility.Visible;
            InstallVBCableButton.Content = hasCable
                ? UiText.L("Configure_VoiSee_Mic_15_1_1")
                : UiText.L("Install_VB_CABLE_d1b4a704");
        }

        if (StartEngineButton is not null)
        {
            StartEngineButton.IsEnabled = hasCable;
        }

        if (!hasCable && _engine is null && EngineStatusTextBlock is not null)
        {
            EngineStatusTextBlock.Text = UiText.L("VB_CABLE_required_1eb7443b");
        }
        else if (hasCable && _engine is null && EngineStatusTextBlock is not null)
        {
            EngineStatusTextBlock.Text = UiText.L("Stopped_1a4f630a");
        }

        RefreshAdvancedSettingsStatus();
    }

    private static VirtualCableConfigurationResult? TryInspectVirtualCable()
    {
        try
        {
            return VirtualCableEndpointManager.Inspect();
        }
        catch (Exception ex)
        {
            StartupLog.Write("VB-CABLE inspection failed: " + ex);
            return null;
        }
    }

    private async void OnInstallVBCableClick(object sender, RoutedEventArgs e)
    {
        var button = sender as Button;
        try
        {
            if (button is not null)
            {
                button.IsEnabled = false;
            }

            ProcessStartInfo startInfo;
            if (IsVBCableReady())
            {
                AppendLog("Configuring VB-CABLE endpoints as VoiSee Mic and VoiSee Internal...");
                startInfo = VirtualCableCommand.CreateConfigureStartInfo();
            }
            else
            {
                var installerPath = PrepareBundledVBCableInstaller();
                if (installerPath is null)
                {
                    AppendLog("Bundled VB-CABLE installer was not found. Opening VB-CABLE download page.");
                    Process.Start(new ProcessStartInfo(VBCableDownloadUrl) { UseShellExecute = true });
                    return;
                }

                AppendLog($"Starting VB-CABLE installation and VoiSee Mic configuration: {installerPath}");
                startInfo = VirtualCableCommand.CreateInstallStartInfo(installerPath);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                AppendLog("VB-CABLE configuration process could not be started.");
                return;
            }

            await process.WaitForExitAsync();
            AppendLog($"VoiSee Mic configuration finished with code {process.ExitCode}.");
            RefreshDevices();

            if (process.ExitCode == 3)
            {
                AppendLog("VB-CABLE requested a Windows restart. Restart, then use Configure VoiSee Mic.");
            }
            else if (process.ExitCode == 4)
            {
                AppendLog("VoiSee Mic is configured, but the optional 16-channel endpoint could not be hidden.");
            }
        }
        catch (Exception ex)
        {
            AppendLog($"VB-CABLE installation/configuration error: {ex.Message}");
        }
        finally
        {
            if (button is not null)
            {
                button.IsEnabled = true;
            }
        }
    }

    private static string? PrepareBundledVBCableInstaller()
    {
        var bundleDir = Path.Combine(AppContext.BaseDirectory, "ThirdParty", "VB-CABLE");
        if (!Directory.Exists(bundleDir))
        {
            return null;
        }

        // Prefer an already extracted full package. Running a copied setup EXE alone fails,
        // because VB-CABLE setup needs INF/CAT/SYS files next to it.
        var extractedDir = Path.Combine(bundleDir, "_extracted");
        var extractedSetup = FindVBCableSetupExecutable(extractedDir, requireDriverPackage: true);
        if (extractedSetup is not null)
        {
            return extractedSetup;
        }

        // If the original ZIP is bundled, extract it to a temp folder and run setup from that
        // complete unzipped package.
        var zip = Directory.EnumerateFiles(bundleDir, "*.zip", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        if (zip is not null)
        {
            var extractDir = Path.Combine(
                Path.GetTempPath(),
                "VoiSee",
                "VB-CABLE",
                Path.GetFileNameWithoutExtension(zip));

            if (Directory.Exists(extractDir))
            {
                Directory.Delete(extractDir, recursive: true);
            }

            Directory.CreateDirectory(extractDir);
            ZipFile.ExtractToDirectory(zip, extractDir);
            return FindVBCableSetupExecutable(extractDir, requireDriverPackage: true);
        }

        // Last fallback: support a manually placed fully extracted VB-CABLE package.
        return FindVBCableSetupExecutable(bundleDir, requireDriverPackage: true);
    }

    private static string? FindVBCableSetupExecutable(string root, bool requireDriverPackage = false)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return null;
        }

        var preferredNames = new[]
        {
            "VBCABLE_Setup_x64.exe",
            "VBCABLE_Setup.exe"
        };

        foreach (var name in preferredNames)
        {
            var path = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)
                .FirstOrDefault(candidate => !requireDriverPackage || HasVBCableDriverPackageNearSetup(candidate));
            if (path is not null)
            {
                return path;
            }
        }

        return Directory.EnumerateFiles(root, "*Setup*x64*.exe", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*Setup*.exe", SearchOption.AllDirectories))
            .FirstOrDefault(candidate => !requireDriverPackage || HasVBCableDriverPackageNearSetup(candidate));
    }

    private static bool HasVBCableDriverPackageNearSetup(string setupPath)
    {
        var setupDir = Path.GetDirectoryName(setupPath);
        if (string.IsNullOrWhiteSpace(setupDir) || !Directory.Exists(setupDir))
        {
            return false;
        }

        // Official VB-CABLE setup expects the INF/CAT/SYS package to be available from
        // the same unzipped folder. Checking recursively is intentionally permissive for
        // future package layouts.
        return Directory.EnumerateFiles(setupDir, "*.inf", SearchOption.AllDirectories).Any()
            && Directory.EnumerateFiles(setupDir, "*.cat", SearchOption.AllDirectories).Any()
            && Directory.EnumerateFiles(setupDir, "*.sys", SearchOption.AllDirectories).Any();
    }

    private System.Threading.CancellationTokenSource? _warmCacheCancellation;
    private async void WarmSoundCacheInBackground(IEnumerable<string>? paths = null)
    {
        var engine = _engine;
        if (engine is null || paths is null || _exitRequested) return;
        _warmCacheCancellation?.Cancel();
        using var cancellation = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_windowLifetime.Token);
        _warmCacheCancellation = cancellation;
        try
        {
            foreach (var path in paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(8))
            {
                if (_exitRequested || !ReferenceEquals(_engine, engine)) break;
                await engine.PreloadSoundAsync(path, cancellation.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_exitRequested) StartupLog.Write("Cache warmup: " + error); }
        finally { if (ReferenceEquals(_warmCacheCancellation, cancellation)) _warmCacheCancellation = null; }
    }

    private void ApplyStoredScalarSettingsToControls()
    {
        _soundFilePath = string.IsNullOrWhiteSpace(_settings.LastSoundFilePath) ? null : _settings.LastSoundFilePath;

        VirtualOutputVolumeSlider.Value = Clamp(_settings.VirtualMicMasterVolume, 0, 1.5);
        SoundVirtualVolumeSlider.Value = Clamp(_settings.SoundBoardVirtualMicVolume, 0, 1.5);
        SoundMonitorVolumeSlider.Value = Clamp(_settings.SoundBoardHeadphonesVolume, 0, 1.5);
        SoundVirtualDelaySlider.Value = Clamp(_settings.SoundBoardVirtualMicDelayMs, 0, 300);
        MediaBridgeVolumeSlider.Value = Clamp(_settings.MediaBridgeVirtualMicVolume, 0, 1.5);
        var storedNoiseMode = ParseNoiseSuppressionMode(_settings.NoiseSuppressionMode);
        if (string.IsNullOrWhiteSpace(_settings.NoiseSuppressionMode) && _settings.NoiseSuppressionEnabled)
        {
            storedNoiseMode = NoiseSuppressionMode.RnNoise;
        }
        SetNoiseSuppressionModeSelection(storedNoiseMode);
        NoiseSuppressionStrengthSlider.Value = Clamp(_settings.NoiseSuppressionStrength, 0, 100);
        UpdateNoiseSuppressionUi();
        UpdateMediaBridgeSavedProfileText();
        UpdateMediaBridgeUiState();
        ResetAllLibraryEffectControls();
        LoadStoredEffectChain();
        _voiceMonitorEnabled = _settings.VoiceMonitorEnabled;
        UpdateAllLabels();
    }

    private static double Clamp(double value, double min, double max)
    {
        if (double.IsNaN(value))
        {
            return min;
        }

        return Math.Min(max, Math.Max(min, value));
    }

    private void OnMainTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSoundInputOverlayBounds();
        if (ReferenceEquals(MainTabView.SelectedItem, MediaBridgeTabViewItem) && _mediaBridgeWindow is not null)
        {
            _ = UpdateMediaBridgePreviewAsync();
        }
    }

    private async void OnMediaBridgeSelectWindowClick(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<CapturableWindowInfo> windows;
        try
        {
            windows = _windowCaptureService.EnumerateCapturableWindows();
        }
        catch (Exception ex)
        {
            AppendLog($"Media Bridge window enumeration error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Media_Bridge_07c2b2d2"), UiText.L("VoiSee_could_not_enumerate_application_windows_8344dc21"));
            return;
        }

        if (windows.Count == 0)
        {
            await ShowMessageDialogAsync(UiText.L("Media_Bridge_07c2b2d2"), UiText.L("No_capturable_application_windows_were_found_O_56d53d76"));
            return;
        }

        var selector = new ComboBox
        {
            ItemsSource = windows,
            DisplayMemberPath = nameof(CapturableWindowInfo.DisplayName),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 560,
            PlaceholderText = UiText.L("Choose_a_window_38598f5f")
        };
        selector.SelectedIndex = 0;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("VoiSee_captures_the_selected_window_s_process__abf27c03"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.74
        });
        panel.Children.Add(selector);

        var dialog = new ContentDialog
        {
            Title = UiText.L("Select_Media_Bridge_window_43160d0d"),
            Content = panel,
            PrimaryButtonText = UiText.L("Select_2a78025d"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary || selector.SelectedItem is not CapturableWindowInfo selected)
        {
            return;
        }

        StopMediaBridgeBroadcast(clearSelectedWindow: true, status: UiText.L("Source_changed_1ff76c54"), writeLog: false);
        _mediaBridgeWindow = selected;
        _settings.MediaBridgeLastProcessName = selected.ProcessName;
        _settings.MediaBridgeLastWindowTitle = selected.WindowTitle;
        var profile = UpsertMediaBridgeProfile(selected);
        _settings.MediaBridgeLastProfileId = profile.Id;
        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        UpdateMediaBridgeSavedProfileText();
        RefreshSceneMediaProfileComboBox();
        UpdateMediaBridgeUiState(UiText.L("Ready_5fa7aac5"));
        AppendLog($"Media Bridge source selected: {selected.DisplayName} (PID {selected.ProcessId}).");
        await UpdateMediaBridgePreviewAsync();
    }

    private async Task<bool> StartMediaBridgeBroadcastAsync(string? ownerSceneId = null, double? volumeOverride = null)
    {
        var selected = _mediaBridgeWindow;
        if (selected is null || !_windowCaptureService.IsAvailable(selected))
        {
            UpdateMediaBridgeUiState(UiText.L("Source_window_is_unavailable_81ef5eb6"));
            return false;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
        {
            await ShowMessageDialogAsync(
                UiText.L("Media_Bridge_is_unavailable_dec8d65b"),
                UiText.L("Application_audio_capture_requires_Windows_10__de217654"));
            return false;
        }

        if (_engine is null && !StartEngine(logAlreadyRunning: false))
        {
            await ShowMessageDialogAsync(
                UiText.L("Audio_engine_is_not_running_a5f4dd81"),
                UiText.L("Start_the_VoiSee_audio_engine_and_make_sure_VB_f07a1a7e"));
            return false;
        }

        var engine = _engine;
        if (engine is null)
        {
            return false;
        }

        _mediaBridgeStarting = true;
        UpdateMediaBridgeUiState(UiText.L("Starting_82b93630"));
        try
        {
            var effectiveVolume = Clamp(volumeOverride ?? MediaBridgeVolumeSlider.Value, 0, 1.5);
            engine.UpdateMediaBridgeVolume((float)effectiveVolume);
            await engine.StartMediaBridgeAsync(selected.ProcessId);
            _mediaBridgeStartedAt = DateTimeOffset.Now;
            _sceneOwnedMediaBridgeSceneId = ownerSceneId;
            UpdateMediaBridgeUiState(UiText.L("Broadcasting_b475c952"));
            AppendLog($"Media Bridge broadcast started: {selected.DisplayName}.");
            return true;
        }
        catch (Exception ex)
        {
            engine.StopMediaBridge();
            _mediaBridgeStartedAt = null;
            UpdateMediaBridgeUiState(UiText.L("Capture_could_not_be_started_e5dc306e"));
            AppendLog($"Media Bridge start error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Media_Bridge_error_9295fca5"), ex.Message);
            return false;
        }
        finally
        {
            _mediaBridgeStarting = false;
            UpdateMediaBridgeUiState();
        }
    }

    private async void OnMediaBridgePauseResumeClick(object sender, RoutedEventArgs e)
    {
        if (_engine?.IsMediaBridgeBroadcasting == true)
        {
            ToggleMediaBridgePauseResume("UI");
            return;
        }

        await StartMediaBridgeBroadcastAsync();
    }

    private void ToggleMediaBridgePauseResume(string source)
    {
        var engine = _engine;
        if (engine?.IsMediaBridgeBroadcasting != true)
        {
            return;
        }

        var paused = engine.ToggleMediaBridgePause();
        UpdateMediaBridgeUiState(paused ? UiText.L("Paused_e159b061") : UiText.L("Broadcasting_b475c952"));
        AppendLog($"Media Bridge {(paused ? "paused" : "resumed")} ({source}).");
    }

    private void OnMediaBridgeStopClick(object sender, RoutedEventArgs e)
    {
        StopMediaBridgeBroadcast(clearSelectedWindow: true, status: "Stopped", writeLog: true);
    }

    private void StopMediaBridgeBroadcast(bool clearSelectedWindow, string status, bool writeLog)
    {
        var previous = _mediaBridgeWindow;
        try
        {
            _engine?.StopMediaBridge();
        }
        catch (Exception ex)
        {
            AppendLog($"Media Bridge stop error: {ex.Message}");
        }

        _mediaBridgeStartedAt = null;
        _sceneOwnedMediaBridgeSceneId = null;
        if (clearSelectedWindow)
        {
            _mediaBridgeWindow = null;
            MediaBridgePreviewImage.Source = null;
            MediaBridgePreviewPlaceholder.Visibility = Visibility.Visible;
        }

        UpdateMediaBridgeLevelMeters(0, 0);
        MediaBridgeLevelTextBlock.Text = "0%";
        MediaBridgeMicLevelTextBlock.Text = "0%";
        MediaBridgeDurationTextBlock.Text = "00:00:00";
        UpdateMediaBridgeUiState(status);
        if (writeLog && previous is not null)
        {
            AppendLog($"Media Bridge stopped: {previous.DisplayName}.");
        }
    }

    private void UpdateMediaBridgeLevelMeters(double sourcePeak, double outputPeak)
    {
        UpdateMediaBridgeLevelMeter(
            sourcePeak,
            MediaBridgeLevelProgressBar,
            MediaBridgeLevelMask,
            MediaBridgeLevelMarker);

        UpdateMediaBridgeLevelMeter(
            outputPeak,
            MediaBridgeMicLevelProgressBar,
            MediaBridgeMicLevelMask,
            MediaBridgeMicLevelMarker);
    }

    private static void UpdateMediaBridgeLevelMeter(
        double peak,
        ProgressBar? progressBar,
        Border? mask,
        Border? marker)
    {
        // User-facing meters use a direct 0-100% scale.
        // 100% corresponds to 0 dBFS, the maximum digital level before clipping.
        var meterValue = Math.Clamp(peak, 0.0, 1.0);
        if (progressBar is not null)
        {
            progressBar.Value = meterValue;
        }

        const double meterHeight = 300.0;
        if (mask is not null)
        {
            mask.Height = meterHeight * (1.0 - meterValue);
        }

        if (marker is not null)
        {
            const double markerHeight = 3.0;
            var bottomOffset = Math.Clamp(
                meterValue * meterHeight - markerHeight / 2.0,
                0.0,
                meterHeight - markerHeight);
            marker.Margin = new Thickness(0, 0, 0, bottomOffset);
        }
    }

    private static string FormatMediaBridgePercent(double peak)
    {
        var percent = Math.Clamp(peak, 0.0, 1.0) * 100.0;
        return percent >= 99.5
            ? UiText.L("100_MAX_a7130dd0")
            : $"{percent:0}%";
    }

    private void OnMediaBridgeVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (MediaBridgeVolumeValueTextBlock is null)
        {
            return;
        }

        MediaBridgeVolumeValueTextBlock.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        _engine?.UpdateMediaBridgeVolume((float)e.NewValue);
        if (!_loadingSettings)
        {
            _settings.MediaBridgeVirtualMicVolume = e.NewValue;
            try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        }
    }

    private void OnMediaBridgeUiTimerTick(object? sender, object e)
    {
        var selected = _mediaBridgeWindow;
        if (selected is not null && !_windowCaptureService.IsAvailable(selected))
        {
            StopMediaBridgeBroadcast(clearSelectedWindow: true, status: UiText.L("Source_window_was_closed_a640ba5e"), writeLog: false);
            AppendLog($"Media Bridge source window was closed: {selected.DisplayName}.");
            return;
        }

        if (!_windowHiddenToTray && Stopwatch.GetElapsedTime(_lastStatusRefresh).TotalMilliseconds >= 500)
        {
            _lastStatusRefresh = Stopwatch.GetTimestamp();
            if (ReferenceEquals(MainTabView.SelectedItem, EqualizerTab))
            { UpdateNoiseSuppressionUi(); UpdateMicrophoneCleanupStatus(); }
            if (_advancedRouteStatusTextBlock is not null) RefreshAdvancedSettingsStatus();
        }
        if (_windowHiddenToTray || !ReferenceEquals(MainTabView.SelectedItem, MediaBridgeTabViewItem)) return;

        var engine = _engine;
        var broadcasting = engine?.IsMediaBridgeBroadcasting == true;
        if (broadcasting && _mediaBridgeStartedAt.HasValue)
        {
            var elapsed = DateTimeOffset.Now - _mediaBridgeStartedAt.Value;
            MediaBridgeDurationTextBlock.Text = elapsed.ToString(@"hh\:mm\:ss");
            var sourcePeak = Math.Clamp(engine!.MediaBridgeSourcePeak, 0.0f, 1.0f);
            var outputPeak = Math.Clamp(engine.MediaBridgeOutputPeak, 0.0f, 1.0f);
            UpdateMediaBridgeLevelMeters(sourcePeak, outputPeak);
            MediaBridgeLevelTextBlock.Text = FormatMediaBridgePercent(sourcePeak);
            MediaBridgeMicLevelTextBlock.Text = FormatMediaBridgePercent(outputPeak);
        }
        else
        {
            UpdateMediaBridgeLevelMeters(0, 0);
            MediaBridgeLevelTextBlock.Text = "0%";
            MediaBridgeMicLevelTextBlock.Text = "0%";
        }

        if (engine is not null && !string.IsNullOrWhiteSpace(engine.MediaBridgeError))
        {
            UpdateMediaBridgeUiState(UiText.L("Capture_stopped_with_an_error_bc86e0e9"));
        }
        else
        {
            UpdateMediaBridgeUiState();
        }

        _mediaBridgePreviewTick++;
        if (_mediaBridgePreviewTick >= 20)
        {
            _mediaBridgePreviewTick = 0;
            if (ReferenceEquals(MainTabView.SelectedItem, MediaBridgeTabViewItem) && selected is not null)
            {
                _ = UpdateMediaBridgePreviewAsync();
            }
        }
    }

    private async Task UpdateMediaBridgePreviewAsync()
    {
        if (_mediaBridgePreviewUpdating)
        {
            return;
        }

        var selected = _mediaBridgeWindow;
        if (selected is null || !_windowCaptureService.IsAvailable(selected))
        {
            return;
        }

        _mediaBridgePreviewUpdating = true;
        try
        {
            var png = await Task.Run(() => _windowCaptureService.CapturePreviewPngAsync(selected));
            if (_exitRequested || png is null || _mediaBridgeWindow?.Handle != selected.Handle)
            {
                return;
            }

            using var randomAccessStream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(randomAccessStream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                writer.DetachStream();
            }

            randomAccessStream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(randomAccessStream);
            if (!_exitRequested && _mediaBridgeWindow?.Handle == selected.Handle)
            {
                MediaBridgePreviewImage.Source = bitmap;
                MediaBridgePreviewPlaceholder.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Media Bridge preview error: {ex.Message}");
        }
        finally
        {
            _mediaBridgePreviewUpdating = false;
        }
    }

    private void UpdateMediaBridgeSavedProfileText()
    {
        if (MediaBridgeSavedProfileTextBlock is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.MediaBridgeLastProcessName) &&
            string.IsNullOrWhiteSpace(_settings.MediaBridgeLastWindowTitle))
        {
            MediaBridgeSavedProfileTextBlock.Text = UiText.L("No_saved_media_profile_2b9931b5");
            return;
        }

        var title = string.IsNullOrWhiteSpace(_settings.MediaBridgeLastWindowTitle)
            ? _settings.MediaBridgeLastProcessName
            : _settings.MediaBridgeLastWindowTitle;
        MediaBridgeSavedProfileTextBlock.Text =
            UiText.L("Saved_profile_0_1_Select_the_window_again_to_r_e9bf80c2", title, _settings.MediaBridgeLastProcessName);
    }

    private void UpdateMediaBridgeUiState(string? explicitStatus = null)
    {
        if (MediaBridgeStopButton is null)
        {
            return;
        }

        var selected = _mediaBridgeWindow;
        var hasSource = selected is not null && _windowCaptureService.IsAvailable(selected);
        var broadcasting = _engine?.IsMediaBridgeBroadcasting == true;
        var paused = broadcasting && _engine?.IsMediaBridgePaused == true;

        var transportVisibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
        MediaBridgeStopButton.Visibility = transportVisibility;
        MediaBridgePauseButton.Visibility = transportVisibility;
        MediaBridgePreviewButton.IsEnabled = !_mediaBridgeStarting;
        MediaBridgePauseButton.IsEnabled = hasSource && !_mediaBridgeStarting;
        MediaBridgePauseButton.Content = broadcasting && !paused ? UiText.L("Pause_858e4ba7") : UiText.L("Play_436e6101");

        if (selected is null)
        {
            MediaBridgeSourceTitleTextBlock.Text = UiText.L("No_window_selected_be668d38");
            MediaBridgeSourceDetailsTextBlock.Text =
                UiText.L("Click_the_preview_panel_to_choose_an_applicati_fe63a28d");
            MediaBridgePreviewImage.Source = null;
            MediaBridgePreviewPlaceholder.Visibility = Visibility.Visible;
        }
        else
        {
            MediaBridgeSourceTitleTextBlock.Text = selected.WindowTitle;
            MediaBridgeSourceDetailsTextBlock.Text =
                UiText.L("0_PID_1_audio_is_sent_only_to_the_virtual_micr_f336a7d4", selected.ProcessName, selected.ProcessId);
            MediaBridgePreviewPlaceholder.Visibility = Visibility.Collapsed;
        }

        RefreshSceneMediaActionButtons();
        MediaBridgeStatusTextBlock.Text = explicitStatus ??
            (_mediaBridgeStarting ? UiText.L("Starting_82b93630") :
             broadcasting ? (paused ? UiText.L("Paused_e159b061") : UiText.L("Broadcasting_b475c952")) :
             hasSource ? UiText.L("Ready_5fa7aac5") : UiText.L("Not_selected_df12aeba"));
    }

    private void OnSettingsTabRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SettingsSystemColumn is null || SettingsThemesColumn is null || SettingsAboutColumn is null ||
            MainSettings is null || SettingsThemesPanel is null || SettingsAboutStack is null || SettingsTabRoot is null)
        {
            return;
        }

        var useThreeColumns = e.NewSize.Width >= 1040;
        SettingsTabRoot.ColumnSpacing = useThreeColumns ? 20 : 0;
        SettingsTabRoot.RowSpacing = useThreeColumns ? 0 : 20;

        if (useThreeColumns)
        {
            SettingsSystemColumn.MinWidth = 360;
            SettingsThemesColumn.MinWidth = 320;
            SettingsAboutColumn.MinWidth = 260;
            SettingsSystemColumn.Width = new GridLength(5, GridUnitType.Star);
            SettingsThemesColumn.Width = new GridLength(4, GridUnitType.Star);
            SettingsAboutColumn.Width = new GridLength(3, GridUnitType.Star);

            Grid.SetColumn(MainSettings, 0);
            Grid.SetRow(MainSettings, 0);
            Grid.SetColumn(SettingsThemesPanel, 1);
            Grid.SetRow(SettingsThemesPanel, 0);
            Grid.SetColumn(SettingsAboutStack, 2);
            Grid.SetRow(SettingsAboutStack, 0);
        }
        else
        {
            SettingsSystemColumn.MinWidth = 0;
            SettingsThemesColumn.MinWidth = 0;
            SettingsAboutColumn.MinWidth = 0;
            SettingsSystemColumn.Width = new GridLength(1, GridUnitType.Star);
            SettingsThemesColumn.Width = new GridLength(0);
            SettingsAboutColumn.Width = new GridLength(0);

            Grid.SetColumn(MainSettings, 0);
            Grid.SetRow(MainSettings, 0);
            Grid.SetColumn(SettingsThemesPanel, 0);
            Grid.SetRow(SettingsThemesPanel, 1);
            Grid.SetColumn(SettingsAboutStack, 0);
            Grid.SetRow(SettingsAboutStack, 2);
        }
    }

    private void InstallSoundBoardWheelHook()
    {
        try
        {
            _lowLevelMouseProc = LowLevelMouseHookProc;
            _mouseHookHandle = SetWindowsHookEx(WhMouseLl, _lowLevelMouseProc, GetModuleHandle(null), 0);
            if (_mouseHookHandle == IntPtr.Zero)
            {
                AppendLog("Mouse wheel hook was not installed; local SoundBoard wheel handling remains active.");
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Mouse wheel hook error: {ex.Message}");
        }
    }

    private void InstallGlobalKeyboardHook()
    {
        try
        {
            _lowLevelKeyboardProc = LowLevelKeyboardHookProc;
            _keyboardHookHandle = SetWindowsHookEx(WhKeyboardLl, _lowLevelKeyboardProc, GetModuleHandle(null), 0);
            if (_keyboardHookHandle == IntPtr.Zero)
            {
                AppendLog("Global hotkey hook was not installed. Hotkeys will work only through UI buttons.");
            }
            else
            {
                AppendLog("Global hotkey hook installed.");
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Global hotkey hook error: {ex.Message}");
        }
    }

    private IntPtr LowLevelKeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            if (_capturingHotkey)
            {
                return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
            }

            if (message == WmKeyDown || message == WmSysKeyDown || message == WmKeyUp || message == WmSysKeyUp)
            {
                try
                {
                    var data = Marshal.PtrToStructure<KeyboardLowLevelHookStruct>(lParam);
                    var isKeyDown = message == WmKeyDown || message == WmSysKeyDown;
                    var isKeyUp = message == WmKeyUp || message == WmSysKeyUp;
                    if (TryHandleGlobalHotkey(data.VkCode, isKeyDown, isKeyUp))
                    {
                        return new IntPtr(1);
                    }
                }
                catch
                {
                    // Never let the hotkey hook break normal keyboard input.
                }
            }
        }

        return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
    }

    private IntPtr LowLevelMouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == WmMouseWheel)
        {
            try
            {
                if (TryHandleMainTabWheel(lParam))
                {
                    return new IntPtr(1);
                }
            }
            catch
            {
                // Never let the diagnostic wheel hook break normal mouse input.
            }
        }

        return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private bool TryHandleMainTabWheel(IntPtr lParam)
    {
        if (MainTabView is null || _windowHandleIsUnavailable())
        {
            return false;
        }

        var foreground = GetForegroundWindow();
        if (foreground != _windowHandle)
        {
            return false;
        }

        var hookData = Marshal.PtrToStructure<MouseLowLevelHookStruct>(lParam);
        var clientPoint = hookData.Point;
        if (!ScreenToClient(_windowHandle, ref clientPoint))
        {
            return false;
        }

        if (RootGrid is null)
        {
            return false;
        }

        var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        var xDip = clientPoint.X / scale;
        var yDip = clientPoint.Y / scale;

        // WH_MOUSE_LL gives screen/client coordinates, while TransformToVisual below works in XAML-root DIPs.
        // With ExtendsContentIntoTitleBar the root is not guaranteed to share the client origin, so normalize once.
        if (RootGrid.XamlRoot?.Content is UIElement xamlContent && !ReferenceEquals(xamlContent, RootGrid))
        {
            try
            {
                var rootOrigin = RootGrid.TransformToVisual(xamlContent)
                    .TransformPoint(new Windows.Foundation.Point(0, 0));
                xDip -= rootOrigin.X;
                yDip -= rootOrigin.Y;
            }
            catch
            {
                // Keep client-DIP coordinates as a safe fallback.
            }
        }

        var delta = unchecked((short)((hookData.MouseData >> 16) & 0xffff));
        if (delta == 0)
        {
            return false;
        }

        // Gate 9.2.7: the modal Sound Editor owns the mouse wheel while it is open.
        // Route the low-level hook directly to its ScrollViewer before any main-tab
        // routing, otherwise the large Gate 6.8 SoundBoard wheel zone steals it.
        if (_soundEditorActive)
        {
            // The editor owns native XAML wheel input; the legacy low-level wheel hook is not installed.
            return false;
        }

        if (_suppressMainTabWheelRouting)
        {
            return TryHandleActiveIconPickerWheel(xDip, yDip, delta);
        }

        return MainTabView.SelectedIndex switch
        {
            0 => IsPointInSoundBoardWheelZone(xDip, yDip) && TryScrollSoundOverlay(delta),
            1 => TryHandleVoiceChangerWheel(xDip, yDip, delta),
            2 => TryHandleScenesWheel(xDip, yDip, delta),
            3 => false,
            4 => false,
            _ => false
        };
    }

    private bool IsPointInSoundBoardWheelZone(double xDip, double yDip)
    {
        if (RootGrid is null || SoundBoardTabRoot is null)
        {
            return false;
        }

        // Gate 6.8: keep the known-good Gate 6.5 / Gate 5.34 SoundBoard wheel calibration.
        // Gate 6.6 changed this to a centered client-pixel zone and broke the SoundBoard scroll area.
        var tabTop = SoundBoardTabRoot.TransformToVisual(RootGrid)
            .TransformPoint(new Windows.Foundation.Point(0, 0))
            .Y;
        var usableHeight = Math.Max(1.0, RootGrid.ActualHeight - tabTop);

        var zoneLeft = 0.0;
        var zoneTop = Math.Max(tabTop, tabTop - usableHeight * SoundWheelZoneExpandUpRatio);
        var zoneRight = RootGrid.ActualWidth * (1.0 + SoundWheelZoneExpandRightRatio);
        var zoneBottom = RootGrid.ActualHeight + usableHeight * SoundWheelZoneExpandBottomRatio;

        return xDip >= zoneLeft && xDip <= zoneRight && yDip >= zoneTop && yDip <= zoneBottom;
    }

    private bool IsPointInVoiceChangerWheelZone(double yDip)
    {
        // Gate 6.11: SoundBoard worked because its wheel zone is allowed to extend
        // below RootGrid.ActualHeight. Voice Changer used to be clipped at
        // RootGrid.ActualHeight, which created a dead lower area in fullscreen.
        return IsPointInExtendedVerticalWheelZone(VoiceChangerStudioRoot, yDip);
    }

    private bool IsPointInExtendedVerticalWheelZone(FrameworkElement? element, double yDip)
    {
        if (RootGrid is null || element is null)
        {
            return false;
        }

        var top = GetElementTopDip(element);
        var usableHeight = Math.Max(1.0, RootGrid.ActualHeight - top);
        var bottom = RootGrid.ActualHeight + usableHeight * SoundWheelZoneExpandBottomRatio;
        return yDip >= top && yDip <= bottom;
    }

    private bool IsPointInElementWheelZone(FrameworkElement? element, double xDip, double yDip, bool extendBottom, double bottomExtensionRatio = 0.0, double leftExtensionRatio = 0.0, double rightExtensionRatio = 0.0, double horizontalShiftRatio = 0.0, double verticalShiftRatio = 0.0)
    {
        if (RootGrid is null || element is null)
        {
            return false;
        }

        try
        {
            var topLeft = element.TransformToVisual(RootGrid)
                .TransformPoint(new Windows.Foundation.Point(0, 0));
            var width = Math.Max(1.0, element.ActualWidth);
            var height = Math.Max(1.0, element.ActualHeight);
            var horizontalShift = width * horizontalShiftRatio;
            var verticalShift = height * verticalShiftRatio;
            var left = topLeft.X + horizontalShift;
            var top = topLeft.Y + verticalShift;
            var right = left + width;
            var bottom = top + height;

            if (leftExtensionRatio > 0.0)
            {
                left -= width * leftExtensionRatio;
            }

            if (rightExtensionRatio > 0.0)
            {
                right += width * rightExtensionRatio;
            }

            if (bottomExtensionRatio > 0.0)
            {
                bottom += height * bottomExtensionRatio;
            }

            if (extendBottom)
            {
                var usableHeight = Math.Max(1.0, RootGrid.ActualHeight - top);
                bottom = Math.Max(bottom, RootGrid.ActualHeight + usableHeight * SoundWheelZoneExpandBottomRatio);
            }

            return xDip >= left && xDip <= right && yDip >= top && yDip <= bottom;
        }
        catch
        {
            return false;
        }
    }

    private bool TryHandleActiveIconPickerWheel(double xDip, double yDip, int wheelDelta)
    {
        var scrollViewer = _activeIconPickerScrollViewer;
        var wheelZone = _activeIconPickerWheelZoneElement;
        if (scrollViewer is null || wheelZone is null)
        {
            return false;
        }

        // Gate 8.1 buildfix 2: modal wheel zones are configurable per popup.
        // Logs keep the left/down expansion from buildfix 1. The icon picker
        // uses right/down expansion so the wheel works in the area where the
        // picker visually opens without stealing the left side unnecessarily.
        return IsPointInElementWheelZone(
                wheelZone,
                xDip,
                yDip,
                extendBottom: false,
                bottomExtensionRatio: ModalWheelZoneExpandBottomRatio,
                leftExtensionRatio: _activeModalWheelZoneLeftExtensionRatio,
                rightExtensionRatio: _activeModalWheelZoneRightExtensionRatio,
                horizontalShiftRatio: _activeModalWheelZoneHorizontalShiftRatio)
            && TryScrollViewer(scrollViewer, wheelDelta, 52.0);
    }

    private bool IsPointInCompactElementWheelZone(FrameworkElement? element, double yDip, double heightMultiplier)
    {
        if (RootGrid is null || element is null)
        {
            return false;
        }

        var top = GetElementTopDip(element);
        var elementHeight = Math.Max(1.0, element.ActualHeight);
        var bottom = top + elementHeight * Math.Max(1.0, heightMultiplier);
        return yDip >= top && yDip <= bottom;
    }

    private double GetElementTopDip(FrameworkElement? element)
    {
        if (RootGrid is null || element is null)
        {
            return 0.0;
        }

        try
        {
            return element.TransformToVisual(RootGrid)
                .TransformPoint(new Windows.Foundation.Point(0, 0))
                .Y;
        }
        catch
        {
            return 0.0;
        }
    }

    private bool TryScrollVoiceChanger(int wheelDelta)
    {
        return false;
    }

    private bool TryHandleVoiceChangerWheel(double xDip, double yDip, int wheelDelta)
    {
        // 12.3.3: Voice Changer uses native ListView / ScrollView ownership only.
        return false;
    }

    private bool TryHandleScenesWheel(double xDip, double yDip, int wheelDelta)
    {
        // 12.3.3: Scenes use their native ListViews only.
        return false;
    }

    private static bool TryScrollViewer(ScrollViewer? scrollViewer, int wheelDelta, double pixelsPerNotch)
    {
        if (scrollViewer is null || wheelDelta == 0)
        {
            return false;
        }

        var notches = Math.Max(1.0, Math.Abs(wheelDelta) / 120.0);
        var step = pixelsPerNotch * notches;
        var target = scrollViewer.VerticalOffset - Math.Sign(wheelDelta) * step;
        target = Math.Max(0, Math.Min(scrollViewer.ScrollableHeight, target));
        scrollViewer.ChangeView(null, target, null, disableAnimation: false);
        return true;
    }

    private async void OnOpenAdvancedSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var engineHeading = new TextBlock
            {
                Text = UiText.L("Engine_Manual_Control_a3515f37"),
                FontSize = 20,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            };

            _advancedEngineStatusTextBlock = new TextBlock
            {
                FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.WrapWholeWords
            };

            _advancedRouteStatusTextBlock = new TextBlock
            {
                Opacity = 0.76,
                TextWrapping = TextWrapping.WrapWholeWords,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12
            };

            var startButton = new Button
            {
                Content = UiText.L("Start_Engine_c442acbc"),
                MinWidth = 132,
                Padding = new Thickness(14, 7, 14, 7)
            };
            startButton.Click += (_, _) =>
            {
                _manualStopRequested = false;
                StartEngine(logAlreadyRunning: true);
                RefreshAdvancedSettingsStatus();
            };

            var stopButton = new Button
            {
                Content = UiText.L("Stop_Engine_bab15227"),
                MinWidth = 132,
                Padding = new Thickness(14, 7, 14, 7)
            };
            stopButton.Click += (_, _) =>
            {
                _manualStopRequested = true;
                StopEngine(log: true);
                RefreshAdvancedSettingsStatus();
            };

            var restartButton = new Button
            {
                Content = UiText.L("Restart_Engine_43a01097"),
                MinWidth = 132,
                Padding = new Thickness(14, 7, 14, 7)
            };
            restartButton.Click += (_, _) =>
            {
                _manualStopRequested = false;
                StopEngine(log: false);
                var started = StartEngine(logAlreadyRunning: false);
                AppendLog(started ? "Engine restarted manually." : "Manual engine restart failed.");
                RefreshAdvancedSettingsStatus();
            };

            var engineButtons = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 8
            };
            engineButtons.Children.Add(startButton);
            engineButtons.Children.Add(stopButton);
            engineButtons.Children.Add(restartButton);

            var refreshDevicesButton = new Button
            {
                Content = UiText.L("Refresh_Devices_f127b1c8"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 7, 14, 7)
            };
            refreshDevicesButton.Click += (_, _) =>
            {
                try
                {
                    RefreshDevices();
                    RefreshAdvancedSettingsStatus();
                }
                catch (Exception ex)
                {
                    AppendLog($"Advanced device refresh error: {ex.Message}");
                }
            };

            var enginePanel = new StackPanel
            {
                Spacing = 12,
                Padding = new Thickness(4, 2, 18, 4)
            };
            enginePanel.Children.Add(engineHeading);
            enginePanel.Children.Add(new TextBlock
            {
                Text = UiText.L("Use_these_controls_only_for_diagnostics_Normal_b6682918"),
                Opacity = 0.7,
                TextWrapping = TextWrapping.WrapWholeWords
            });
            enginePanel.Children.Add(_advancedEngineStatusTextBlock);
            enginePanel.Children.Add(engineButtons);
            enginePanel.Children.Add(refreshDevicesButton);
            enginePanel.Children.Add(new TextBlock
            {
                Text = UiText.L("Current_routes_c059374d"),
                FontSize = 16,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 0)
            });
            enginePanel.Children.Add(_advancedRouteStatusTextBlock);

            var engineScrollViewer = new ScrollViewer
            {
                Content = enginePanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled,
                ZoomMode = ZoomMode.Disabled
            };

            var logHeading = new TextBlock
            {
                Text = UiText.L("Logs_ea2100dc"),
                FontSize = 20,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };

            var clearButton = new Button
            {
                Content = UiText.L("Clear_83b12c22"),
                Padding = new Thickness(12, 6, 12, 6)
            };
            clearButton.Click += (_, _) =>
            {
                _logBuffer.Clear();
                RefreshAdvancedLogViewer(scrollToEnd: false);
            };

            var copyButton = new Button
            {
                Content = UiText.L("Copy_e21f935f"),
                Padding = new Thickness(12, 6, 12, 6)
            };
            copyButton.Click += (_, _) =>
            {
                try
                {
                    var dataPackage = new DataPackage
                    {
                        RequestedOperation = DataPackageOperation.Copy
                    };
                    dataPackage.SetText(GetApplicationLogText());
                    Clipboard.SetContent(dataPackage);
                    Clipboard.Flush();
                }
                catch (Exception ex)
                {
                    AppendLog($"Copy log error: {ex.Message}");
                }
            };

            var exportButton = new Button
            {
                Content = UiText.L("Export_36648955"),
                Padding = new Thickness(12, 6, 12, 6)
            };
            exportButton.Click += async (_, _) => await ExportApplicationLogAsync();

            var logToolbar = new Grid
            {
                ColumnSpacing = 10
            };
            logToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            logToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            logToolbar.Children.Add(logHeading);

            var logButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8
            };
            logButtons.Children.Add(clearButton);
            logButtons.Children.Add(copyButton);
            logButtons.Children.Add(exportButton);
            Grid.SetColumn(logButtons, 1);
            logToolbar.Children.Add(logButtons);

            _advancedLogTextBlock = new TextBlock
            {
                Text = GetApplicationLogText(),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                IsTextSelectionEnabled = true
            };

            _advancedLogScrollViewer = new ScrollViewer
            {
                Content = _advancedLogTextBlock,
                VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                VerticalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled,
                ZoomMode = ZoomMode.Disabled,
                Padding = new Thickness(2, 4, 8, 4)
            };

            var logPanel = new Grid
            {
                RowSpacing = 10,
                Padding = new Thickness(18, 2, 2, 4)
            };
            logPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            logPanel.Children.Add(logToolbar);
            Grid.SetRow(_advancedLogScrollViewer, 1);
            logPanel.Children.Add(_advancedLogScrollViewer);

            var divider = new Border
            {
                Width = 1,
                Opacity = 0.35,
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x66, 0xFF, 0xFF, 0xFF))
            };

            var contentWidth = RootGrid is null || RootGrid.ActualWidth <= 0
                ? 1040
                : Math.Clamp(RootGrid.ActualWidth * 0.88, 720, 1120);
            var contentHeight = RootGrid is null || RootGrid.ActualHeight <= 0
                ? 600
                : Math.Clamp(RootGrid.ActualHeight * 0.76, 460, 680);

            var root = new Grid
            {
                Width = contentWidth,
                Height = contentHeight,
                ColumnSpacing = 0
            };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            root.Children.Add(engineScrollViewer);
            Grid.SetColumn(divider, 1);
            root.Children.Add(divider);
            Grid.SetColumn(logPanel, 2);
            root.Children.Add(logPanel);

            RefreshAdvancedSettingsStatus();

            var dialog = new ContentDialog
            {
                Title = UiText.L("Advanced_Settings_22d4f608"),
                Content = root,
                CloseButtonText = UiText.L("Close_7d9eb7ac"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = ((FrameworkElement)Content).XamlRoot
            };
            dialog.Resources["ContentDialogMaxWidth"] = 1200d;

            _suppressMainTabWheelRouting = true;
            _activeIconPickerScrollViewer = _advancedLogScrollViewer;
            _activeIconPickerWheelZoneElement = root;
            _activeModalWheelZoneLeftExtensionRatio = 0.0;
            _activeModalWheelZoneRightExtensionRatio = 0.0;
            _activeModalWheelZoneHorizontalShiftRatio = 0.0;

            _advancedLogScrollViewer.Loaded += (_, _) => DispatcherQueue.TryEnqueue(() =>
                _advancedLogScrollViewer?.ChangeView(null, _advancedLogScrollViewer.ScrollableHeight, null, disableAnimation: true));

            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                _advancedEngineStatusTextBlock = null;
                _advancedRouteStatusTextBlock = null;
                _advancedLogTextBlock = null;
                _advancedLogScrollViewer = null;
                _activeIconPickerScrollViewer = null;
                _activeIconPickerWheelZoneElement = null;
                _activeModalWheelZoneLeftExtensionRatio = 0.0;
                _activeModalWheelZoneRightExtensionRatio = 0.0;
                _activeModalWheelZoneHorizontalShiftRatio = 0.0;
                _suppressMainTabWheelRouting = false;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Open advanced settings error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Advanced_Settings_22d4f608"), ex.Message);
        }
    }

    private void RefreshAdvancedSettingsStatus()
    {
        if (_advancedEngineStatusTextBlock is not null)
        {
            _advancedEngineStatusTextBlock.Text = _engine is not null
                ? UiText.L("Engine_status_Running_8fe0ad3a")
                : IsVBCableReady()
                    ? UiText.L("Engine_status_Stopped_d929c05a")
                    : UiText.L("Engine_status_VB_CABLE_required_90a75098");
        }

        if (_advancedRouteStatusTextBlock is not null)
        {
            var input = (InputDeviceComboBox?.SelectedItem as AudioDeviceInfo)?.FriendlyName ?? "Not selected";
            var bridge = IsVBCableReady() ? UiText.L("Ready_automatic_2fdabf90") : UiText.L("Not_detected_9f4a1062");
            var monitor = (MonitorOutputComboBox?.SelectedItem as AudioDeviceInfo)?.FriendlyName ?? UiText.L("Disabled_75081b59");
            var routeState = _engine is not null
                ? UiText.L("Active_92340695")
                : IsVBCableReady() && InputDeviceComboBox?.SelectedItem is AudioDeviceInfo
                    ? "Ready"
                    : UiText.L("Incomplete_75f33cdf");

            var timing = _engine?.GetTimingSnapshot();
            var timingText = timing.HasValue
                ? UiText.L("Processing_0_1_F2_ms_block_7840512a", (timing.Value.FastPath ? UiText.L("Fast_6c582b62") : UiText.L("Full_008dacb6")), timing.Value.ProcessingMs) +
                  UiText.L("Mic_media_queue_0_F0_1_F0_ms_a96c6cfa", timing.Value.MicrophoneQueuedMs, timing.Value.MediaQueuedMs) +
                  UiText.L("WASAPI_targets_0_1_ms_mic_drops_2_b08869b9", timing.Value.CaptureTargetMs, timing.Value.RenderTargetMs, timing.Value.DroppedMicrophoneSamples) +
                  UiText.L("Internal_measurements_excludes_driver_receiver_a42a8a6f")
                : string.Empty;
            _advancedRouteStatusTextBlock.Text =
                UiText.L("Input_Device_0_c552e186", input) +
                UiText.L("VB_CABLE_bridge_0_da27b0ca", bridge) +
                UiText.L("Monitor_Device_0_00f9e239", monitor) +
                UiText.L("Route_state_0_02c93134", routeState) +
                UiText.L("Virtual_Mic_0_c52527e2", (_virtualMicMuted ? UiText.L("Muted_2346f214") : UiText.L("Live_b64ac05f"))) + timingText;
        }
    }

    private string GetApplicationLogText()
    {
        return _logBuffer.Length == 0 ? UiText.L("No_log_entries_yet_985ed983") : _logBuffer.ToString();
    }

    private string GetDiagnosticLogText()
    {
        var text = new StringBuilder();
        text.AppendLine(AppVersionInfo.ProductName);
        text.AppendLine($"OS: {RuntimeInformation.OSDescription}");
        text.AppendLine($"Architecture: process={RuntimeInformation.ProcessArchitecture}; OS={RuntimeInformation.OSArchitecture}");
        text.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
        text.AppendLine($"Processors: {Environment.ProcessorCount}; PID: {Environment.ProcessId}");
        var deepFilterTiming = _engine?.GetDeepFilterTimingSnapshot();
        if (deepFilterTiming is { BlockCount: > 0 } timing)
        {
            text.AppendLine(
                $"DeepFilterNet: blocks={timing.BlockCount}; mean={timing.MeanMs:F2} ms; " +
                $"p50={timing.P50Ms:F2} ms; p95={timing.P95Ms:F2} ms; p99={timing.P99Ms:F2} ms; " +
                $"max={timing.MaxMs:F2} ms; deadline>{timing.DeadlineMs:F0} ms={timing.DeadlineMisses}");
        }
        text.AppendLine();
        text.AppendLine("=== APPLICATION LOG ===");
        text.AppendLine(GetApplicationLogText());
        text.AppendLine("=== STARTUP AND UI FAILURES ===");
        text.AppendLine(StartupLog.ReadStartupLog());
        text.AppendLine("=== AUDIO HOST ===");
        text.AppendLine(StartupLog.ReadAudioHostLog());
        return text.ToString();
    }

    private void RefreshAdvancedLogViewer(bool scrollToEnd)
    {
        if (_advancedLogTextBlock is null)
        {
            return;
        }

        _advancedLogTextBlock.Text = GetApplicationLogText();
        if (scrollToEnd && _advancedLogScrollViewer is not null)
        {
            DispatcherQueue.TryEnqueue(() =>
                _advancedLogScrollViewer?.ChangeView(null, _advancedLogScrollViewer.ScrollableHeight, null, disableAnimation: true));
        }
    }

    private async Task ExportApplicationLogAsync()
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"VoiSee-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}"
            };
            picker.FileTypeChoices.Add(UiText.L("Text_file_0eaa5cb3"), new List<string> { ".txt" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await File.WriteAllTextAsync(file.Path, GetDiagnosticLogText(), Encoding.UTF8);
            AppendLog($"Application log exported: {file.Path}");
        }
        catch (Exception ex)
        {
            AppendLog($"Export log error: {ex.Message}");
            await ShowMessageDialogAsync(UiText.L("Export_log_6331ae83"), ex.Message);
        }
    }

    private async void OnOpenLogFullscreenClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var logText = _logBuffer.ToString();
            if (string.IsNullOrWhiteSpace(logText))
            {
                logText = UiText.L("No_log_entries_yet_985ed983");
            }

            var textBlock = new TextBlock
            {
                Text = logText,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                IsTextSelectionEnabled = true
            };

            var scrollViewer = new ScrollViewer
            {
                Content = textBlock,
                Width = Math.Max(900, RootGrid?.ActualWidth * 0.82 ?? 900),
                Height = Math.Max(420, Math.Min(560, RootGrid?.ActualHeight * 0.62 ?? 520)),
                VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                VerticalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled,
                ZoomMode = ZoomMode.Disabled
            };
            scrollViewer.Loaded += (_, _) => DispatcherQueue.TryEnqueue(() => scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true));

            var dialog = new ContentDialog
            {
                Title = UiText.L("Application_log_61d83bc0"),
                Content = scrollViewer,
                CloseButtonText = UiText.L("Close_7d9eb7ac"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = ((FrameworkElement)Content).XamlRoot
            };

            _suppressMainTabWheelRouting = true;
            _activeIconPickerScrollViewer = scrollViewer;
            _activeIconPickerWheelZoneElement = scrollViewer;
            _activeModalWheelZoneLeftExtensionRatio = ModalWheelZoneExpandLeftRatio;
            _activeModalWheelZoneRightExtensionRatio = 0.0;
            _activeModalWheelZoneHorizontalShiftRatio = 0.0;
            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                _activeIconPickerScrollViewer = null;
                _activeIconPickerWheelZoneElement = null;
                _activeModalWheelZoneLeftExtensionRatio = 0.0;
                _activeModalWheelZoneRightExtensionRatio = 0.0;
                _activeModalWheelZoneHorizontalShiftRatio = 0.0;
                _suppressMainTabWheelRouting = false;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Open logs error: {ex.Message}");
        }
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scrollViewer)
            {
                return scrollViewer;
            }

            var nested = FindDescendantScrollViewer(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private bool _windowHandleIsUnavailable() => _windowHandle == IntPtr.Zero;

    private void UpdateSoundInputOverlayBounds()
    {
        // 12.3.3: no separate SoundBoard input overlay exists.
        // The SoundBoard ListView is both the collection viewport and interaction surface.
    }

    private void OnSoundInputOverlayPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(SoundItemsListView).Properties.MouseWheelDelta;
        if (delta != 0 && TryScrollSoundOverlay(delta))
        {
            e.Handled = true;
        }
    }

    private bool TryScrollSoundOverlay(int wheelDelta)
    {
        // Compatibility helper only. Native wheel input is owned by the ListView itself.
        var nativeScroller = SoundItemsListView is null ? null : FindDescendantScrollViewer(SoundItemsListView);
        return TryScrollViewer(nativeScroller, wheelDelta, SoundBoardWheelPixelsPerNotch);
    }

    private bool TryHandleGlobalHotkey(int vkCode, bool isKeyDown, bool isKeyUp)
    {
        if (IsModifierKey(vkCode))
        {
            return false;
        }

        if (isKeyUp)
        {
            return TryHandlePushToTalkRelease(vkCode);
        }

        if (!isKeyDown)
        {
            return false;
        }

        var currentMaybe = HotkeyGesture.FromKeyboardState(vkCode, IsModifierDown);
        if (!currentMaybe.HasValue)
        {
            return false;
        }

        var current = currentMaybe.Value;

        // Gate 9.2.6: while the modal Sound Editor is open, all normal VoiSee
        // hotkeys are disabled. Only the configured Play/Pause and Stop keys
        // are redirected to the editor preview state machine.
        if (_soundEditorActive)
        {
            if ((HotkeyGesture.TryParse(_settings.SoundBoardPlayHotkey, out var editorPlayPause) && editorPlayPause.Equals(current)) ||
                (HotkeyGesture.TryParse(_settings.SoundBoardPauseHotkey, out var editorLegacyPause) && editorLegacyPause.Equals(current)))
            {
                DispatcherQueue.TryEnqueue(() => _soundEditorPlayPauseAction?.Invoke());
                return true;
            }

            if (HotkeyGesture.TryParse(_settings.SoundBoardStopHotkey, out var editorStop) && editorStop.Equals(current))
            {
                DispatcherQueue.TryEnqueue(() => _soundEditorStopAction?.Invoke());
                return true;
            }

            return false;
        }

        // Only plain English letter keys and < > { } are local-only.
        // This keeps common typing keys like H from being stolen in Telegram/Discord/browser text fields.
        // Other single keys and Ctrl/Alt/Shift combinations remain global when explicitly assigned.
        if (IsLocalOnlyPlainHotkey(current))
        {
            if (GetForegroundWindow() != _windowHandle || IsTextInputFocused())
            {
                return false;
            }
        }

        if (TryHandleVirtualMicMuteHotkey(current)) return true;
        if (TryHandleMediaBridgeHotkey(current)) return true;
        if (TryHandleTransportHotkey(current)) return true;
        if (TryHandleSceneHotkey(current)) return true;
        if (TryHandleSoundHotkey(current)) return true;
        if (TryHandleVoicePresetHotkey(current)) return true;

        return false;
    }

    private VoiSeScene? GetActiveScene()
    {
        return string.IsNullOrWhiteSpace(_activeSceneId)
            ? null
            : _scenes.FirstOrDefault(scene => string.Equals(scene.Id, _activeSceneId, StringComparison.OrdinalIgnoreCase));
    }

    private bool TryHandleVirtualMicMuteHotkey(HotkeyGesture current)
    {
        if (!HotkeyGesture.TryParse(_settings.VirtualMicMuteHotkey, out var muteHotkey) || !muteHotkey.Equals(current))
        {
            return false;
        }

        DispatcherQueue.TryEnqueue(() => ToggleVirtualMicMute("Hotkey"));
        return true;
    }

    private bool TryHandleMediaBridgeHotkey(HotkeyGesture current)
    {
        if (!HotkeyGesture.TryParse(_settings.MediaBridgePauseHotkey, out var mediaHotkey) || !mediaHotkey.Equals(current))
        {
            return false;
        }

        if (_engine?.IsMediaBridgeBroadcasting != true)
        {
            return false;
        }

        DispatcherQueue.TryEnqueue(() => ToggleMediaBridgePauseResume("Hotkey"));
        return true;
    }

    private bool TryHandleSceneHotkey(HotkeyGesture current)
    {
        var activeScene = GetActiveScene();
        if (activeScene is null)
        {
            return false;
        }

        foreach (var sceneButton in activeScene.SoundButtons.OrderBy(button => button.IsLooped ? 0 : 1).ThenBy(button => button.SortOrder))
        {
            if (!HotkeyGesture.TryParse(sceneButton.SceneHotkey, out var configured) || !configured.Equals(current))
            {
                continue;
            }

            var sound = PickSound(sceneButton.SoundId);
            if (sound is null)
            {
                continue;
            }

            var displayName = string.IsNullOrWhiteSpace(sceneButton.LocalName) ? sound.DisplayName : sceneButton.LocalName!.Trim();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (sceneButton.IsLooped)
                {
                    PlaySceneSound(activeScene, sceneButton, sound, true, "Scene looped sound");
                }
                else
                {
                    // Scene sound hotkeys intentionally restart the assigned one-shot from the beginning.
                    // Mouse clicks keep the play/pause/resume behavior.
                    PlaySceneSound(activeScene, sceneButton, sound, false, "Scene sound hotkey");
                }

                AppendLog($"Scene hotkey: {activeScene.Name} / {displayName} [{configured}]");
            });
            return true;
        }

        return false;
    }

    private bool TryHandleSoundHotkey(HotkeyGesture current)
    {
        if (IsSceneActive)
        {
            foreach (var sound in _library.Sounds)
            {
                if (HotkeyGesture.TryParse(sound.Hotkey, out var blocked) && blocked.Equals(current))
                {
                    DispatcherQueue.TryEnqueue(() => AppendLog("SoundBoard hotkey blocked while a scene is active."));
                    return true;
                }
            }

            return false;
        }

        foreach (var sound in _library.Sounds)
        {
            if (HotkeyGesture.TryParse(sound.Hotkey, out var configured) && configured.Equals(current))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    SelectSound(sound);
                    PlaySelectedSound();
                    AppendLog($"Sound hotkey: {sound.DisplayName} [{configured}]");
                });
                return true;
            }
        }

        return false;
    }

    private bool TryHandleVoicePresetHotkey(HotkeyGesture current)
    {
        foreach (var preset in _voicePresets)
        {
            if (HotkeyGesture.TryParse(preset.PresetHotkey, out var presetHotkey) && presetHotkey.Equals(current))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ApplyVoicePreset(preset);
                    AppendLog($"Voice preset hotkey: {preset.Name} [{presetHotkey}]");
                });
                return true;
            }

            if (HotkeyGesture.TryParse(preset.PushToTalkHotkey, out var pushHotkey) && pushHotkey.Equals(current))
            {
                if (_activePushToTalkGesture is not null)
                {
                    return true;
                }

                _activePushToTalkGesture = pushHotkey;
                DispatcherQueue.TryEnqueue(() =>
                {
                    _pushToTalkPreviousVoicePreset = CaptureCurrentVoicePreset("Before push to talk");
                    ApplyVoicePreset(preset);
                    AppendLog($"Push-to-talk voice preset on: {preset.Name} [{pushHotkey}]");
                });
                return true;
            }
        }

        return false;
    }

    private bool TryHandlePushToTalkRelease(int vkCode)
    {
        if (!_activePushToTalkGesture.HasValue || _activePushToTalkGesture.Value.KeyCode != vkCode)
        {
            return false;
        }

        var gesture = _activePushToTalkGesture.Value;
        _activePushToTalkGesture = null;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_pushToTalkPreviousVoicePreset is not null)
            {
                ApplyVoicePreset(_pushToTalkPreviousVoicePreset);
                _pushToTalkPreviousVoicePreset = null;
                AppendLog($"Push-to-talk voice preset off: [{gesture}]");
            }
        });
        return true;
    }

    private bool TryHandleTransportHotkey(HotkeyGesture current)
    {
        var activeScene = GetActiveScene();
        var sceneActive = activeScene is not null;

        if (sceneActive && HotkeyGesture.TryParse(_settings.DisableSceneHotkey, out var disableScene) && disableScene.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() => DisableActiveScene($"Hotkey: scene disabled [{disableScene}]."));
            return true;
        }

        if (HotkeyGesture.TryParse(_settings.SoundBoardPlayHotkey, out var playPause) && playPause.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (activeScene is not null)
                {
                    ToggleSceneOneShotSoundsPause(activeScene);
                }
                else
                {
                    TransportPlayPause();
                }
            });
            return true;
        }

        // Legacy fallback: old settings files may still contain a separate Pause hotkey.
        if (HotkeyGesture.TryParse(_settings.SoundBoardPauseHotkey, out var legacyPause) && legacyPause.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (activeScene is not null)
                {
                    ToggleSceneOneShotSoundsPause(activeScene);
                }
                else
                {
                    TransportPlayPause();
                }
            });
            return true;
        }

        if (HotkeyGesture.TryParse(_settings.SoundBoardStopHotkey, out var stop) && stop.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (activeScene is not null)
                {
                    StopSceneOneShotSounds(activeScene, "Transport hotkey: scene one-shot sounds stopped.");
                }
                else
                {
                    TransportStop();
                }
            });
            return true;
        }

        if (HotkeyGesture.TryParse(_settings.SoundBoardNextHotkey, out var next) && next.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (sceneActive)
                {
                    AppendLog("Next hotkey blocked while a scene is active.");
                }
                else
                {
                    SelectRelativeSound(1, play: true);
                }
            });
            return true;
        }

        if (HotkeyGesture.TryParse(_settings.SoundBoardPreviousHotkey, out var previous) && previous.Equals(current))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (sceneActive)
                {
                    AppendLog("Previous hotkey blocked while a scene is active.");
                }
                else
                {
                    SelectRelativeSound(-1, play: true);
                }
            });
            return true;
        }

        return false;
    }

    private void TransportPlayPause()
    {
        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        if (status.IsActive)
        {
            _engine?.ToggleSoundPause();
            UpdateTimeline();
            AppendLog(status.IsPaused ? "Transport hotkey: resume." : "Transport hotkey: pause.");
            return;
        }

        PlaySelectedSound();
        AppendLog("Transport hotkey: play.");
    }

    private void TransportPlay()
    {
        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        if (status.IsActive && status.IsPaused)
        {
            _engine?.ToggleSoundPause();
            UpdateTimeline();
            AppendLog("Transport hotkey: play/resume.");
            return;
        }

        if (!status.IsActive)
        {
            PlaySelectedSound();
            AppendLog("Transport hotkey: play.");
        }
    }

    private void TransportPause()
    {
        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        if (status.IsActive && !status.IsPaused)
        {
            _engine?.ToggleSoundPause();
            UpdateTimeline();
            AppendLog("Transport hotkey: pause.");
        }
    }

    private void TransportStop()
    {
        _engine?.StopSound();
        _currentSoundDisplayName = null;
        UpdateTimeline();
        AppendLog("Transport hotkey: stop.");
    }

    private static bool IsModifierKey(int vkCode) => vkCode is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    private static bool IsModifierDown(int vkCode) => (GetAsyncKeyState(vkCode) & unchecked((short)0x8000)) != 0;

    private bool IsTextInputFocused()
    {
        try
        {
            if (Content is not FrameworkElement root)
            {
                return false;
            }

            var focused = FocusManager.GetFocusedElement(root.XamlRoot);
            return focused is TextBox or PasswordBox;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsLocalOnlyPlainHotkey(HotkeyGesture gesture)
    {
        return !gesture.HasModifier && IsLocalOnlyPlainKeyCode(gesture.KeyCode);
    }

    private static bool IsLocalOnlyPlainKeyCode(int keyCode)
    {
        return keyCode is >= 0x41 and <= 0x5A // A-Z
            or 0xBC // < / comma key
            or 0xBE // > / period key
            or 0xDB // { / [ key
            or 0xDD; // } / ] key
    }

    private async void OnConfigureTransportHotkeysClick(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("Click_a_hotkey_button_then_press_a_key_or_Ctrl_326f8cfb"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.78
        });

        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Play_Pause_6f97fb8c"), _settings.SoundBoardPlayHotkey, out var playPauseButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Stop_cae7d57b"), _settings.SoundBoardStopHotkey, out var stopButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Next_1ff57a29"), _settings.SoundBoardNextHotkey, out var nextButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Previous_a57b08a4"), _settings.SoundBoardPreviousHotkey, out var previousButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Disable_scene_521eed8b"), _settings.DisableSceneHotkey, out var disableSceneButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Virtual_Mic_Mute_9085b2a9"), _settings.VirtualMicMuteHotkey, out var virtualMicMuteButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Pause_Resume_Media_Bridge_fa8acf59"), _settings.MediaBridgePauseHotkey, out var mediaBridgePauseButton));

        var dialog = new ContentDialog
        {
            Title = UiText.L("Hotkeys_c15f1530"),
            Content = panel,
            PrimaryButtonText = UiText.L("Save_1509f561"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        _capturingHotkey = true;
        try
        {
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return;
            }
        }
        finally
        {
            _capturingHotkey = false;
        }

        _settings.SoundBoardPlayHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(playPauseButton));
        _settings.SoundBoardPauseHotkey = null;
        _settings.SoundBoardStopHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(stopButton));
        _settings.SoundBoardNextHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(nextButton));
        _settings.SoundBoardPreviousHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(previousButton));
        _settings.DisableSceneHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(disableSceneButton));
        _settings.VirtualMicMuteHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(virtualMicMuteButton));
        _settings.MediaBridgePauseHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(mediaBridgePauseButton));
        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        UpdateTransportHotkeySummary();
        AppendLog("Hotkeys updated.");
    }

    private FrameworkElement CreateHotkeyCaptureRow(string header, string? initialValue, out Button captureButton)
    {
        var grid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 4
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock
        {
            Text = header,
            FontSize = 12,
            Opacity = 0.72
        };
        Grid.SetColumn(label, 0);
        Grid.SetRow(label, 0);
        grid.Children.Add(label);

        captureButton = CreateHotkeyCaptureButton(initialValue);
        var capturedButton = captureButton;
        Grid.SetColumn(capturedButton, 0);
        Grid.SetRow(capturedButton, 1);
        grid.Children.Add(capturedButton);

        var clearButton = new Button
        {
            Content = "✕",
            MinWidth = 42,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        clearButton.Click += (_, _) =>
        {
            capturedButton.Tag = null;
            SetHotkeyButtonText(capturedButton, null);
        };
        Grid.SetColumn(clearButton, 1);
        Grid.SetRow(clearButton, 1);
        grid.Children.Add(clearButton);

        return grid;
    }

    private Button CreateHotkeyCaptureButton(string? initialValue)
    {
        var button = new Button
        {
            Content = string.Empty,
            MinWidth = 380,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 8, 12, 8)
        };

        SetHotkeyButtonText(button, initialValue);
        button.Click += OnHotkeyCaptureButtonClick;
        button.KeyDown += OnHotkeyCaptureButtonKeyDown;
        button.LostFocus += OnHotkeyCaptureButtonLostFocus;
        return button;
    }

    private sealed class HotkeyCaptureState
    {
        public HotkeyCaptureState(string? previousText)
        {
            PreviousText = previousText;
        }

        public string? PreviousText { get; }
    }

    private static void SetHotkeyButtonText(Button button, string? hotkey)
    {
        button.Content = string.IsNullOrWhiteSpace(hotkey) ? "—" : hotkey.Trim();
    }

    private static string? GetHotkeyButtonValue(Button button)
    {
        if (button.Tag is HotkeyCaptureState capture) return capture.PreviousText;
        var text = button.Content?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text == "—")
        {
            return null;
        }

        return text;
    }

    private void OnHotkeyCaptureButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        var previous = GetHotkeyButtonValue(button);
        button.Tag = new HotkeyCaptureState(previous);
        button.Content = UiText.L("Press_key_Esc_cancels_f3ed7483");
        button.Focus(FocusState.Programmatic);
    }

    private void OnHotkeyCaptureButtonLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HotkeyCaptureState state } button)
        {
            SetHotkeyButtonText(button, state.PreviousText);
            button.Tag = null;
        }
    }

    private void OnHotkeyCaptureButtonKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not HotkeyCaptureState state)
        {
            return;
        }

        var vkCode = (int)e.Key;
        if (vkCode == 0x1B) // Esc cancels capture.
        {
            SetHotkeyButtonText(button, state.PreviousText);
            button.Tag = null;
            e.Handled = true;
            return;
        }

        if (IsModifierKey(vkCode))
        {
            e.Handled = true;
            return;
        }

        var gestureMaybe = HotkeyGesture.FromKeyboardState(vkCode, IsModifierDown);
        if (gestureMaybe.HasValue)
        {
            SetHotkeyButtonText(button, gestureMaybe.Value.ToString());
            button.Tag = null;
            e.Handled = true;
        }
    }

    private async Task<string?> CaptureHotkeyDialogAsync(string title, string description, string? initialValue)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.78
        });

        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Hotkey_6a6485af"), initialValue, out var hotkeyButton));

        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = UiText.L("Save_1509f561"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        _capturingHotkey = true;
        try
        {
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return null;
            }

            return GetHotkeyButtonValue(hotkeyButton) ?? string.Empty;
        }
        finally
        {
            _capturingHotkey = false;
        }
    }

    private static string? NormalizeOptionalHotkey(string? text)
    {
        return HotkeyGesture.TryParse(text, out var gesture) ? gesture.ToString() : null;
    }

    private void UpdateTransportHotkeySummary()
    {
        if (TransportHotkeysSummaryTextBlock is null)
        {
            return;
        }

        var parts = new[]
        {
            UiText.L("Play_Pause_0_aefe460d", (_settings.SoundBoardPlayHotkey ?? "—")),
            UiText.L("Stop_0_5218d5d7", (_settings.SoundBoardStopHotkey ?? "—")),
            UiText.L("Next_0_88faee86", (_settings.SoundBoardNextHotkey ?? "—")),
            UiText.L("Prev_0_2cc83f7d", (_settings.SoundBoardPreviousHotkey ?? "—")),
            UiText.L("Disable_scene_0_06ba53a8", (_settings.DisableSceneHotkey ?? "—")),
            UiText.L("Virtual_Mic_Mute_0_cf8d24da", (_settings.VirtualMicMuteHotkey ?? "—")),
            UiText.L("Media_Bridge_Pause_Resume_0_88eab41f", (_settings.MediaBridgePauseHotkey ?? "—"))
        };
        TransportHotkeysSummaryTextBlock.Text = UiText.L("Hotkeys_4c307138") + string.Join("    ", parts);
    }

    private readonly record struct HotkeyGesture(bool Ctrl, bool Alt, bool Shift, int KeyCode)
    {
        public bool HasModifier => Ctrl || Alt || Shift;

        public static HotkeyGesture? FromKeyboardState(int vkCode, Func<int, bool> isDown)
        {
            if (!TryGetKeyName(vkCode, out _))
            {
                return null;
            }

            return new HotkeyGesture(
                isDown(0x11) || isDown(0xA2) || isDown(0xA3),
                isDown(0x12) || isDown(0xA4) || isDown(0xA5),
                isDown(0x10) || isDown(0xA0) || isDown(0xA1),
                vkCode);
        }

        public static bool TryParse(string? text, out HotkeyGesture gesture)
        {
            gesture = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var ctrl = false;
            var alt = false;
            var shift = false;
            int? keyCode = null;

            foreach (var rawPart in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var part = rawPart.Trim();
                if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                {
                    ctrl = true;
                    continue;
                }

                if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                {
                    alt = true;
                    continue;
                }

                if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                {
                    shift = true;
                    continue;
                }

                if (TryParseKeyCode(part, out var parsedKeyCode))
                {
                    keyCode = parsedKeyCode;
                }
            }

            if (keyCode is null)
            {
                return false;
            }

            gesture = new HotkeyGesture(ctrl, alt, shift, keyCode.Value);
            return true;
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (Ctrl) parts.Add("Ctrl");
            if (Alt) parts.Add("Alt");
            if (Shift) parts.Add("Shift");
            parts.Add(TryGetKeyName(KeyCode, out var keyName) ? keyName : KeyCode.ToString());
            return string.Join("+", parts);
        }

        private static bool TryParseKeyCode(string token, out int keyCode)
        {
            keyCode = 0;
            var upper = token.Trim().ToUpperInvariant();
            if (upper.Length == 1)
            {
                var ch = upper[0];
                if (ch is >= 'A' and <= 'Z' || ch is >= '0' and <= '9')
                {
                    keyCode = ch;
                    return true;
                }

                keyCode = ch switch
                {
                    '<' => 0xBC,
                    '>' => 0xBE,
                    '{' => 0xDB,
                    '}' => 0xDD,
                    _ => 0
                };
                if (keyCode != 0)
                {
                    return true;
                }
            }

            if ((upper.StartsWith("NUMPAD") && int.TryParse(upper[6..], out var numpadLong) && numpadLong is >= 0 and <= 9)
                || (upper.StartsWith("NUM") && int.TryParse(upper[3..], out numpadLong) && numpadLong is >= 0 and <= 9))
            {
                keyCode = 0x60 + numpadLong;
                return true;
            }

            if (upper.StartsWith("F") && int.TryParse(upper[1..], out var fn) && fn is >= 1 and <= 24)
            {
                keyCode = 0x70 + fn - 1;
                return true;
            }

            keyCode = upper switch
            {
                "NUMPADMULTIPLY" or "NUMMULTIPLY" or "NUM*" => 0x6A,
                "NUMPADADD" or "NUMADD" or "NUM+" => 0x6B,
                "NUMPADSUBTRACT" or "NUMSUBTRACT" or "NUM-" => 0x6D,
                "NUMPADDECIMAL" or "NUMDECIMAL" or "NUM." => 0x6E,
                "NUMPADDIVIDE" or "NUMDIVIDE" or "NUM/" => 0x6F,
                "SPACE" => 0x20,
                "ENTER" or "RETURN" => 0x0D,
                "ESC" or "ESCAPE" => 0x1B,
                "TAB" => 0x09,
                "LEFT" => 0x25,
                "UP" => 0x26,
                "RIGHT" => 0x27,
                "DOWN" => 0x28,
                "HOME" => 0x24,
                "END" => 0x23,
                "PAGEUP" or "PGUP" => 0x21,
                "PAGEDOWN" or "PGDN" => 0x22,
                "INSERT" or "INS" => 0x2D,
                "DELETE" or "DEL" => 0x2E,
                "BACKSPACE" => 0x08,
                _ => 0
            };
            return keyCode != 0;
        }

        private static bool TryGetKeyName(int keyCode, out string keyName)
        {
            keyName = string.Empty;
            if (keyCode is >= 0x41 and <= 0x5A || keyCode is >= 0x30 and <= 0x39)
            {
                keyName = ((char)keyCode).ToString();
                return true;
            }

            keyName = keyCode switch
            {
                0xBC => "<",
                0xBE => ">",
                0xDB => "{",
                0xDD => "}",
                _ => string.Empty
            };
            if (keyName.Length > 0)
            {
                return true;
            }

            if (keyCode is >= 0x60 and <= 0x69)
            {
                keyName = "Num" + (keyCode - 0x60);
                return true;
            }

            keyName = keyCode switch
            {
                0x6A => "Num*",
                0x6B => "Num+",
                0x6D => "Num-",
                0x6E => "Num.",
                0x6F => "Num/",
                _ => string.Empty
            };
            if (keyName.Length > 0)
            {
                return true;
            }

            if (keyCode is >= 0x70 and <= 0x87)
            {
                keyName = "F" + (keyCode - 0x70 + 1);
                return true;
            }

            keyName = keyCode switch
            {
                0x20 => "Space",
                0x0D => "Enter",
                0x1B => "Esc",
                0x09 => "Tab",
                0x25 => "Left",
                0x26 => "Up",
                0x27 => "Right",
                0x28 => "Down",
                0x24 => "Home",
                0x23 => "End",
                0x21 => "PageUp",
                0x22 => "PageDown",
                0x2D => "Insert",
                0x2E => "Delete",
                0x08 => "Backspace",
                _ => string.Empty
            };
            return keyName.Length > 0;
        }
    }

    private void OnSoundInputOverlayPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(SoundItemsListView);
        var sound = TryGetSoundAtOverlayPoint(point.Position);
        if (sound is null)
        {
            return;
        }

        if (point.Properties.IsRightButtonPressed)
        {
            SelectSound(sound);
            var flyout = CreateSoundContextFlyout();
            var options = new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
            {
                Position = point.Position
            };
            flyout.ShowAt(SoundItemsListView, options);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        SelectSound(sound);
        var now = DateTime.UtcNow;
        var isDoubleClick = string.Equals(_lastSoundRowClickSoundId, sound.Id, StringComparison.Ordinal)
            && (now - _lastSoundRowClickUtc).TotalMilliseconds <= 520;

        _lastSoundRowClickSoundId = sound.Id;
        _lastSoundRowClickUtc = now;
        if (isDoubleClick)
        {
            PlaySelectedSound();
            _lastSoundRowClickSoundId = null;
            _lastSoundRowClickUtc = DateTime.MinValue;
        }

        e.Handled = true;
    }

    private SoundBoardSound? TryGetSoundAtOverlayPoint(Windows.Foundation.Point overlayPoint)
    {
        if (SoundItemsListView is null)
        {
            return null;
        }

        foreach (var child in SoundItemsListView.Items.OfType<FrameworkElement>())
        {
            if (child.Tag is not SoundBoardSound sound || child.ActualWidth <= 0 || child.ActualHeight <= 0)
            {
                continue;
            }

            try
            {
                var childPoint = child.TransformToVisual(SoundItemsListView).TransformPoint(new Windows.Foundation.Point(0, 0));
                if (overlayPoint.X >= childPoint.X
                    && overlayPoint.X <= childPoint.X + child.ActualWidth
                    && overlayPoint.Y >= childPoint.Y
                    && overlayPoint.Y <= childPoint.Y + child.ActualHeight)
                {
                    return sound;
                }
            }
            catch
            {
                // Ignore transient layout states while rows are being rebuilt.
            }
        }

        return null;
    }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseLowLevelHookStruct
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardLowLevelHookStruct
    {
        public int VkCode;
        public int ScanCode;
        public int Flags;
        public int Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private void UpdateBottomPanelVisibility()
    {
        // Gate 5.6: no shared bottom panel. Kept as a no-op for older call sites.
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "TrayIcon.ico");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            }

            _trayIconService = new TrayIconService(
                _windowHandle, iconPath,
                () => DispatcherQueue.TryEnqueue(RestoreAndActivate),
                () => DispatcherQueue.TryEnqueue(RequestExit));
            _trayIconService.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Tray icon initialization error: " + ex);
            AppendLog($"Tray icon unavailable: {ex.Message}");
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested)
        {
            return;
        }

        if (_trayIconService?.IsAvailable != true)
        {
            _exitRequested = true;
            return;
        }

        args.Cancel = true;
        if (!HideToTray())
        {
            _exitRequested = true;
            args.Cancel = false;
        }
    }

    private bool HideToTray(bool log = true)
    {
        if (_exitRequested || _trayIconService?.IsAvailable != true)
        {
            return false;
        }

        if (_windowHiddenToTray)
        {
            return true;
        }

        try
        {
            SaveCurrentSettings();
            AppWindow.Hide();
            _windowHiddenToTray = true;
            if (log)
            {
                AppendLog("VoiSee hidden to the notification area. Audio and global hotkeys remain active.");
            }

            return true;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Window hide-to-tray error: " + ex);
            AppendLog($"Could not hide VoiSee to the notification area: {ex.Message}");
            return false;
        }
    }

    public bool StartHiddenInTray()
    {
        if (_trayIconService?.IsAvailable != true)
        {
            return false;
        }

        if (!_loadedOnce)
        {
            _loadedOnce = true;
            RestoreSettingsAfterWindowActivation();
        }

        return HideToTray(log: false);
    }

    public void RestoreAndActivate()
    {
        if (_exitRequested)
        {
            return;
        }

        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            AppWindow.Show();
            Activate();
            SetForegroundWindow(_windowHandle);
            _windowHiddenToTray = false;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Window restore error: " + ex);
        }
    }

    private void RequestExit()
    {
        if (_exitRequested)
        {
            return;
        }

        _exitRequested = true;
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _exitRequested = true;
        _windowLifetime.Cancel();
        DisposeDeviceLifecycle();
        _equalizerApplyTimer.Stop();
        _equalizerSaveTimer.Stop();
        _manualStopRequested = true;
        SaveCurrentSettings();
        FlushPendingSettings();
        StopEngine(log: false);
        _routeRestartTimer.Stop();
        _voiceSettingsApplyTimer.Stop();
        _timelineTimer.Stop();
        _mediaBridgeUiTimer.Stop();
        _discordCableSessionIsolationTimer.Stop();
        _themeReloadTimer.Stop();
        _themeFileWatcher?.Dispose();
        _themeFileWatcher = null;
        _trayIconService?.Dispose();
        _trayIconService = null;
        AppWindow.Closing -= OnAppWindowClosing;
        if (_mouseHookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }
        if (_keyboardHookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHookHandle);
            _keyboardHookHandle = IntPtr.Zero;
        }
        _audioSession.Dispose();
        _devices.Dispose();
        _discordCableSessionIsolationService.Dispose();
    }

    private void LoadSoundBoardLibraryIntoUi()
    {
        _loadingLibrary = true;
        try
        {
            _library = _libraryStore.Load();
            RefreshCategoryControls();

            var selectedCategory = PickCategory(_settings.LastSoundCategoryId)
                ?? PickCategory(_selectedSound?.CategoryId)
                ?? _library.Categories.OrderBy(c => c.SortOrder).FirstOrDefault();

            if (selectedCategory is not null)
            {
                CategoryComboBox.SelectedItem = selectedCategory;
            }

            RefreshSoundList();

            _selectedSound = PickSound(_settings.LastSoundId)
                ?? _library.Sounds.FirstOrDefault(snd => string.Equals(snd.FilePath, _settings.LastSoundFilePath, StringComparison.OrdinalIgnoreCase))
                ?? FilterSoundsForSelectedCategory().FirstOrDefault();

            if (_selectedSound is not null)
            {
                _soundFilePath = _selectedSound.FilePath;
                RefreshSoundList();
            }

            UpdateBottomStats();
            RebuildSceneSoundButtons();
            AppendLog($"SoundBoard library loaded: {_library.Categories.Count} categories, {_library.Sounds.Count} sounds.");
            AppendLog($"SoundBoard data: {_libraryStore.LibraryPath}");
            // On-demand playback: never decode the whole library on engine start.
        }
        catch (Exception ex)
        {
            StartupLog.Write("SoundBoard library UI load error: " + ex);
            AppendLog($"SoundBoard library load error: {ex.Message}");
        }
        finally
        {
            _loadingLibrary = false;
        }
    }

    private void RefreshCategoryControls()
    {
        var categories = _library.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToList();
        CategoryComboBox.ItemsSource = categories;
    }

    private void RefreshSoundList()
    {
        _visibleSounds = FilterSoundsForSelectedCategory().ToList();
        if (_selectedSound is not null && _visibleSounds.All(s => s.Id != _selectedSound.Id))
        {
            _selectedSound = null;
            _soundFilePath = null;
        }

        RebuildSoundRows();
        UpdateBottomStats();
    }

    private void RebuildSoundRows()
    {
        if (SoundItemsListView is null)
        {
            return;
        }

        SoundItemsListView.Items.Clear();

        foreach (var sound in _visibleSounds)
        {
            SoundItemsListView.Items.Add(CreateSoundRow(sound));
        }

        UpdateSoundInputOverlayBounds();
    }

    private FrameworkElement CreateSoundRow(SoundBoardSound sound)
    {
        var isSelected = _selectedSound?.Id == sound.Id;
        var row = new Border
        {
            Tag = sound,
            MinHeight = 38,
            Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(isSelected
                ? Microsoft.UI.ColorHelper.FromArgb(0x28, 0xFF, 0xFF, 0xFF)
                : Microsoft.UI.ColorHelper.FromArgb(0x01, 0x00, 0x00, 0x00)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsTapEnabled = true,
            IsDoubleTapEnabled = true,
            IsRightTapEnabled = true
        };

        var text = new TextBlock
        {
            Text = sound.ListText,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        row.Child = text;
        row.PointerPressed += OnSoundRowPointerPressed;
        row.Tapped += OnSoundRowTapped;
        row.DoubleTapped += OnSoundRowDoubleTapped;
        row.RightTapped += OnSoundRowRightTapped;
        return row;
    }

    private MenuFlyout CreateSoundContextFlyout()
    {
        var flyout = new MenuFlyout();
        var play = new MenuFlyoutItem { Text = UiText.L("Play_436e6101") };
        play.Click += OnSoundContextPlayClick;
        var hotkey = new MenuFlyoutItem { Text = UiText.L("Assign_Hotkey_ab1f1cbb") };
        hotkey.Click += OnSoundContextAssignHotkeyClick;
        var rename = new MenuFlyoutItem { Text = UiText.L("Rename_3064d79a") };
        rename.Click += OnSoundContextRenameClick;
        var edit = new MenuFlyoutItem { Text = UiText.L("Edit_Sound_a2ada35c") };
        edit.Click += OnSoundContextEditClick;
        var replace = new MenuFlyoutItem { Text = UiText.L("Choose_Another_File_28da390c") };
        replace.Click += OnSoundContextReplaceFileClick;
        var showInExplorer = new MenuFlyoutItem { Text = UiText.L("Show_in_File_Explorer_b390c3cc") };
        showInExplorer.Click += OnSoundContextShowInExplorerClick;
        var transferCategory = new MenuFlyoutSubItem
        {
            Text = UiText.L("Transfer_to_Category_8c0b102a"),
            IsEnabled = _library.Categories.Count > 1
        };
        var moveToCategory = new MenuFlyoutItem { Text = UiText.L("Move_751aff26") };
        moveToCategory.Click += OnSoundContextMoveToCategoryClick;
        var copyToCategory = new MenuFlyoutItem { Text = UiText.L("Copy_dbb2be21") };
        copyToCategory.Click += OnSoundContextCopyToCategoryClick;
        transferCategory.Items.Add(moveToCategory);
        transferCategory.Items.Add(copyToCategory);
        var delete = new MenuFlyoutItem { Text = UiText.L("Delete_From_Category_18f63ca5") };
        delete.Click += OnSoundContextDeleteClick;

        flyout.Items.Add(play);
        flyout.Items.Add(hotkey);
        flyout.Items.Add(rename);
        flyout.Items.Add(edit);
        flyout.Items.Add(replace);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(showInExplorer);
        flyout.Items.Add(transferCategory);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(delete);
        return flyout;
    }

    private void SelectSound(SoundBoardSound? sound, bool save = true)
    {
        _selectedSound = sound;
        _soundFilePath = sound?.FilePath;
        if (sound is not null)
        {
            _settings.LastSoundId = sound.Id;
            _settings.LastSoundFilePath = sound.FilePath;
        }
        else
        {
            _settings.LastSoundId = null;
            _settings.LastSoundFilePath = null;
        }

        // 12.4.0 buildfix 1: selecting a track must not rebuild ListView.Items.
        // Rebuilding here resets the native ListView viewport and, on RightTapped,
        // removes the row that is about to be used as the MenuFlyout anchor.
        UpdateSoundRowSelectionVisuals();
        UpdateBottomStats();
        if (save)
        {
            SaveCurrentSettings();
        }
    }

    private void UpdateSoundRowSelectionVisuals()
    {
        if (SoundItemsListView is null)
        {
            return;
        }

        foreach (var row in SoundItemsListView.Items.OfType<Border>())
        {
            if (row.Tag is not SoundBoardSound rowSound)
            {
                continue;
            }

            var isSelected = _selectedSound?.Id == rowSound.Id;
            row.Background = new SolidColorBrush(isSelected
                ? Microsoft.UI.ColorHelper.FromArgb(0x28, 0xFF, 0xFF, 0xFF)
                : Microsoft.UI.ColorHelper.FromArgb(0x01, 0x00, 0x00, 0x00));
        }
    }

    private IEnumerable<SoundBoardSound> FilterSoundsForSelectedCategory()
    {
        var category = CategoryComboBox.SelectedItem as SoundBoardCategory;
        var query = _library.Sounds.AsEnumerable();
        if (category is not null)
        {
            query = query.Where(s => s.CategoryId == category.Id);
        }

        if (!string.IsNullOrWhiteSpace(_trackSearchText))
        {
            var term = _trackSearchText.Trim();
            query = query.Where(s =>
                s.DisplayName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                s.OriginalFileName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(s.Hotkey) && s.Hotkey.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
        }

        return query.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase);
    }

    private SoundBoardCategory? PickCategory(string? categoryId)
    {
        return string.IsNullOrWhiteSpace(categoryId)
            ? null
            : _library.Categories.FirstOrDefault(c => c.Id == categoryId);
    }

    private SoundBoardSound? PickSound(string? soundId)
    {
        return string.IsNullOrWhiteSpace(soundId)
            ? null
            : _library.Sounds.FirstOrDefault(s => s.Id == soundId);
    }

    private SoundBoardCategory? CurrentCategory => CategoryComboBox.SelectedItem as SoundBoardCategory;

    private void OnCategorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLibrary) return;

        var selected = CurrentCategory;
        _settings.LastSoundCategoryId = selected?.Id;
        _selectedSound = null;
        _soundFilePath = null;
        RefreshSoundList();
        SaveCurrentSettings();
    }

    private void OnSoundSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Gate 5.29: the ListView was replaced with a custom overlay scroller.
    }

    private async void OnAddSoundClick(object sender, RoutedEventArgs e)
    {
        var category = CurrentCategory ?? _library.Categories.OrderBy(c => c.SortOrder).FirstOrDefault();
        if (category is null)
        {
            AppendLog("Create a category before adding sounds.");
            return;
        }

        var filePath = await PickSoundFileAsync();
        if (filePath is null) return;

        try
        {
            var sound = _libraryStore.AddSound(_library, filePath, category);
            _selectedSound = sound;
            _soundFilePath = sound.FilePath;
            _settings.LastSoundCategoryId = category.Id;
            _settings.LastSoundId = sound.Id;
            _settings.LastSoundFilePath = sound.FilePath;
            RefreshSoundList();
            SelectSound(sound);
            WarmSoundCacheInBackground(new[] { sound.FilePath });
            AppendLog($"Track added to {category.Name}: {sound.DisplayName}");
        }
        catch (Exception ex)
        {
            AppendLog($"Add track error: {ex.Message}");
        }
    }


    private static bool IsSupportedSoundFile(string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        return extension.Equals(".wav", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase);
    }

    private void OnRootGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_effectPointerDragActive) EndEffectPointerDrag();
        if (EqualizerPlot is not null) EqualizerPlot.Height = Math.Clamp(e.NewSize.Height - 380, 180, 360);
        UpdateSoundBoardDropOverlaySize();
    }

    private void UpdateSoundBoardDropOverlaySize()
    {
        if (RootGrid is null || SoundBoardDropOverlay is null
            || RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
        {
            return;
        }

        SoundBoardDropOverlay.Width = Math.Max(320, RootGrid.ActualWidth * 0.75);
        SoundBoardDropOverlay.Height = Math.Max(220, RootGrid.ActualHeight * 0.75);
        SoundBoardDropOverlay.MaxWidth = Math.Max(320, RootGrid.ActualWidth - 36);
        SoundBoardDropOverlay.MaxHeight = Math.Max(220, RootGrid.ActualHeight - 36);
    }

    private void ShowSoundBoardExternalDropOverlay()
    {
        if (SoundBoardDropOverlay is null || IsSceneActive)
        {
            return;
        }

        UpdateSoundBoardDropOverlaySize();
        var categoryName = CurrentCategory?.Name ?? UiText.L("the_current_category_77ff1f3b");
        if (SoundBoardDropOverlayDescriptionTextBlock is not null)
        {
            SoundBoardDropOverlayDescriptionTextBlock.Text =
                UiText.L("Release_WAV_MP3_or_OGG_files_to_add_them_to_0_c5c3f407", categoryName);
        }

        SoundBoardDropOverlay.Visibility = Visibility.Visible;
    }

    private void HideSoundBoardExternalDropOverlay()
    {
        if (SoundBoardDropOverlay is not null)
        {
            SoundBoardDropOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSoundBoardDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;


        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            ShowSoundBoardExternalDropOverlay();
        }
        else
        {
            HideSoundBoardExternalDropOverlay();
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void OnSoundBoardDragLeave(object sender, DragEventArgs e)
    {
        e.Handled = true;
        HideSoundBoardExternalDropOverlay();
    }

    private async void OnSoundBoardDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        HideSoundBoardExternalDropOverlay();


        var category = CurrentCategory ?? _library.Categories.OrderBy(c => c.SortOrder).FirstOrDefault();
        if (category is null)
        {
            AppendLog("Create a category before dropping sounds.");
            return;
        }

        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var uniquePaths = items
                .OfType<Windows.Storage.StorageFile>()
                .Select(file => file.Path)
                .Where(path => !string.IsNullOrWhiteSpace(path) && IsSupportedSoundFile(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (uniquePaths.Count == 0)
            {
                AppendLog("No supported sound files were dropped. Supported: wav, mp3, ogg.");
                return;
            }

            var signature = category.Id + "|" + string.Join("|", uniquePaths);
            var now = DateTime.UtcNow;
            if (string.Equals(signature, _lastSoundBoardDropSignature, StringComparison.Ordinal)
                && (now - _lastSoundBoardDropUtc).TotalMilliseconds < 1500)
            {
                AppendLog("Duplicate drop event ignored.");
                return;
            }

            _lastSoundBoardDropSignature = signature;
            _lastSoundBoardDropUtc = now;

            var added = 0;
            var addedSoundPaths = new List<string>();
            SoundBoardSound? lastSound = null;
            foreach (var path in uniquePaths)
            {
                lastSound = _libraryStore.AddSound(_library, path, category);
                addedSoundPaths.Add(lastSound.FilePath);
                added++;
            }

            if (added == 0)
            {
                AppendLog("No supported sound files were dropped. Supported: wav, mp3, ogg.");
                return;
            }

            _settings.LastSoundCategoryId = category.Id;
            RefreshSoundList();
            SelectSound(lastSound);
            WarmSoundCacheInBackground(addedSoundPaths);
            AppendLog($"Dropped {added} track(s) into {category.Name}.");
        }
        catch (Exception ex)
        {
            AppendLog($"Drop sound files error: {ex.Message}");
        }
    }

    private async Task<string?> PickSoundFileAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".wav");
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".ogg");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private async void OnAddCategoryClick(object sender, RoutedEventArgs e)
    {
        var name = await ShowTextDialogAsync(UiText.L("Create_category_12748aa5"), UiText.L("Category_name_73ddd937"), UiText.L("New_Category_3a0878e4"));
        if (name is null) return;

        try
        {
            var category = _libraryStore.AddCategory(_library, name);
            RefreshCategoryControls();
            CategoryComboBox.SelectedItem = category;
            SaveCurrentSettings();
            AppendLog($"Category added: {category.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Add category error: {ex.Message}");
        }
    }

    private async void OnRenameCategoryClick(object sender, RoutedEventArgs e)
    {
        var category = CurrentCategory;
        if (category is null)
        {
            AppendLog("Select a category to rename.");
            return;
        }

        var name = await ShowTextDialogAsync(UiText.L("Rename_category_89799313"), UiText.L("Category_name_73ddd937"), category.Name);
        if (name is null) return;

        if (!RunLibraryChange(() => _libraryStore.RenameCategory(_library, category, name))) return;
        RefreshCategoryControls();
        CategoryComboBox.SelectedItem = PickCategory(category.Id);
        SaveCurrentSettings();
        AppendLog($"Category renamed: {name}");
    }

    private async void OnDeleteCategoryClick(object sender, RoutedEventArgs e)
    {
        var category = CurrentCategory;
        if (category is null)
        {
            AppendLog("Select a category to delete.");
            return;
        }

        var soundCount = _library.Sounds.Count(sound => sound.CategoryId == category.Id);
        var dialog = new ContentDialog
        {
            Title = UiText.L("Delete_category_a91d0087"),
            Content = UiText.L("Delete_category_0_and_1_track_s_Sound_files_st_17c53ff6", category.Name, soundCount),
            PrimaryButtonText = UiText.L("Delete_e2d0a549"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            AppendLog($"Category delete cancelled: {category.Name}");
            return;
        }

        try
        {
            _libraryStore.DeleteCategory(_library, category, deleteFiles: true);
            _selectedSound = null;
            _soundFilePath = null;
            RefreshCategoryControls();
            CategoryComboBox.SelectedItem = _library.Categories.OrderBy(c => c.SortOrder).FirstOrDefault();
            RefreshSoundList();
            SaveCurrentSettings();
            AppendLog($"Category deleted: {category.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Delete category error: {ex.Message}");
        }
    }

    private void OnDeleteSoundClick(object sender, RoutedEventArgs e)
    {
        DeleteSelectedSound();
    }

    private void OnSearchTrackClick(object sender, RoutedEventArgs e)
    {
        ApplyTrackSearch();
    }

    private void OnTrackSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ApplyTrackSearch();
        }
    }

    private void ApplyTrackSearch()
    {
        _trackSearchText = TrackSearchTextBox?.Text?.Trim() ?? string.Empty;
        RefreshSoundList();
        var first = _visibleSounds.FirstOrDefault();
        SelectSound(first);

        AppendLog(string.IsNullOrWhiteSpace(_trackSearchText)
            ? "Track search cleared."
            : $"Track search: {_trackSearchText}");
    }

    private bool RunLibraryChange(Action change)
    {
        try { change(); return true; }
        catch (Exception error) { AppendLog("Library change was not saved: " + error.Message); return false; }
    }

    private void DeleteSelectedSound()
    {
        if (_selectedSound is null)
        {
            AppendLog("Select a track to delete.");
            return;
        }

        var deletedName = _selectedSound.DisplayName;
        if (!RunLibraryChange(() => _libraryStore.DeleteSound(_library, _selectedSound, deleteFile: true))) return;
        _selectedSound = null;
        _soundFilePath = null;
        _settings.LastSoundId = null;
        _settings.LastSoundFilePath = null;
        RefreshSoundList();
        SaveCurrentSettings();
        AppendLog($"Track deleted: {deletedName}");
    }

    private async Task<string?> ShowTextDialogAsync(string title, string placeholder, string value)
    {
        var textBox = new TextBox
        {
            PlaceholderText = placeholder,
            Text = value,
            MinWidth = 320
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = textBox,
            PrimaryButtonText = UiText.L("OK_565339bc"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? textBox.Text.Trim() : null;
    }

    private void OnSoundListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // Gate 5.29: kept for compatibility with older XAML packages.
    }

    private void OnSoundListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Gate 5.29: kept for compatibility with older XAML packages.
    }

    private void OnSoundRowPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SoundBoardSound sound })
        {
            return;
        }

        var pointer = e.GetCurrentPoint((UIElement)sender);
        if (!pointer.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var isDoubleClick = string.Equals(_lastSoundRowClickSoundId, sound.Id, StringComparison.Ordinal)
            && (now - _lastSoundRowClickUtc).TotalMilliseconds <= 520;

        _lastSoundRowClickSoundId = sound.Id;
        _lastSoundRowClickUtc = now;

        if (isDoubleClick)
        {
            SelectSound(sound);
            PlaySelectedSound();
            _lastSoundRowClickSoundId = null;
            _lastSoundRowClickUtc = DateTime.MinValue;
            e.Handled = true;
        }
    }

    private void OnSoundRowTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SoundBoardSound sound })
        {
            SelectSound(sound);
        }
    }

    private void OnSoundRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SoundBoardSound sound } row)
        {
            return;
        }

        SelectSound(sound);

        // 12.4.0 buildfix 1: SelectSound now updates row visuals in-place, so this row
        // stays in the visual tree and remains a valid MenuFlyout anchor.
        var flyout = CreateSoundContextFlyout();
        var options = new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Position = e.GetPosition(row)
        };
        flyout.ShowAt(row, options);
        e.Handled = true;
    }

    private void OnSoundRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SoundBoardSound sound })
        {
            SelectSound(sound);
            PlaySelectedSound();
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
    {
        var current = start;
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void OnSoundContextPlayClick(object sender, RoutedEventArgs e) => PlaySelectedSound();

    private async void OnSoundContextAssignHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSound is null) return;
        var hotkey = await CaptureHotkeyDialogAsync(
            UiText.L("Assign_sound_hotkey_03ae2bb6"),
            UiText.L("Click_the_hotkey_button_then_press_a_key_or_Ct_92d682b9"),
            _selectedSound.Hotkey);
        if (hotkey is null) return;
        var normalized = NormalizeOptionalHotkey(hotkey);
        if (!RunLibraryChange(() => _libraryStore.SetHotkey(_library, _selectedSound, normalized))) return;
        RefreshSoundList();
        SaveCurrentSettings();
        AppendLog($"Hotkey assigned: {_selectedSound.DisplayName} -> {normalized ?? "none"}");
    }

    private async void OnSoundContextRenameClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSound is null) return;
        var name = await ShowTextDialogAsync(UiText.L("Rename_track_45815523"), UiText.L("Display_name_2b7f6a84"), _selectedSound.DisplayName);
        if (name is null) return;
        if (!RunLibraryChange(() => _libraryStore.RenameSound(_library, _selectedSound, name))) return;
        RefreshSoundList();
        RebuildSceneSoundButtons();
        SaveCurrentSettings();
        AppendLog($"Track renamed: {name}");
    }

    private async void OnSoundContextShowInExplorerClick(object sender, RoutedEventArgs e)
    {
        var sound = _selectedSound;
        if (sound is null)
        {
            return;
        }

        try
        {
            if (!File.Exists(sound.FilePath))
            {
                await ShowMessageDialogAsync(
                    UiText.L("Sound_file_not_found_d31e3e3d"),
                    UiText.L("VoiSee_could_not_find_the_file_for_0_1_fdc9280e", sound.DisplayName, sound.FilePath));
                AppendLog($"Show in File Explorer failed; file missing: {sound.FilePath}");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{sound.FilePath}\"",
                UseShellExecute = true
            });
            AppendLog($"Opened sound in File Explorer: {sound.DisplayName}");
        }
        catch (Exception ex)
        {
            await ShowMessageDialogAsync(UiText.L("Open_File_Explorer_d43973e5"), ex.Message);
            AppendLog($"Show in File Explorer error: {ex.Message}");
        }
    }

    private async void OnSoundContextMoveToCategoryClick(object sender, RoutedEventArgs e)
    {
        await TransferSelectedSoundToCategoryAsync(copy: false);
    }

    private async void OnSoundContextCopyToCategoryClick(object sender, RoutedEventArgs e)
    {
        await TransferSelectedSoundToCategoryAsync(copy: true);
    }

    private async Task TransferSelectedSoundToCategoryAsync(bool copy)
    {
        var sourceSound = _selectedSound;
        if (sourceSound is null)
        {
            return;
        }

        var sourceCategory = PickCategory(sourceSound.CategoryId);
        var targetCategories = _library.Categories
            .Where(category => category.Id != sourceSound.CategoryId)
            .OrderBy(category => category.SortOrder)
            .ThenBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var operationName = copy ? UiText.L("Copy_e21f935f") : UiText.L("Move_6ecc3df6");
        if (targetCategories.Count == 0)
        {
            await ShowMessageDialogAsync(
                UiText.L("0_track_4cc75906", operationName),
                UiText.L("Create_another_category_before_trying_to_0_thi_ef0651a0", operationName.ToLowerInvariant()));
            return;
        }

        var categoryComboBox = new ComboBox
        {
            Header = UiText.L("Target_category_7c1d708e"),
            ItemsSource = targetCategories,
            DisplayMemberPath = nameof(SoundBoardCategory.Name),
            SelectedIndex = 0,
            MinWidth = 360,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var operationDescription = copy
            ? UiText.L("Copy_creates_an_independent_physical_audio_fil_7582ae30")
            : UiText.L("Move_keeps_the_same_physical_file_track_ID_hot_6226e1a3");
        var description = new TextBlock
        {
            Text =
                UiText.L("Track_0_3cdf4882", sourceSound.DisplayName) +
                UiText.L("Current_category_0_9872de77", sourceCategory?.Name ?? UiText.L("Unknown_b764cdc0")) +
                operationDescription,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 460
        };

        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(description);
        panel.Children.Add(categoryComboBox);

        var dialog = new ContentDialog
        {
            Title = UiText.L("0_track_to_category_a4f0c71e", operationName),
            Content = panel,
            PrimaryButtonText = operationName,
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary
            || categoryComboBox.SelectedItem is not SoundBoardCategory targetCategory)
        {
            return;
        }

        await ExecuteSoundCategoryTransferAsync(sourceSound, targetCategory, copy, "Context menu");
    }

    private async Task<SoundBoardSound?> ExecuteSoundCategoryTransferAsync(
        SoundBoardSound sourceSound,
        SoundBoardCategory targetCategory,
        bool copy,
        string origin)
    {
        var operationName = copy ? UiText.L("Copy_e21f935f") : UiText.L("Move_6ecc3df6");
        if (string.Equals(sourceSound.CategoryId, targetCategory.Id, StringComparison.Ordinal))
        {
            AppendLog($"{origin}: {operationName.ToLowerInvariant()} ignored because the target category is unchanged.");
            return null;
        }

        try
        {
            SoundBoardSound selectedAfterOperation;
            if (copy)
            {
                selectedAfterOperation = _libraryStore.CopySoundToCategory(_library, sourceSound, targetCategory);
                WarmSoundCacheInBackground(new[] { selectedAfterOperation.FilePath });
                AppendLog($"{origin}: track copied: {sourceSound.DisplayName} -> {targetCategory.Name} as {selectedAfterOperation.DisplayName}");
            }
            else
            {
                _libraryStore.MoveSoundToCategory(_library, sourceSound, targetCategory);
                selectedAfterOperation = sourceSound;
                AppendLog($"{origin}: track moved: {sourceSound.DisplayName} -> {targetCategory.Name}");
            }

            ShowSoundInCategory(targetCategory, selectedAfterOperation);
            SaveCurrentSettings();
            return selectedAfterOperation;
        }
        catch (Exception ex)
        {
            await ShowMessageDialogAsync(UiText.L("0_track_4cc75906", operationName), ex.Message);
            AppendLog($"{origin}: {operationName} track error: {ex.Message}");
            return null;
        }
    }

    private void ShowSoundInCategory(SoundBoardCategory category, SoundBoardSound sound)
    {
        _loadingLibrary = true;
        try
        {
            CategoryComboBox.SelectedItem = PickCategory(category.Id);
        }
        finally
        {
            _loadingLibrary = false;
        }

        _settings.LastSoundCategoryId = category.Id;
        RefreshSoundList();
        SelectSound(sound);
    }

    private async void OnSoundContextEditClick(object sender, RoutedEventArgs e)
    {
        try { await ShowSoundEditorDialogAsync(); }
        catch (OperationCanceledException) when (_exitRequested) { }
        catch (Exception error) { if (!_exitRequested) await ShowMessageDialogAsync(UiText.L("Error_54a0e8c1"), error.Message); }
    }



    private async Task ShowSoundEditorDialogAsync()
    {
        var sound = _selectedSound;
        if (sound is null)
        {
            AppendLog("Select a track to edit.");
            return;
        }

        if (!File.Exists(sound.FilePath))
        {
            AppendLog("Selected track file was not found.");
            return;
        }

        await using var editorOperations = new BackgroundOperationScope(_windowLifetime.Token);
        var originalSourcePath = sound.FilePath;
        var workingSourcePath = originalSourcePath;
        var originalDuration = SoundEditProcessor.GetDurationSeconds(originalSourcePath);
        if (originalDuration <= 0.05)
        {
            AppendLog("Sound editor cannot read this track duration.");
            return;
        }

        var editorDuration = originalDuration;
        var waveformPeaks = await editorOperations.Run(token => BuildSoundEditorWaveform(workingSourcePath, cancellationToken: token));
        const double minimumSelectionSeconds = 0.2;
        const double pointerDragThresholdPixels = 4.0;

        double? selectionStartSeconds = null;
        double? selectionEndSeconds = null;
        var previewPositionSeconds = 0.0;
        var previewRenderOriginSeconds = 0.0;
        var previewReturnSeconds = 0.0;
        var operationBusy = false;
        ContentDialog? activeEditorDialog = null;
        var sessionTempPaths = new List<string>();

        string FormatEditorTime(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
            {
                return "00:00";
            }

            var roundedTenths = Math.Round(seconds, 1);
            var time = TimeSpan.FromSeconds(roundedTenths);
            var showTenths = Math.Abs(roundedTenths - Math.Round(roundedTenths)) > 0.001 || roundedTenths < 1.0;
            if (time.TotalHours >= 1)
            {
                return showTenths
                    ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 100}"
                    : $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
            }

            return showTenths
                ? $"{(int)time.TotalMinutes:00}:{time.Seconds:00}.{time.Milliseconds / 100}"
                : $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
        }

        bool HasSelection()
            => selectionStartSeconds.HasValue
               && selectionEndSeconds.HasValue
               && selectionEndSeconds.Value - selectionStartSeconds.Value >= Math.Min(minimumSelectionSeconds, editorDuration) - 0.001;

        double SelectionStart() => selectionStartSeconds ?? 0.0;
        double SelectionEnd() => selectionEndSeconds ?? 0.0;
        double SelectionLength() => HasSelection() ? SelectionEnd() - SelectionStart() : 0.0;

        var title = new TextBlock
        {
            Text = sound.DisplayName,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.WrapWholeWords
        };

        var originalDurationText = new TextBlock
        {
            Text = UiText.L("Original_duration_0_68cdad51", FormatEditorTime(originalDuration)),
            Opacity = 0.72,
            VerticalAlignment = VerticalAlignment.Center
        };

        var currentDurationText = new TextBlock
        {
            Text = UiText.L("Selected_duration_6f962e85"),
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            Opacity = 0.85,
            VerticalAlignment = VerticalAlignment.Center
        };

        var durationRow = new Grid { ColumnSpacing = 16 };
        durationRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        durationRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(originalDurationText, 0);
        Grid.SetColumn(currentDurationText, 1);
        durationRow.Children.Add(originalDurationText);
        durationRow.Children.Add(currentDurationText);

        Button CreateToolbarButton(UIElement icon, string toolTip)
        {
            var button = new Button
            {
                Width = 46,
                Height = 40,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = icon
            };
            ToolTipService.SetToolTip(button, toolTip);
            return button;
        }

        UIElement CreateGlyph(string glyph, double fontSize = 20)
            => new TextBlock
            {
                Text = glyph,
                FontSize = fontSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

        UIElement CreateSelectionPlayIcon()
        {
            var icon = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.Children.Add(new TextBlock
            {
                Text = "│",
                FontSize = 17,
                Opacity = 0.82,
                VerticalAlignment = VerticalAlignment.Center
            });
            icon.Children.Add(new SymbolIcon(Symbol.Play)
            {
                Width = 18,
                Height = 18,
                VerticalAlignment = VerticalAlignment.Center
            });
            icon.Children.Add(new TextBlock
            {
                Text = "│",
                FontSize = 17,
                Opacity = 0.82,
                VerticalAlignment = VerticalAlignment.Center
            });
            return icon;
        }

        var playFromStartButton = CreateToolbarButton(
            new SymbolIcon(Symbol.Play),
            UiText.L("Play_from_the_beginning_with_the_current_Sound_f0125ca3"));
        var playSelectionButton = CreateToolbarButton(
            CreateSelectionPlayIcon(),
            UiText.L("Play_only_the_selected_fragment_from_its_begin_c79dda9a"));
        var stopButton = CreateToolbarButton(
            new SymbolIcon(Symbol.Stop),
            UiText.L("Stop_preview_and_return_the_playhead_to_the_pr_7ef46e59"));
        var trimOutsideButton = CreateToolbarButton(
            new SymbolIcon(Symbol.Crop),
            UiText.L("Trim_outside_keep_the_selected_fragment_and_re_7c90efac"));
        var cutSelectionButton = CreateToolbarButton(
            CreateGlyph("✀", 22),
            UiText.L("Cut_selection_remove_the_selected_fragment_and_56d8b8a2"));
        var resetButton = CreateToolbarButton(
            new SymbolIcon(Symbol.Refresh),
            UiText.L("Reset_all_editor_changes_volume_gain_selection_9a0487cb"));

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                playSelectionButton,
                playFromStartButton,
                stopButton,
                trimOutsideButton,
                cutSelectionButton,
                resetButton
            }
        };

        var waveformRuler = new Canvas
        {
            Height = 28,
            Width = 820,
            MinWidth = 820,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var waveformCanvas = new Canvas
        {
            Height = 208,
            Width = 820,
            MinWidth = 820,
            Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x1F, 0x1F, 0x1F))
        };

        var waveformBorder = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x1F, 0x1F, 0x1F)),
            BorderBrush = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x3A, 0x3A, 0x3A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    waveformRuler,
                    waveformCanvas
                }
            }
        };

        var selectionStartText = new TextBlock
        {
            Text = UiText.L("Selection_start_36396064"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var selectionEndText = new TextBlock
        {
            Text = UiText.L("Selection_end_6298bf34"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right
        };

        var selectionTimesRow = new Grid { ColumnSpacing = 16 };
        selectionTimesRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        selectionTimesRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(selectionStartText, 0);
        Grid.SetColumn(selectionEndText, 1);
        selectionTimesRow.Children.Add(selectionStartText);
        selectionTimesRow.Children.Add(selectionEndText);

        var selectionHintText = new TextBlock
        {
            Text = UiText.L("Drag_across_the_waveform_to_select_a_fragment__975ab960"),
            TextWrapping = TextWrapping.WrapWholeWords,
            Opacity = 0.76,
            MaxWidth = 860
        };

        var gainLabel = new TextBlock
        {
            Text = UiText.L("Volume_gain_0b32bee7"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var gainSlider = new Slider
        {
            Minimum = -24,
            Maximum = 12,
            Value = 0,
            StepFrequency = 0.1,
            SmallChange = 0.5,
            LargeChange = 3,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 190
        };

        var gainValueText = new TextBlock
        {
            Width = 92,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };

        var gainGrid = new Grid
        {
            ColumnSpacing = 10,
            MinWidth = 300,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        gainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        gainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(gainLabel, 0);
        Grid.SetColumn(gainSlider, 1);
        Grid.SetColumn(gainValueText, 2);
        gainGrid.Children.Add(gainLabel);
        gainGrid.Children.Add(gainSlider);
        gainGrid.Children.Add(gainValueText);

        var normalizeToggle = new ToggleSwitch
        {
            Header = UiText.L("Normalize_427ed16b"),
            OffContent = UiText.L("Off_ca7981b4"),
            OnContent = UiText.L("On_13001175"),
            IsOn = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var fadeInValueText = new TextBlock
        {
            Width = 72,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        var fadeInSlider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(0.2, editorDuration),
            Value = 0,
            StepFrequency = 0.05,
            SmallChange = 0.05,
            LargeChange = 0.5,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 170
        };

        var fadeOutValueText = new TextBlock
        {
            Width = 72,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        var fadeOutSlider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(0.2, editorDuration),
            Value = 0,
            StepFrequency = 0.05,
            SmallChange = 0.05,
            LargeChange = 0.5,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 170
        };

        var distortionValueText = new TextBlock
        {
            Width = 58,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        var distortionSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            StepFrequency = 1,
            SmallChange = 1,
            LargeChange = 10,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 170
        };

        Grid CreateEffectSliderRow(string label, Slider slider, TextBlock valueText)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labelBlock = new TextBlock
            {
                Text = label,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(labelBlock, 0);
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(valueText, 2);
            row.Children.Add(labelBlock);
            row.Children.Add(slider);
            row.Children.Add(valueText);
            return row;
        }

        var leftEffectsColumn = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                gainGrid,
                CreateEffectSliderRow(UiText.L("Fade_in_2fd5d206"), fadeInSlider, fadeInValueText),
                CreateEffectSliderRow(UiText.L("Fade_out_2193021e"), fadeOutSlider, fadeOutValueText)
            }
        };

        var rightEffectsColumn = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                normalizeToggle,
                CreateEffectSliderRow(UiText.L("Distortion_ab6e8c54"), distortionSlider, distortionValueText),
                new TextBlock
                {
                    Text = UiText.L("All_effects_are_non_destructive_until_Save_The_d6e89c34"),
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Opacity = 0.68
                }
            }
        };

        var effectsColumns = new Grid { ColumnSpacing = 18 };
        effectsColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        effectsColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(leftEffectsColumn, 0);
        Grid.SetColumn(rightEffectsColumn, 1);
        effectsColumns.Children.Add(leftEffectsColumn);
        effectsColumns.Children.Add(rightEffectsColumn);

        var effectsPanel = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(14, 12, 14, 12),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = UiText.L("Effects_358511c8"),
                        FontSize = 18,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                    },
                    effectsColumns
                }
            }
        };

        var editorStatusText = new TextBlock
        {
            Text = UiText.L("Select_a_fragment_or_adjust_effects_Preview_an_e26b668a"),
            TextWrapping = TextWrapping.WrapWholeWords,
            Opacity = 0.75,
            MaxWidth = 860
        };

        var panel = new StackPanel
        {
            Spacing = 10,
            Width = 860,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children =
            {
                title,
                durationRow,
                toolbar,
                waveformBorder,
                selectionTimesRow,
                effectsPanel,
                selectionHintText,
                editorStatusText
            }
        };

        var contentViewer = new ScrollViewer
        {
            Content = panel,
            Width = 880,
            Height = 650,
            MaxHeight = 650,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        var pointerMode = "none";
        var rulerDragging = false;
        var pointerPressX = 0.0;
        var selectionAnchorSeconds = 0.0;
        var pointerMoved = false;
        var playheadDragStoppedPreview = false;

        double GetWaveformWidth()
            => Math.Max(1, waveformCanvas.ActualWidth > 1 ? waveformCanvas.ActualWidth : waveformCanvas.Width);

        double ClampToEditor(double value)
            => Math.Clamp(value, 0, Math.Max(0, editorDuration));

        double ClampPlayhead(double value)
            => Math.Clamp(value, 0, Math.Max(0, editorDuration - 0.001));

        double TimeToX(double seconds)
            => editorDuration <= 0.0001 ? 0 : Math.Clamp(seconds / editorDuration, 0, 1) * GetWaveformWidth();

        double XToTime(double x)
            => editorDuration <= 0.0001 ? 0 : Math.Clamp(x / GetWaveformWidth(), 0, 1) * editorDuration;

        float CurrentBoardMonitorVolume()
            => (float)Math.Clamp(SoundMonitorVolumeSlider?.Value ?? 1.0, 0.0, 1.5);

        void UpdateToolbarState()
        {
            var hasSelection = HasSelection();
            playFromStartButton.IsEnabled = !operationBusy;
            playSelectionButton.IsEnabled = !operationBusy && hasSelection;
            stopButton.IsEnabled = !operationBusy;
            trimOutsideButton.IsEnabled = !operationBusy && hasSelection;
            cutSelectionButton.IsEnabled = !operationBusy
                                           && hasSelection
                                           && editorDuration - SelectionLength() >= minimumSelectionSeconds - 0.001;
            resetButton.IsEnabled = !operationBusy;
            gainSlider.IsEnabled = !operationBusy;
            normalizeToggle.IsEnabled = !operationBusy;
            fadeInSlider.IsEnabled = !operationBusy;
            fadeOutSlider.IsEnabled = !operationBusy;
            distortionSlider.IsEnabled = !operationBusy;
            waveformCanvas.IsHitTestVisible = !operationBusy;
            waveformRuler.IsHitTestVisible = !operationBusy;
            if (activeEditorDialog is not null)
            {
                activeEditorDialog.IsPrimaryButtonEnabled = !operationBusy;
                activeEditorDialog.IsSecondaryButtonEnabled = !operationBusy;
                activeEditorDialog.IsEnabled = true;
            }
        }

        void RenderWaveformRuler()
        {
            waveformRuler.Children.Clear();
            var width = Math.Max(1, waveformRuler.ActualWidth > 1 ? waveformRuler.ActualWidth : waveformRuler.Width);
            var majorTickCount = Math.Max(4, Math.Min(12, (int)Math.Ceiling(editorDuration / 20.0) + 4));
            const int minorDivisions = 4;

            for (var majorIndex = 0; majorIndex <= majorTickCount; majorIndex++)
            {
                var ratio = majorIndex / (double)majorTickCount;
                var x = ratio * width;
                waveformRuler.Children.Add(new XamlLine
                {
                    X1 = x,
                    X2 = x,
                    Y1 = 10,
                    Y2 = 24,
                    StrokeThickness = 1,
                    Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xAA, 0xD0, 0xD0, 0xD0))
                });

                var label = new TextBlock
                {
                    Text = FormatEditorTime(editorDuration * ratio),
                    FontSize = 12,
                    Opacity = 0.82
                };
                Canvas.SetLeft(label, Math.Max(0, Math.Min(width - 48, x - 10)));
                Canvas.SetTop(label, 0);
                waveformRuler.Children.Add(label);

                if (majorIndex == majorTickCount)
                {
                    continue;
                }

                for (var minor = 1; minor < minorDivisions; minor++)
                {
                    var minorX = ((majorIndex + minor / (double)minorDivisions) / majorTickCount) * width;
                    waveformRuler.Children.Add(new XamlLine
                    {
                        X1 = minorX,
                        X2 = minorX,
                        Y1 = 16,
                        Y2 = 24,
                        StrokeThickness = 1,
                        Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x66, 0xA0, 0xA0, 0xA0))
                    });
                }
            }
        }

        void RenderWaveform()
        {
            waveformCanvas.Children.Clear();
            var width = GetWaveformWidth();
            var height = Math.Max(1, waveformCanvas.ActualHeight > 1 ? waveformCanvas.ActualHeight : waveformCanvas.Height);
            var centerY = height / 2.0;
            var halfHeight = Math.Max(24, height / 2.0 - 10);
            var peakCount = Math.Max(1, waveformPeaks.Length);
            var columnWidth = width / peakCount;
            var rawPeakMaximum = waveformPeaks.Length == 0 ? 0.0f : waveformPeaks.Max();
            var normalizeScale = normalizeToggle.IsOn && rawPeakMaximum > 0.000001f
                ? 0.98 / rawPeakMaximum
                : 1.0;
            var gainScale = Math.Pow(10.0, Math.Clamp(gainSlider.Value, -48.0, 24.0) / 20.0);
            var distortion = Math.Clamp(distortionSlider.Value / 100.0, 0.0, 1.0);
            var distortionDrive = 1.0 + distortion * 11.0;
            var distortionScale = distortion > 0.0001 ? Math.Tanh(distortionDrive) : 1.0;

            waveformCanvas.Children.Add(new XamlRectangle
            {
                Width = width,
                Height = height,
                Fill = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x2A, 0x2A, 0x2A))
            });

            for (var i = 0; i < peakCount; i++)
            {
                var sourceAmplitude = waveformPeaks[Math.Min(i, waveformPeaks.Length - 1)];
                var ratio = peakCount <= 1 ? 0.0 : i / (double)(peakCount - 1);
                var timelineSeconds = ratio * editorDuration;
                var envelope = 1.0;
                if (fadeInSlider.Value > 0.0001 && timelineSeconds < fadeInSlider.Value)
                {
                    envelope *= timelineSeconds / fadeInSlider.Value;
                }
                if (fadeOutSlider.Value > 0.0001)
                {
                    var secondsFromEnd = Math.Max(0, editorDuration - timelineSeconds);
                    if (secondsFromEnd < fadeOutSlider.Value)
                    {
                        envelope *= secondsFromEnd / fadeOutSlider.Value;
                    }
                }

                var effectedAmplitude = sourceAmplitude * normalizeScale * gainScale * envelope;
                if (distortion > 0.0001)
                {
                    effectedAmplitude = Math.Tanh(effectedAmplitude * distortionDrive) / distortionScale;
                }

                var amplitude = Math.Clamp(effectedAmplitude, 0.005, 1.0);
                var barHeight = amplitude * halfHeight;
                var x = i * columnWidth;
                waveformCanvas.Children.Add(new XamlLine
                {
                    X1 = x,
                    X2 = x,
                    Y1 = centerY - barHeight,
                    Y2 = centerY + barHeight,
                    Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xD9, 0xE0, 0xE5)),
                    StrokeThickness = Math.Max(1.0, Math.Min(2.0, columnWidth))
                });
            }

            if (HasSelection())
            {
                var startX = TimeToX(SelectionStart());
                var endX = TimeToX(SelectionEnd());
                var selectionFill = new XamlRectangle
                {
                    Width = Math.Max(2, endX - startX),
                    Height = height,
                    Fill = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x42, 0x36, 0xA9, 0xFF)),
                    Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xE0, 0x36, 0xA9, 0xFF)),
                    StrokeThickness = 1,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(selectionFill, startX);
                waveformCanvas.Children.Add(selectionFill);
            }

            var playheadX = TimeToX(previewPositionSeconds);
            waveformCanvas.Children.Add(new XamlLine
            {
                X1 = playheadX,
                X2 = playheadX,
                Y1 = 0,
                Y2 = height,
                StrokeThickness = 3,
                Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xC1, 0x07)),
                IsHitTestVisible = false
            });

            var playheadCap = new XamlRectangle
            {
                Width = 14,
                Height = 7,
                RadiusX = 2,
                RadiusY = 2,
                Fill = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xC1, 0x07)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(playheadCap, Math.Max(0, Math.Min(width - playheadCap.Width, playheadX - playheadCap.Width / 2.0)));
            Canvas.SetTop(playheadCap, 0);
            waveformCanvas.Children.Add(playheadCap);
        }

        void UpdateEditorState()
        {
            previewPositionSeconds = ClampPlayhead(previewPositionSeconds);
            var maximumFade = Math.Max(0.2, editorDuration);
            fadeInSlider.Maximum = maximumFade;
            fadeOutSlider.Maximum = maximumFade;
            if (fadeInSlider.Value > maximumFade) fadeInSlider.Value = maximumFade;
            if (fadeOutSlider.Value > maximumFade) fadeOutSlider.Value = maximumFade;
            gainValueText.Text = UiText.L("0_0_0_0_0_0_0_dB_4e3f8330", gainSlider.Value);
            fadeInValueText.Text = FormatEditorTime(fadeInSlider.Value);
            fadeOutValueText.Text = FormatEditorTime(fadeOutSlider.Value);
            distortionValueText.Text = $"{distortionSlider.Value:0}%";

            if (HasSelection())
            {
                var selectedDuration = SelectionLength();
                currentDurationText.Text = UiText.L("Selected_duration_0_70e51beb", FormatEditorTime(selectedDuration));
                selectionStartText.Text = UiText.L("Selection_start_0_f6e54f61", FormatEditorTime(SelectionStart()));
                selectionEndText.Text = UiText.L("Selection_end_0_5ad26e3b", FormatEditorTime(SelectionEnd()));
                selectionHintText.Text = UiText.L("Selected_0_Use_Trim_Outside_to_keep_it_or_Cut__3ff1819e", FormatEditorTime(selectedDuration));
            }
            else
            {
                currentDurationText.Text = UiText.L("Selected_duration_6f962e85");
                selectionStartText.Text = UiText.L("Selection_start_36396064");
                selectionEndText.Text = UiText.L("Selection_end_6298bf34");
                selectionHintText.Text = UiText.L("Drag_across_the_waveform_to_select_a_fragment__975ab960");
            }

            UpdateToolbarState();
            RenderWaveformRuler();
            RenderWaveform();
        }

        void StopPreviewCore(bool resetPlayhead, string? statusText = null)
        {
            var status = _engine?.GetSoundStatus(SoundEditorPreviewPlaybackKey) ?? SoundboardStatus.Empty;
            if (status.IsActive)
            {
                previewPositionSeconds = ClampPlayhead(previewRenderOriginSeconds + status.CurrentSeconds);
            }

            _engine?.StopSound(SoundEditorPreviewPlaybackKey);
            previewTimer.Stop();

            if (resetPlayhead)
            {
                previewPositionSeconds = ClampPlayhead(previewReturnSeconds);
            }

            RenderWaveform();
            if (!string.IsNullOrWhiteSpace(statusText))
            {
                editorStatusText.Text = statusText;
            }
        }

        async Task StartPreviewAsync(double startSeconds, double endSeconds, double returnSeconds, string statusText)
        {
            var previewEngine = _engine;
            if (previewEngine is null)
            {
                editorStatusText.Text = UiText.L("Start_the_audio_engine_to_preview_in_headphone_ae63f60a");
                return;
            }

            startSeconds = Math.Clamp(startSeconds, 0, editorDuration);
            endSeconds = Math.Clamp(endSeconds, startSeconds, editorDuration);
            if (endSeconds - startSeconds < 0.01)
            {
                editorStatusText.Text = UiText.L("The_preview_range_is_empty_349666e8");
                return;
            }

            try
            {
                operationBusy = true;
                UpdateToolbarState();
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Rendering_preview_dfe992db");

                previewRenderOriginSeconds = startSeconds;
                previewReturnSeconds = returnSeconds;
                previewPositionSeconds = startSeconds;

                Directory.CreateDirectory(_libraryStore.EditedSoundsDirectory);
                var previewPath = Path.Combine(
                    _libraryStore.EditedSoundsDirectory,
                    $"preview_{sound.Id}_{DateTime.UtcNow:yyyyMMddHHmmssfff}.wav");
                sessionTempPaths.Add(previewPath);

                var request = new SoundEditRequest
                {
                    SourcePath = workingSourcePath,
                    TargetPath = previewPath,
                    TrimStartSeconds = startSeconds,
                    TrimEndSeconds = endSeconds,
                    GainDb = gainSlider.Value,
                    Normalize = normalizeToggle.IsOn,
                    FadeInSeconds = fadeInSlider.Value,
                    FadeOutSeconds = fadeOutSlider.Value,
                    DistortionAmount = distortionSlider.Value / 100.0,
                    EffectTimelineOffsetSeconds = startSeconds,
                    EffectTimelineDurationSeconds = editorDuration
                };

                await editorOperations.Run(token => SoundEditProcessor.RenderToWav(request, token));
                await previewEngine.PlaySoundAsync(
                    previewPath,
                    virtualVolume: 0.0f,
                    monitorVolume: CurrentBoardMonitorVolume(),
                    virtualDelayMs: 0,
                    loop: false,
                    playbackKey: SoundEditorPreviewPlaybackKey, cancellationToken: editorOperations.Token);
                editorOperations.Token.ThrowIfCancellationRequested();

                previewTimer.Start();
                RenderWaveform();
                editorStatusText.Text = statusText;
            }
            catch (Exception ex)
            {
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Preview_error_0_90bb3993", ex.Message);
                AppendLog($"Sound editor preview error: {ex.Message}");
            }
            finally
            {
                operationBusy = false;
                UpdateToolbarState();
            }
        }

        async Task HandlePlayPauseHotkeyAsync()
        {
            var status = _engine?.GetSoundStatus(SoundEditorPreviewPlaybackKey) ?? SoundboardStatus.Empty;
            if (!status.IsActive)
            {
                var start = ClampPlayhead(previewPositionSeconds);
                await StartPreviewAsync(
                    start,
                    editorDuration,
                    start,
                    UiText.L("Preview_started_from_0_at_SoundBoard_headphone_7133a2c8", FormatEditorTime(start), CurrentBoardMonitorVolume()));
                return;
            }

            previewPositionSeconds = ClampPlayhead(previewRenderOriginSeconds + status.CurrentSeconds);
            var nowPaused = _engine?.ToggleSoundPause(SoundEditorPreviewPlaybackKey) ?? false;
            if (nowPaused)
            {
                previewTimer.Stop();
                editorStatusText.Text = UiText.L("Preview_paused_at_0_80c937c4", FormatEditorTime(previewPositionSeconds));
            }
            else
            {
                previewTimer.Start();
                editorStatusText.Text = UiText.L("Preview_resumed_at_0_e163d417", FormatEditorTime(previewPositionSeconds));
            }

            RenderWaveform();
        }

        void HandleStop()
            => StopPreviewCore(resetPlayhead: true, UiText.L("Preview_stopped_b8e649eb"));

        previewTimer.Tick += (_, _) =>
        {
            var status = _engine?.GetSoundStatus(SoundEditorPreviewPlaybackKey) ?? SoundboardStatus.Empty;
            if (!status.IsActive)
            {
                previewTimer.Stop();
                    previewPositionSeconds = ClampPlayhead(previewReturnSeconds);
                RenderWaveform();
                editorStatusText.Text = UiText.L("Preview_finished_697546b8");
                return;
            }

            previewPositionSeconds = ClampPlayhead(previewRenderOriginSeconds + status.CurrentSeconds);
            RenderWaveform();
        };

        void ApplySelectionDrag(double currentSeconds)
        {
            var minLength = Math.Min(minimumSelectionSeconds, editorDuration);
            var start = Math.Min(selectionAnchorSeconds, currentSeconds);
            var end = Math.Max(selectionAnchorSeconds, currentSeconds);

            if (end - start < minLength)
            {
                if (currentSeconds >= selectionAnchorSeconds)
                {
                    end = Math.Min(editorDuration, selectionAnchorSeconds + minLength);
                    start = Math.Max(0, end - minLength);
                }
                else
                {
                    start = Math.Max(0, selectionAnchorSeconds - minLength);
                    end = Math.Min(editorDuration, start + minLength);
                }
            }

            selectionStartSeconds = start;
            selectionEndSeconds = end;
            UpdateEditorState();
        }

        waveformRuler.PointerPressed += (_, e) =>
        {
            StopPreviewCore(resetPlayhead: false);
            rulerDragging = true;
            waveformRuler.CapturePointer(e.Pointer);
            previewPositionSeconds = ClampPlayhead(XToTime(e.GetCurrentPoint(waveformRuler).Position.X));
            RenderWaveform();
            e.Handled = true;
        };

        waveformRuler.PointerMoved += (_, e) =>
        {
            if (!rulerDragging)
            {
                return;
            }

            previewPositionSeconds = ClampPlayhead(XToTime(e.GetCurrentPoint(waveformRuler).Position.X));
            RenderWaveform();
            e.Handled = true;
        };

        waveformRuler.PointerReleased += (_, e) =>
        {
            if (!rulerDragging)
            {
                return;
            }

            rulerDragging = false;
            waveformRuler.ReleasePointerCaptures();
            editorStatusText.Text = UiText.L("Preview_position_0_9cd41355", FormatEditorTime(previewPositionSeconds));
            e.Handled = true;
        };
        waveformRuler.PointerCanceled += (_, _) =>
        {
            rulerDragging = false;
            waveformRuler.ReleasePointerCaptures();
        };
        waveformRuler.PointerCaptureLost += (_, _) => rulerDragging = false;

        waveformCanvas.PointerPressed += (_, e) =>
        {
            var x = e.GetCurrentPoint(waveformCanvas).Position.X;
            var playheadX = TimeToX(previewPositionSeconds);
            const double playheadHitWidth = 9.0;

            pointerPressX = x;
            selectionAnchorSeconds = ClampToEditor(XToTime(x));
            pointerMoved = false;
            playheadDragStoppedPreview = false;
            pointerMode = Math.Abs(x - playheadX) <= playheadHitWidth ? "playhead" : "pending";
            waveformCanvas.CapturePointer(e.Pointer);
            e.Handled = true;
        };

        waveformCanvas.PointerMoved += (_, e) =>
        {
            if (pointerMode == "none")
            {
                return;
            }

            var x = e.GetCurrentPoint(waveformCanvas).Position.X;
            var seconds = ClampToEditor(XToTime(x));

            if (pointerMode == "playhead")
            {
                if (!playheadDragStoppedPreview)
                {
                    StopPreviewCore(resetPlayhead: false);
                    playheadDragStoppedPreview = true;
                }

                pointerMoved = true;
                previewPositionSeconds = ClampPlayhead(seconds);
                RenderWaveform();
                e.Handled = true;
                return;
            }

            if (pointerMode == "pending" && Math.Abs(x - pointerPressX) >= pointerDragThresholdPixels)
            {
                pointerMode = "selection";
                pointerMoved = true;
            }

            if (pointerMode == "selection")
            {
                ApplySelectionDrag(seconds);
            }

            e.Handled = true;
        };

        void EndWaveformPointer(PointerRoutedEventArgs e)
        {
            if (pointerMode == "none")
            {
                return;
            }

            var releaseSeconds = ClampToEditor(XToTime(e.GetCurrentPoint(waveformCanvas).Position.X));
            if (pointerMode == "pending" && !pointerMoved)
            {
                StopPreviewCore(resetPlayhead: false);
                previewPositionSeconds = ClampPlayhead(releaseSeconds);
                editorStatusText.Text = UiText.L("Preview_position_0_9cd41355", FormatEditorTime(previewPositionSeconds));
            }
            else if (pointerMode == "selection")
            {
                ApplySelectionDrag(releaseSeconds);
                editorStatusText.Text = UiText.L("Selected_0_The_playhead_position_was_preserved_d16e946a", FormatEditorTime(SelectionLength()));
            }
            else if (pointerMode == "playhead")
            {
                previewPositionSeconds = ClampPlayhead(releaseSeconds);
                editorStatusText.Text = UiText.L("Preview_position_0_9cd41355", FormatEditorTime(previewPositionSeconds));
            }

            pointerMode = "none";
            waveformCanvas.ReleasePointerCaptures();
            UpdateEditorState();
            e.Handled = true;
        }

        waveformCanvas.PointerReleased += (_, e) => EndWaveformPointer(e);
        waveformCanvas.PointerCanceled += (_, e) => EndWaveformPointer(e);
        waveformCanvas.PointerCaptureLost += (_, _) => pointerMode = "none";

        void OnEffectValueChanged()
        {
            StopPreviewCore(resetPlayhead: false);
            UpdateEditorState();
        }

        gainSlider.ValueChanged += (_, _) => OnEffectValueChanged();
        normalizeToggle.Toggled += (_, _) => OnEffectValueChanged();
        fadeInSlider.ValueChanged += (_, _) => OnEffectValueChanged();
        fadeOutSlider.ValueChanged += (_, _) => OnEffectValueChanged();
        distortionSlider.ValueChanged += (_, _) => OnEffectValueChanged();
        waveformCanvas.SizeChanged += (_, _) => UpdateEditorState();
        waveformRuler.SizeChanged += (_, _) => UpdateEditorState();

        async Task RefreshWorkingWaveformAsync(string statusText, double nextPlayhead)
        {
            editorDuration = SoundEditProcessor.GetDurationSeconds(workingSourcePath);
            waveformPeaks = await editorOperations.Run(token => BuildSoundEditorWaveform(workingSourcePath, cancellationToken: token));
            selectionStartSeconds = null;
            selectionEndSeconds = null;
            previewPositionSeconds = ClampPlayhead(nextPlayhead);
            previewReturnSeconds = previewPositionSeconds;
            UpdateEditorState();
            editorStatusText.Text = statusText;
        }

        async Task TrimOutsideSelectionAsync()
        {
            if (!HasSelection() || operationBusy)
            {
                return;
            }

            try
            {
                operationBusy = true;
                UpdateToolbarState();
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Trimming_outside_the_selection_aeb98708");
                Directory.CreateDirectory(_libraryStore.EditedSoundsDirectory);
                var targetPath = Path.Combine(
                    _libraryStore.EditedSoundsDirectory,
                    $"edit_trim_{sound.Id}_{DateTime.UtcNow:yyyyMMddHHmmssfff}.wav");
                sessionTempPaths.Add(targetPath);

                var request = new SoundEditRequest
                {
                    SourcePath = workingSourcePath,
                    TargetPath = targetPath,
                    TrimStartSeconds = SelectionStart(),
                    TrimEndSeconds = SelectionEnd(),
                    GainDb = 0
                };

                await editorOperations.Run(token => SoundEditProcessor.RenderToWav(request, token));
                workingSourcePath = targetPath;
                await RefreshWorkingWaveformAsync(UiText.L("Everything_outside_the_selection_was_removed_90fbb913"), 0);
            }
            catch (Exception ex)
            {
                editorStatusText.Text = UiText.L("Trim_error_0_10967978", ex.Message);
                AppendLog($"Sound editor trim error: {ex.Message}");
            }
            finally
            {
                operationBusy = false;
                UpdateToolbarState();
            }
        }

        async Task CutSelectionAsync()
        {
            if (!HasSelection() || operationBusy)
            {
                return;
            }

            if (editorDuration - SelectionLength() < minimumSelectionSeconds - 0.001)
            {
                editorStatusText.Text = UiText.L("Cut_blocked_at_least_0_2_seconds_must_remain_i_9297de9e");
                return;
            }

            var cutStart = SelectionStart();
            try
            {
                operationBusy = true;
                UpdateToolbarState();
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Cutting_the_selected_fragment_9501d206");
                Directory.CreateDirectory(_libraryStore.EditedSoundsDirectory);
                var targetPath = Path.Combine(
                    _libraryStore.EditedSoundsDirectory,
                    $"edit_cut_{sound.Id}_{DateTime.UtcNow:yyyyMMddHHmmssfff}.wav");
                sessionTempPaths.Add(targetPath);

                var request = new SoundCutRequest
                {
                    SourcePath = workingSourcePath,
                    TargetPath = targetPath,
                    CutStartSeconds = SelectionStart(),
                    CutEndSeconds = SelectionEnd(),
                    GainDb = 0
                };

                await editorOperations.Run(token => SoundEditProcessor.RenderCutToWav(request, token));
                workingSourcePath = targetPath;
                await RefreshWorkingWaveformAsync(UiText.L("The_selected_fragment_was_removed_and_the_rema_5e775dcb"), cutStart);
            }
            catch (Exception ex)
            {
                editorStatusText.Text = UiText.L("Cut_error_0_6aecb0a4", ex.Message);
                AppendLog($"Sound editor cut error: {ex.Message}");
            }
            finally
            {
                operationBusy = false;
                UpdateToolbarState();
            }
        }

        playFromStartButton.Click += async (_, _) =>
            await StartPreviewAsync(
                0,
                editorDuration,
                0,
                UiText.L("Preview_started_from_the_beginning_at_SoundBoa_d590ee46", CurrentBoardMonitorVolume()));

        playSelectionButton.Click += async (_, _) =>
        {
            if (!HasSelection())
            {
                editorStatusText.Text = UiText.L("Select_a_fragment_first_a98aae57");
                return;
            }

            await StartPreviewAsync(
                SelectionStart(),
                SelectionEnd(),
                SelectionStart(),
                UiText.L("Preview_started_from_the_selection_start_at_So_f1f933b0", CurrentBoardMonitorVolume()));
        };

        stopButton.Click += (_, _) => HandleStop();
        trimOutsideButton.Click += async (_, _) => await TrimOutsideSelectionAsync();
        cutSelectionButton.Click += async (_, _) => await CutSelectionAsync();
        resetButton.Click += async (_, _) =>
        {
            if (operationBusy)
            {
                return;
            }

            try
            {
                operationBusy = true;
                UpdateToolbarState();
                StopPreviewCore(resetPlayhead: false);
                workingSourcePath = originalSourcePath;
                editorDuration = originalDuration;
                waveformPeaks = await editorOperations.Run(token => BuildSoundEditorWaveform(workingSourcePath, cancellationToken: token));
                selectionStartSeconds = null;
                selectionEndSeconds = null;
                gainSlider.Value = 0;
                normalizeToggle.IsOn = false;
                fadeInSlider.Value = 0;
                fadeOutSlider.Value = 0;
                distortionSlider.Value = 0;
                previewPositionSeconds = 0;
                previewReturnSeconds = 0;
                UpdateEditorState();
                editorStatusText.Text = UiText.L("All_unsaved_editor_changes_were_reset_70d57cfa");
            }
            catch (Exception ex)
            {
                editorStatusText.Text = UiText.L("Reset_error_0_0f47b76f", ex.Message);
                AppendLog($"Sound editor reset error: {ex.Message}");
            }
            finally
            {
                operationBusy = false;
                UpdateToolbarState();
            }
        };

        UpdateEditorState();

        var dialog = new ContentDialog
        {
            Title = UiText.L("Sound_Editor_8e97e2d3"),
            Content = contentViewer,
            PrimaryButtonText = UiText.L("Save_File_5be8dc97"),
            SecondaryButtonText = UiText.L("Save_as_60af8a30"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            MinWidth = 940,
            MaxWidth = 940,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };
        activeEditorDialog = dialog;
        UpdateToolbarState();
        dialog.Resources["ContentDialogMinWidth"] = 940d;
        dialog.Resources["ContentDialogMaxWidth"] = 940d;
        void CenterEditorDialog()
        {
            if (dialog.XamlRoot?.Content is not FrameworkElement rootElement
                || rootElement.ActualWidth <= 0
                || rootElement.ActualHeight <= 0
                || dialog.ActualWidth <= 0
                || dialog.ActualHeight <= 0)
            {
                return;
            }

            dialog.RenderTransform = null;
            var currentTopLeft = dialog.TransformToVisual(rootElement)
                .TransformPoint(new Windows.Foundation.Point(0, 0));
            var targetX = Math.Max(0, (rootElement.ActualWidth - dialog.ActualWidth) / 2.0);
            var targetY = Math.Max(0, (rootElement.ActualHeight - dialog.ActualHeight) / 2.0);
            dialog.RenderTransform = new TranslateTransform
            {
                X = targetX - currentTopLeft.X,
                Y = targetY - currentTopLeft.Y
            };
        }

        dialog.Loaded += (_, _) => dialog.DispatcherQueue.TryEnqueue(CenterEditorDialog);
        dialog.SizeChanged += (_, _) => dialog.DispatcherQueue.TryEnqueue(CenterEditorDialog);

        async Task<string> RenderSavedOutputAsync(string prefix)
        {
            Directory.CreateDirectory(_libraryStore.EditedSoundsDirectory);
            var renderedPath = Path.Combine(
                _libraryStore.EditedSoundsDirectory,
                $"{prefix}_{sound.Id}_{DateTime.UtcNow:yyyyMMddHHmmssfff}.wav");
            sessionTempPaths.Add(renderedPath);
            var request = new SoundEditRequest
            {
                SourcePath = workingSourcePath,
                TargetPath = renderedPath,
                TrimStartSeconds = 0,
                TrimEndSeconds = editorDuration,
                GainDb = gainSlider.Value,
                Normalize = normalizeToggle.IsOn,
                FadeInSeconds = fadeInSlider.Value,
                FadeOutSeconds = fadeOutSlider.Value,
                DistortionAmount = distortionSlider.Value / 100.0,
                EffectTimelineOffsetSeconds = 0,
                EffectTimelineDurationSeconds = editorDuration
            };
            await editorOperations.Run(token => SoundEditProcessor.RenderToWav(request, token));
            return renderedPath;
        }

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Saving_edited_file_54de30a4");
                args.Cancel = true;
                var renderedPath = await RenderSavedOutputAsync("save");
                await SaveEditedSoundAsync(sound, renderedPath, saveAsCopy: false);
                args.Cancel = false;
            }
            catch (Exception ex)
            {
                editorStatusText.Text = UiText.L("Save_error_0_7919e949", ex.Message);
                AppendLog($"Sound editor save error: {ex.Message}");
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };

        dialog.SecondaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                StopPreviewCore(resetPlayhead: false);
                editorStatusText.Text = UiText.L("Saving_edited_file_as_a_new_edit_copy_c134d3bf");
                args.Cancel = true;
                var renderedPath = await RenderSavedOutputAsync("copy");
                await SaveEditedSoundAsync(sound, renderedPath, saveAsCopy: true);
                args.Cancel = false;
            }
            catch (Exception ex)
            {
                editorStatusText.Text = UiText.L("Save_as_error_0_d8fdc1d6", ex.Message);
                AppendLog($"Sound editor Save as error: {ex.Message}");
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };

        _engine?.StopSound();
        if (_pushToTalkPreviousVoicePreset is not null)
        {
            ApplyVoicePreset(_pushToTalkPreviousVoicePreset);
            _pushToTalkPreviousVoicePreset = null;
        }
        _activePushToTalkGesture = null;
        UpdateTimeline();
        _suppressSoundBoardTimelineForEditorPreview = true;
        _soundEditorActive = true;
        _soundEditorPlayPauseAction = () => _ = HandlePlayPauseHotkeyAsync();
        _soundEditorStopAction = HandleStop;

        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            StopPreviewCore(resetPlayhead: false);
            await editorOperations.DisposeAsync();
            activeEditorDialog = null;
            _soundEditorPlayPauseAction = null;
            _soundEditorStopAction = null;
            _soundEditorActive = false;
            _suppressSoundBoardTimelineForEditorPreview = false;
            UpdateTimeline();

            foreach (var tempPath in sessionTempPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    SoundFileLoader.Invalidate(tempPath);
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Editor cleanup is best-effort and must never break closing.
                }
            }
        }

        AppendLog(result == ContentDialogResult.None
            ? "Sound editor closed."
            : $"Sound editor finished: {sound.DisplayName}.");
    }

    private static float[] BuildSoundEditorWaveform(string filePath, int requestedPeaks = 900, System.Threading.CancellationToken cancellationToken = default)
    {
        try { return AudioWaveform.Read(filePath, requestedPeaks, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch { return new[] { 0.05f }; }
    }

    private static float[] NormalizeWaveformPeaks(IReadOnlyList<float> peaks)
    {
        if (peaks.Count == 0)
        {
            return Array.Empty<float>();
        }

        var max = peaks.Max();
        if (max <= 0.0001f)
        {
            max = 1f;
        }

        var result = new float[peaks.Count];
        for (var i = 0; i < peaks.Count; i++)
        {
            result[i] = Math.Clamp(peaks[i] / max, 0.02f, 1.0f);
        }

        return result;
    }

    private async Task SaveEditedSoundAsync(SoundBoardSound sourceSound, string renderedPath, bool saveAsCopy)
    {
        var oldPath = sourceSound.FilePath;
        SoundBoardSound selectedAfterSave;

        if (saveAsCopy)
        {
            selectedAfterSave = _libraryStore.AddEditedCopy(_library, sourceSound, renderedPath);
            AppendLog($"Edited copy created: {selectedAfterSave.DisplayName}");
        }
        else
        {
            _engine?.StopSound();
            _libraryStore.ReplaceSoundWithEditedWav(_library, sourceSound, renderedPath);
            selectedAfterSave = sourceSound;
            AppendLog($"Track edited: {selectedAfterSave.DisplayName}");
        }

        SoundFileLoader.Invalidate(oldPath);
        SoundFileLoader.Invalidate(selectedAfterSave.FilePath);
        _soundDurationSecondsCache.Remove(oldPath);
        _soundDurationSecondsCache.Remove(selectedAfterSave.FilePath);

        _selectedSound = selectedAfterSave;
        _soundFilePath = selectedAfterSave.FilePath;
        _settings.LastSoundId = selectedAfterSave.Id;
        _settings.LastSoundFilePath = selectedAfterSave.FilePath;
        _settings.LastSoundCategoryId = selectedAfterSave.CategoryId;
        RefreshSoundList();
        SelectSound(selectedAfterSave);
        RebuildSceneSoundButtons();
        UpdateSceneTimelines();
        SaveCurrentSettings();
        WarmSoundCacheInBackground(new[] { selectedAfterSave.FilePath });

        await Task.CompletedTask;
    }

    private async void OnSoundContextReplaceFileClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSound is null) return;
        var path = await PickSoundFileAsync();
        if (path is null) return;
        try
        {
            _libraryStore.ReplaceSoundFile(_library, _selectedSound, path);
            _soundFilePath = _selectedSound.FilePath;
            RefreshSoundList();
            SaveCurrentSettings();
            AppendLog($"Track file replaced: {_selectedSound.DisplayName}");
        }
        catch (Exception ex)
        {
            AppendLog($"Replace file error: {ex.Message}");
        }
    }

    private void OnSoundContextDeleteClick(object sender, RoutedEventArgs e) => DeleteSelectedSound();

    private void OnVirtualMicMuteToggleClick(object sender, RoutedEventArgs e)
    {
        ToggleVirtualMicMute("UI");
    }

    private void ToggleVirtualMicMute(string source)
    {
        _virtualMicMuted = !_virtualMicMuted;
        ApplyVirtualMicMuteState(playCue: true);
        AppendLog($"Virtual mic output {(_virtualMicMuted ? "muted" : "live")} ({source}).");
    }

    private void ApplyVirtualMicMuteState(bool playCue)
    {
        _engine?.SetVirtualMicMuted(_virtualMicMuted);
        UpdateVirtualMicMuteUi();

        if (playCue)
        {
            PlayVirtualMicMuteCue(_virtualMicMuted);
        }
    }

    private void UpdateVirtualMicMuteUi()
    {
        if (VirtualMicMuteStatusTextBlock is not null)
        {
            VirtualMicMuteStatusTextBlock.Text = _virtualMicMuted ? UiText.L("Muted_2346f214") : UiText.L("Live_b64ac05f");
            VirtualMicMuteStatusTextBlock.Foreground = new SolidColorBrush(_virtualMicMuted
                ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0x4D, 0x4D)
                : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x37, 0xD6, 0x7A));
        }

        if (VirtualMicMuteToggleButton is not null)
        {
            VirtualMicMuteToggleButton.Content = _virtualMicMuted ? UiText.L("Unmute_ce4ee4ef") : UiText.L("Mute_8dd6857b");
        }

        if (VirtualMicMutedBanner is not null)
        {
            VirtualMicMutedBanner.Visibility = _virtualMicMuted ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async void PlayVirtualMicMuteCue(bool muted)
    {
        var engine = _engine;
        if (engine is null)
        {
            return;
        }

        var cuePath = Path.Combine(AppContext.BaseDirectory, muted ? MuteOnCueRelativePath : MuteOffCueRelativePath);
        if (!File.Exists(cuePath))
        {
            AppendLog($"Virtual mic mute cue not found: {cuePath}");
            return;
        }

        try { await engine.PlaySoundAsync(cuePath, 0.0f, 0.45f, 0, loop: false, playbackKey: "__voisee_virtual_mic_mute_cue", cancellationToken: _windowLifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_exitRequested) AppendLog($"Virtual mic mute cue error: {ex.Message}"); }
    }

    private void ApplyLiveSettings(string reason)
    {
        UpdateAllLabels();
        SaveCurrentSettings();

        if (_engine is null) return;

        _engine.UpdateEffectSettings(CreateEffectSettings());
        AppendLog($"Live settings applied: {reason}.");
    }

    private EffectSettings CreateEffectSettings()
    {
        var gateValue = ToLegacyEffectValue("Gate", GetEffectiveEffectValue("Gate"));
        var compressorValue = ToLegacyEffectValue("Compressor", GetEffectiveEffectValue("Compressor"));

        return new EffectSettings
        {
            EchoCancellationEnabled = EchoCancellationSwitch.IsOn,
            RoomEchoReductionEnabled = EchoCancellationSwitch.IsOn,
            EchoReferenceDeviceId = null, // Follow the Windows playback device automatically.
            NoiseSuppressionMode = GetSelectedNoiseSuppressionMode(),
            NoiseSuppressionStrength = (float)Clamp((NoiseSuppressionStrengthSlider?.Value ?? 70.0) / 100.0, 0.0, 1.0),
            InputGainDb = 0.0f,
            VoiceGainDb = (float)MapCentered(GetEffectiveEffectValue("VoiceGain"), 0, -24, 18),
            GateThresholdDb = (float)MapCentered(gateValue, -45, -80, -15),
            CompressorThresholdDb = (float)MapCentered(compressorValue, -24, -60, -6),
            CompressorRatio = (float)GetActiveEffectParameterValue(VoiceEffectCatalog.ParameterKey("Compressor", "Ratio"), 3),
            PitchSemitones = ToPitchSemitones(GetEffectiveEffectValue("Pitch")),
            FormantShiftSemitones = ToFormantSemitones(GetEffectiveEffectValue("Formant")),
            BassAmount = ToEffectAmount(GetEffectiveEffectValue("Bass")),
            TrebleAmount = ToEffectAmount(GetEffectiveEffectValue("Treble")),
            DistortionAmount = ToEffectAmount(GetEffectiveEffectValue("Distortion")),
            RobotAmount = ToEffectAmount(GetEffectiveEffectValue("Robot")),
            TremoloAmount = ToEffectAmount(GetEffectiveEffectValue("Tremolo")),
            EchoAmount = ToEffectAmount(GetEffectiveEffectValue("Echo")),
            ReverbAmount = ToEffectAmount(GetEffectiveEffectValue("Reverb")),
            RadioAmount = ToEffectAmount(GetEffectiveEffectValue("Radio")),
            BitCrusherAmount = ToEffectAmount(GetEffectiveEffectValue("BitCrusher")),
            AlienAmount = ToEffectAmount(GetEffectiveEffectValue("Alien")),
            ChorusAmount = ToEffectAmount(GetEffectiveEffectValue("Chorus")),
            FlangerAmount = ToEffectAmount(GetEffectiveEffectValue("Flanger")),
            PhaserAmount = ToEffectAmount(GetEffectiveEffectValue("Phaser")),
            VibratoAmount = ToEffectAmount(GetEffectiveEffectValue("Vibrato")),
            DoublerAmount = ToEffectAmount(GetEffectiveEffectValue("Doubler")),
            RingModAmount = ToEffectAmount(GetEffectiveEffectValue("RingMod")),
            ChipmunkAmount = ToEffectAmount(GetEffectiveEffectValue("Chipmunk")),
            GiantAmount = ToEffectAmount(GetEffectiveEffectValue("Giant")),
            GhostAmount = ToEffectAmount(GetEffectiveEffectValue("Ghost")),
            StutterAmount = ToEffectAmount(GetEffectiveEffectValue("Stutter")),
            WobblyAmount = ToEffectAmount(GetEffectiveEffectValue("Wobbly")),
            GenderMaleAmount = ToEffectAmount(GetEffectiveEffectValue("GenderMale")),
            GenderFemaleAmount = ToEffectAmount(GetEffectiveEffectValue("GenderFemale")),
            PossessedAmount = ToEffectAmount(GetEffectiveEffectValue("Possessed")),
            MegaphoneAmount = ToEffectAmount(GetEffectiveEffectValue("Megaphone")),
            HelicopterAmount = ToEffectAmount(GetEffectiveEffectValue("Helicopter")),
            CyborgAmount = ToEffectAmount(GetEffectiveEffectValue("Cyborg")),
            BrokenRadioAmount = ToEffectAmount(GetEffectiveEffectValue("BrokenRadio")),
            VocoderAmount = ToEffectAmount(GetEffectiveEffectValue("Vocoder")),
            ExtendedEffectAmounts = VoiceEffectCatalog.Extended.ToDictionary(
                effect => effect.Kind,
                effect => ToEffectAmount(GetEffectiveEffectValue(effect.Id))),
            EffectParameters = VoiceEffectCatalog.All
                .SelectMany(effect => effect.Parameters.Select(parameter => (Key: VoiceEffectCatalog.ParameterKey(effect.Id, parameter.Id), parameter.DefaultValue)))
                .ToDictionary(item => item.Key, item => (float)GetActiveEffectParameterValue(item.Key, item.DefaultValue), StringComparer.OrdinalIgnoreCase),
            GateEnabled = IsEffectEnabledInSignalPath("Gate"),
            CompressorEnabled = IsEffectEnabledInSignalPath("Compressor"),
            LimiterEnabled = true,
            LimiterCeilingDb = -1.0f,
            VirtualOutputGain = (float)VirtualOutputVolumeSlider.Value,
            VoiceMonitorGain = _voiceMonitorEnabled ? 1.0f : 0.0f,
            EffectOrder = BuildEffectOrder()
        };
    }

    private IReadOnlyList<VoiceEffectKind> BuildEffectOrder()
    {
        if (_effectChainBypassed)
        {
            return Array.Empty<VoiceEffectKind>();
        }

        var order = new List<VoiceEffectKind>(_effectChainOrder.Count + (_previewEffectKey is null ? 0 : 1));
        foreach (var effectKey in _effectChainOrder)
        {
            if (_bypassedEffectKeys.Contains(effectKey))
            {
                continue;
            }

            if (TryMapEffectKind(effectKey, out var effectKind))
            {
                order.Add(effectKind);
            }
        }

        if (!string.IsNullOrWhiteSpace(_previewEffectKey) && TryMapEffectKind(_previewEffectKey, out var previewKind))
        {
            order.Add(previewKind);
        }

        return order;
    }

    private static bool TryMapEffectKind(string effectKey, out VoiceEffectKind effectKind)
    {
        return Enum.TryParse(effectKey, ignoreCase: true, out effectKind);
    }

    private static float ToPitchSemitones(double value)
    {
        // Slider -100..+100 maps to +/-12 semitones. Numeric boxes may go
        // further, but the real-time shifter is clamped to +/-24 semitones.
        return (float)Clamp(value / 100.0 * 12.0, -24.0, 24.0);
    }

    private static float ToFormantSemitones(double value)
    {
        // Formant is intentionally separate from Bass/Treble: it shifts the vocal
        // resonance model up/down while Pitch changes perceived note height.
        return (float)Clamp(value / 100.0 * 12.0, -24.0, 24.0);
    }

    private static float ToEffectAmount(double value)
    {
        // The slider range maps to -1..+1. Numeric fields may intentionally exceed it,
        // but the DSP clamps to keep the real-time audio path stable.
        return (float)Clamp(value / 100.0, -4.0, 4.0);
    }

    private static double MapCentered(double normalized, double center, double min, double max)
    {
        normalized = Clamp(normalized, -100, 100);
        return normalized < 0
            ? center + (normalized / 100.0) * (center - min)
            : center + (normalized / 100.0) * (max - center);
    }


    private void OnSoundLoopToggleChanged(object sender, RoutedEventArgs e)
    {
        if (IsSceneActive)
        {
            UpdateSoundBoardSceneLockState();
            AppendLog("SoundBoard loop toggle is unavailable while a scene is active.");
            return;
        }

        _soundBoardLoopEnabled = SoundLoopToggleButton?.IsChecked == true;
        _engine?.UpdateSoundLoop(_soundBoardLoopEnabled);

        AppendLog(_soundBoardLoopEnabled
            ? "SoundBoard loop enabled for the current track."
            : "SoundBoard loop disabled.");
    }

    private void OnPlaySoundClick(object sender, RoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        PlaySelectedSound();
    }

    private void OnPlayPauseSoundClick(object sender, RoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        if (!status.IsActive)
        {
            PlaySelectedSound();
            return;
        }

        var paused = _engine?.ToggleSoundPause() ?? false;
        UpdateTimeline();
        AppendLog(paused ? "Sound paused." : "Sound resumed.");
    }

    private void PlaySelectedSound(bool loop = false)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        loop = loop || _soundBoardLoopEnabled;
        var soundPath = _selectedSound?.FilePath ?? _soundFilePath;
        var displayName = _selectedSound?.DisplayName ?? (string.IsNullOrWhiteSpace(soundPath) ? "Sound" : System.IO.Path.GetFileName(soundPath));
        PlaySoundPath(
            soundPath,
            _selectedSound,
            displayName,
            loop,
            SoundVirtualVolumeSlider?.Value ?? 1.0,
            SoundMonitorVolumeSlider?.Value ?? 1.0,
            "Sound");
    }

    private void PlaySoundBoardSound(SoundBoardSound sound, bool loop, double virtualVolume, double monitorVolume, string sourceLabel)
    {
        SelectSound(sound);
        PlaySoundPath(sound.FilePath, sound, sound.DisplayName, loop, virtualVolume, monitorVolume, sourceLabel);
    }

    private void PlaySceneSound(VoiSeScene scene, SceneSoundButton sceneButton, SoundBoardSound sound, bool loop, string sourceLabel)
    {
        var playbackKey = loop
            ? SceneLoopPlaybackKey(scene.Id, sceneButton.Id)
            : SceneButtonPlaybackKey(scene.Id, sceneButton.Id);
        var virtualVolume = loop ? scene.LoopedSoundVirtualMicVolume : sceneButton.VirtualMicVolume;
        var monitorVolume = loop ? scene.LoopedSoundHeadphonesVolume : sceneButton.HeadphonesVolume;
        var displayName = loop || string.IsNullOrWhiteSpace(sceneButton.LocalName)
            ? sound.DisplayName
            : sceneButton.LocalName!.Trim();
        PlaySoundPath(sound.FilePath, sound, displayName, loop, virtualVolume, monitorVolume, sourceLabel, playbackKey, updateSoundBoardTransportUi: false);
        UpdateSceneTimelines();
    }

    private void PlaySoundPath(
        string? soundPath,
        SoundBoardSound? librarySound,
        string? displayName,
        bool loop,
        double virtualVolume,
        double monitorVolume,
        string sourceLabel,
        string? playbackKey = null,
        bool updateSoundBoardTransportUi = true)
    {
        if (_engine is null)
        {
            AppendLog("Start engine before playing sound.");
            return;
        }

        if (string.IsNullOrWhiteSpace(soundPath) || !File.Exists(soundPath))
        {
            AppendLog("Choose an existing track from the SoundBoard library first.");
            return;
        }

        try
        {
            SaveCurrentSettings();
            var delayMs = (int)Math.Round(SoundVirtualDelaySlider.Value);
            var virtualRouteVolume = (float)Clamp(virtualVolume, 0, 1.5);
            var monitorRouteVolume = (float)Clamp(monitorVolume, 0, 1.5);
            var normalizedDisplayName = string.IsNullOrWhiteSpace(displayName)
                ? System.IO.Path.GetFileNameWithoutExtension(soundPath)
                : displayName!.Trim();
            if (updateSoundBoardTransportUi)
            {
                _currentSoundDisplayName = normalizedDisplayName;
            }

            var engine = _engine;
            var logMessage = $"{sourceLabel} started{(loop ? " in loop" : string.Empty)}: {normalizedDisplayName}. HP: {(int)Math.Round(monitorRouteVolume * 100)}%, Mic: {(int)Math.Round(virtualRouteVolume * 100)}%, Virtual delay: {delayMs} ms.";

            // Decoding/resampling can be expensive and used to freeze the pointer/UI for
            // ~0.5-1s on larger files. Keep the UI thread free; the transport is thread-safe
            // and SoundFileLoader caches the decoded PCM for future starts.
            _ = engine.PlaySoundAsync(soundPath, virtualRouteVolume, monitorRouteVolume, delayMs, loop, playbackKey, _windowLifetime.Token)
                .ContinueWith(task =>
                {
                    if (task.IsCanceled || _exitRequested || !ReferenceEquals(_engine, engine)) return;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (_exitRequested || !ReferenceEquals(_engine, engine)) return;
                        if (task.Exception is not null)
                        {
                            AppendLog($"Sound playback error: {task.Exception.GetBaseException().Message}");
                            return;
                        }

                        if (librarySound is not null)
                        {
                            if (!RunLibraryChange(() => _libraryStore.IncrementUsage(_library, librarySound))) return;
                        }

                        UpdateBottomStats();
                        AppendLog(logMessage);
                    });
                }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            AppendLog($"Sound playback error: {ex.Message}");
        }
    }

    private void OnStopSoundClick(object sender, RoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        _engine?.StopSound();
        _currentSoundDisplayName = null;
        UpdateTimeline();
        AppendLog("Sound stopped.");
    }


    private void OnPreviousSoundClick(object sender, RoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        SelectRelativeSound(-1, play: true);
    }

    private void OnNextSoundClick(object sender, RoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        SelectRelativeSound(1, play: true);
    }

    private void SelectRelativeSound(int delta, bool play)
    {
        if (play && BlockSoundBoardPlaybackIfSceneActive()) return;
        var sounds = FilterSoundsForSelectedCategory().ToList();
        if (sounds.Count == 0) return;

        var index = _selectedSound is null ? -1 : sounds.FindIndex(s => s.Id == _selectedSound.Id);
        var nextIndex = index < 0 ? 0 : (index + delta + sounds.Count) % sounds.Count;
        SelectSound(sounds[nextIndex]);
        if (play) PlaySelectedSound();
    }

    private void OnRouteSettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingDevices || _loadingSettings) return;
        UpdateVBCableUiState();
        SaveCurrentSettings();
        ScheduleEngineRestart("audio route changed");
    }

    private void OnDelayChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        UpdateDelayLabel();
        if (!_loadingSettings) SaveCurrentSettings();
    }

    private void OnSoundVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        UpdateSoundVolumeLabels();
        if (_loadingSettings) return;

        SaveCurrentSettings();
        if (_engine is not null && !IsSceneActive)
        {
            _engine.UpdateSoundVolumes((float)SoundVirtualVolumeSlider.Value, (float)SoundMonitorVolumeSlider.Value);
        }
    }

    private void OnSceneVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        UpdateSceneVolumeLabels();
        if (_loadingSceneUi || _selectedScene is null)
        {
            return;
        }

        _selectedScene.LoopedSoundHeadphonesVolume = SceneLoopHeadphonesVolumeSlider?.Value ?? 1.0;
        _selectedScene.LoopedSoundVirtualMicVolume = SceneLoopVirtualMicVolumeSlider?.Value ?? 1.0;
        var loopedButton = GetSelectedSceneLoopedButton();
        if (loopedButton is not null && _engine is not null)
        {
            _engine.UpdateSoundVolumes(
                (float)_selectedScene.LoopedSoundVirtualMicVolume,
                (float)_selectedScene.LoopedSoundHeadphonesVolume,
                SceneLoopPlaybackKey(_selectedScene.Id, loopedButton.Id));
        }
        SaveSelectedSceneVolumeChange();
    }

    private void SaveSelectedSceneVolumeChange()
    {
        if (_selectedScene is null || _loadingSceneUi)
        {
            return;
        }

        try
        {
            var savedScene = _selectedScene;
            if (!_persistence.Save("scene:" + savedScene.Id, () => _sceneStore.OverwriteScene(savedScene))) return;
        }
        catch (Exception ex)
        {
            AppendLog($"Scene volume save error: {ex.Message}");
        }
    }

    private void OnOutputVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        UpdateOutputVolumeLabels();
        if (!_loadingSettings) ApplyLiveSettings("master output volume changed");
    }

    private void OnNoiseSuppressionModeChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateNoiseSuppressionUi();
        if (_loadingSettings)
        {
            return;
        }

        SaveCurrentSettings();
        var mode = GetSelectedNoiseSuppressionMode();
        if (_engine is not null)
        {
            // Engine changes can load or unload a native model. Restarting keeps
            // that work away from the live audio callback and resets latency.
            ScheduleEngineRestart($"noise suppression engine changed to {GetNoiseSuppressionDisplayName(mode)}");
        }
    }

    private void OnNoiseSuppressionStrengthChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        UpdateNoiseSuppressionUi();
        if (!_loadingSettings)
        {
            ScheduleVoiceSettingsApply();
        }
    }

    private void UpdateNoiseSuppressionUi()
    {
        if (NoiseSuppressionStrengthSlider is null ||
            NoiseSuppressionStrengthValueText is null ||
            NoiseSuppressionModeComboBox is null ||
            NoiseSuppressionStatusText is null)
        {
            return;
        }

        var mode = GetSelectedNoiseSuppressionMode();
        var enabled = mode != NoiseSuppressionMode.Off;
        NoiseSuppressionStrengthSlider.IsEnabled = enabled;
        NoiseSuppressionStrengthValueText.Text = $"{(int)Math.Round(NoiseSuppressionStrengthSlider.Value)}%";
        NoiseSuppressionStrengthValueText.Opacity = enabled ? 0.78 : 0.45;
        var active = enabled && NoiseSuppressionStrengthSlider.Value > 0 && _engine?.NoiseSuppressionAvailable == true && _engine.NoiseSuppressionError is null;
        NoiseSuppressionStatusText.Text = !enabled ? UiText.L("Text_ff337177")
            : NoiseSuppressionStrengthSlider.Value == 0 ? UiText.L("0_ce66540d")
            : _engine is null ? UiText.L("Text_f884719a")
            : !active ? UiText.L("Text_669172d3") + UiText.ErrorMessage(_engine.NoiseSuppressionError ?? UiText.L("Text_fcad8a79"))
            : UiText.L("0_63926916", GetNoiseSuppressionDisplayName(mode));

        if (NoiseSuppressionActiveIndicator is not null)
        {
            NoiseSuppressionActiveIndicator.Fill = new SolidColorBrush(active
                ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x55, 0xD8, 0x5A)
                : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x7A, 0x7A, 0x7A));
        }

        if (NoiseSuppressionActiveText is not null)
        {
            NoiseSuppressionActiveText.Text = active ? UiText.L("Text_4d1d4304") : enabled ? UiText.L("Text_9cf249e2") : UiText.L("Text_3c151fb2");
            NoiseSuppressionActiveText.Opacity = enabled ? 0.72 : 0.55;
        }
    }

    private NoiseSuppressionMode GetSelectedNoiseSuppressionMode()
    {
        if (NoiseSuppressionModeComboBox?.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            return ParseNoiseSuppressionMode(tag);
        }

        return NoiseSuppressionMode.Off;
    }

    private void SetNoiseSuppressionModeSelection(NoiseSuppressionMode mode)
    {
        if (NoiseSuppressionModeComboBox is null)
        {
            return;
        }

        var tag = mode.ToString();
        foreach (var candidate in NoiseSuppressionModeComboBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(candidate.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                NoiseSuppressionModeComboBox.SelectedItem = candidate;
                return;
            }
        }

        NoiseSuppressionModeComboBox.SelectedIndex = 0;
    }

    private static NoiseSuppressionMode ParseNoiseSuppressionMode(string? value)
    {
        return Enum.TryParse<NoiseSuppressionMode>(value, ignoreCase: true, out var mode)
            ? mode
            : NoiseSuppressionMode.Off;
    }

    private static string GetNoiseSuppressionDisplayName(NoiseSuppressionMode mode)
    {
        return mode switch
        {
            NoiseSuppressionMode.RnNoise => "RNNoise",
            NoiseSuppressionMode.DeepFilterNet => "DeepFilterNet",
            _ => UiText.L("Off_ca7981b4"),
        };
    }

    private void OnVoiceSettingsChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingVoiceControls)
        {
            return;
        }

        if (sender is not Slider slider)
        {
            return;
        }

        _syncingVoiceControls = true;
        try
        {
            SyncVoiceTextBoxFromSlider(slider);
        }
        finally
        {
            _syncingVoiceControls = false;
        }

        PreviewLibraryEffect(slider);
    }

    private void OnVoiceValueTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingVoiceControls || sender is not TextBox textBox)
        {
            return;
        }

        if (!TryParseVoiceValue(textBox.Text, out var value))
        {
            return;
        }

        var slider = GetVoiceSliderForTextBox(textBox);
        if (slider is null)
        {
            return;
        }

        value = Clamp(value, slider.Minimum, slider.Maximum);
        _syncingVoiceControls = true;
        try
        {
            slider.Value = value;
            textBox.Text = ((int)Math.Round(value)).ToString();
        }
        finally
        {
            _syncingVoiceControls = false;
        }

        PreviewLibraryEffect(slider);
    }

    private void PreviewLibraryEffect(Slider slider)
    {
        if (_loadingSettings || _loadingVoicePreset)
        {
            return;
        }

        var effectKey = GetEffectKey(slider);
        if (_previewEffectSlider is not null && _previewEffectSlider != slider)
        {
            ResetLibraryEffectControl(GetEffectKey(_previewEffectSlider));
        }

        _previewEffectSlider = slider;
        _previewEffectKey = effectKey;
        _previewEffectValue = slider.Value;

        ShowPreviewEffectCard(effectKey, _previewEffectValue);
        UpdateVoiceSettingLabels();
        _engine?.UpdateEffectSettings(CreateEffectSettings());
    }

    private void ClearEffectPreview(bool restoreValue)
    {
        if (_previewEffectSlider is not null && restoreValue)
        {
            ResetLibraryEffectControl(GetEffectKey(_previewEffectSlider));
        }

        _previewEffectSlider = null;
        _previewEffectKey = null;
        _previewEffectValue = 0.0;
        if (EffectPreviewHost is not null)
        {
            EffectPreviewHost.Child = null;
            EffectPreviewHost.Visibility = Visibility.Collapsed;
        }

        _engine?.UpdateEffectSettings(CreateEffectSettings());
    }

    private void ShowPreviewEffectCard(string effectKey, double value)
    {
        if (EffectPreviewHost is null)
        {
            return;
        }

        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("Preview_0_935e5ac2", GetEffectDisplayName(effectKey)),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("Temporary_value_0_applied_after_the_current_ch_b0f18f94", (int)Math.Round(value)),
            Opacity = 0.78,
            TextWrapping = TextWrapping.Wrap
        });
        EffectPreviewHost.Child = panel;
        EffectPreviewHost.Visibility = Visibility.Visible;
    }

    private void OnEffectChainDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = UiText.L("Add_to_processing_chain_c0256d5a");
        e.DragUIOverride.IsCaptionVisible = true;
    }

    private async void OnEffectChainDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.Text))
        {
            return;
        }

        var effectKey = await e.DataView.GetTextAsync();
        AddEffectToProcessingChain(effectKey, _effectChainOrder.Count);
    }

    private Dictionary<string, double> CaptureEffectChainYPositions()
    {
        var positions = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (EffectChainCardsPanel is null)
        {
            return positions;
        }

        try
        {
            EffectChainCardsPanel.UpdateLayout();
            foreach (var child in EffectChainCardsPanel.Children.OfType<FrameworkElement>())
            {
                if (child.Tag is not string effectKey || string.IsNullOrWhiteSpace(effectKey))
                {
                    continue;
                }

                var point = child.TransformToVisual(EffectChainCardsPanel)
                    .TransformPoint(new Windows.Foundation.Point(0, 0));
                positions[effectKey] = point.Y;
            }
        }
        catch
        {
            // Animation is optional. A transient layout state must never block chain edits.
        }

        return positions;
    }

    private void AddEffectToProcessingChain(string effectKey, int insertionIndex)
    {
        var slider = GetSliderForEffectKey(effectKey);
        if (EffectChainCardsPanel is null)
        {
            return;
        }

        _pendingEffectChainPreviousYPositions = CaptureEffectChainYPositions();

        var value = string.Equals(_previewEffectKey, effectKey, StringComparison.OrdinalIgnoreCase)
            ? _previewEffectValue
            : slider?.Value ?? GetEffectUiRange(effectKey).DefaultValue;
        var range = GetEffectUiRange(effectKey);
        value = Clamp(value, range.Minimum, range.Maximum);

        var oldIndex = _effectChainOrder.FindIndex(key => string.Equals(key, effectKey, StringComparison.OrdinalIgnoreCase));
        if (oldIndex >= 0)
        {
            _effectChainOrder.RemoveAt(oldIndex);
            if (oldIndex < insertionIndex)
            {
                insertionIndex--;
            }
        }

        insertionIndex = (int)Clamp(insertionIndex, 0, _effectChainOrder.Count);
        _effectChainOrder.Insert(insertionIndex, effectKey);
        _activeEffectValues[effectKey] = value;

        ClearEffectPreview(restoreValue: true);
        if (slider is not null) ResetLibraryEffectControl(effectKey);
        _pendingEffectChainAttentionKey = effectKey;
        _pendingEffectChainAttentionOffsetY = 14.0;
        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void MoveEffectWithinProcessingChain(string effectKey, int insertionIndex)
    {
        var oldIndex = _effectChainOrder.FindIndex(key => string.Equals(key, effectKey, StringComparison.OrdinalIgnoreCase));
        if (oldIndex < 0)
        {
            return;
        }

        _pendingEffectChainPreviousYPositions = CaptureEffectChainYPositions();

        var moveDirection = insertionIndex < oldIndex ? -1.0 : 1.0;
        _effectChainOrder.RemoveAt(oldIndex);
        if (oldIndex < insertionIndex)
        {
            insertionIndex--;
        }
        insertionIndex = (int)Clamp(insertionIndex, 0, _effectChainOrder.Count);
        _effectChainOrder.Insert(insertionIndex, effectKey);
        _pendingEffectChainAttentionKey = effectKey;
        _pendingEffectChainAttentionOffsetY = 18.0 * moveDirection;
        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void RebuildEffectChainCards()
    {
        EndEffectPointerDrag();
        if (EffectChainCardsPanel is null)
        {
            return;
        }

        var previousYPositions = _pendingEffectChainPreviousYPositions;
        var pendingAttentionKey = _pendingEffectChainAttentionKey;
        var pendingAttentionOffset = _pendingEffectChainAttentionOffsetY;

        _activeEffectSliders.Clear();
        _activeEffectTextBoxes.Clear();
        _activeEffectParameterSliders.Clear();
        _activeEffectParameterChoices.Clear();
        _activeEffectParameterToggles.Clear();
        EffectChainCardsPanel.Children.Clear();

        var rebuiltCards = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        foreach (var effectKey in _effectChainOrder.ToList())
        {
            if (!_activeEffectValues.TryGetValue(effectKey, out var value))
            {
                continue;
            }

            var effectCard = CreateActiveEffectCard(effectKey, value);
            EffectChainCardsPanel.Children.Add(effectCard);
            rebuiltCards[effectKey] = effectCard;
        }

        // FLIP-style motion: after the rebuilt chain has its final layout, translate every
        // surviving card from its previous Y position to the new one. Cards pushed by an
        // insertion therefore visibly slide rather than teleport.
        if (previousYPositions is not null && previousYPositions.Count > 0)
        {
            try
            {
                EffectChainCardsPanel.UpdateLayout();
                foreach (var pair in rebuiltCards)
                {
                    if (!previousYPositions.TryGetValue(pair.Key, out var oldY))
                    {
                        continue;
                    }

                    var newPoint = pair.Value.TransformToVisual(EffectChainCardsPanel)
                        .TransformPoint(new Windows.Foundation.Point(0, 0));
                    var offsetY = oldY - newPoint.Y;
                    if (Math.Abs(offsetY) >= 0.5)
                    {
                        _ = AnimateEffectCardShiftAsync(pair.Value, offsetY);
                    }
                }
            }
            catch
            {
                // A layout race only disables the cosmetic animation.
            }
        }

        // A newly inserted card has no previous position, so give only that card the
        // lightweight entrance animation. On reorder, surviving cards already use FLIP.
        if (!string.IsNullOrWhiteSpace(pendingAttentionKey)
            && rebuiltCards.TryGetValue(pendingAttentionKey, out var attentionCard)
            && (previousYPositions is null || !previousYPositions.ContainsKey(pendingAttentionKey)))
        {
            _ = AnimateEffectCardAttentionAsync(attentionCard, pendingAttentionOffset);
        }

        _pendingEffectChainAttentionKey = null;
        _pendingEffectChainPreviousYPositions = null;

        if (EffectChainSummaryText is not null)
        {
            EffectChainSummaryText.Text = UiText.L("0_active_effect_1_66ec0dc4", _effectChainOrder.Count, (_effectChainOrder.Count == 1 ? string.Empty : "s"));
        }
        UpdateEffectChainBypassButton();
    }

    private Border CreateActiveEffectCard(string effectKey, double value)
    {
        var range = GetEffectUiRange(effectKey);
        var rawValue = Clamp(value, VoiceValueMin, VoiceValueMax);
        var sliderValue = Clamp(rawValue, range.Minimum, range.Maximum);
        var enabled = !_bypassedEffectKeys.Contains(effectKey) && !_effectChainBypassed;
        var orderIndex = Math.Max(1, _effectChainOrder.FindIndex(key => string.Equals(key, effectKey, StringComparison.OrdinalIgnoreCase)) + 1);

        var card = new Border
        {
            MinHeight = 62,
            Padding = new Thickness(9, 7, 9, 7),
            CornerRadius = new CornerRadius(8),
            Background = Application.Current.Resources["VoiSee.CardValueBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            BorderThickness = new Thickness(enabled ? 1.0 : 1.0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Opacity = enabled ? 1.0 : 0.56,
            Tag = effectKey
        };

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star), MinWidth = 64 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        var grip = new Grid
        {
            Tag = effectKey,
            Width = 34,
            MinHeight = 48,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        grip.Children.Add(new TextBlock
        {
            Text = "⋮⋮",
            Opacity = 0.58,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        ToolTipService.SetToolTip(grip, EffectDragText("ChainGrip"));
        grip.PointerPressed += OnEffectChainGripPointerPressed;
        grip.PointerMoved += OnEffectDragPointerMoved;
        grip.PointerReleased += OnEffectDragPointerReleased;
        grip.PointerCanceled += OnEffectDragPointerCanceled;
        grip.PointerCaptureLost += OnEffectDragPointerCaptureLost;
        row.Children.Add(grip);

        var numberHost = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(7),
            Background = Application.Current.Resources["VoiSee.PanelBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = orderIndex.ToString(),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(numberHost, 1);
        row.Children.Add(numberHost);

        var iconHost = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(7),
            Background = Application.Current.Resources["VoiSee.PanelBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = GetEffectIconGlyph(effectKey),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(iconHost, 2);
        row.Children.Add(iconHost);

        var titleStack = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(titleStack, GetEffectDisplayName(effectKey) + "\n" + GetEffectParameterLabel(effectKey));
        titleStack.Children.Add(new OverflowMarqueeText
        {
            Text = GetEffectDisplayName(effectKey),
            TextFontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextFontSize = 12.5
        });
        titleStack.Children.Add(new OverflowMarqueeText
        {
            Text = GetEffectParameterLabel(effectKey),
            TextFontSize = 9.5,
            TextOpacity = 0.52
        });
        Grid.SetColumn(titleStack, 3);
        row.Children.Add(titleStack);

        var slider = new Slider
        {
            Minimum = range.Minimum,
            Maximum = range.Maximum,
            Value = sliderValue,
            StepFrequency = 1,
            Tag = effectKey,
            VerticalAlignment = VerticalAlignment.Center,
            Style = Application.Current.Resources["VoiSee.Style.Slider"] as Style
        };
        slider.ValueChanged += OnActiveEffectSliderChanged;
        var sliderHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        sliderHost.Children.Add(slider);
        if (VoiceEffectCatalog.Get(effectKey).IsBipolar)
        {
            sliderHost.Children.Add(new Border
            {
                Width = 1,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Application.Current.Resources["VoiSee.PrimaryTextBrush"] as Brush,
                Opacity = 0.34,
                IsHitTestVisible = false
            });
        }
        Grid.SetColumn(sliderHost, 4);
        row.Children.Add(sliderHost);

        var valueBox = new TextBox
        {
            Text = ((int)Math.Round(rawValue)).ToString(),
            MaxLength = 6,
            Width = 62,
            Height = 30,
            Padding = new Thickness(6, 3, 6, 3),
            TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = effectKey,
            Style = Application.Current.Resources["VoiSee.Style.TextBox"] as Style
        };
        valueBox.TextChanged += OnActiveEffectTextChanged;
        Grid.SetColumn(valueBox, 5);
        row.Children.Add(valueBox);

        var enabledToggle = new ToggleButton
        {
            Tag = effectKey,
            Width = 36,
            Height = 28,
            MinWidth = 0,
            Padding = new Thickness(0),
            Content = "●",
            IsChecked = !_bypassedEffectKeys.Contains(effectKey),
            VerticalAlignment = VerticalAlignment.Center,
            Style = Application.Current.Resources["VoiSee.Style.ToggleButton"] as Style
        };
        ToolTipService.SetToolTip(enabledToggle, UiText.L("Enable_bypass_this_effect_e6acc1c4"));
        enabledToggle.Click += OnActiveEffectBypassClick;
        Grid.SetColumn(enabledToggle, 6);
        row.Children.Add(enabledToggle);

        var deleteButton = new Button
        {
            Content = "×",
            Tag = effectKey,
            Width = 30,
            Height = 28,
            MinWidth = 0,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Style = Application.Current.Resources["VoiSee.Style.Button"] as Style
        };
        ToolTipService.SetToolTip(deleteButton, UiText.L("Remove_effect_4e7556b8"));
        deleteButton.Click += OnRemoveEffectCardClick;
        Grid.SetColumn(deleteButton, 7);
        row.Children.Add(deleteButton);
        var cardContent = new StackPanel { Spacing = 7 };
        cardContent.Children.Add(row);
        var descriptor = VoiceEffectCatalog.Get(effectKey);
        foreach (var parameter in descriptor.Parameters)
            cardContent.Children.Add(CreateEffectParameterControl(effectKey, parameter));
        card.Child = cardContent;

        var insertMarker = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = Application.Current.Resources["VoiSee.CardValueBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            Opacity = 0.78,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Border
            {
                Height = 1,
                Margin = new Thickness(18, 0, 18, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Application.Current.Resources["VoiSee.PrimaryTextBrush"] as Brush,
                Opacity = 0.22
            }
        };

        var flowStack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        flowStack.Children.Add(new Border
        {
            Width = 2,
            Height = 7,
            Background = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            Opacity = 0.45,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        flowStack.Children.Add(insertMarker);
        flowStack.Children.Add(new Border
        {
            Width = 2,
            Height = 7,
            Background = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            Opacity = 0.45,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        flowStack.Children.Add(card);

        var container = new Border
        {
            MinHeight = 110,
            Margin = new Thickness(12, 0, 12, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Tag = effectKey,
            Child = flowStack
        };

        _activeEffectSliders[effectKey] = slider;
        _activeEffectTextBoxes[effectKey] = valueBox;
        return container;
    }

    private FrameworkElement CreateEffectParameterControl(string effectKey, VoiceEffectParameterDescriptor parameter)
    {
        var key = VoiceEffectCatalog.ParameterKey(effectKey, parameter.Id);
        var value = GetActiveEffectParameterValue(key, parameter.DefaultValue);
        var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(110, 0, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        row.Children.Add(new TextBlock
        {
            Text = GetEffectParameterDisplayName(parameter.Id),
            FontSize = 11,
            Opacity = 0.68,
            VerticalAlignment = VerticalAlignment.Center
        });

        if (parameter.Control == VoiceEffectParameterControl.Choice)
        {
            var choice = new ComboBox
            {
                Tag = key,
                MinWidth = 110,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                SelectedIndex = (int)Clamp(Math.Round(value), parameter.Minimum, parameter.Maximum),
                Style = Application.Current.Resources["VoiSee.Style.ComboBox"] as Style
            };
            foreach (var option in parameter.Choices ?? Array.Empty<string>()) choice.Items.Add(GetEffectChoiceDisplayName(option));
            choice.SelectionChanged += OnActiveEffectParameterChoiceChanged;
            Grid.SetColumn(choice, 1);
            Grid.SetColumnSpan(choice, 2);
            row.Children.Add(choice);
            _activeEffectParameterChoices[key] = choice;
        }
        else if (parameter.Control == VoiceEffectParameterControl.Toggle)
        {
            var toggle = new ToggleSwitch
            {
                Tag = key,
                IsOn = value >= .5,
                OnContent = UiText.LanguageCode == "ru" ? "Включено" : "On",
                OffContent = UiText.LanguageCode == "ru" ? "Выключено" : "Off",
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Toggled += OnActiveEffectParameterToggleChanged;
            Grid.SetColumn(toggle, 1);
            Grid.SetColumnSpan(toggle, 2);
            row.Children.Add(toggle);
            _activeEffectParameterToggles[key] = toggle;
            UpdateReverseFragmentControl(toggle.IsOn);
        }
        else
        {
            var valueText = new TextBlock
            {
                Text = Math.Round(value).ToString(),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = key
            };
            var slider = new Slider
            {
                Tag = (key, valueText),
                Minimum = parameter.Minimum,
                Maximum = parameter.Maximum,
                Value = Clamp(value, parameter.Minimum, parameter.Maximum),
                StepFrequency = 1,
                Style = Application.Current.Resources["VoiSee.Style.Slider"] as Style
            };
            slider.ValueChanged += OnActiveEffectParameterSliderChanged;
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);
            Grid.SetColumn(valueText, 2);
            row.Children.Add(valueText);
            _activeEffectParameterSliders[key] = slider;
        }
        return row;
    }

    private double GetActiveEffectParameterValue(string key, double fallback) =>
        _activeEffectValues.TryGetValue(key, out var value) ? value : fallback;

    private void OnActiveEffectParameterSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingEffectCardControls || sender is not Slider { Tag: ValueTuple<string, TextBlock> tag }) return;
        _activeEffectValues[tag.Item1] = e.NewValue;
        tag.Item2.Text = Math.Round(e.NewValue).ToString();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnActiveEffectParameterChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingEffectCardControls || sender is not ComboBox { Tag: string key } choice || choice.SelectedIndex < 0) return;
        _activeEffectValues[key] = choice.SelectedIndex;
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnActiveEffectParameterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingEffectCardControls || sender is not ToggleSwitch { Tag: string key } toggle) return;
        _activeEffectValues[key] = toggle.IsOn ? 1 : 0;
        if (key.Equals(VoiceEffectCatalog.ParameterKey("Reverse", "PhraseMode"), StringComparison.OrdinalIgnoreCase))
            UpdateReverseFragmentControl(toggle.IsOn);
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void UpdateReverseFragmentControl(bool phraseMode)
    {
        var fragmentKey = VoiceEffectCatalog.ParameterKey("Reverse", "Fragment");
        if (_activeEffectParameterSliders.TryGetValue(fragmentKey, out var slider)) slider.IsEnabled = !phraseMode;
    }

    private static string GetEffectParameterDisplayName(string id)
    {
        var russian = UiText.LanguageCode == "ru";
        return id switch
        {
            "Release" => russian ? "Отпускание" : "Release",
            "Ratio" => russian ? "Сжатие" : "Ratio",
            "Attack" => russian ? "Атака" : "Attack",
            "Smoothness" => russian ? "Плавность" : "Smoothness",
            "Resonance" => russian ? "Резонанс" : "Resonance",
            "Frequency" => russian ? "Частота" : "Frequency",
            "Tone" => russian ? "Тон" : "Tone",
            "Rate" => russian ? "Скорость" : "Rate",
            "Delay" => russian ? "Задержка" : "Delay",
            "Feedback" => russian ? "Повторы" : "Feedback",
            "RoomSize" or "Size" => russian ? "Размер" : "Size",
            "Damping" => russian ? "Затухание" : "Damping",
            "Noise" => russian ? "Шум" : "Noise",
            "Resolution" => russian ? "Разрядность" : "Resolution",
            "Motion" => russian ? "Движение" : "Motion",
            "Naturalness" => russian ? "Естественность" : "Naturalness",
            "Tail" => russian ? "Хвост" : "Tail",
            "Fragment" => russian ? "Фрагмент" : "Fragment",
            "PhraseMode" => russian ? "Определять фразу" : "Detect phrase",
            "Metal" => russian ? "Металл" : "Metal",
            "Bandwidth" => russian ? "Полоса" : "Bandwidth",
            "Carrier" => russian ? "Несущая" : "Carrier",
            "Depth" => russian ? "Глубина" : "Depth",
            "Breath" => russian ? "Дыхание" : "Breath",
            "Octave" => russian ? "Октава" : "Octave",
            "Interval" => russian ? "Интервал" : "Interval",
            "Voices" => russian ? "Голоса" : "Voices",
            "Note" => russian ? "Нота" : "Note",
            "Speed" => russian ? "Скорость коррекции" : "Correction speed",
            "Throat" => russian ? "Гортань" : "Throat",
            "Crackle" => russian ? "Треск" : "Crackle",
            "Vowel" => russian ? "Гласная" : "Vowel",
            "Sensitivity" => russian ? "Чувствительность" : "Sensitivity",
            "Shift" => russian ? "Сдвиг" : "Shift",
            "Hold" => russian ? "Удержание" : "Hold",
            "Blur" => russian ? "Размытие" : "Blur",
            "Wear" => russian ? "Износ" : "Wear",
            "Room" => russian ? "Помещение" : "Room",
            _ => id
        };
    }

    private static string GetEffectChoiceDisplayName(string value) => UiText.LanguageCode == "ru" ? value switch
    {
        "Studio" => "Студия", "Bathroom" => "Ванная", "Cathedral" => "Собор", "Tunnel" => "Тоннель", "Canyon" => "Каньон", _ => value
    } : value;

    private async Task AnimateEffectCardShiftAsync(Border container, double startOffsetY)
    {
        try
        {
            var transform = new TranslateTransform { Y = startOffsetY };
            container.RenderTransform = transform;

            const int steps = 12;
            for (var step = 1; step <= steps; step++)
            {
                var progress = step / (double)steps;
                var eased = 1.0 - Math.Pow(1.0 - progress, 3.0);
                transform.Y = startOffsetY * (1.0 - eased);
                await Task.Delay(16);
            }

            transform.Y = 0.0;
            container.RenderTransform = null;
        }
        catch
        {
            container.RenderTransform = null;
        }
    }

    private async Task AnimateEffectCardAttentionAsync(Border container, double startOffsetY)
    {
        try
        {
            var transform = new TranslateTransform { Y = startOffsetY };
            container.RenderTransform = transform;
            container.Opacity = 0.68;

            const int steps = 9;
            for (var step = 1; step <= steps; step++)
            {
                var progress = step / (double)steps;
                var eased = 1.0 - Math.Pow(1.0 - progress, 3.0);
                transform.Y = startOffsetY * (1.0 - eased);
                container.Opacity = 0.68 + 0.32 * eased;
                await Task.Delay(18);
            }

            transform.Y = 0.0;
            container.Opacity = 1.0;
            await Task.Delay(55);

            // Small settle motion makes reorder perceptible without flashing a color.
            transform.Y = -Math.Sign(startOffsetY) * 2.0;
            await Task.Delay(35);
            transform.Y = 0.0;
            container.RenderTransform = null;
        }
        catch
        {
            container.Opacity = 1.0;
            container.RenderTransform = null;
        }
    }

    private static string GetEffectIconGlyph(string effectKey)
    {
        return effectKey switch
        {
            "VoiceGain" => "◖",
            "Gate" => "⊣",
            "Compressor" => "≋",
            "Pitch" => "♫",
            "Formant" => "◫",
            "Bass" => "◒",
            "Treble" => "◓",
            "Distortion" => "ϟ",
            "Robot" => "▦",
            "Tremolo" => "∿",
            "Echo" => "↻",
            "Reverb" => "◇",
            "Radio" => "▣",
            "BitCrusher" => "▥",
            "Alien" => "◉",
            "Chorus" => "≋",
            "Flanger" => "⌁",
            "Phaser" => "◌",
            "Vibrato" => "≈",
            "Doubler" => "◫",
            "RingMod" => "⊗",
            "Chipmunk" => "🐿",
            "Giant" => "♜",
            "Ghost" => "♧",
            "Stutter" => "▥",
            "Wobbly" => "〰",
            "GenderMale" => "♂",
            "GenderFemale" => "♀",
            "Possessed" => "☠",
            "Megaphone" => "📣",
            "Helicopter" => "✣",
            "Cyborg" => "⚙",
            "BrokenRadio" => "📻",
            "Vocoder" => "▤",
            "Telephone" => "☎",
            "Underwater" => "≋",
            "Whisper" => "♨",
            "Nasal" => "◭",
            "Hollow" => "○",
            "Overdrive" => "➤",
            "Fuzz" => "▰",
            "Octaver" => "Ⅷ",
            "Harmonizer" => "♬",
            "Ensemble" => "≡",
            "Space" => "✦",
            "Cave" => "◈",
            "Reverse" => "◀",
            "Granular" => "⠿",
            "Synth" => "⌁",
            "Resonator" => "◎",
            "AutoTune" => "♯",
            "Monotone" => "━",
            "Growl" => "♜",
            "VocalFry" => "≋",
            "Chopper" => "▥",
            "VowelMorph" => "A↔",
            "AutoWah" => "◒",
            "FrequencyShift" => "⇅",
            "SpectralFreeze" => "❄",
            "SpectralBlur" => "◌",
            "Glitch" => "⌁",
            "BadConnection" => "⌁",
            "Cassette" => "▣",
            "Shimmer" => "✧",
            "Mutation" => "⟲",
            "Environment" => "⌂",
            _ => "●"
        };
    }

    private static string GetEffectParameterLabel(string effectKey)
    {
        return effectKey switch
        {
            "VoiceGain" => UiText.L("Gain_4e125a3e"),
            "Gate" => UiText.L("Threshold_0da627ad"),
            "Compressor" => UiText.L("Intensity_a6d01dcf"),
            "Pitch" => UiText.L("Pitch_6af11cc5"),
            "Formant" => UiText.L("Formant_5f2de693"),
            "Bass" => UiText.L("Low_tone_de35be70"),
            "Treble" => UiText.L("High_tone_152749c6"),
            "Distortion" => UiText.L("Drive_6312b4b9"),
            "Robot" => UiText.L("Amount_49e96d7c"),
            "Tremolo" => UiText.L("Depth_f1dbc339"),
            "Echo" => UiText.L("Amount_49e96d7c"),
            "Reverb" => UiText.L("Mix_dce6eb44"),
            "Radio" => UiText.L("Amount_49e96d7c"),
            "BitCrusher" => UiText.L("Amount_49e96d7c"),
            "Alien" => UiText.L("Amount_49e96d7c"),
            "Chorus" => UiText.L("Depth_f1dbc339"),
            "Flanger" => UiText.L("Depth_f1dbc339"),
            "Phaser" => UiText.L("Depth_f1dbc339"),
            "Vibrato" => UiText.L("Depth_f1dbc339"),
            "Doubler" => UiText.L("Amount_49e96d7c"),
            "RingMod" => UiText.L("Amount_49e96d7c"),
            "Chipmunk" => UiText.L("Amount_49e96d7c"),
            "Giant" => UiText.L("Amount_49e96d7c"),
            "Ghost" => UiText.L("Amount_49e96d7c"),
            "Stutter" => UiText.L("Amount_49e96d7c"),
            "Wobbly" => UiText.L("Amount_49e96d7c"),
            "GenderMale" => UiText.L("Transformation_cf2a6337"),
            "GenderFemale" => UiText.L("Transformation_cf2a6337"),
            "Possessed" => UiText.L("Intensity_a6d01dcf"),
            "Megaphone" => UiText.L("Intensity_a6d01dcf"),
            "Helicopter" => UiText.L("Rotor_f214fc83"),
            "Cyborg" => UiText.L("Intensity_a6d01dcf"),
            "BrokenRadio" => UiText.L("Damage_0c874f58"),
            "Vocoder" => UiText.L("Intensity_a6d01dcf"),
            "Telephone" or "Nasal" or "Hollow" => UiText.L("Amount_49e96d7c"),
            "Underwater" or "Whisper" or "Ensemble" or "Space" or "Cave" => UiText.L("Mix_dce6eb44"),
            "Overdrive" or "Fuzz" => UiText.L("Drive_6312b4b9"),
            "Octaver" or "Harmonizer" => UiText.L("Transformation_cf2a6337"),
            "Reverse" or "Granular" or "Synth" or "Resonator" => UiText.L("Intensity_a6d01dcf"),
            "AutoTune" or "Monotone" => UiText.L("Transformation_cf2a6337"),
            "Growl" or "VocalFry" or "Chopper" or "VowelMorph" or "AutoWah" or "FrequencyShift"
                or "SpectralFreeze" or "SpectralBlur" or "Glitch" or "BadConnection" or "Cassette" or "Shimmer" or "Mutation" or "Environment" => UiText.L("Intensity_a6d01dcf"),
            _ => UiText.L("Amount_49e96d7c")
        };
    }

    private void OnActiveEffectSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingEffectCardControls || sender is not Slider { Tag: string effectKey } slider)
        {
            return;
        }

        _activeEffectValues[effectKey] = slider.Value;
        if (_activeEffectTextBoxes.TryGetValue(effectKey, out var valueBox))
        {
            _syncingEffectCardControls = true;
            try
            {
                valueBox.Text = ((int)Math.Round(slider.Value)).ToString();
            }
            finally
            {
                _syncingEffectCardControls = false;
            }
        }

        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnActiveEffectTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingEffectCardControls || sender is not TextBox { Tag: string effectKey } valueBox)
        {
            return;
        }

        if (!double.TryParse(valueBox.Text.Trim(), out var value))
        {
            return;
        }

        var range = GetEffectUiRange(effectKey);
        value = Clamp(value, VoiceValueMin, VoiceValueMax);
        _activeEffectValues[effectKey] = value;
        if (_activeEffectSliders.TryGetValue(effectKey, out var slider))
        {
            _syncingEffectCardControls = true;
            try
            {
                slider.Value = Clamp(value, range.Minimum, range.Maximum);
                valueBox.Text = ((int)Math.Round(value)).ToString();
            }
            finally
            {
                _syncingEffectCardControls = false;
            }
        }

        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnRemoveEffectCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string effectKey })
        {
            return;
        }

        RemoveEffectFromProcessingChain(effectKey);
    }

    private void RemoveEffectFromProcessingChain(string effectKey)
    {
        if (_effectChainOrder.RemoveAll(key => string.Equals(key, effectKey, StringComparison.OrdinalIgnoreCase)) == 0) return;
        _activeEffectValues.Remove(effectKey);
        foreach (var parameter in VoiceEffectCatalog.Get(effectKey).Parameters)
            _activeEffectValues.Remove(VoiceEffectCatalog.ParameterKey(effectKey, parameter.Id));
        _bypassedEffectKeys.Remove(effectKey);
        if (string.Equals(_previewEffectKey, effectKey, StringComparison.OrdinalIgnoreCase)) ClearEffectPreview(restoreValue: true);
        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnClearEffectChainClick(object sender, RoutedEventArgs e)
    {
        ClearEffectPreview(restoreValue: true);
        _effectChainOrder.Clear();
        _activeEffectValues.Clear();
        _bypassedEffectKeys.Clear();
        _effectChainBypassed = false;
        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
        AppendLog("Voice processing chain cleared.");
    }

    private void OnActiveEffectBypassClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string effectKey } toggle)
        {
            return;
        }

        if (toggle.IsChecked == true)
        {
            _bypassedEffectKeys.Remove(effectKey);
        }
        else
        {
            _bypassedEffectKeys.Add(effectKey);
        }

        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void OnBypassEffectChainClick(object sender, RoutedEventArgs e)
    {
        _effectChainBypassed = !_effectChainBypassed;
        RebuildEffectChainCards();
        _lastAppliedVoicePresetName = null;
        ScheduleVoiceSettingsApply();
    }

    private void UpdateEffectChainBypassButton()
    {
        if (BypassEffectChainButton is null)
        {
            return;
        }

        BypassEffectChainButton.Content = _effectChainBypassed ? UiText.L("Enable_Chain_8c3ba89a") : UiText.L("Bypass_All_17060eb6");
    }

    private void OnEffectChainVerticalWheel(object sender, PointerRoutedEventArgs e)
    {
        // Native ScrollView owns wheel input in 12.3.3.
    }

    private void OnEffectLibraryPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        // Native ListView owns wheel input in 12.3.3.
    }

    private void OnVoicePresetListPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        // Native ListView owns wheel input in 12.3.3.
    }

    private void OnVoicePresetSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        _voicePresetSearchText = VoicePresetSearchBox?.Text?.Trim() ?? string.Empty;
        RebuildVoicePresetButtons();
    }

    private void OnAddEffectFromLibraryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string effectKey })
        {
            return;
        }

        AddEffectToProcessingChain(effectKey, _effectChainOrder.Count);
    }

    private void OnEffectLibraryFilterSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: ComboBoxItem { Tag: string filter } })
        {
            _effectLibraryFilter = filter;
            ApplyEffectLibraryFilter();
        }
    }

    private void OnEffectLibrarySearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyEffectLibraryFilter();
    }

    private void OnEffectLibraryFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string filter })
        {
            _effectLibraryFilter = filter;
            ApplyEffectLibraryFilter();
        }
    }

    private void BuildEffectLibraryList()
    {
        if (EffectLibraryListView is null)
        {
            return;
        }

        EffectLibraryListView.Items.Clear();
        EffectLibraryListView.Items.Add(CreateEffectLibrarySection("Utility", "VoiceGain"));
        EffectLibraryListView.Items.Add(CreateEffectLibrarySection("Dynamics", "Gate", "Compressor"));
        EffectLibraryListView.Items.Add(CreateEffectLibrarySection("Tone", "Pitch", "Formant", "Bass", "Treble", "Telephone", "Nasal", "Hollow", "AutoTune", "Monotone", "VowelMorph", "FrequencyShift"));
        EffectLibraryListView.Items.Add(CreateEffectLibrarySection("Space", "Tremolo", "Echo", "Reverb", "Chorus", "Flanger", "Vibrato", "Doubler", "Cave", "Shimmer", "SpectralBlur", "Environment"));
        EffectLibraryListView.Items.Add(CreateEffectLibrarySection("Special", "Distortion", "Robot", "BitCrusher", "Alien", "RingMod", "Stutter", "Wobbly", "Megaphone", "Helicopter", "Cyborg", "Vocoder", "Underwater", "Whisper", "Fuzz", "Octaver", "Harmonizer", "Reverse", "Synth", "Resonator", "Growl", "VocalFry", "AutoWah", "Glitch"));
        ApplyEffectLibraryFilter();
    }

    private StackPanel CreateEffectLibrarySection(string category, params string[] effectKeys)
    {
        var section = new StackPanel
        {
            Tag = category,
            Spacing = 7,
            Margin = new Thickness(0, 0, 0, 7),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = UiText.CategoryName(category),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 13
        });
        header.Children.Add(new TextBlock
        {
            Text = "⌃",
            HorizontalAlignment = HorizontalAlignment.Right,
            FontSize = 11,
            Opacity = 0.55
        });
        section.Children.Add(header);

        var cardsGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        foreach (var effectKey in effectKeys) cardsGrid.Children.Add(CreateEffectLibraryCard(effectKey));
        cardsGrid.SizeChanged += (_, _) => LayoutLocalizedEffectLibrary(cardsGrid);
        LayoutLocalizedEffectLibrary(cardsGrid);

        section.Children.Add(cardsGrid);
        return section;
    }

    private Border CreateEffectLibraryCard(string effectKey)
    {
        var card = new Border
        {
            Tag = effectKey,
            MinHeight = 74,
            Padding = new Thickness(9, 8, 9, 8),
            CornerRadius = Application.Current.Resources["VoiSee.CornerRadius.Medium"] is CornerRadius radius ? radius : new CornerRadius(8),
            Background = Application.Current.Resources["VoiSee.CardValueBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.CardValueBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var grip = new Grid
        {
            Tag = effectKey,
            Width = 32,
            MinHeight = 46,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        grip.Children.Add(new TextBlock
        {
            Text = "⋮⋮",
            Opacity = 0.55,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        ToolTipService.SetToolTip(grip, EffectDragText("LibraryGrip"));
        grip.PointerPressed += OnEffectLibraryGripPointerPressed;
        grip.PointerMoved += OnEffectDragPointerMoved;
        grip.PointerReleased += OnEffectDragPointerReleased;
        grip.PointerCanceled += OnEffectDragPointerCanceled;
        grip.PointerCaptureLost += OnEffectDragPointerCaptureLost;
        row.Children.Add(grip);

        var iconHost = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(7),
            Background = Application.Current.Resources["VoiSee.PanelBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = GetEffectIconGlyph(effectKey),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(iconHost, 1);
        row.Children.Add(iconHost);

        var textStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(textStack, GetEffectDisplayName(effectKey) + "\n" + GetEffectLibraryDescription(effectKey));
        textStack.Children.Add(new OverflowMarqueeText
        {
            Text = GetEffectDisplayName(effectKey),
            TextFontSize = 12.5,
            TextFontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        textStack.Children.Add(new OverflowMarqueeText
        {
            Text = GetEffectLibraryDescription(effectKey),
            TextFontSize = 9.5,
            TextOpacity = 0.55
        });
        Grid.SetColumn(textStack, 2);
        row.Children.Add(textStack);

        var addButton = new Button
        {
            Content = UiText.L("Add_9fd728c6"),
            Tag = effectKey,
            MinWidth = 46,
            Height = 30,
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Style = Application.Current.Resources["VoiSee.Style.Button"] as Style
        };
        addButton.Click += OnAddEffectFromLibraryClick;
        Grid.SetColumn(addButton, 3);
        row.Children.Add(addButton);

        card.Child = row;
        return card;
    }

    private static string GetEffectLibraryDescription(string effectKey)
    {
        return effectKey switch
        {
            "VoiceGain" => UiText.L("Input_level_before_effects_93eb7327"),
            "Gate" => UiText.L("Remove_signal_below_threshold_b167171f"),
            "Compressor" => UiText.L("Control_peaks_and_dynamics_ea523678"),
            "Pitch" => UiText.L("Shift_the_pitch_of_your_voice_e895a11b"),
            "Formant" => UiText.L("Change_vocal_tone_character_7aceea51"),
            "Bass" => UiText.L("Boost_or_cut_low_frequencies_cd6b5b2c"),
            "Treble" => UiText.L("Boost_or_cut_high_frequencies_c307dce1"),
            "Tremolo" => UiText.L("Rhythmic_volume_modulation_02ec20f8"),
            "Echo" => UiText.L("Add_repeating_echo_6f61e1c1"),
            "Reverb" => UiText.L("Add_space_and_ambience_80917e39"),
            "Distortion" => UiText.L("Add_grit_and_harmonic_edge_493e953e"),
            "Robot" => UiText.L("Robotic_metallic_character_8bf93e26"),
            "Radio" => UiText.L("Broadcast_and_radio_character_5f9f873a"),
            "BitCrusher" => UiText.L("Lo_fi_digital_degradation_8d5300b0"),
            "Alien" => UiText.L("Otherworldly_vocal_effect_231eeca1"),
            "Chorus" => UiText.L("Wide_layered_modulation_c3d1b638"),
            "Flanger" => UiText.L("Sweeping_jet_like_resonance_6f8edc16"),
            "Phaser" => UiText.L("Smooth_moving_phase_notches_19f35ed0"),
            "Vibrato" => UiText.L("Periodic_pitch_wobble_498bd78a"),
            "Doubler" => UiText.L("Add_a_short_second_voice_layer_2f163be8"),
            "RingMod" => UiText.L("Metallic_carrier_modulation_f0fee01a"),
            "Chipmunk" => UiText.L("Squeaky_high_cartoon_voice_fceff067"),
            "Giant" => UiText.L("Huge_low_cartoon_voice_2beedba9"),
            "Ghost" => UiText.L("Wavering_spectral_echo_94122a61"),
            "Stutter" => UiText.L("Hard_rhythmic_voice_chopping_6eb6d91d"),
            "Wobbly" => UiText.L("Woozy_unstable_pitch_wobble_ce9cf8de"),
            "GenderMale" => UiText.L("Lower_pitch_plus_shifted_vocal_resonances_d7e7fadc"),
            "GenderFemale" => UiText.L("Raised_pitch_plus_shifted_vocal_resonances_6812020c"),
            "Possessed" => UiText.L("Low_delayed_voice_layer_with_dark_modulation_6ba78838"),
            "Megaphone" => UiText.L("Aggressive_narrow_band_amplified_speaker_c77b86c9"),
            "Helicopter" => UiText.L("Hard_rotor_like_rhythmic_voice_chopping_4503985e"),
            "Cyborg" => UiText.L("Metallic_carrier_with_digital_articulation_343a5427"),
            "BrokenRadio" => UiText.L("Damaged_radio_band_dropouts_and_crackle_e8abd8e5"),
            "Vocoder" => UiText.L("Multiband_speech_envelopes_driving_a_synth_car_e3ccfadd"),
            "Telephone" => UiText.L("EffectDescription_Telephone"),
            "Underwater" => UiText.L("EffectDescription_Underwater"),
            "Whisper" => UiText.L("EffectDescription_Whisper"),
            "Nasal" => UiText.L("EffectDescription_Nasal"),
            "Hollow" => UiText.L("EffectDescription_Hollow"),
            "Overdrive" => UiText.L("EffectDescription_Overdrive"),
            "Fuzz" => UiText.L("EffectDescription_Fuzz"),
            "Octaver" => UiText.L("EffectDescription_Octaver"),
            "Harmonizer" => UiText.L("EffectDescription_Harmonizer"),
            "Ensemble" => UiText.L("EffectDescription_Ensemble"),
            "Space" => UiText.L("EffectDescription_Space"),
            "Cave" => UiText.L("EffectDescription_Cave"),
            "Reverse" => UiText.L("EffectDescription_Reverse"),
            "Granular" => UiText.L("EffectDescription_Granular"),
            "Synth" => UiText.L("EffectDescription_Synth"),
            "Resonator" => UiText.L("EffectDescription_Resonator"),
            "AutoTune" => UiText.L("EffectDescription_AutoTune"),
            "Monotone" => UiText.L("EffectDescription_Monotone"),
            "Growl" => UiText.L("EffectDescription_Growl"),
            "VocalFry" => UiText.L("EffectDescription_VocalFry"),
            "Chopper" => UiText.L("EffectDescription_Chopper"),
            "VowelMorph" => UiText.L("EffectDescription_VowelMorph"),
            "AutoWah" => UiText.L("EffectDescription_AutoWah"),
            "FrequencyShift" => UiText.L("EffectDescription_FrequencyShift"),
            "SpectralFreeze" => UiText.L("EffectDescription_SpectralFreeze"),
            "SpectralBlur" => UiText.L("EffectDescription_SpectralBlur"),
            "Glitch" => UiText.L("EffectDescription_Glitch"),
            "BadConnection" => UiText.L("EffectDescription_BadConnection"),
            "Cassette" => UiText.L("EffectDescription_Cassette"),
            "Shimmer" => UiText.L("EffectDescription_Shimmer"),
            "Mutation" => UiText.L("EffectDescription_Mutation"),
            "Environment" => UiText.L("EffectDescription_Environment"),
            _ => string.Empty
        };
    }

    private void ApplyEffectLibraryFilter()
    {
        if (EffectLibraryListView is null)
        {
            return;
        }

        var search = EffectLibrarySearchBox?.Text?.Trim() ?? string.Empty;
        foreach (var sectionElement in EffectLibraryListView.Items)
        {
            if (sectionElement is not StackPanel section || section.Tag is not string sectionCategory)
            {
                continue;
            }

            var anyVisible = false;
            foreach (var card in EnumerateEffectLibraryCards(section))
            {
                var effectKey = card.Tag as string ?? string.Empty;
                var categoryMatch = string.Equals(_effectLibraryFilter, "All", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(GetEffectLibraryCategory(effectKey), _effectLibraryFilter, StringComparison.OrdinalIgnoreCase);
                var searchMatch = string.IsNullOrWhiteSpace(search)
                    || GetEffectDisplayName(effectKey).Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || GetEffectLibraryCategory(effectKey).Contains(search, StringComparison.CurrentCultureIgnoreCase);
                var visible = categoryMatch && searchMatch;
                card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                anyVisible |= visible;
            }

            var sectionSelected = string.Equals(_effectLibraryFilter, "All", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sectionCategory, _effectLibraryFilter, StringComparison.OrdinalIgnoreCase);
            section.Visibility = anyVisible && sectionSelected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static IEnumerable<Border> EnumerateEffectLibraryCards(DependencyObject root)
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Border border && border.Tag is string)
            {
                yield return border;
            }

            foreach (var nested in EnumerateEffectLibraryCards(child))
            {
                yield return nested;
            }
        }
    }

    private static string GetEffectLibraryCategory(string effectKey)
    {
        return effectKey switch
        {
            "VoiceGain" => "Utility",
            "Gate" or "Compressor" => "Dynamics",
            "Pitch" or "Formant" or "Bass" or "Treble" or "Telephone" or "Nasal" or "Hollow"
                or "AutoTune" or "Monotone" or "VowelMorph" or "FrequencyShift" => "Tone",
            "Echo" or "Reverb" or "Tremolo" or "Chorus" or "Flanger" or "Phaser" or "Vibrato" or "Doubler"
                or "Ensemble" or "Space" or "Cave" or "Shimmer" or "SpectralBlur" or "Environment" => "Space",
            _ => "Special"
        };
    }

    private double GetActiveEffectValue(string effectKey)
    {
        return _activeEffectValues.TryGetValue(effectKey, out var value)
            ? value
            : GetEffectUiRange(effectKey).DefaultValue;
    }

    private double GetLibraryEffectValue(string effectKey)
    {
        var slider = GetSliderForEffectKey(effectKey);
        return slider?.Value ?? GetEffectUiRange(effectKey).DefaultValue;
    }

    private double GetEffectiveEffectValue(string effectKey)
    {
        if (string.Equals(_previewEffectKey, effectKey, StringComparison.OrdinalIgnoreCase))
        {
            return _previewEffectValue;
        }

        return GetActiveEffectValue(effectKey);
    }

    private bool IsEffectEnabledInSignalPath(string effectKey)
    {
        if (_effectChainBypassed)
        {
            return false;
        }

        return (_activeEffectValues.ContainsKey(effectKey) && !_bypassedEffectKeys.Contains(effectKey))
            || string.Equals(_previewEffectKey, effectKey, StringComparison.OrdinalIgnoreCase);
    }

    private void ResetLibraryEffectControl(string effectKey)
    {
        var slider = GetSliderForEffectKey(effectKey);
        var textBox = slider is null ? null : GetVoiceTextBoxForSlider(slider);
        if (slider is null || textBox is null)
        {
            return;
        }

        SetVoiceControl(slider, textBox, GetEffectUiRange(effectKey).DefaultValue);
    }

    private void ResetAllLibraryEffectControls()
    {
        foreach (var effectKey in KnownVoiceEffectKeys)
        {
            ResetLibraryEffectControl(effectKey);
        }
    }

    private void LoadStoredEffectChain()
    {
        _effectChainOrder.Clear();
        _activeEffectValues.Clear();
        _bypassedEffectKeys.Clear();
        _effectChainBypassed = false;

        var storedOrder = _settings.ActiveVoiceEffectOrder ?? new List<string>();
        var storedValues = _settings.ActiveVoiceEffectValues ?? new Dictionary<string, double>();
        foreach (var effectKey in storedOrder)
        {
            if (!KnownVoiceEffectKeys.Contains(effectKey, StringComparer.OrdinalIgnoreCase)
                || _effectChainOrder.Contains(effectKey, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var range = GetEffectUiRange(effectKey);
            var value = storedValues.TryGetValue(effectKey, out var storedValue)
                ? Clamp(storedValue, VoiceValueMin, VoiceValueMax)
                : range.DefaultValue;
            _effectChainOrder.Add(effectKey);
            _activeEffectValues[effectKey] = value;
            foreach (var parameter in VoiceEffectCatalog.Get(effectKey).Parameters)
            {
                var key = VoiceEffectCatalog.ParameterKey(effectKey, parameter.Id);
                _activeEffectValues[key] = storedValues.TryGetValue(key, out var storedParameter) && double.IsFinite(storedParameter)
                    ? Clamp(storedParameter, VoiceValueMin, VoiceValueMax)
                    : parameter.DefaultValue;
            }
        }

        _bypassedEffectKeys.UnionWith((_settings.ActiveVoiceBypassedEffects ?? new()).Where(id => _effectChainOrder.Contains(id)));
        _effectChainBypassed = _settings.ActiveVoiceChainBypassed;
        RebuildEffectChainCards();
    }

    private static (double Minimum, double Maximum, double DefaultValue) GetEffectUiRange(string effectKey)
    {
        var effect = VoiceEffectCatalog.Get(effectKey);
        return (effect.Minimum, effect.Maximum, effect.DefaultValue);
    }

    private static double ToLegacyEffectValue(string effectKey, double uiValue)
    {
        return effectKey switch
        {
            "Gate" => Clamp(uiValue, 0, 100) - 100.0,
            "Compressor" => Clamp(uiValue, 0, 200) - 100.0,
            _ => uiValue
        };
    }

    private static double FromLegacyEffectValue(string effectKey, double legacyValue)
    {
        var range = GetEffectUiRange(effectKey);
        var uiValue = effectKey switch
        {
            "Gate" => legacyValue + 100.0,
            "Compressor" => legacyValue + 100.0,
            "Robot" or "Echo" or "Radio" or "Alien" or "Distortion" or "Tremolo" or "Reverb" or "BitCrusher"
                or "Chorus" or "Flanger" or "Phaser" or "Vibrato" or "Doubler" or "RingMod"
                or "Chipmunk" or "Giant" or "Ghost" or "Stutter" or "Wobbly"
                or "GenderMale" or "GenderFemale" or "Possessed" or "Megaphone" or "Helicopter" or "Cyborg" or "BrokenRadio" or "Vocoder"
                or "Telephone" or "Underwater" or "Whisper" or "Nasal" or "Hollow" or "Overdrive" or "Fuzz"
                or "Octaver" or "Harmonizer" or "Ensemble" or "Space" or "Cave" or "Reverse" or "Granular" or "Synth" or "Resonator" => Math.Max(0.0, legacyValue),
            _ => legacyValue
        };
        return Clamp(uiValue, range.Minimum, range.Maximum);
    }

    private static string GetEffectKey(Slider slider)
    {
        return slider.Name.EndsWith("Slider", StringComparison.Ordinal)
            ? slider.Name[..^"Slider".Length].Replace("Threshold", string.Empty)
            : slider.Name;
    }

    private Slider? GetSliderForEffectKey(string effectKey)
    {
        return effectKey switch
        {
            "VoiceGain" => VoiceGainSlider, "Gate" => GateThresholdSlider, "Compressor" => CompressorThresholdSlider,
            "Pitch" => PitchSlider, "Formant" => FormantSlider, "Bass" => BassSlider, "Treble" => TrebleSlider,
            "Distortion" => DistortionSlider, "Robot" => RobotSlider, "Tremolo" => TremoloSlider,
            "Echo" => EchoSlider, "Reverb" => ReverbSlider, "Radio" => RadioSlider,
            "BitCrusher" => BitCrusherSlider, "Alien" => AlienSlider,
            "Chorus" => ChorusSlider, "Flanger" => FlangerSlider, "Phaser" => PhaserSlider,
            "Vibrato" => VibratoSlider, "Doubler" => DoublerSlider, "RingMod" => RingModSlider,
            "Chipmunk" => ChipmunkSlider, "Giant" => GiantSlider, "Ghost" => GhostSlider,
            "Stutter" => StutterSlider, "Wobbly" => WobblySlider,
            "GenderMale" => GenderMaleSlider, "GenderFemale" => GenderFemaleSlider,
            "Possessed" => PossessedSlider, "Megaphone" => MegaphoneSlider, "Helicopter" => HelicopterSlider,
            "Cyborg" => CyborgSlider, "BrokenRadio" => BrokenRadioSlider, "Vocoder" => VocoderSlider, _ => null
        };
    }

    private static string GetEffectDisplayName(string effectKey) => UiText.EffectName(effectKey);

    private void ScheduleVoiceSettingsApply()
    {
        if (_loadingSettings || _loadingVoicePreset)
        {
            return;
        }

        _voiceSettingsApplyTimer.Stop();
        _voiceSettingsApplyTimer.Start();
    }

    private void OnVoiceSettingsApplyTimerTick(object? sender, object e)
    {
        _voiceSettingsApplyTimer.Stop();
        ApplyLiveSettings("voice setting changed");
    }

    private void OnToggleVoiceMonitorClick(object sender, RoutedEventArgs e)
    {
        _voiceMonitorEnabled = !_voiceMonitorEnabled;
        UpdateVoiceMonitorButton();
        ApplyLiveSettings(_voiceMonitorEnabled ? "voice monitor enabled" : "voice monitor disabled");
        if (_engine is not null)
        {
            AppendLog($"Voice monitor route: {(_engine.VoiceMonitorRouteEnabled ? "connected" : "hard disconnected")}");
        }
    }

    private void OnTimelineHostPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (BlockSoundBoardPlaybackIfSceneActive()) return;
        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        if (!status.IsActive)
        {
            return;
        }

        _timelineUserDragging = true;
        TimelineHost.CapturePointer(e.Pointer);
        SeekSoundToPointer(e);
    }

    private void OnTimelineHostPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_timelineUserDragging)
        {
            return;
        }

        SeekSoundToPointer(e);
    }

    private void OnTimelineHostPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_timelineUserDragging)
        {
            return;
        }

        SeekSoundToPointer(e);
        _timelineUserDragging = false;
        TimelineHost.ReleasePointerCapture(e.Pointer);
        UpdateTimeline();
    }

    private void OnTimelineHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTimeline();

    private void SeekSoundToPointer(PointerRoutedEventArgs e)
    {
        if (_engine is null || TimelineHost.ActualWidth <= 1)
        {
            return;
        }

        var point = e.GetCurrentPoint(TimelineHost).Position;
        var ratio = Math.Max(0, Math.Min(1, point.X / TimelineHost.ActualWidth));
        var seconds = ratio * _timelineMaximumSeconds;
        _engine.SeekSound(seconds);
        SetTimelineVisual(seconds, _timelineMaximumSeconds);
        CurrentTimeTextBlock.Text = FormatTime(seconds);
    }

    private string? _lastSoundPlaybackError;
    private void OnTimelineTimerTick(object? sender, object e)
    {
        var playbackError = _engine?.SoundPlaybackError;
        if (playbackError is not null && playbackError != _lastSoundPlaybackError)
        { _lastSoundPlaybackError = playbackError; AppendLog("Sound decoder error: " + playbackError); }
        if (playbackError is null) _lastSoundPlaybackError = null;
        if (_windowHiddenToTray) return;
        if (MainTabView.SelectedItem is TabViewItem tab)
        {
            if (ReferenceEquals(tab.Content, SoundBoardTabRoot)) UpdateTimeline();
            else if (ReferenceEquals(tab.Content, ScenesTabRoot)) UpdateSceneTimelines();
        }
    }

    private void UpdateTimeline()
    {
        if (TimelineHost is null)
        {
            return;
        }

        // Sound Editor preview is an isolated overlay. It must never drive the
        // main SoundBoard transport timeline while the dialog is previewing.
        if (_suppressSoundBoardTimelineForEditorPreview)
        {
            return;
        }

        UpdateSoundBoardSceneLockState();
        if (IsSceneActive)
        {
            _timelineMaximumSeconds = 1;
            if (!_timelineUserDragging)
            {
                SetTimelineVisual(0, 1);
                CurrentTimeTextBlock.Text = "00:00";
            }

            TotalTimeTextBlock.Text = "00:00";
            TransportStatusTextBlock.Text = UiText.L("Scene_active_SoundBoard_locked_583189ba");
            PlayPauseButton.Content = "";
            TimelineHost.Opacity = 0.28;
            return;
        }

        var status = _engine?.GetSoundStatus() ?? SoundboardStatus.Empty;
        var max = Math.Max(1, status.DurationSeconds);
        _timelineMaximumSeconds = max;

        if (!_timelineUserDragging)
        {
            SetTimelineVisual(status.CurrentSeconds, max);
            CurrentTimeTextBlock.Text = FormatTime(status.CurrentSeconds);
        }

        TotalTimeTextBlock.Text = FormatTime(status.DurationSeconds);
        if (status.IsActive)
        {
            var title = string.IsNullOrWhiteSpace(_currentSoundDisplayName) ? UiText.L("sound_dd29442d") : _currentSoundDisplayName;
            TransportStatusTextBlock.Text = status.IsPaused
                ? UiText.L("paused_0_22bf79f6", title)
                : UiText.L("playing_0_4f38e793", title);
        }
        else
        {
            TransportStatusTextBlock.Text = UiText.L("No_sound_0c08def0");
        }
        PlayPauseButton.Content = status.IsActive && !status.IsPaused ? "\uE769" : "\uE768";
        TimelineHost.Opacity = status.IsActive ? 1.0 : 0.45;
    }

    private void SetTimelineVisual(double currentSeconds, double durationSeconds)
    {
        if (TimelineHost is null || TimelineFill is null || TimelineThumbTransform is null)
        {
            return;
        }

        var width = Math.Max(0, TimelineHost.ActualWidth);
        var duration = Math.Max(1, durationSeconds);
        var ratio = Math.Max(0, Math.Min(1, currentSeconds / duration));
        var fillWidth = width * ratio;
        TimelineFill.Width = fillWidth;
        TimelineThumbTransform.X = Math.Max(0, Math.Min(width - 16, fillWidth - 8));
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"mm\:ss");
    }


    private void LoadScenesIntoUi()
    {
        try
        {
            var selectedId = _selectedScene?.Id;
            _scenes = _sceneStore.LoadScenes();
            foreach (var scene in _scenes)
            {
                if (scene.HasVoiceSnapshot) continue;
                SceneVoiceState.Migrate(scene, _voicePresets);
                _persistence.Save("scene:" + scene.Id, () => _sceneStore.OverwriteScene(scene));
            }
            UpdateSceneActiveFlags();
            if (ScenesListView is not null)
            {
                var nextSelection = _scenes.FirstOrDefault(s => s.Id == selectedId) ?? _scenes.FirstOrDefault();
                ScenesListView.ItemsSource = _scenes;
                ScenesListView.SelectedItem = nextSelection;
                _selectedScene = nextSelection;
            }

            UpdateSceneDetails();
            AppendLog($"Scenes loaded: {_scenes.Count}. Folder: {_sceneStore.ScenesDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scenes load error: {ex.Message}");
        }
    }

    private void OnSceneSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedScene = ScenesListView?.SelectedItem as VoiSeScene;
        UpdateSceneDetails();
    }

    private void UpdateSceneDetails()
    {
        var hasScene = _selectedScene is not null;
        if (SceneApplyButton is not null) SceneApplyButton.IsEnabled = hasScene;
        if (SceneRenameButton is not null) SceneRenameButton.IsEnabled = hasScene;
        if (SceneDeleteButton is not null) SceneDeleteButton.IsEnabled = hasScene;
        SetSceneEditorEnabled(hasScene);

        if (SceneDetailsTitleTextBlock is not null)
        {
            SceneDetailsTitleTextBlock.Text = _selectedScene?.Name ?? UiText.L("Scene_details_56b2fb91");
        }

        RefreshSceneVoicePresetComboBox();
        RefreshSceneBackgroundEditor();
        RefreshSceneLoopAutostartCheckBox();
        RefreshSceneVolumeControls();
        RebuildSceneSoundButtons();
    }

    private void SetSceneEditorEnabled(bool enabled)
    {
        if (SceneVoicePresetComboBox is not null) SceneVoicePresetComboBox.IsEnabled = enabled;
        if (SceneVoicePresetClearButton is not null) SceneVoicePresetClearButton.IsEnabled = enabled;
        if (SceneVoicePresetCreateButton is not null) SceneVoicePresetCreateButton.IsEnabled = enabled;
        if (SceneVoiceMonitorButton is not null) SceneVoiceMonitorButton.IsEnabled = enabled;
        if (SceneBackgroundTypeComboBox is not null) SceneBackgroundTypeComboBox.IsEnabled = enabled;
        if (SceneAutostartLoopsCheckBox is not null) SceneAutostartLoopsCheckBox.IsEnabled = enabled;
        if (SceneMediaProfileComboBox is not null) SceneMediaProfileComboBox.IsEnabled = enabled;
        if (SceneCaptureMediaOnStartCheckBox is not null) SceneCaptureMediaOnStartCheckBox.IsEnabled = enabled;
        if (SceneLoopHeadphonesVolumeSlider is not null) SceneLoopHeadphonesVolumeSlider.IsEnabled = enabled;
        if (SceneLoopVirtualMicVolumeSlider is not null) SceneLoopVirtualMicVolumeSlider.IsEnabled = enabled;
        RefreshSceneLoopActionButtons();
    }

    private void RefreshSceneVoicePresetComboBox()
    {
        if (SceneVoicePresetComboBox is null)
        {
            return;
        }

        _loadingSceneUi = true;
        try
        {
            var selectedName = _selectedScene?.VoicePresetName;
            var presets = _voicePresets.ToList();
            SceneVoicePresetComboBox.ItemsSource = presets;
            SceneVoicePresetComboBox.SelectedItem = _selectedScene is null ? null : SceneVoiceState.FindPreset(_selectedScene, presets);
        }
        finally
        {
            _loadingSceneUi = false;
        }
    }

    private void RefreshSceneBackgroundEditor()
    {
        if (SceneBackgroundTypeComboBox is null)
        {
            return;
        }

        _loadingSceneUi = true;
        try
        {
            SceneBackgroundTypeComboBox.ItemsSource = new[] { UiText.L("Looped_Sound_1f4a1636"), UiText.L("Media_Source_fdaeb638") };
            var mediaMode = _selectedScene?.UsesMediaSource == true;
            SceneBackgroundTypeComboBox.SelectedIndex = mediaMode ? 1 : 0;
            if (SceneLoopBackgroundPanel is not null)
            {
                SceneLoopBackgroundPanel.Visibility = mediaMode ? Visibility.Collapsed : Visibility.Visible;
            }
            if (SceneMediaBackgroundPanel is not null)
            {
                SceneMediaBackgroundPanel.Visibility = mediaMode ? Visibility.Visible : Visibility.Collapsed;
            }
            RefreshSceneMediaProfileComboBox();
            if (SceneCaptureMediaOnStartCheckBox is not null)
            {
                SceneCaptureMediaOnStartCheckBox.IsChecked = _selectedScene?.CaptureMediaBridgeOnSceneStart ?? false;
            }
        }
        finally
        {
            _loadingSceneUi = false;
        }

        RefreshSceneMediaActionButtons();
    }

    private void RefreshSceneMediaProfileComboBox()
    {
        if (SceneMediaProfileComboBox is null)
        {
            return;
        }

        var wasLoading = _loadingSceneUi;
        _loadingSceneUi = true;
        try
        {
            _settings.MediaBridgeProfiles ??= new List<MediaBridgeProfile>();
            var profiles = _settings.MediaBridgeProfiles
                .OrderBy(profile => profile.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            SceneMediaProfileComboBox.ItemsSource = profiles;
            var profileId = _selectedScene?.MediaBridgeProfileId;
            SceneMediaProfileComboBox.SelectedItem = string.IsNullOrWhiteSpace(profileId)
                ? null
                : profiles.FirstOrDefault(profile => string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (SceneMediaSourceNameTextBlock is not null)
            {
                SceneMediaSourceNameTextBlock.Text = SceneMediaProfileComboBox.SelectedItem is MediaBridgeProfile selected
                    ? (string.IsNullOrWhiteSpace(selected.WindowTitleHint) ? selected.DisplayName : selected.WindowTitleHint)
                    : UiText.L("No_media_source_selected_331a32f0");
            }
        }
        finally
        {
            _loadingSceneUi = wasLoading;
        }
    }

    private void RefreshSceneMediaActionButtons()
    {
        var hasProfile = GetSelectedSceneMediaProfile() is not null;
        if (SceneMediaLaunchSourceButton is not null)
        {
            SceneMediaLaunchSourceButton.IsEnabled = _selectedScene is not null && hasProfile;
        }
    }

    private void RefreshSceneLoopAutostartCheckBox()
    {
        if (SceneAutostartLoopsCheckBox is null)
        {
            return;
        }

        _loadingSceneUi = true;
        try
        {
            SceneAutostartLoopsCheckBox.IsChecked = _selectedScene?.AutoStartLoopedSounds ?? false;
        }
        finally
        {
            _loadingSceneUi = false;
        }
    }

    private void RefreshSceneVolumeControls()
    {
        if (SceneLoopHeadphonesVolumeSlider is null ||
            SceneLoopVirtualMicVolumeSlider is null)
        {
            return;
        }

        _loadingSceneUi = true;
        try
        {
            SceneLoopHeadphonesVolumeSlider.Value = Clamp(_selectedScene?.LoopedSoundHeadphonesVolume ?? 1.0, 0, 1.5);
            SceneLoopVirtualMicVolumeSlider.Value = Clamp(_selectedScene?.LoopedSoundVirtualMicVolume ?? 1.0, 0, 1.5);
        }
        finally
        {
            _loadingSceneUi = false;
        }

        UpdateSceneVolumeLabels();
    }

    private string CreateSceneDetailsText(VoiSeScene scene)
    {
        var normalCount = scene.SoundButtons.Count(b => !b.IsLooped);
        var hasLoop = scene.SoundButtons.Any(b => b.IsLooped);
        return string.Join(Environment.NewLine,
            UiText.L("Voice_preset_0_2c961781", scene.VoicePresetName ?? UiText.L("none_140bedbf")),
            UiText.L("Scene_buttons_0_d868cf05", normalCount),
            UiText.L("Background_source_0_d426a1bd", (scene.UsesMediaSource ? UiText.L("Media_Source_fdaeb638") : UiText.L("Looped_Sound_1f4a1636"))),
            UiText.L("Looped_sound_0_5f3cf5c6", (hasLoop ? UiText.L("set_6ee0eb49") : UiText.L("none_140bedbf"))),
            UiText.L("Media_profile_0_af7cbd7b", scene.MediaBridgeProfileName ?? UiText.L("none_140bedbf")),
            UiText.L("Capture_media_on_scene_start_0_effc67bc", (scene.CaptureMediaBridgeOnSceneStart ? UiText.L("on_b8d31e85") : UiText.L("off_b4dc66dd"))),
            UiText.L("Autostart_loop_0_70bdeca6", (scene.AutoStartLoopedSounds ? UiText.L("on_b8d31e85") : UiText.L("off_b4dc66dd"))),
            UiText.L("Looped_Virtual_Mic_0_P0_ccedf7aa", scene.LoopedSoundVirtualMicVolume),
            UiText.L("Looped_Headphones_0_P0_05d37f4e", scene.LoopedSoundHeadphonesVolume),
            UiText.L("Virtual_Mic_Master_0_P0_0d2dbec5", scene.VirtualMicMasterVolume),
            UiText.L("SoundBoard_Virtual_Mic_0_P0_ef866ff5", scene.SoundBoardVirtualMicVolume),
            UiText.L("SoundBoard_Headphones_0_P0_31d4d895", scene.SoundBoardHeadphonesVolume),
            UiText.L("SoundBoard_Delay_0_0_ms_327a39a2", scene.SoundBoardVirtualMicDelayMs),
            UiText.L("Updated_UTC_0_yyyy_MM_dd_HH_mm_ss_99673ddf", scene.UpdatedAtUtc));
    }

    private async void OnCreateNewSceneClick(object sender, RoutedEventArgs e)
    {
        var name = await ShowTextDialogAsync(UiText.L("Create_new_scene_3549632c"), UiText.L("Scene_name_e3fe736a"), UiText.L("New_Scene_7919af28"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var scene = CaptureCurrentScene(name.Trim());
            SceneVoiceState.Clear(scene);
            scene.SoundCategoryId = null;
            scene.SoundCategoryName = null;
            scene.BackgroundSoundId = null;
            scene.BackgroundSoundName = null;
            scene.SoundButtons.Clear();
            scene.BackgroundSourceKind = "LoopedSound";
            scene.MediaBridgeProfileId = null;
            scene.MediaBridgeProfileName = null;
            scene.MediaBridgeVirtualMicVolume = 1.0;
            scene.CaptureMediaBridgeOnSceneStart = false;
            scene.AutoStartLoopedSounds = false;
            scene.LoopedSoundVirtualMicVolume = 1.0;
            scene.LoopedSoundHeadphonesVolume = 1.0;
            scene.SceneButtonsVirtualMicVolume = 1.0;
            scene.SceneButtonsHeadphonesVolume = 1.0;
            scene.SoundBoardVirtualMicVolume = 1.0;
            scene.SoundBoardHeadphonesVolume = 1.0;
            _sceneStore.SaveScene(scene);
            _selectedScene = scene;
            LoadScenesIntoUi();
            SelectSceneById(scene.Id);
            AppendLog($"Scene created: {scene.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scene create error: {ex.Message}");
        }
    }

    private void OnDisableScenesClick(object sender, RoutedEventArgs e)
    {
        DisableActiveScene("Scenes disabled.");
    }

    private void DisableActiveScene(string logMessage)
    {
        var disabledSceneId = _activeSceneId;
        StopSceneOwnedMediaBridge(disabledSceneId, UiText.L("Scene_media_stopped_8bae58fb"));
        _activeSceneId = null;
        UpdateSceneActiveFlags();
        RefreshSceneListBinding();
        TransportStop();
        RestoreVoiceChangerStateBeforeScene();
        AppendLog(logMessage);
    }

    private void OnApplySceneClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            AppendLog("Select a scene to apply.");
            return;
        }

        ApplyScene(_selectedScene);
    }

    private void OnUpdateSceneClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            AppendLog("Select a scene to update.");
            return;
        }

        try
        {
            var previousButtons = _selectedScene.SoundButtons
                .Select(CloneSceneSoundButton)
                .ToList();
            var previousAutostartLoops = _selectedScene.AutoStartLoopedSounds;
            var previousLoopVirtualVolume = _selectedScene.LoopedSoundVirtualMicVolume;
            var previousLoopHeadphonesVolume = _selectedScene.LoopedSoundHeadphonesVolume;
            var previousBackgroundSourceKind = _selectedScene.BackgroundSourceKind;
            var previousMediaProfileId = _selectedScene.MediaBridgeProfileId;
            var previousMediaProfileName = _selectedScene.MediaBridgeProfileName;
            var previousMediaVolume = _selectedScene.MediaBridgeVirtualMicVolume;
            var previousCaptureMedia = _selectedScene.CaptureMediaBridgeOnSceneStart;
            var updated = CaptureCurrentScene(_selectedScene.Name);
            updated.Id = _selectedScene.Id;
            updated.Icon = _selectedScene.Icon;
            updated.CreatedAtUtc = _selectedScene.CreatedAtUtc;
            updated.FilePath = _selectedScene.FilePath;
            updated.SoundButtons = previousButtons.Count == 0 ? updated.SoundButtons : previousButtons;
            updated.AutoStartLoopedSounds = previousAutostartLoops;
            updated.LoopedSoundVirtualMicVolume = previousLoopVirtualVolume;
            updated.LoopedSoundHeadphonesVolume = previousLoopHeadphonesVolume;
            updated.BackgroundSourceKind = previousBackgroundSourceKind;
            updated.MediaBridgeProfileId = previousMediaProfileId;
            updated.MediaBridgeProfileName = previousMediaProfileName;
            updated.MediaBridgeVirtualMicVolume = previousMediaVolume;
            updated.CaptureMediaBridgeOnSceneStart = previousCaptureMedia;
            _sceneStore.OverwriteScene(updated);
            _selectedScene = updated;
            LoadScenesIntoUi();
            SelectSceneById(updated.Id);
            AppendLog($"Scene updated from current state: {updated.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scene update error: {ex.Message}");
        }
    }

    private async void OnRenameSceneClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            AppendLog("Select a scene to rename.");
            return;
        }

        var newName = await ShowTextDialogAsync(UiText.L("Rename_scene_482a488a"), UiText.L("Scene_name_e3fe736a"), _selectedScene.Name);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        try
        {
            var id = _selectedScene.Id;
            _sceneStore.RenameScene(_selectedScene, newName.Trim());
            LoadScenesIntoUi();
            SelectSceneById(id);
            AppendLog($"Scene renamed: {newName.Trim()}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scene rename error: {ex.Message}");
        }
    }

    private async void OnDeleteSceneClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            AppendLog("Select a scene to delete.");
            return;
        }

        var scene = _selectedScene;
        var dialog = new ContentDialog
        {
            Title = UiText.L("Delete_scene_21cace70"),
            Content = UiText.L("Delete_scene_0_The_JSON_file_will_be_removed_f_47efa3d1", scene.Name),
            PrimaryButtonText = UiText.L("Delete_e2d0a549"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            _sceneStore.DeleteScene(scene);
            if (string.Equals(_activeSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
            {
                StopSceneOwnedMediaBridge(scene.Id, UiText.L("Scene_media_stopped_8bae58fb"));
                _activeSceneId = null;
                RestoreVoiceChangerStateBeforeScene();
            }

            _selectedScene = null;
            LoadScenesIntoUi();
            AppendLog($"Scene deleted: {scene.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scene delete error: {ex.Message}");
        }
    }

    private void OnOpenScenesFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_sceneStore.ScenesDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _sceneStore.ScenesDirectory,
                UseShellExecute = true
            });
            AppendLog($"Scenes folder opened: {_sceneStore.ScenesDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"Open scenes folder error: {ex.Message}");
        }
    }

    private VoiSeScene CaptureCurrentScene(string name)
    {
        var category = CurrentCategory;
        var sound = _selectedSound;
        var sceneSoundButtons = new List<SceneSoundButton>();
        if (sound is not null)
        {
            sceneSoundButtons.Add(new SceneSoundButton
            {
                SoundId = sound.Id,
                LocalName = sound.DisplayName,
                VirtualMicVolume = SoundVirtualVolumeSlider?.Value ?? 1.0,
                HeadphonesVolume = SoundMonitorVolumeSlider?.Value ?? 1.0,
                IsLooped = false,
                SortOrder = 0
            });
        }

        return new VoiSeScene
        {
            Name = name,
            VoicePresetName = _lastAppliedVoicePresetName,
            VoicePresetId = _voicePresets.FirstOrDefault(p => p.Name == _lastAppliedVoicePresetName)?.Id,
            VoiceSliders = CaptureCurrentVoicePreset(name).Sliders,
            VoiceEffectOrder = _effectChainOrder.ToList(),
            VoiceBypassedEffects = _bypassedEffectKeys.ToList(),
            VoiceChainBypassed = _effectChainBypassed,
            HasVoiceSnapshot = true,
            VoiceMonitorEnabled = false,
            SoundCategoryId = category?.Id,
            SoundCategoryName = category?.Name,
            BackgroundSoundId = sound?.Id,
            BackgroundSoundName = sound?.DisplayName,
            SoundButtons = sceneSoundButtons,
            LoopedSoundVirtualMicVolume = SoundVirtualVolumeSlider?.Value ?? 1.0,
            LoopedSoundHeadphonesVolume = SoundMonitorVolumeSlider?.Value ?? 1.0,
            SceneButtonsVirtualMicVolume = SoundVirtualVolumeSlider?.Value ?? 1.0,
            SceneButtonsHeadphonesVolume = SoundMonitorVolumeSlider?.Value ?? 1.0,
            BackgroundSourceKind = "LoopedSound",
            MediaBridgeVirtualMicVolume = 1.0,
            CaptureMediaBridgeOnSceneStart = false,
            VirtualMicMasterVolume = VirtualOutputVolumeSlider?.Value ?? 1.0,
            SoundBoardVirtualMicVolume = SoundVirtualVolumeSlider?.Value ?? 1.0,
            SoundBoardHeadphonesVolume = SoundMonitorVolumeSlider?.Value ?? 1.0,
            SoundBoardVirtualMicDelayMs = SoundVirtualDelaySlider?.Value ?? 85.0
        };
    }

    private void ApplyScene(VoiSeScene scene)
    {
        try
        {
            CaptureVoiceChangerStateBeforeSceneIfNeeded();
            VirtualOutputVolumeSlider.Value = Clamp(scene.VirtualMicMasterVolume, 0, 1.5);
            SoundVirtualVolumeSlider.Value = Clamp(scene.SoundBoardVirtualMicVolume, 0, 1.5);
            SoundMonitorVolumeSlider.Value = Clamp(scene.SoundBoardHeadphonesVolume, 0, 1.5);
            SoundVirtualDelaySlider.Value = Clamp(scene.SoundBoardVirtualMicDelayMs, 0, 300);
            SceneVoiceState.Migrate(scene, _voicePresets);
            var scenePreset = SceneVoiceState.Resolve(scene, _voicePresets);
            if (scenePreset is not null)
            {
                ApplyVoicePreset(scenePreset);
            }
            else
            {
                ApplyVoiceSliderDictionary(scene.VoiceSliders);
                _lastAppliedVoicePresetName = null;
            }

            // Applying a scene must not disturb the user's current SoundBoard category or selected sound.
            // Scene playback uses SoundId lookups directly and is intentionally independent from SoundBoard browsing state.
            UpdateAllLabels();
            ApplyLiveSettings($"scene applied: {scene.Name}");
            if (_engine is not null)
            {
                _engine.UpdateSoundVolumes((float)SoundVirtualVolumeSlider.Value, (float)SoundMonitorVolumeSlider.Value);
            }

            var previousActiveSceneId = _activeSceneId;
            if (!string.IsNullOrWhiteSpace(previousActiveSceneId) &&
                !string.Equals(previousActiveSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
            {
                StopSceneOwnedMediaBridge(previousActiveSceneId, UiText.L("Previous_scene_media_stopped_36ba930a"));
            }

            _activeSceneId = scene.Id;
            UpdateSceneActiveFlags();
            RefreshSceneListBinding();

            if (!scene.UsesMediaSource && scene.AutoStartLoopedSounds)
            {
                _engine?.StopSound();
                var loopedButton = scene.SoundButtons
                    .Where(b => b.IsLooped)
                    .OrderBy(b => b.SortOrder)
                    .FirstOrDefault();
                var loopedSound = loopedButton is null ? null : PickSound(loopedButton.SoundId);
                if (loopedButton is not null && loopedSound is not null)
                {
                    PlaySceneSound(scene, loopedButton, loopedSound, true, "Scene looped sound");
                    AppendLog("Looped sound autostart requested. Scene looped sound started in loop mode.");
                }
            }

            if (scene.UsesMediaSource && scene.CaptureMediaBridgeOnSceneStart)
            {
                _ = StartSceneMediaBridgeAsync(scene);
            }

            AppendLog($"Scene applied: {scene.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Scene apply error: {ex.Message}");
        }
    }

    private void CaptureVoiceChangerStateBeforeSceneIfNeeded()
    {
        if (!string.IsNullOrWhiteSpace(_activeSceneId) || _voicePresetBeforeActiveScene is not null)
        {
            return;
        }

        _voicePresetBeforeActiveScene = CaptureCurrentVoicePreset("Before active scene");
        _lastAppliedVoicePresetNameBeforeActiveScene = _lastAppliedVoicePresetName;
    }

    private void RestoreVoiceChangerStateBeforeScene()
    {
        if (_voicePresetBeforeActiveScene is null)
        {
            return;
        }

        var previous = _voicePresetBeforeActiveScene;
        var previousPresetName = _lastAppliedVoicePresetNameBeforeActiveScene;
        _voicePresetBeforeActiveScene = null;
        _lastAppliedVoicePresetNameBeforeActiveScene = null;

        _loadingVoicePreset = true;
        try
        {
            ResetAllLibraryEffectControls();
            LoadEffectChainFromPreset(previous);
        }
        finally
        {
            _loadingVoicePreset = false;
        }
        UpdateVoiceSettingLabels();
        _lastAppliedVoicePresetName = previousPresetName;
        ApplyLiveSettings("voice settings restored after scene disabled");
    }

    private void ApplyVoiceSliderDictionary(IReadOnlyDictionary<string, double>? sliders)
    {
        if (sliders is null)
        {
            return;
        }

        _loadingVoicePreset = true;
        try
        {
            ResetAllLibraryEffectControls();
            _effectChainOrder.Clear();
            _activeEffectValues.Clear();
            foreach (var effectKey in KnownVoiceEffectKeys)
            {
                if (!sliders.TryGetValue(effectKey, out var value))
                {
                    continue;
                }

                value = Clamp(value, VoiceValueMin, VoiceValueMax);
                _effectChainOrder.Add(effectKey);
                _activeEffectValues[effectKey] = value;
                foreach (var parameter in VoiceEffectCatalog.Get(effectKey).Parameters)
                {
                    var key = VoiceEffectCatalog.ParameterKey(effectKey, parameter.Id);
                    _activeEffectValues[key] = sliders.TryGetValue(key, out var storedParameter) && double.IsFinite(storedParameter)
                        ? Clamp(storedParameter, VoiceValueMin, VoiceValueMax)
                        : parameter.DefaultValue;
                }
            }
            RebuildEffectChainCards();
        }
        finally
        {
            _loadingVoicePreset = false;
        }
    }

    private void SetVoiceControlFromDictionary(Slider slider, TextBox textBox, IReadOnlyDictionary<string, double> sliders, string key)
    {
        if (sliders.TryGetValue(key, out var value))
        {
            SetVoiceControl(slider, textBox, value);
        }
    }


    private bool IsSceneActive => !string.IsNullOrWhiteSpace(_activeSceneId);

    private bool IsSceneActiveForPlayback(VoiSeScene? scene)
    {
        return scene is not null
            && !string.IsNullOrWhiteSpace(_activeSceneId)
            && string.Equals(scene.Id, _activeSceneId, StringComparison.OrdinalIgnoreCase);
    }

    private bool RequireSceneActiveForPlayback(VoiSeScene? scene, string action)
    {
        if (IsSceneActiveForPlayback(scene))
        {
            return true;
        }

        AppendLog($"Scene must be active to {action}.");
        return false;
    }

    private void UpdateScenePlaybackInteractivity()
    {
        RefreshSceneLoopActionButtons();
        foreach (var binding in _sceneTimelineBindings.Values)
        {
            binding.Slider.IsEnabled = IsSelectedSceneActiveForPlayback();
        }
    }

    private bool IsSelectedSceneActiveForPlayback() => IsSceneActiveForPlayback(_selectedScene);

    private void UpdateSceneActiveFlags()
    {
        foreach (var scene in _scenes)
        {
            scene.IsActive = !string.IsNullOrWhiteSpace(_activeSceneId)
                && string.Equals(scene.Id, _activeSceneId, StringComparison.OrdinalIgnoreCase);
        }

        UpdateSoundBoardSceneLockState();
    }

    private void UpdateSoundBoardSceneLockState()
    {
        var locked = IsSceneActive;
        if (PreviousSoundButton is not null) PreviousSoundButton.IsEnabled = !locked;
        if (NextSoundButton is not null) NextSoundButton.IsEnabled = !locked;
        if (StopSoundButton is not null) StopSoundButton.IsEnabled = !locked;
        if (SoundLoopToggleButton is not null) SoundLoopToggleButton.IsEnabled = !locked;
        if (PlayPauseButton is not null) PlayPauseButton.IsEnabled = !locked;
        if (TimelineHost is not null) TimelineHost.IsHitTestVisible = !locked;
        if (SoundVirtualVolumeSlider is not null) SoundVirtualVolumeSlider.IsEnabled = !locked;
        if (SoundMonitorVolumeSlider is not null) SoundMonitorVolumeSlider.IsEnabled = !locked;
        if (SoundBoardSceneLockOverlay is not null) SoundBoardSceneLockOverlay.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        UpdateScenePlaybackInteractivity();
    }

    private bool BlockSoundBoardPlaybackIfSceneActive()
    {
        if (!IsSceneActive)
        {
            return false;
        }

        UpdateSoundBoardSceneLockState();
        AppendLog("SoundBoard playback is unavailable while a scene is active. Use scene buttons or disable scenes first.");
        return true;
    }

    private static string SceneLoopPlaybackKey(string sceneId, string buttonId) => $"scene:{sceneId}:loop:{buttonId}";

    private static string SceneButtonPlaybackKey(string sceneId, string buttonId) => $"scene:{sceneId}:button:{buttonId}";

    private static string FormatDuration(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return "00:00";
        }

        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }

    private double GetSoundDurationSeconds(SoundBoardSound? sound)
    {
        if (sound is null || string.IsNullOrWhiteSpace(sound.FilePath) || !File.Exists(sound.FilePath))
        {
            return 0;
        }

        try { return _soundDurationSecondsCache.GetDuration(sound.FilePath); }
        catch { return 0; }
    }

    private void SelectSceneById(string sceneId)
    {
        var scene = _scenes.FirstOrDefault(s => s.Id == sceneId);
        if (scene is not null && ScenesListView is not null)
        {
            ScenesListView.SelectedItem = scene;
            _selectedScene = scene;
            UpdateSceneDetails();
        }
    }

    private static SceneSoundButton CloneSceneSoundButton(SceneSoundButton source)
    {
        return new SceneSoundButton
        {
            Id = source.Id,
            SoundId = source.SoundId,
            LocalName = source.LocalName,
            SceneHotkey = source.SceneHotkey,
            VirtualMicVolume = source.VirtualMicVolume,
            HeadphonesVolume = source.HeadphonesVolume,
            IsLooped = source.IsLooped,
            SortOrder = source.SortOrder
        };
    }

    private sealed class SceneTimelineBinding
    {
        public required string PlaybackKey { get; init; }
        public required Slider Slider { get; init; }
        public required TextBlock CurrentText { get; init; }
        public required TextBlock TotalText { get; init; }
        public Button? PlayPauseButton { get; init; }
        public double DurationFallbackSeconds { get; init; }
        public bool IsDragging { get; set; }
    }

    private sealed class SceneSoundButtonContext
    {
        public required VoiSeScene Scene { get; init; }
        public required SceneSoundButton Button { get; init; }
        public SoundBoardSound? Sound { get; init; }
        public string SourceName => Sound?.DisplayName ?? "Missing SoundBoard sound";
        public string DisplayName => string.IsNullOrWhiteSpace(Button.LocalName) ? SourceName : Button.LocalName!.Trim();
    }

    private void RebuildSceneSoundButtons()
    {
        if (LoopedSceneSoundsPanel is null || SceneSoundsListView is null)
        {
            return;
        }

        LoopedSceneSoundsPanel.Children.Clear();
        SceneSoundsListView.Items.Clear();
        _sceneTimelineBindings.Clear();

        if (_selectedScene is null)
        {
            LoopedSceneSoundsPanel.Children.Add(CreateLoopedSceneSoundSlot(null, UiText.L("No_scene_selected_d93b56b1")));
            RefreshSceneLoopActionButtons();
            return;
        }

        var orderedButtons = _selectedScene.SoundButtons
            .OrderBy(b => b.SortOrder)
            .ThenBy(b => b.LocalName)
            .ToList();

        var loopedButton = orderedButtons.FirstOrDefault(b => b.IsLooped);
        LoopedSceneSoundsPanel.Children.Add(CreateLoopedSceneSoundSlot(loopedButton, "No sound"));

        foreach (var sceneButton in orderedButtons.Where(b => !b.IsLooped))
        {
            SceneSoundsListView.Items.Add(CreateSceneSoundButton(sceneButton));
        }

        SceneSoundsListView.Items.Add(CreateSceneAddSoundButton());

        RefreshSceneLoopActionButtons();
    }

    private void RefreshSceneLoopActionButtons()
    {
        var hasScene = _selectedScene is not null;
        var playbackEnabled = IsSelectedSceneActiveForPlayback();
        var hasLoopedSound = GetSelectedSceneLoopedButton() is not null;
        if (SceneLoopPlayLoopButton is not null) SceneLoopPlayLoopButton.IsEnabled = hasLoopedSound && playbackEnabled;
        if (SceneLoopPlayOnceButton is not null)
        {
            SceneLoopPlayOnceButton.IsEnabled = hasLoopedSound && playbackEnabled;
            var loopedButton = GetSelectedSceneLoopedButton();
            var playbackKey = _selectedScene is not null && loopedButton is not null
                ? SceneLoopPlaybackKey(_selectedScene.Id, loopedButton.Id)
                : null;
            var status = string.IsNullOrWhiteSpace(playbackKey)
                ? SoundboardStatus.Empty
                : _engine?.GetSoundStatus(playbackKey) ?? SoundboardStatus.Empty;
            SceneLoopPlayOnceButton.Content = status.IsActive && !status.IsPaused ? "\uE769" : "\uE768";
        }
        if (SceneLoopRemoveButton is not null) SceneLoopRemoveButton.IsEnabled = hasLoopedSound;
        if (SceneLoopChooseButton is not null) SceneLoopChooseButton.IsEnabled = hasScene;
    }

    private SceneSoundButton? GetSelectedSceneLoopedButton()
    {
        return _selectedScene?.SoundButtons
            .OrderBy(b => b.SortOrder)
            .FirstOrDefault(b => b.IsLooped);
    }

    private Button CreateSceneButtonShell()
    {
        return new Button
        {
            Width = SceneSoundButtonWidth,
            Height = SceneSoundButtonHeight,
            MinWidth = 0,
            Margin = new Thickness(0, 0, 10, 10),
            Padding = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center
        };
    }

    private FrameworkElement CreateLoopedSceneSoundSlot(SceneSoundButton? sceneButton, string emptyText)
    {
        var displayName = emptyText;
        var opacity = 0.62;
        SoundBoardSound? sound = null;
        string? playbackKey = null;

        if (sceneButton is not null)
        {
            sound = PickSound(sceneButton.SoundId);
            // Looped sound has no scene-local alias. Keep the visible name synchronized with SoundBoard.
            displayName = sound?.DisplayName ?? UiText.L("Missing_SoundBoard_sound_91258fc6");
            opacity = 1.0;
            if (_selectedScene is not null)
            {
                playbackKey = SceneLoopPlaybackKey(_selectedScene.Id, sceneButton.Id);
            }
        }

        var root = new Grid
        {
            Height = 88,
            MinHeight = 88,
            RowSpacing = 4,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top
        };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SceneLoopIconHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });

        var label = new Border
        {
            Height = SceneLoopIconHeight,
            MinHeight = SceneLoopIconHeight,
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(sceneButton is null
                ? Microsoft.UI.ColorHelper.FromArgb(0x12, 0xFF, 0xFF, 0xFF)
                : Microsoft.UI.ColorHelper.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = displayName,
                Opacity = opacity,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetRow(label, 0);
        root.Children.Add(label);

        if (playbackKey is not null)
        {
            var timeline = CreateSceneTimeline(playbackKey, GetSoundDurationSeconds(sound), includePlayPauseButton: false);
            Grid.SetRow(timeline, 1);
            root.Children.Add(timeline);
        }
        else
        {
            var placeholder = CreateSceneTimeline($"scene:none:loop:{Guid.NewGuid():N}", 0, includePlayPauseButton: false);
            placeholder.Opacity = 0.45;
            placeholder.IsHitTestVisible = false;
            Grid.SetRow(placeholder, 1);
            root.Children.Add(placeholder);
        }

        return root;
    }

    private FrameworkElement CreateSceneTimeline(string playbackKey, double durationFallbackSeconds, bool includePlayPauseButton)
    {
        var root = new Grid
        {
            ColumnSpacing = 6,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (includePlayPauseButton)
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        else
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        Button? playPause = null;
        var timelineColumn = includePlayPauseButton ? 1 : 0;
        if (includePlayPauseButton)
        {
            playPause = new Button
            {
                Content = "\uE768",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Width = 30,
                Height = 28,
                MinWidth = 0,
                Padding = new Thickness(0),
                Tag = playbackKey,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTipService.SetToolTip(playPause, UiText.L("Play_pause_this_scene_sound_623f0192"));
            playPause.Click += OnSceneTimelinePlayPauseClick;
            Grid.SetColumn(playPause, 0);
            root.Children.Add(playPause);
        }

        var timelineGrid = new Grid
        {
            RowSpacing = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        timelineGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        timelineGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });

        var slider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(1, durationFallbackSeconds),
            Value = 0,
            StepFrequency = 0.05,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0),
            Margin = new Thickness(0, -3, 0, -3),
            IsEnabled = IsSelectedSceneActiveForPlayback()
        };
        Grid.SetRow(slider, 0);
        timelineGrid.Children.Add(slider);

        var labels = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var currentText = new TextBlock
        {
            Text = "00:00",
            FontSize = 10,
            Opacity = 0.72,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        labels.Children.Add(currentText);

        var totalText = new TextBlock
        {
            Text = FormatDuration(durationFallbackSeconds),
            FontSize = 10,
            Opacity = 0.72,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(totalText, 1);
        labels.Children.Add(totalText);

        Grid.SetRow(labels, 1);
        timelineGrid.Children.Add(labels);

        Grid.SetColumn(timelineGrid, timelineColumn);
        root.Children.Add(timelineGrid);

        var binding = new SceneTimelineBinding
        {
            PlaybackKey = playbackKey,
            Slider = slider,
            CurrentText = currentText,
            TotalText = totalText,
            PlayPauseButton = playPause,
            DurationFallbackSeconds = durationFallbackSeconds
        };
        _sceneTimelineBindings[playbackKey] = binding;

        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            binding.IsDragging = true;
            e.Handled = true;
        }), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            binding.IsDragging = false;
            _engine?.SeekSound(slider.Value, playbackKey);
            e.Handled = true;
        }), true);
        slider.ValueChanged += (_, args) =>
        {
            if (binding.IsDragging)
            {
                _engine?.SeekSound(args.NewValue, playbackKey);
                currentText.Text = FormatDuration(args.NewValue);
            }
        };

        return root;
    }

    private void UpdateSceneTimelines()
    {
        if (_sceneTimelineBindings.Count == 0)
        {
            return;
        }

        foreach (var binding in _sceneTimelineBindings.Values.ToList())
        {
            var status = _engine?.GetSoundStatus(binding.PlaybackKey) ?? SoundboardStatus.Empty;
            var duration = status.IsActive && status.DurationSeconds > 0
                ? status.DurationSeconds
                : binding.DurationFallbackSeconds;
            duration = Math.Max(0, duration);
            var sliderMaximum = Math.Max(1, duration);

            if (!binding.IsDragging)
            {
                binding.Slider.Maximum = sliderMaximum;
                binding.Slider.Value = status.IsActive ? Clamp(status.CurrentSeconds, 0, sliderMaximum) : 0;
            }

            binding.CurrentText.Text = FormatDuration(status.IsActive ? status.CurrentSeconds : 0);
            binding.TotalText.Text = FormatDuration(duration);
            binding.Slider.Opacity = status.IsActive ? 1.0 : 0.52;
            binding.Slider.IsEnabled = IsSelectedSceneActiveForPlayback();
            if (binding.PlayPauseButton is not null)
            {
                binding.PlayPauseButton.Content = status.IsActive && !status.IsPaused ? "\uE769" : "\uE768";
            }
        }

        RefreshSceneLoopActionButtons();
    }

    private void OnSceneTimelinePlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string playbackKey })
        {
            return;
        }

        if (!RequireSceneActiveForPlayback(_selectedScene, "control scene sound playback"))
        {
            return;
        }

        var status = _engine?.GetSoundStatus(playbackKey) ?? SoundboardStatus.Empty;
        if (status.IsActive)
        {
            _engine?.ToggleSoundPause(playbackKey);
            UpdateSceneTimelines();
            return;
        }

        var loopedButton = GetSelectedSceneLoopedButton();
        if (loopedButton is not null && _selectedScene is not null && playbackKey == SceneLoopPlaybackKey(_selectedScene.Id, loopedButton.Id))
        {
            PlaySceneLoopedSound(loop: true);
        }
    }

    private Button CreateSceneSoundButton(SceneSoundButton sceneButton)
    {
        var sound = PickSound(sceneButton.SoundId);
        var context = new SceneSoundButtonContext
        {
            Scene = _selectedScene!,
            Button = sceneButton,
            Sound = sound
        };

        var button = CreateSceneButtonShell();
        button.Tag = context;
        button.Content = CreateSceneSoundButtonContent(context);
        button.ContextFlyout = CreateSceneSoundButtonFlyout(context);
        button.Click += OnSceneSoundButtonClick;
        return button;
    }

    private FrameworkElement CreateSceneSoundButtonContent(SceneSoundButtonContext context)
    {
        var root = new Grid
        {
            Width = SceneSoundButtonContentWidth,
            MaxWidth = SceneSoundButtonContentWidth,
            RowSpacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid
        {
            Width = SceneSoundButtonContentWidth,
            MaxWidth = SceneSoundButtonContentWidth,
            ColumnSpacing = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 0 });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });

        header.Children.Add(new TextBlock
        {
            Text = context.DisplayName,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        });

        var hotkeyParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(context.Button.SceneHotkey))
        {
            hotkeyParts.Add(UiText.L("Scene_0_be799803", context.Button.SceneHotkey));
        }

        if (!string.IsNullOrWhiteSpace(context.Sound?.Hotkey))
        {
            hotkeyParts.Add(UiText.L("SB_0_02e00ec1", context.Sound!.Hotkey));
        }

        var hotkeyText = new TextBlock
        {
            Text = hotkeyParts.Count == 0 ? string.Empty : string.Join("  ", hotkeyParts),
            FontSize = 10,
            Opacity = 0.68,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 82
        };
        Grid.SetColumn(hotkeyText, 1);
        header.Children.Add(hotkeyText);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var playbackKey = SceneButtonPlaybackKey(context.Scene.Id, context.Button.Id);
        var timeline = CreateSceneTimeline(playbackKey, GetSoundDurationSeconds(context.Sound), includePlayPauseButton: false);
        Grid.SetRow(timeline, 1);
        root.Children.Add(timeline);

        return root;
    }

    private Button CreateSceneAddSoundButton()
    {
        var button = CreateSceneButtonShell();
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Content = new TextBlock
        {
            Text = "+",
            FontSize = 38,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };

        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom
        };
        flyout.Content = CreateSceneAddSoundFlyoutContent(flyout);
        button.Flyout = flyout;
        return button;
    }

    private FrameworkElement CreateSceneAddSoundFlyoutContent(Flyout flyout)
    {
        var panel = new StackPanel
        {
            Width = 420,
            Spacing = 8,
            Padding = new Thickness(10)
        };

        var categoryCombo = new ComboBox
        {
            Header = UiText.L("Category_292c06f0"),
            DisplayMemberPath = "Name",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _library.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToList()
        };
        categoryCombo.SelectedIndex = categoryCombo.Items.Count > 0 ? 0 : -1;

        var searchBox = new TextBox
        {
            Header = UiText.L("Search_49c266ba"),
            PlaceholderText = UiText.L("Search_sound_6b0e13c5")
        };

        var soundList = new ListView
        {
            Height = 260,
            SelectionMode = ListViewSelectionMode.Single,
            DisplayMemberPath = "ListText"
        };

        void refreshList()
        {
            soundList.ItemsSource = FilterSoundsForScenePicker(categoryCombo.SelectedItem as SoundBoardCategory, searchBox.Text)
                .ToList();
        }

        categoryCombo.SelectionChanged += (_, _) => refreshList();
        searchBox.TextChanged += (_, _) => refreshList();
        soundList.SelectionChanged += (_, _) =>
        {
            if (soundList.SelectedItem is SoundBoardSound sound)
            {
                AddSceneSoundButton(sound);
                flyout.Hide();
            }
        };

        panel.Children.Add(categoryCombo);
        panel.Children.Add(searchBox);
        panel.Children.Add(soundList);
        refreshList();
        return panel;
    }

    private IEnumerable<SoundBoardSound> FilterSoundsForScenePicker(SoundBoardCategory? category, string? searchText)
    {
        var query = _library.Sounds.AsEnumerable();
        if (category is not null)
        {
            query = query.Where(s => s.CategoryId == category.Id);
        }

        var term = searchText?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(s =>
                s.DisplayName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                s.OriginalFileName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(s.Hotkey) && s.Hotkey.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
        }

        return query.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase);
    }

    private void AddSceneSoundButton(SoundBoardSound sound)
    {
        if (_selectedScene is null)
        {
            AppendLog("Select a scene before adding sounds.");
            return;
        }

        var nextOrder = _selectedScene.SoundButtons.Count == 0
            ? 0
            : _selectedScene.SoundButtons.Max(b => b.SortOrder) + 1;
        _selectedScene.SoundButtons.Add(new SceneSoundButton
        {
            SoundId = sound.Id,
            LocalName = sound.DisplayName,
            VirtualMicVolume = 1.0,
            HeadphonesVolume = 1.0,
            IsLooped = false,
            SortOrder = nextOrder
        });

        SaveSelectedSceneEditorChange($"Scene sound added: {sound.DisplayName}");
    }

    private Flyout CreateSceneSoundButtonFlyout(SceneSoundButtonContext context)
    {
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom
        };

        var panel = new StackPanel
        {
            Width = 420,
            Spacing = 8,
            Padding = new Thickness(10)
        };

        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("SoundBoard_0_89a89693", context.SourceName),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        });

        panel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(context.Button.SceneHotkey)
                ? UiText.L("Scene_hotkey_none_584c65e6")
                : UiText.L("Scene_hotkey_0_a2d9b166", context.Button.SceneHotkey),
            FontSize = 12,
            Opacity = 0.72,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        });

        var actions = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 8
        };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Button makeAction(string text, int row, int column, int columnSpan = 1)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Grid.SetRow(button, row);
            Grid.SetColumn(button, column);
            if (columnSpan > 1)
            {
                Grid.SetColumnSpan(button, columnSpan);
            }

            actions.Children.Add(button);
            return button;
        }

        var rename = makeAction("Rename", 0, 0);
        rename.Click += async (_, _) =>
        {
            flyout.Hide();
            await RenameSceneSoundButtonAsync(context.Button);
        };

        var chooseAnother = makeAction("Choose", 0, 1);
        chooseAnother.Click += async (_, _) =>
        {
            flyout.Hide();
            await ChooseAnotherSceneSoundAsync(context.Button);
        };

        var hotkey = makeAction("Hotkey", 1, 0);
        hotkey.IsEnabled = context.Sound is not null;
        ToolTipService.SetToolTip(hotkey, string.IsNullOrWhiteSpace(context.Button.SceneHotkey) ? UiText.L("Set_scene_hotkey_8aa37a7e") : UiText.L("Scene_hotkey_0_a2d9b166", context.Button.SceneHotkey));
        hotkey.Click += async (_, _) =>
        {
            flyout.Hide();
            await EditSceneSoundHotkeyAsync(context.Button);
        };

        var stop = makeAction("Stop", 1, 1);
        stop.Click += (_, _) =>
        {
            flyout.Hide();
            if (RequireSceneActiveForPlayback(context.Scene, "stop scene sounds"))
            {
                StopSceneSoundButton(context.Scene, context.Button);
            }
        };

        var delete = makeAction("Delete", 2, 0, 2);
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            DeleteSceneSoundButton(context.Button);
        };

        panel.Children.Add(actions);

        panel.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 2, 0, 2)
        });

        panel.Children.Add(CreateSceneSoundButtonVolumeRow(context.Button, UiText.L("Headphones_86df32cf"), isHeadphones: true));
        panel.Children.Add(CreateSceneSoundButtonVolumeRow(context.Button, UiText.L("Virtual_Mic_5eab0e3c"), isHeadphones: false));

        flyout.Content = panel;
        return flyout;
    }

    private FrameworkElement CreateSceneSoundButtonVolumeRow(SceneSoundButton button, string label, bool isHeadphones)
    {
        var grid = new Grid
        {
            ColumnSpacing = 8
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

        var title = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.78
        };
        Grid.SetColumn(title, 0);
        grid.Children.Add(title);

        var currentValue = isHeadphones ? button.HeadphonesVolume : button.VirtualMicVolume;
        var value = new TextBlock
        {
            Text = $"{(int)Math.Round(Clamp(currentValue, 0, 1.5) * 100)}%",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.78
        };
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);

        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1.5,
            StepFrequency = 0.01,
            Value = Clamp(currentValue, 0, 1.5),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        slider.ValueChanged += (_, args) =>
        {
            var clamped = Clamp(args.NewValue, 0, 1.5);
            if (isHeadphones)
            {
                button.HeadphonesVolume = clamped;
            }
            else
            {
                button.VirtualMicVolume = clamped;
            }

            value.Text = $"{(int)Math.Round(clamped * 100)}%";
            SaveSceneSoundButtonVolumeChange(button);
        };
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        return grid;
    }

    private void SaveSceneSoundButtonVolumeChange(SceneSoundButton button)
    {
        if (_selectedScene is null || !_selectedScene.SoundButtons.Any(candidate => candidate.Id == button.Id))
        {
            return;
        }

        try
        {
            _selectedScene.UpdatedAtUtc = DateTime.UtcNow;
            var savedScene = _selectedScene;
            if (!_persistence.Save("scene:" + savedScene.Id, () => _sceneStore.OverwriteScene(savedScene))) return;
            _engine?.UpdateSoundVolumes(
                (float)button.VirtualMicVolume,
                (float)button.HeadphonesVolume,
                SceneButtonPlaybackKey(_selectedScene.Id, button.Id));
        }
        catch (Exception ex)
        {
            AppendLog($"Scene sound volume save error: {ex.Message}");
        }
    }

    private void StopSceneSoundButton(VoiSeScene scene, SceneSoundButton button)
    {
        var key = button.IsLooped
            ? SceneLoopPlaybackKey(scene.Id, button.Id)
            : SceneButtonPlaybackKey(scene.Id, button.Id);
        _engine?.StopSound(key);
        UpdateSceneTimelines();
        AppendLog($"Scene sound stopped: {button.LocalName ?? button.SoundId}");
    }

    private void OnSceneSoundButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SceneSoundButtonContext context })
        {
            return;
        }

        if (context.Sound is null)
        {
            AppendLog($"Scene sound button target is missing: {context.DisplayName}");
            return;
        }

        if (!RequireSceneActiveForPlayback(context.Scene, "play scene sounds"))
        {
            return;
        }

        ToggleSceneSoundButtonPlayback(context.Scene, context.Button, context.Sound);
    }

    private void ToggleSceneSoundButtonPlayback(VoiSeScene scene, SceneSoundButton button, SoundBoardSound sound)
    {
        var playbackKey = SceneButtonPlaybackKey(scene.Id, button.Id);
        var status = _engine?.GetSoundStatus(playbackKey) ?? SoundboardStatus.Empty;
        if (status.IsActive)
        {
            var paused = _engine?.ToggleSoundPause(playbackKey) ?? false;
            UpdateSceneTimelines();
            AppendLog(paused
                ? $"Scene sound paused: {button.LocalName ?? sound.DisplayName}"
                : $"Scene sound resumed: {button.LocalName ?? sound.DisplayName}");
            return;
        }

        PlaySceneSound(scene, button, sound, false, "Scene sound");
    }

    private async Task RenameSceneSoundButtonAsync(SceneSoundButton sceneButton)
    {
        if (_selectedScene is null)
        {
            return;
        }

        var sound = PickSound(sceneButton.SoundId);
        var currentName = string.IsNullOrWhiteSpace(sceneButton.LocalName)
            ? sound?.DisplayName ?? "Scene sound"
            : sceneButton.LocalName!;
        var name = await ShowTextDialogAsync(UiText.L("Rename_scene_button_3805f071"), UiText.L("Button_name_97fa823d"), currentName);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        sceneButton.LocalName = name.Trim();
        SaveSelectedSceneEditorChange($"Scene button renamed: {sceneButton.LocalName}");
    }

    private async Task ChooseAnotherSceneSoundAsync(SceneSoundButton sceneButton)
    {
        var sound = await ShowSceneSoundPickerDialogAsync(UiText.L("Choose_another_sound_76dabdd8"));
        if (sound is null)
        {
            return;
        }

        if (_selectedScene is not null)
        {
            StopSceneSoundButton(_selectedScene, sceneButton);
        }

        sceneButton.SoundId = sound.Id;
        sceneButton.LocalName = sound.DisplayName;
        SaveSelectedSceneEditorChange($"Scene button sound changed: {sound.DisplayName}");
    }

    private void DeleteSceneSoundButton(SceneSoundButton sceneButton)
    {
        if (_selectedScene is null)
        {
            return;
        }

        var soundName = PickSound(sceneButton.SoundId)?.DisplayName ?? sceneButton.LocalName ?? sceneButton.SoundId;
        StopSceneSoundButton(_selectedScene, sceneButton);
        _selectedScene.SoundButtons.RemoveAll(b => b.Id == sceneButton.Id);
        NormalizeSceneButtonSortOrder(_selectedScene);
        SaveSelectedSceneEditorChange($"Scene button deleted: {soundName}");
    }

    private async Task EditSceneSoundHotkeyAsync(SceneSoundButton sceneButton)
    {
        var sound = PickSound(sceneButton.SoundId);
        if (sound is null)
        {
            AppendLog("Cannot assign scene hotkey: source SoundBoard sound is missing.");
            return;
        }

        var hotkey = await CaptureHotkeyDialogAsync(
            UiText.L("Scene_sound_hotkey_84910556"),
            UiText.L("This_hotkey_belongs_only_to_the_selected_scene_0d3502ee"),
            sceneButton.SceneHotkey);
        if (hotkey is null)
        {
            return;
        }

        sceneButton.SceneHotkey = NormalizeOptionalHotkey(hotkey);
        SaveSelectedSceneEditorChange($"Scene hotkey updated: {sound.DisplayName} -> {sceneButton.SceneHotkey ?? "none"}");
    }

    private void SetSceneSoundLooped(SceneSoundButton sceneButton, bool looped)
    {
        if (_selectedScene is null)
        {
            return;
        }

        if (looped)
        {
            foreach (var button in _selectedScene.SoundButtons.Where(b => b.Id != sceneButton.Id))
            {
                button.IsLooped = false;
            }
        }

        sceneButton.IsLooped = looped;
        sceneButton.SortOrder = _selectedScene.SoundButtons
            .Where(b => b.Id != sceneButton.Id && b.IsLooped == looped)
            .Select(b => b.SortOrder)
            .DefaultIfEmpty(-1)
            .Max() + 1;
        NormalizeSceneButtonSortOrder(_selectedScene);
        SaveSelectedSceneEditorChange(looped ? "Scene button moved to looped sound." : "Scene button moved to normal sounds.");
    }


    private static void EnforceSingleLoopedSceneSound(VoiSeScene scene)
    {
        var firstLoop = scene.SoundButtons
            .Where(button => button.IsLooped)
            .OrderBy(button => button.SortOrder)
            .FirstOrDefault();

        if (firstLoop is null)
        {
            return;
        }

        foreach (var button in scene.SoundButtons)
        {
            button.IsLooped = button.Id == firstLoop.Id;
        }
    }

    private static void NormalizeSceneButtonSortOrder(VoiSeScene scene)
    {
        var order = 0;
        foreach (var button in scene.SoundButtons.OrderBy(b => b.IsLooped ? 0 : 1).ThenBy(b => b.SortOrder).ToList())
        {
            button.SortOrder = order++;
        }
    }

    private async Task<SoundBoardSound?> ShowSceneSoundPickerDialogAsync(string title)
    {
        var panel = new StackPanel
        {
            Spacing = 10,
            MinWidth = 420
        };

        var categoryCombo = new ComboBox
        {
            Header = UiText.L("Category_292c06f0"),
            DisplayMemberPath = "Name",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _library.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToList()
        };
        categoryCombo.SelectedIndex = categoryCombo.Items.Count > 0 ? 0 : -1;

        var searchBox = new TextBox
        {
            Header = UiText.L("Search_49c266ba"),
            PlaceholderText = UiText.L("Search_sound_6b0e13c5")
        };

        var soundList = new ListView
        {
            Height = 300,
            SelectionMode = ListViewSelectionMode.Single,
            DisplayMemberPath = "ListText"
        };

        ContentDialog? dialog = null;
        void refreshList()
        {
            soundList.ItemsSource = FilterSoundsForScenePicker(categoryCombo.SelectedItem as SoundBoardCategory, searchBox.Text)
                .ToList();
            if (dialog is not null)
            {
                dialog.IsPrimaryButtonEnabled = soundList.SelectedItem is SoundBoardSound;
            }
        }

        categoryCombo.SelectionChanged += (_, _) => refreshList();
        searchBox.TextChanged += (_, _) => refreshList();
        soundList.SelectionChanged += (_, _) =>
        {
            if (dialog is not null)
            {
                dialog.IsPrimaryButtonEnabled = soundList.SelectedItem is SoundBoardSound;
            }
        };

        panel.Children.Add(categoryCombo);
        panel.Children.Add(searchBox);
        panel.Children.Add(soundList);
        refreshList();

        dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = UiText.L("Choose_c7f93783"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? soundList.SelectedItem as SoundBoardSound : null;
    }

    private void SaveSelectedSceneEditorChange(string logMessage)
    {
        if (_selectedScene is null || _loadingSceneUi)
        {
            return;
        }

        try
        {
            EnforceSingleLoopedSceneSound(_selectedScene);
            NormalizeSceneButtonSortOrder(_selectedScene);
            var savedScene = _selectedScene;
            if (!_persistence.Save("scene:" + savedScene.Id, () => _sceneStore.OverwriteScene(savedScene))) return;
            RefreshSceneListBinding();
            RebuildSceneSoundButtons();
            AppendLog(logMessage);
        }
        catch (Exception ex)
        {
            AppendLog($"Scene save error: {ex.Message}");
        }
    }

    private void RefreshSceneListBinding()
    {
        if (ScenesListView is null)
        {
            return;
        }

        UpdateSceneActiveFlags();
        var selectedId = _selectedScene?.Id;
        ScenesListView.ItemsSource = null;
        ScenesListView.ItemsSource = _scenes;

        if (!string.IsNullOrWhiteSpace(selectedId))
        {
            SelectSceneById(selectedId);
        }
    }

    private void StopSceneOneShotSounds(VoiSeScene scene, string logMessage)
    {
        foreach (var button in scene.SoundButtons.Where(button => !button.IsLooped))
        {
            _engine?.StopSound(SceneButtonPlaybackKey(scene.Id, button.Id));
        }

        UpdateSceneTimelines();
        AppendLog(logMessage);
    }

    private void ToggleSceneOneShotSoundsPause(VoiSeScene scene)
    {
        var oneShotKeys = scene.SoundButtons
            .Where(button => !button.IsLooped)
            .Select(button => SceneButtonPlaybackKey(scene.Id, button.Id))
            .ToList();
        var activeStatuses = oneShotKeys
            .Select(key => new { Key = key, Status = _engine?.GetSoundStatus(key) ?? SoundboardStatus.Empty })
            .Where(item => item.Status.IsActive)
            .ToList();

        if (activeStatuses.Count == 0)
        {
            AppendLog("No active scene one-shot sounds to pause.");
            return;
        }

        var shouldPause = activeStatuses.Any(item => !item.Status.IsPaused);
        foreach (var item in activeStatuses)
        {
            if (shouldPause && !item.Status.IsPaused)
            {
                _engine?.ToggleSoundPause(item.Key);
            }
            else if (!shouldPause && item.Status.IsPaused)
            {
                _engine?.ToggleSoundPause(item.Key);
            }
        }

        UpdateSceneTimelines();
        AppendLog(shouldPause ? "Scene one-shot sounds paused." : "Scene one-shot sounds resumed.");
    }

    private void OnSceneBackgroundTypeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSceneUi || _selectedScene is null || SceneBackgroundTypeComboBox is null)
        {
            return;
        }

        _selectedScene.BackgroundSourceKind = SceneBackgroundTypeComboBox.SelectedIndex == 1
            ? "MediaSource"
            : "LoopedSound";
        SaveSelectedSceneEditorChange(_selectedScene.UsesMediaSource
            ? "Scene background changed to Media Source."
            : "Scene background changed to Looped Sound.");
        RefreshSceneBackgroundEditor();
    }

    private void OnSceneMediaProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSceneUi || _selectedScene is null)
        {
            return;
        }

        var profile = SceneMediaProfileComboBox?.SelectedItem as MediaBridgeProfile;
        _selectedScene.MediaBridgeProfileId = profile?.Id;
        _selectedScene.MediaBridgeProfileName = profile?.DisplayName;
        if (SceneMediaSourceNameTextBlock is not null)
        {
            SceneMediaSourceNameTextBlock.Text = profile is null
                ? UiText.L("No_media_source_selected_331a32f0")
                : string.IsNullOrWhiteSpace(profile.WindowTitleHint) ? profile.DisplayName : profile.WindowTitleHint;
        }
        SaveSelectedSceneEditorChange(profile is null
            ? "Scene media profile cleared."
            : $"Scene media profile selected: {profile.DisplayName}");
        RefreshSceneMediaActionButtons();
    }

    private void OnSceneCaptureMediaOnStartChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSceneUi || _selectedScene is null || SceneCaptureMediaOnStartCheckBox is null)
        {
            return;
        }

        _selectedScene.CaptureMediaBridgeOnSceneStart = SceneCaptureMediaOnStartCheckBox.IsChecked == true;
        SaveSelectedSceneEditorChange(_selectedScene.CaptureMediaBridgeOnSceneStart
            ? "Scene media autostart enabled."
            : "Scene media autostart disabled.");
    }

    private void OnSceneMediaLaunchSourceClick(object sender, RoutedEventArgs e)
    {
        var profile = GetSelectedSceneMediaProfile();
        if (profile is null)
        {
            AppendLog("Select a Media Bridge profile for this scene.");
            return;
        }

        LaunchMediaBridgeProfile(profile);
    }

    private MediaBridgeProfile? GetSelectedSceneMediaProfile()
    {
        var profileId = _selectedScene?.MediaBridgeProfileId;
        return string.IsNullOrWhiteSpace(profileId)
            ? null
            : _settings.MediaBridgeProfiles.FirstOrDefault(profile =>
                string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task StartSceneMediaBridgeAsync(VoiSeScene scene)
    {
        if (!IsSceneActiveForPlayback(scene))
        {
            return;
        }

        var profile = _settings.MediaBridgeProfiles.FirstOrDefault(item =>
            string.Equals(item.Id, scene.MediaBridgeProfileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            AppendLog($"Scene media profile is missing: {scene.MediaBridgeProfileName ?? "unknown"}.");
            return;
        }

        if (_engine?.IsMediaBridgeBroadcasting == true)
        {
            if (!string.Equals(_sceneOwnedMediaBridgeSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
            {
                AppendLog("Scene did not replace the manually running Media Bridge broadcast.");
            }
            return;
        }

        var window = ResolveWindowForMediaBridgeProfile(profile);
        if (window is null)
        {
            AppendLog($"Media source is not open: {profile.DisplayName}. Use Launch Source, then apply the scene again.");
            return;
        }

        _mediaBridgeWindow = window;
        _settings.MediaBridgeLastProfileId = profile.Id;
        _settings.MediaBridgeLastProcessName = window.ProcessName;
        _settings.MediaBridgeLastWindowTitle = window.WindowTitle;
        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
        UpdateMediaBridgeUiState(UiText.L("Ready_5fa7aac5"));
        await UpdateMediaBridgePreviewAsync();
        var started = await StartMediaBridgeBroadcastAsync(scene.Id);
        if (started)
        {
            AppendLog($"Scene media started: {scene.Name} → {profile.DisplayName}.");
        }
        RefreshSceneMediaActionButtons();
    }

    private void StopSceneOwnedMediaBridge(string? sceneId, string status)
    {
        if (string.IsNullOrWhiteSpace(sceneId) ||
            !string.Equals(_sceneOwnedMediaBridgeSceneId, sceneId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        StopMediaBridgeBroadcast(clearSelectedWindow: true, status: status, writeLog: true);
    }

    private void MigrateLegacyMediaBridgeProfile()
    {
        var profile = MediaBridgeProfileCatalog.MigrateLegacy(
            _settings.MediaBridgeProfiles,
            _settings.MediaBridgeLastProcessName,
            _settings.MediaBridgeLastWindowTitle,
            DateTime.UtcNow);
        if (profile is not null) _settings.MediaBridgeLastProfileId = profile.Id;
    }

    private MediaBridgeProfile UpsertMediaBridgeProfile(CapturableWindowInfo window)
    {
        _settings.MediaBridgeProfiles ??= new List<MediaBridgeProfile>();
        return MediaBridgeProfileCatalog.Upsert(_settings.MediaBridgeProfiles, window, DateTime.UtcNow);
    }

    private CapturableWindowInfo? ResolveWindowForMediaBridgeProfile(MediaBridgeProfile profile)
    {
        IReadOnlyList<CapturableWindowInfo> windows;
        try
        {
            windows = _windowCaptureService.EnumerateCapturableWindows();
        }
        catch
        {
            return null;
        }

        return MediaBridgeProfileCatalog.Resolve(profile, windows);
    }

    private void LaunchMediaBridgeProfile(MediaBridgeProfile profile)
    {
        try
        {
            var browserProfile = MediaBridgeProfileCatalog.IsBrowserProcess(profile.ProcessName);
            if (!browserProfile && !string.IsNullOrWhiteSpace(profile.ExecutablePath) && File.Exists(profile.ExecutablePath))
            {
                Process.Start(new ProcessStartInfo { FileName = profile.ExecutablePath, UseShellExecute = true });
                AppendLog($"Media source launched: {profile.DisplayName}.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(profile.BrowserFallbackUrl))
            {
                Process.Start(new ProcessStartInfo { FileName = profile.BrowserFallbackUrl, UseShellExecute = true });
                AppendLog($"Media source opened in browser: {profile.DisplayName}.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(profile.ExecutablePath) && File.Exists(profile.ExecutablePath))
            {
                Process.Start(new ProcessStartInfo { FileName = profile.ExecutablePath, UseShellExecute = true });
                AppendLog($"Media source launched: {profile.DisplayName}.");
                return;
            }

            AppendLog($"Media source cannot be launched: {profile.DisplayName}.");
        }
        catch (Exception ex)
        {
            AppendLog($"Launch media source error: {ex.Message}");
        }
    }

    private void OnSceneVoicePresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSceneUi || _selectedScene is null)
        {
            return;
        }

        if (SceneVoicePresetComboBox.SelectedItem is not VoicePreset preset)
        {
            return;
        }

        SceneVoiceState.Capture(_selectedScene, preset);
        SaveSelectedSceneEditorChange($"Scene voice preset selected: {preset.Name}");
    }

    private void OnSceneLoopPlayLoopClick(object sender, RoutedEventArgs e)
    {
        if (!RequireSceneActiveForPlayback(_selectedScene, "play the looped sound"))
        {
            return;
        }

        PlaySceneLoopedSound(loop: true);
    }

    private void OnSceneLoopPlayOnceClick(object sender, RoutedEventArgs e)
    {
        var loopedButton = GetSelectedSceneLoopedButton();
        if (_selectedScene is null || loopedButton is null)
        {
            return;
        }

        if (!RequireSceneActiveForPlayback(_selectedScene, "pause or resume the looped sound"))
        {
            return;
        }

        var playbackKey = SceneLoopPlaybackKey(_selectedScene.Id, loopedButton.Id);
        var status = _engine?.GetSoundStatus(playbackKey) ?? SoundboardStatus.Empty;
        if (status.IsActive)
        {
            var paused = _engine?.ToggleSoundPause(playbackKey) ?? false;
            UpdateSceneTimelines();
            RefreshSceneLoopActionButtons();
            AppendLog(paused ? "Scene looped sound paused." : "Scene looped sound resumed.");
            return;
        }

        PlaySceneLoopedSound(loop: true);
        RefreshSceneLoopActionButtons();
    }

    private void OnSceneLoopRemoveClick(object sender, RoutedEventArgs e)
    {
        var loopedButton = GetSelectedSceneLoopedButton();
        if (_selectedScene is null || loopedButton is null)
        {
            return;
        }

        var soundName = PickSound(loopedButton.SoundId)?.DisplayName ?? loopedButton.LocalName ?? loopedButton.SoundId;
        StopSceneSoundButton(_selectedScene, loopedButton);
        _selectedScene.SoundButtons.RemoveAll(b => b.Id == loopedButton.Id);
        NormalizeSceneButtonSortOrder(_selectedScene);
        SaveSelectedSceneEditorChange($"Scene looped sound removed: {soundName}");
    }

    private async void OnSceneLoopChooseClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            return;
        }

        var sound = await ShowSceneSoundPickerDialogAsync(UiText.L("Choose_looped_sound_e7a16c27"));
        if (sound is null)
        {
            return;
        }

        var loopedButton = GetSelectedSceneLoopedButton();
        if (loopedButton is null)
        {
            var nextOrder = _selectedScene.SoundButtons.Count == 0
                ? 0
                : _selectedScene.SoundButtons.Max(b => b.SortOrder) + 1;
            _selectedScene.SoundButtons.Add(new SceneSoundButton
            {
                SoundId = sound.Id,
                LocalName = null,
                VirtualMicVolume = 1.0,
                HeadphonesVolume = 1.0,
                IsLooped = true,
                SortOrder = nextOrder
            });
        }
        else
        {
            StopSceneSoundButton(_selectedScene, loopedButton);
            loopedButton.SoundId = sound.Id;
            loopedButton.LocalName = null;
        }

        EnforceSingleLoopedSceneSound(_selectedScene);
        SaveSelectedSceneEditorChange($"Scene looped sound selected: {sound.DisplayName}");
    }

    private void PlaySceneLoopedSound(bool loop)
    {
        var loopedButton = GetSelectedSceneLoopedButton();
        if (loopedButton is null)
        {
            AppendLog("No looped sound selected for this scene.");
            return;
        }

        var sound = PickSound(loopedButton.SoundId);
        if (sound is null)
        {
            AppendLog($"Scene looped sound target is missing: {loopedButton.LocalName ?? loopedButton.SoundId}");
            return;
        }

        if (_selectedScene is not null)
        {
            if (!RequireSceneActiveForPlayback(_selectedScene, "play the looped sound"))
            {
                return;
            }

            PlaySceneSound(_selectedScene, loopedButton, sound, loop, "Scene looped sound");
            RefreshSceneLoopActionButtons();
        }
    }

    private void OnSceneVoicePresetClearClick(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is null)
        {
            return;
        }

        SceneVoiceState.Clear(_selectedScene);
        RefreshSceneVoicePresetComboBox();
        SaveSelectedSceneEditorChange("Scene voice preset cleared.");
    }

    private void OnSceneVoicePresetCreateClick(object sender, RoutedEventArgs e)
    {
        MainTabView.SelectedIndex = 1;
        AppendLog("Open Voice Changer to create a new preset.");
    }

    private void OnSceneAutostartLoopsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSceneUi || _selectedScene is null || SceneAutostartLoopsCheckBox is null)
        {
            return;
        }

        _selectedScene.AutoStartLoopedSounds = SceneAutostartLoopsCheckBox.IsChecked == true;
        SaveSelectedSceneEditorChange(_selectedScene.AutoStartLoopedSounds
            ? "Scene loop autostart enabled."
            : "Scene loop autostart disabled.");
    }

    private void LoadVoicePresetsIntoUi()
    {
        try
        {
            _voicePresets = _voicePresetStore.LoadPresets();
            RebuildVoicePresetButtons();
            RefreshSceneVoicePresetComboBox();
            AppendLog($"Voice presets loaded: {_voicePresets.Count}. Folder: {_voicePresetStore.PresetsDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice presets load error: {ex.Message}");
        }
    }

    private void RebuildVoicePresetButtons()
    {
        if (VoicePresetsListView is null)
        {
            return;
        }

        VoicePresetsListView.Items.Clear();
        var visiblePresets = _voicePresets.Where(preset =>
            string.IsNullOrWhiteSpace(_voicePresetSearchText)
            || preset.Name.Contains(_voicePresetSearchText, StringComparison.CurrentCultureIgnoreCase));

        foreach (var preset in visiblePresets)
        {
            VoicePresetsListView.Items.Add(CreateVoicePresetTile(preset));
        }
    }


    private static readonly VoicePresetIconChoice[] VoicePresetIconChoices =
    {
        new("Microphone", "\uE720", true),
        new("Speaker", "\uE767", true),
        new("Headphones", "\uE7F6", true),
        new("Music", "\uE8D6", true),
        new("Radio", "\uE789", true),
        new("Robot", "🤖", false),
        new("Alien", "👽", false),
        new("Monster", "👾", false),
        new("Ghost", "👻", false),
        new("Skull", "💀", false),
        new("Fire", "🔥", false),
        new("Snow", "❄️", false),
        new("Storm", "⚡", false),
        new("Star", "⭐", false),
        new("Moon", "🌙", false),
        new("Sun", "☀️", false),
        new("Cloud", "☁️", false),
        new("Rain", "🌧️", false),
        new("Rainbow", "🌈", false),
        new("Wind", "💨", false),
        new("Water", "💧", false),
        new("Wave", "🌊", false),
        new("Leaf", "🍃", false),
        new("Tree", "🌲", false),
        new("Mushroom", "🍄", false),
        new("Cat", "🐱", false),
        new("Dog", "🐶", false),
        new("Wolf", "🐺", false),
        new("Dragon", "🐉", false),
        new("Owl", "🦉", false),
        new("Frog", "🐸", false),
        new("Bat", "🦇", false),
        new("Snake", "🐍", false),
        new("Fox", "🦊", false),
        new("Bear", "🐻", false),
        new("Laugh", "😄", false),
        new("Cool", "😎", false),
        new("Sad", "😢", false),
        new("Angry", "😡", false),
        new("Demon", "😈", false),
        new("Clown", "🤡", false),
        new("Wizard", "🧙", false),
        new("Ninja", "🥷", false),
        new("Crown", "👑", false),
        new("Gem", "💎", false),
        new("Crystal Ball", "🔮", false),
        new("Dice", "🎲", false),
        new("Game", "🎮", false),
        new("Drama", "🎭", false),
        new("Piano", "🎹", false),
        new("Guitar", "🎸", false),
        new("Drum", "🥁", false),
        new("Saxophone", "🎷", false),
        new("Trumpet", "🎺", false),
        new("Bell", "🔔", false),
        new("Alarm", "⏰", false),
        new("Hourglass", "⏳", false),
        new("Rocket", "🚀", false),
        new("UFO", "🛸", false),
        new("Car", "🚗", false),
        new("Train", "🚂", false),
        new("Ship", "🚢", false),
        new("Plane", "✈️", false),
        new("Sword", "⚔️", false),
        new("Shield", "🛡️", false),
        new("Bomb", "💣", false),
        new("Magic", "✨", false),
        new("Sparkles", "💫", false),
        new("Heart", "❤️", false),
        new("Broken Heart", "💔", false),
        new("Mask", "😷", false),
        new("Microphone Emoji", "🎙️", false),
        new("Headphones Emoji", "🎧", false),
        new("Speaker Emoji", "🔊", false),
        new("Muted", "🔇", false)
    };

    private static string NormalizeVoicePresetIcon(string? icon)
    {
        return string.IsNullOrWhiteSpace(icon) ? DefaultVoicePresetIcon : icon.Trim();
    }

    private static bool IsMdl2VoicePresetIcon(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return true;
        }

        return VoicePresetIconChoices.Any(choice => choice.UseMdl2 && string.Equals(choice.Icon, icon, StringComparison.Ordinal));
    }

    private TextBlock CreateVoicePresetIconTextBlock(string? icon, double fontSize)
    {
        var normalized = NormalizeVoicePresetIcon(icon);
        return new TextBlock
        {
            Text = normalized,
            FontFamily = new FontFamily(IsMdl2VoicePresetIcon(normalized) ? "Segoe MDL2 Assets" : "Segoe UI Emoji"),
            FontSize = fontSize,
            Foreground = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
    }

    private static void AttachIconPickerWheelRouting(UIElement source, ScrollViewer targetScrollViewer)
    {
        source.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, args) =>
        {
            var delta = args.GetCurrentPoint(targetScrollViewer).Properties.MouseWheelDelta;
            if (delta == 0)
            {
                return;
            }

            TryScrollViewer(targetScrollViewer, delta, 52.0);
            args.Handled = true;
        }), true);
    }

    private async Task<(string Name, string Icon)?> ShowVoicePresetNameAndIconDialogAsync(string title, string initialName, string? initialIcon)
    {
        var selectedIcon = NormalizeVoicePresetIcon(initialIcon);
        var nameBox = new TextBox
        {
            PlaceholderText = UiText.L("Preset_name_e534a666"),
            Text = initialName,
            MinWidth = 360
        };

        var iconGrid = new VariableSizedWrapGrid
        {
            Orientation = Orientation.Horizontal,
            ItemWidth = 52,
            ItemHeight = 52,
            MaximumRowsOrColumns = 8,
            MinWidth = 416
        };

        var buttons = new List<ToggleButton>();
        foreach (var choice in VoicePresetIconChoices)
        {
            var button = new ToggleButton
            {
                Width = 44,
                Height = 44,
                MinWidth = 0,
                Tag = choice.Icon,
                Content = CreateVoicePresetIconTextBlock(choice.Icon, choice.UseMdl2 ? 22 : 24),
                IsChecked = string.Equals(choice.Icon, selectedIcon, StringComparison.Ordinal)
            };
            ToolTipService.SetToolTip(button, UiText.IconName(choice.Name));
            button.Checked += (_, _) =>
            {
                selectedIcon = (string)button.Tag;
                foreach (var other in buttons.Where(other => !ReferenceEquals(other, button)))
                {
                    other.IsChecked = false;
                }
            };
            buttons.Add(button);
            iconGrid.Children.Add(button);
        }

        if (!buttons.Any(button => button.IsChecked == true) && buttons.Count > 0)
        {
            buttons[0].IsChecked = true;
            selectedIcon = (string)buttons[0].Tag;
        }

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("Icon_a35abcd6"),
            Opacity = 0.78,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        var iconScrollViewer = new ScrollViewer
        {
            Content = iconGrid,
            MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        panel.Children.Add(iconScrollViewer);

        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = UiText.L("OK_565339bc"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        ContentDialogResult result;
        _suppressMainTabWheelRouting = true;
        _activeIconPickerScrollViewer = iconScrollViewer;
        _activeIconPickerWheelZoneElement = iconScrollViewer;
        _activeModalWheelZoneLeftExtensionRatio = 0.0;
        _activeModalWheelZoneRightExtensionRatio = ModalWheelZoneExpandRightRatio;
        _activeModalWheelZoneHorizontalShiftRatio = IconPickerWheelZoneShiftRightRatio;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            _activeIconPickerScrollViewer = null;
            _activeIconPickerWheelZoneElement = null;
            _activeModalWheelZoneLeftExtensionRatio = 0.0;
            _activeModalWheelZoneRightExtensionRatio = 0.0;
            _activeModalWheelZoneHorizontalShiftRatio = 0.0;
            _suppressMainTabWheelRouting = false;
        }

        return result == ContentDialogResult.Primary
            ? (nameBox.Text.Trim(), selectedIcon)
            : null;
    }

    private FrameworkElement CreateVoicePresetTile(VoicePreset preset)
    {
        var isSelected = string.Equals(_lastAppliedVoicePresetName, preset.Name, StringComparison.CurrentCultureIgnoreCase);
        var button = new Button
        {
            Height = 58,
            Margin = new Thickness(0, 0, 0, 6),
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6),
            Tag = preset,
            BorderThickness = new Thickness(isSelected ? 1.2 : 1.0),
            BorderBrush = Application.Current.Resources["VoiSee.PanelBorderBrush"] as Brush,
            Style = Application.Current.Resources["VoiSee.Style.Button"] as Style
        };

        var grid = new Grid { ColumnSpacing = 9 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconHost = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(8),
            Background = Application.Current.Resources["VoiSee.CardValueBackgroundBrush"] as Brush,
            BorderBrush = Application.Current.Resources["VoiSee.CardValueBorderBrush"] as Brush,
            BorderThickness = new Thickness(1),
            Child = CreateVoicePresetIconTextBlock(preset.Icon, 19)
        };
        grid.Children.Add(iconHost);

        var details = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(new OverflowMarqueeText
        {
            Text = preset.Name,
            TextFontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextFontSize = 13
        });
        var effectCount = preset.EffectOrder?.Count ?? 0;
        var subtitle = string.IsNullOrWhiteSpace(preset.PresetHotkey)
            ? UiText.L("0_effect_1_db8c979f", effectCount, (effectCount == 1 ? string.Empty : "s"))
            : UiText.L("0_effects_1_20828fa9", effectCount, preset.PresetHotkey);
        details.Children.Add(new OverflowMarqueeText
        {
            Text = subtitle,
            TextFontSize = 10,
            TextOpacity = 0.58
        });
        Grid.SetColumn(details, 1);
        grid.Children.Add(details);

        if (isSelected)
        {
            var selectedMark = new TextBlock
            {
                Text = "✓",
                FontSize = 18,
                Foreground = Application.Current.Resources["VoiSee.PrimaryTextBrush"] as Brush,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(selectedMark, 2);
            grid.Children.Add(selectedMark);
        }

        button.Content = grid;
        button.Click += OnVoicePresetClick;
        button.ContextFlyout = CreateVoicePresetFlyout(preset);
        return button;
    }

    private MenuFlyout CreateVoicePresetFlyout(VoicePreset preset)
    {
        var flyout = new MenuFlyout();

        var selectItem = new MenuFlyoutItem { Text = UiText.L("Select_2a78025d") };
        selectItem.Click += (_, _) => ApplyVoicePreset(preset);
        flyout.Items.Add(selectItem);

        var renameItem = new MenuFlyoutItem { Text = UiText.L("Rename_3064d79a") };
        renameItem.Click += async (_, _) => await RenameVoicePresetAsync(preset);
        flyout.Items.Add(renameItem);

        var recreateItem = new MenuFlyoutItem { Text = UiText.L("Recreate_15efb691") };
        recreateItem.Click += (_, _) => RecreateVoicePreset(preset);
        flyout.Items.Add(recreateItem);

        var hotkeyItem = new MenuFlyoutItem { Text = UiText.L("Choose_hotkey_c208d938") };
        hotkeyItem.Click += async (_, _) => await EditVoicePresetHotkeysAsync(preset);
        flyout.Items.Add(hotkeyItem);

        var copyJsonFileItem = new MenuFlyoutItem { Text = UiText.L("Copy_JSON_file_f97fdd48") };
        copyJsonFileItem.Click += async (_, _) => await CopyVoicePresetJsonFileToClipboardAsync(preset);
        flyout.Items.Add(copyJsonFileItem);

        var deleteItem = new MenuFlyoutItem { Text = UiText.L("Delete_e2d0a549") };
        deleteItem.Click += async (_, _) => await DeleteVoicePresetAsync(preset);
        flyout.Items.Add(deleteItem);

        return flyout;
    }

    private async Task CopyVoicePresetJsonFileToClipboardAsync(VoicePreset preset)
    {
        try
        {
            var path = preset.FilePath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                var refreshed = _voicePresetStore.LoadPresets()
                    .FirstOrDefault(p => string.Equals(p.Name, preset.Name, StringComparison.CurrentCultureIgnoreCase));
                path = refreshed?.FilePath;
            }

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                AppendLog($"Voice preset JSON copy failed: file not found for {preset.Name}.");
                return;
            }

            var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var dataPackage = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy
            };
            dataPackage.SetStorageItems(new[] { storageFile });
            Clipboard.SetContent(dataPackage);
            Clipboard.Flush();
            AppendLog($"Voice preset JSON file copied to clipboard: {System.IO.Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset JSON copy error: {ex.Message}");
        }
    }

    private async Task RenameVoicePresetAsync(VoicePreset preset)
    {
        var edited = await ShowVoicePresetNameAndIconDialogAsync(UiText.L("Rename_voice_preset_b3215d19"), preset.Name, preset.Icon);
        if (edited is null)
        {
            return;
        }

        var (newName, newIcon) = edited.Value;
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        try
        {
            _voicePresetStore.RenamePreset(preset, newName.Trim());
            preset.Icon = NormalizeVoicePresetIcon(newIcon);
            _voicePresetStore.OverwritePreset(preset);
            LoadVoicePresetsIntoUi();
            AppendLog($"Voice preset renamed: {preset.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset rename error: {ex.Message}");
        }
    }

    private void RecreateVoicePreset(VoicePreset preset)
    {
        try
        {
            var recreated = CaptureCurrentVoicePreset(preset.Name);
            recreated.Id = preset.Id;
            recreated.Icon = NormalizeVoicePresetIcon(preset.Icon);
            recreated.PushToTalkHotkey = preset.PushToTalkHotkey;
            recreated.PresetHotkey = preset.PresetHotkey;
            recreated.FilePath = preset.FilePath;
            _voicePresetStore.OverwritePreset(recreated);
            LoadVoicePresetsIntoUi();
            AppendLog($"Voice preset recreated from current sliders: {recreated.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset recreate error: {ex.Message}");
        }
    }

    private async Task EditVoicePresetHotkeysAsync(VoicePreset preset)
    {
        var panel = new StackPanel
        {
            Spacing = 12
        };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.L("Click_a_hotkey_button_then_press_a_key_or_Ctrl_326f8cfb"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.78
        });
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Push_to_talk_03fc694c"), preset.PushToTalkHotkey, out var pushToTalkButton));
        panel.Children.Add(CreateHotkeyCaptureRow(UiText.L("Preset_select_c33b05c0"), preset.PresetHotkey, out var presetButton));

        var dialog = new ContentDialog
        {
            Title = UiText.L("Hotkeys_0_a6461917", preset.Name),
            Content = panel,
            PrimaryButtonText = UiText.L("Save_1509f561"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        _capturingHotkey = true;
        try
        {
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return;
            }
        }
        finally
        {
            _capturingHotkey = false;
        }

        preset.PushToTalkHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(pushToTalkButton));
        preset.PresetHotkey = NormalizeOptionalHotkey(GetHotkeyButtonValue(presetButton));
        _voicePresetStore.OverwritePreset(preset);
        LoadVoicePresetsIntoUi();
        AppendLog($"Voice preset hotkeys saved: {preset.Name}");
    }

    private async Task DeleteVoicePresetAsync(VoicePreset preset)
    {
        var dialog = new ContentDialog
        {
            Title = UiText.L("Delete_voice_preset_fece6074"),
            Content = UiText.L("Delete_preset_0_The_JSON_file_will_be_removed__0d5b6007", preset.Name),
            PrimaryButtonText = UiText.L("Delete_e2d0a549"),
            CloseButtonText = UiText.L("Cancel_19766ed6"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            _voicePresetStore.DeletePreset(preset);
            LoadVoicePresetsIntoUi();
            AppendLog($"Voice preset deleted: {preset.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset delete error: {ex.Message}");
        }
    }

    private FrameworkElement CreateNewVoicePresetTile()
    {
        var stack = new StackPanel
        {
            Width = 104,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var button = new Button
        {
            Width = 84,
            Height = 84,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Content = new TextBlock
            {
                Text = "+",
                FontSize = 42,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        button.Click += OnNewVoicePresetClick;

        var label = new TextBlock
        {
            Text = UiText.L("New_preset_75be83ad"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        stack.Children.Add(button);
        stack.Children.Add(label);
        return stack;
    }

    private FrameworkElement CreateVoicePresetToolsTile()
    {
        var stack = new StackPanel
        {
            Width = 104,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var grid = new Grid
        {
            Width = 84,
            Height = 84,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            RowSpacing = 4
        };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var importButton = new Button
        {
            Content = UiText.L("Import_2cff9baa"),
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        importButton.Click += OnImportVoicePresetClick;
        Grid.SetRow(importButton, 0);

        var folderButton = new Button
        {
            Content = UiText.L("Folder_74ccd433"),
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        folderButton.Click += OnOpenVoicePresetsFolderClick;
        Grid.SetRow(folderButton, 1);

        grid.Children.Add(importButton);
        grid.Children.Add(folderButton);

        var label = new TextBlock
        {
            Text = UiText.L("Preset_tools_8f97e034"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        stack.Children.Add(grid);
        stack.Children.Add(label);
        return stack;
    }

    private async void OnImportVoicePresetClick(object sender, RoutedEventArgs e)
    {
        var filePath = await PickVoicePresetFileAsync();
        if (filePath is null)
        {
            return;
        }

        try
        {
            var importedPath = _voicePresetStore.ImportPreset(filePath);
            LoadVoicePresetsIntoUi();
            AppendLog($"Voice preset imported: {System.IO.Path.GetFileName(importedPath)}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset import error: {ex.Message}");
        }
    }

    private async Task<string?> PickVoicePresetFileAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private void OnOpenVoicePresetsFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_voicePresetStore.PresetsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _voicePresetStore.PresetsDirectory,
                UseShellExecute = true
            });
            AppendLog($"Voice presets folder opened: {_voicePresetStore.PresetsDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"Open voice presets folder error: {ex.Message}");
        }
    }

    private void OnVoicePresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: VoicePreset preset })
        {
            return;
        }

        ApplyVoicePreset(preset);
    }

    private void OnUpdateCurrentVoicePresetClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastAppliedVoicePresetName))
        {
            AppendLog("Voice preset update skipped: select a preset first.");
            return;
        }

        var preset = _voicePresets.FirstOrDefault(p =>
            string.Equals(p.Name, _lastAppliedVoicePresetName, StringComparison.CurrentCultureIgnoreCase));
        if (preset is null)
        {
            AppendLog("Voice preset update skipped: selected preset was not found.");
            return;
        }

        RecreateVoicePreset(preset);
    }

    private async void OnNewVoicePresetClick(object sender, RoutedEventArgs e)
    {
        var edited = await ShowVoicePresetNameAndIconDialogAsync(UiText.L("New_voice_preset_fddae719"), UiText.L("New_Preset_18ba9c86"), DefaultVoicePresetIcon);
        if (edited is null)
        {
            return;
        }

        var (name, icon) = edited.Value;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var preset = CaptureCurrentVoicePreset(name.Trim());
            preset.Icon = NormalizeVoicePresetIcon(icon);
            var path = _voicePresetStore.SavePreset(preset);
            LoadVoicePresetsIntoUi();
            AppendLog($"Voice preset saved: {preset.Name} -> {System.IO.Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            AppendLog($"Voice preset save error: {ex.Message}");
        }
    }

    private VoicePreset CaptureCurrentVoicePreset(string name) => _voiceState.Capture(name, DefaultVoicePresetIcon);

    private void ApplyVoicePreset(VoicePreset preset)
    {
        _loadingVoicePreset = true;
        try
        {
            ResetAllLibraryEffectControls();
            LoadEffectChainFromPreset(preset);
        }
        finally
        {
            _loadingVoicePreset = false;
        }

        UpdateVoiceSettingLabels();
        _lastAppliedVoicePresetName = preset.Name;
        RebuildVoicePresetButtons();
        ApplyLiveSettings($"voice preset applied: {preset.Name}");
    }

    private void LoadEffectChainFromPreset(VoicePreset preset)
    {
        _voiceState.Restore(preset);
        RebuildEffectChainCards();
    }

    private static bool IsLegacyEffectActive(string effectKey, double legacyValue)
    {
        return effectKey switch
        {
            "Gate" or "Compressor" => legacyValue > -99.5,
            "Robot" or "Echo" or "Radio" or "Alien" or "Distortion" or "Tremolo" or "Reverb" or "BitCrusher"
                or "Chorus" or "Flanger" or "Phaser" or "Vibrato" or "Doubler" or "RingMod"
                or "Chipmunk" or "Giant" or "Ghost" or "Stutter" or "Wobbly"
                or "GenderMale" or "GenderFemale" or "Possessed" or "Megaphone" or "Helicopter" or "Cyborg" or "BrokenRadio" or "Vocoder" => legacyValue > 0.5,
            _ => Math.Abs(legacyValue) > 0.5
        };
    }

    private void SetVoiceControlFromPreset(Slider slider, TextBox textBox, VoicePreset preset, string key)
    {
        if (preset.Sliders is not null && preset.Sliders.TryGetValue(key, out var value))
        {
            SetVoiceControl(slider, textBox, value);
        }
    }

    private void SetVoiceControl(Slider slider, TextBox textBox, double value)
    {
        value = Clamp(value, slider.Minimum, slider.Maximum);
        _syncingVoiceControls = true;
        try
        {
            slider.Value = value;
            textBox.Text = ((int)Math.Round(value)).ToString();
        }
        finally
        {
            _syncingVoiceControls = false;
        }
    }

    private void SyncVoiceTextBoxFromSlider(Slider slider)
    {
        var value = (int)Math.Round(slider.Value);
        var textBox = GetVoiceTextBoxForSlider(slider);
        if (textBox is not null)
        {
            textBox.Text = value.ToString();
        }
    }

    private void SyncVoiceSliderFromTextBox(TextBox textBox, double value)
    {
        var slider = GetVoiceSliderForTextBox(textBox);
        if (slider is not null)
        {
            slider.Value = Clamp(value, slider.Minimum, slider.Maximum);
        }
    }

    private TextBox? GetVoiceTextBoxForSlider(Slider slider)
    {
        if (slider == VoiceGainSlider) return VoiceGainValueBox;
        if (slider == GateThresholdSlider) return GateThresholdValueBox;
        if (slider == CompressorThresholdSlider) return CompressorThresholdValueBox;
        if (slider == PitchSlider) return PitchValueBox;
        if (slider == FormantSlider) return FormantValueBox;
        if (slider == BassSlider) return BassValueBox;
        if (slider == TrebleSlider) return TrebleValueBox;
        if (slider == DistortionSlider) return DistortionValueBox;
        if (slider == RobotSlider) return RobotValueBox;
        if (slider == TremoloSlider) return TremoloValueBox;
        if (slider == EchoSlider) return EchoValueBox;
        if (slider == ReverbSlider) return ReverbValueBox;
        if (slider == RadioSlider) return RadioValueBox;
        if (slider == BitCrusherSlider) return BitCrusherValueBox;
        if (slider == AlienSlider) return AlienValueBox;
        if (slider == ChorusSlider) return ChorusValueBox;
        if (slider == FlangerSlider) return FlangerValueBox;
        if (slider == PhaserSlider) return PhaserValueBox;
        if (slider == VibratoSlider) return VibratoValueBox;
        if (slider == DoublerSlider) return DoublerValueBox;
        if (slider == RingModSlider) return RingModValueBox;
        if (slider == ChipmunkSlider) return ChipmunkValueBox;
        if (slider == GiantSlider) return GiantValueBox;
        if (slider == GhostSlider) return GhostValueBox;
        if (slider == StutterSlider) return StutterValueBox;
        if (slider == WobblySlider) return WobblyValueBox;
        if (slider == GenderMaleSlider) return GenderMaleValueBox;
        if (slider == GenderFemaleSlider) return GenderFemaleValueBox;
        if (slider == PossessedSlider) return PossessedValueBox;
        if (slider == MegaphoneSlider) return MegaphoneValueBox;
        if (slider == HelicopterSlider) return HelicopterValueBox;
        if (slider == CyborgSlider) return CyborgValueBox;
        if (slider == BrokenRadioSlider) return BrokenRadioValueBox;
        if (slider == VocoderSlider) return VocoderValueBox;
        return null;
    }

    private Slider? GetVoiceSliderForTextBox(TextBox textBox)
    {
        if (textBox == VoiceGainValueBox) return VoiceGainSlider;
        if (textBox == GateThresholdValueBox) return GateThresholdSlider;
        if (textBox == CompressorThresholdValueBox) return CompressorThresholdSlider;
        if (textBox == PitchValueBox) return PitchSlider;
        if (textBox == FormantValueBox) return FormantSlider;
        if (textBox == BassValueBox) return BassSlider;
        if (textBox == TrebleValueBox) return TrebleSlider;
        if (textBox == DistortionValueBox) return DistortionSlider;
        if (textBox == RobotValueBox) return RobotSlider;
        if (textBox == TremoloValueBox) return TremoloSlider;
        if (textBox == EchoValueBox) return EchoSlider;
        if (textBox == ReverbValueBox) return ReverbSlider;
        if (textBox == RadioValueBox) return RadioSlider;
        if (textBox == BitCrusherValueBox) return BitCrusherSlider;
        if (textBox == AlienValueBox) return AlienSlider;
        if (textBox == ChorusValueBox) return ChorusSlider;
        if (textBox == FlangerValueBox) return FlangerSlider;
        if (textBox == PhaserValueBox) return PhaserSlider;
        if (textBox == VibratoValueBox) return VibratoSlider;
        if (textBox == DoublerValueBox) return DoublerSlider;
        if (textBox == RingModValueBox) return RingModSlider;
        if (textBox == ChipmunkValueBox) return ChipmunkSlider;
        if (textBox == GiantValueBox) return GiantSlider;
        if (textBox == GhostValueBox) return GhostSlider;
        if (textBox == StutterValueBox) return StutterSlider;
        if (textBox == WobblyValueBox) return WobblySlider;
        if (textBox == GenderMaleValueBox) return GenderMaleSlider;
        if (textBox == GenderFemaleValueBox) return GenderFemaleSlider;
        if (textBox == PossessedValueBox) return PossessedSlider;
        if (textBox == MegaphoneValueBox) return MegaphoneSlider;
        if (textBox == HelicopterValueBox) return HelicopterSlider;
        if (textBox == CyborgValueBox) return CyborgSlider;
        if (textBox == BrokenRadioValueBox) return BrokenRadioSlider;
        if (textBox == VocoderValueBox) return VocoderSlider;
        return null;
    }

    private static bool TryParseVoiceValue(string text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "-" || text.Trim() == "+")
        {
            return false;
        }

        if (!int.TryParse(text.Trim(), out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static double GetVoiceValue(Slider slider, TextBox textBox)
    {
        return TryParseVoiceValue(textBox.Text, out var value)
            ? Clamp(value, slider.Minimum, slider.Maximum)
            : slider.Value;
    }

    private void UpdateVoiceMonitorButton()
    {
        if (EqualizerVoiceMonitorButton is not null) EqualizerVoiceMonitorButton.Content = _voiceMonitorEnabled ? UiText.L("Text_184dd8c0") : UiText.L("Text_5d5a6cce");
        var text = _voiceMonitorEnabled ? UiText.L("Voice_Monitor_On_d727af9c") : UiText.L("Voice_Monitor_Off_f0b11e44");
        if (VoiceMonitorButton is not null)
        {
            VoiceMonitorButton.Content = text;
        }

        if (SceneVoiceMonitorButton is not null)
        {
            SceneVoiceMonitorButton.Content = text;
        }
    }

    private void UpdateAllLabels()
    {
        UpdateDelayLabel();
        UpdateSoundVolumeLabels();
        UpdateSceneVolumeLabels();
        UpdateOutputVolumeLabels();
        UpdateNoiseSuppressionUi();
        UpdateVoiceSettingLabels();
        UpdateVoiceMonitorButton();
        UpdateBottomStats();
        UpdateTimeline();
        UpdateBottomPanelVisibility();
        UpdateTransportHotkeySummary();
    }

    private void UpdateDelayLabel()
    {
        if (DelayLabel is null || SoundVirtualDelaySlider is null) return;
        DelayLabel.Text = UiText.L("SoundBoard_Delay_0_ms_19a3a664", (int)Math.Round(SoundVirtualDelaySlider.Value));
    }

    private void UpdateSoundVolumeLabels()
    {
        if (SoundVirtualVolumeLabel is null || SoundMonitorVolumeLabel is null) return;
        SoundVirtualVolumeLabel.Text = UiText.L("SoundBoard_Virtual_Mic_0_91433000", (int)Math.Round(SoundVirtualVolumeSlider.Value * 100));
        SoundMonitorVolumeLabel.Text = UiText.L("SoundBoard_Headphones_0_ba1b0dd3", (int)Math.Round(SoundMonitorVolumeSlider.Value * 100));
    }

    private void UpdateSceneVolumeLabels()
    {
        if (SceneLoopHeadphonesVolumeValueBox is not null && SceneLoopHeadphonesVolumeSlider is not null)
        {
            SceneLoopHeadphonesVolumeValueBox.Text = $"{(int)Math.Round(SceneLoopHeadphonesVolumeSlider.Value * 100)}%";
        }

        if (SceneLoopVirtualMicVolumeValueBox is not null && SceneLoopVirtualMicVolumeSlider is not null)
        {
            SceneLoopVirtualMicVolumeValueBox.Text = $"{(int)Math.Round(SceneLoopVirtualMicVolumeSlider.Value * 100)}%";
        }

    }

    private void UpdateOutputVolumeLabels()
    {
        if (VirtualOutputVolumeLabel is null || VirtualOutputVolumeSlider is null) return;
        VirtualOutputVolumeLabel.Text = UiText.L("Virtual_Mic_Master_0_69721452", (int)Math.Round(VirtualOutputVolumeSlider.Value * 100));
    }

    private void UpdateVoiceSettingLabels()
    {
        if (VoiceGainLabel is null) return;
        VoiceGainLabel.Text = UiText.L("Voice_Gain_85e54875");
        GateThresholdLabel.Text = UiText.L("Gate_fa77a525");
        CompressorThresholdLabel.Text = UiText.L("Compressor_75e948e4");
        PitchLabel.Text = UiText.L("Pitch_6af11cc5");
        FormantLabel.Text = UiText.L("Formant_5f2de693");
        BassLabel.Text = UiText.L("Bass_ca445e86");
        TrebleLabel.Text = UiText.L("Treble_7891c4a9");
        DistortionLabel.Text = UiText.L("Distortion_ab6e8c54");
        RobotLabel.Text = UiText.L("Robot_3bf6b51b");
        TremoloLabel.Text = UiText.L("Tremolo_fd73295b");
        EchoLabel.Text = UiText.L("Echo_8335e4c9");
        ReverbLabel.Text = UiText.L("Reverb_bf7d7f51");
        RadioLabel.Text = UiText.L("Radio_2a7dfeb2");
        BitCrusherLabel.Text = UiText.L("Bit_Crusher_6b8f0f97");
        AlienLabel.Text = UiText.L("Alien_72e4646b");
        ChorusLabel.Text = UiText.L("Chorus_89ae15b9");
        FlangerLabel.Text = UiText.L("Flanger_1c35e606");
        PhaserLabel.Text = UiText.L("Phaser_1083767b");
        VibratoLabel.Text = UiText.L("Vibrato_d2af1e9d");
        DoublerLabel.Text = UiText.L("Doubler_031420b5");
        RingModLabel.Text = UiText.L("Ring_Mod_71c5faf9");
        ChipmunkLabel.Text = UiText.L("Chipmunk_04ca704f");
        GiantLabel.Text = UiText.L("Giant_db5bea37");
        GhostLabel.Text = UiText.L("Ghost_df1bc498");
        StutterLabel.Text = UiText.L("Stutter_3dd08259");
        WobblyLabel.Text = UiText.L("Wobbly_9f8aa090");
        GenderMaleLabel.Text = UiText.L("Gender_Male_66b5b012");
        GenderFemaleLabel.Text = UiText.L("Gender_Female_919650a6");
        PossessedLabel.Text = UiText.L("Possessed_ef0b496b");
        MegaphoneLabel.Text = UiText.L("Megaphone_b9b9cdc7");
        HelicopterLabel.Text = UiText.L("Helicopter_0fa9e71f");
        CyborgLabel.Text = UiText.L("Cyborg_b98c9f3a");
        BrokenRadioLabel.Text = UiText.L("Broken_Radio_ef820c0f");
        VocoderLabel.Text = UiText.L("Vocoder_927878ea");
    }

    private static string FormatSigned(double value)
    {
        var rounded = (int)Math.Round(value);
        return rounded > 0 ? "+" + rounded : rounded.ToString();
    }

    private void UpdateBottomStats()
    {
        if (CategoryInfoTextBlock is null)
        {
            return;
        }

        var category = CurrentCategory;
        var soundsInCategory = category is null
            ? Enumerable.Empty<SoundBoardSound>()
            : _library.Sounds.Where(s => s.CategoryId == category.Id);
        var soundCount = soundsInCategory.Count();
        var categoryUsage = category?.UsageCount ?? 0;
        var soundUsage = soundsInCategory.Sum(s => s.UsageCount);
        var visibleCount = FilterSoundsForSelectedCategory().Count();

        CategoryInfoTextBlock.Text =
            UiText.L("Categories_0_7a66421f", _library.Categories.Count) +
            UiText.L("Tracks_in_category_0_851c29bf", soundCount) +
            UiText.L("Visible_tracks_0_fb7ccdea", visibleCount) +
            UiText.L("Category_uses_0_da0cc866", categoryUsage) +
            UiText.L("Track_uses_0_eb05e0ea", soundUsage);
    }

    private void RefreshAutostartState()
    {
        if (StartWithWindowsCheckBox is null)
        {
            return;
        }

        try
        {
            _updatingAutostartUi = true;
            StartWithWindowsCheckBox.IsChecked = _autostartService.IsEnabled();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Autostart state read error: " + ex);
            StartWithWindowsCheckBox.IsChecked = false;
        }
        finally
        {
            _updatingAutostartUi = false;
        }
    }

    private async void OnStartWithWindowsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || _updatingAutostartUi || StartWithWindowsCheckBox is null)
        {
            return;
        }

        var enabled = StartWithWindowsCheckBox.IsChecked == true;
        try
        {
            _autostartService.SetEnabled(enabled);
            RefreshAutostartState();
            AppendLog(enabled
                ? "Windows autostart enabled: VoiSee will start hidden in the notification area."
                : "Windows autostart disabled.");
        }
        catch (Exception ex)
        {
            StartupLog.Write("Autostart update error: " + ex);
            RefreshAutostartState();
            await ShowMessageDialogAsync(UiText.L("Autostart_error_0bfacf75"), ex.Message);
        }
    }

    private void SaveCurrentSettings()
    {
        if (_loadingSettings) return;

        _settings.SchemaVersion = 12;

        var input = InputDeviceComboBox?.SelectedItem as AudioDeviceInfo;
        var virtualOutput = VirtualOutputComboBox?.SelectedItem as AudioDeviceInfo;
        var monitor = MonitorOutputComboBox?.SelectedItem as AudioDeviceInfo;

        _settings.InputDeviceId = input?.Id;
        _settings.InputDeviceName = input?.FriendlyName;
        _settings.VirtualOutputDeviceId = virtualOutput?.Id;
        _settings.VirtualOutputDeviceName = virtualOutput?.FriendlyName;
        _settings.MonitorOutputDeviceId = monitor?.Id;
        _settings.MonitorOutputDeviceName = monitor?.FriendlyName;
        _settings.LastSoundFilePath = _soundFilePath;
        _settings.LastSoundId = _selectedSound?.Id;
        _settings.LastSoundCategoryId = CurrentCategory?.Id;

        _settings.VirtualMicMasterVolume = VirtualOutputVolumeSlider?.Value ?? 1.0;
        _settings.VoiceMonitorEnabled = _voiceMonitorEnabled;
        _settings.SoundBoardVirtualMicVolume = SoundVirtualVolumeSlider?.Value ?? 1.0;
        _settings.SoundBoardHeadphonesVolume = SoundMonitorVolumeSlider?.Value ?? 1.0;
        _settings.SoundBoardVirtualMicDelayMs = SoundVirtualDelaySlider?.Value ?? 85.0;
        _settings.MediaBridgeVirtualMicVolume = MediaBridgeVolumeSlider?.Value ?? 1.0;
        var noiseMode = GetSelectedNoiseSuppressionMode();
        _settings.EchoCancellationEnabled = EchoCancellationSwitch.IsOn;
        _settings.RoomEchoReductionEnabled = EchoCancellationSwitch.IsOn;
        _settings.EchoReferenceDeviceId = null;
        _settings.NoiseSuppressionMode = noiseMode.ToString();
        _settings.NoiseSuppressionEnabled = noiseMode != NoiseSuppressionMode.Off;
        _settings.NoiseSuppressionStrength = NoiseSuppressionStrengthSlider?.Value ?? 70.0;
        _settings.ActiveVoiceEffectOrder = _effectChainOrder.ToList();
        _settings.ActiveVoiceBypassedEffects = _bypassedEffectKeys.ToList();
        _settings.ActiveVoiceChainBypassed = _effectChainBypassed;
        _settings.ActiveVoiceEffectValues = new Dictionary<string, double>(_activeEffectValues, StringComparer.OrdinalIgnoreCase);

        _settings.VoiceGain = ToLegacyEffectValue("VoiceGain", GetActiveEffectValue("VoiceGain"));
        _settings.VoiceGate = ToLegacyEffectValue("Gate", GetActiveEffectValue("Gate"));
        _settings.VoiceCompressor = ToLegacyEffectValue("Compressor", GetActiveEffectValue("Compressor"));
        _settings.VoicePitch = ToLegacyEffectValue("Pitch", GetActiveEffectValue("Pitch"));
        _settings.VoiceFormant = ToLegacyEffectValue("Formant", GetActiveEffectValue("Formant"));
        _settings.VoiceBass = ToLegacyEffectValue("Bass", GetActiveEffectValue("Bass"));
        _settings.VoiceTreble = ToLegacyEffectValue("Treble", GetActiveEffectValue("Treble"));
        _settings.VoiceDistortion = ToLegacyEffectValue("Distortion", GetActiveEffectValue("Distortion"));
        _settings.VoiceRobot = ToLegacyEffectValue("Robot", GetActiveEffectValue("Robot"));
        _settings.VoiceTremolo = ToLegacyEffectValue("Tremolo", GetActiveEffectValue("Tremolo"));
        _settings.VoiceEcho = ToLegacyEffectValue("Echo", GetActiveEffectValue("Echo"));
        _settings.VoiceReverb = ToLegacyEffectValue("Reverb", GetActiveEffectValue("Reverb"));
        _settings.VoiceRadio = ToLegacyEffectValue("Radio", GetActiveEffectValue("Radio"));
        _settings.VoiceBitCrusher = ToLegacyEffectValue("BitCrusher", GetActiveEffectValue("BitCrusher"));
        _settings.VoiceAlien = ToLegacyEffectValue("Alien", GetActiveEffectValue("Alien"));

        // Keep legacy dB fields meaningful for older settings readers.
        _settings.VoiceGainDb = MapCentered(_settings.VoiceGain, 0, -24, 12);
        _settings.GateThresholdDb = MapCentered(_settings.VoiceGate, -45, -70, -20);
        _settings.CompressorThresholdDb = MapCentered(_settings.VoiceCompressor, -24, -60, -6);

        try { ScheduleSettingsSave(); }
        catch (Exception storageError) { AppendLog("Settings were not saved: " + storageError.Message); }
    }



    private async Task ShowMessageDialogAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = UiText.ErrorMessage(message),
            CloseButtonText = UiText.L("OK_565339bc"),
            XamlRoot = ((FrameworkElement)Content).XamlRoot
        };
        await dialog.ShowAsync();
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (_logBuffer.Length > 0)
        {
            _logBuffer.AppendLine();
        }

        if (_logBuffer.Length > 64 * 1024) _logBuffer.Remove(0, _logBuffer.Length - 48 * 1024);
        _logBuffer.Append(line);
        if (_advancedLogTextBlock is not null)
        {
            DispatcherQueue.TryEnqueue(() => RefreshAdvancedLogViewer(scrollToEnd: true));
        }
    }
    private readonly record struct VoicePresetIconChoice(string Name, string Icon, bool UseMdl2);

    private sealed record ThemeComboItem(string DisplayName, string? FilePath, bool IsDefault);
}

