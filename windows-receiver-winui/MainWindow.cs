using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using NAudio.Wave;
using QRCoder;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using Path = System.IO.Path;

namespace PocketMicReceiver.WinUI;

/// <summary>WinUI presentation only; audio, protocol and reversible routing remain in Core.</summary>
public sealed partial class MainWindow : Window
{
    private readonly PocketMicEngine _engine = new();
    private readonly ReceiverSettings _settings = ReceiverSettings.Load();
    private readonly CaptureDefaultRouting _routing = DefaultDeviceSwitcher.CreateRoutingController();
    private CaptureDefaultRoute? _ownedRoute;
    private readonly Grid _root = new();
    private readonly StackPanel _advanced = new() { Spacing = 16 };
    private readonly ComboBox _output = new() { Header = "Playback output", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _monitorOutput = new() { Header = null, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleSwitch _monitor = new() { Header = "Also listen through speakers" };
    private readonly StackPanel _home = new() { Spacing = 12 };
    private readonly ScrollViewer _scroll = new();
    private readonly Button _back = new() { Content = Decoration("\uE72B", 16), Padding = new Thickness(9) };
    private readonly Grid _settingsHeader;
    private readonly CheckBox _startInTray = new() { Content = "Open in the tray when PocketMic launches" };
    private readonly Button _refreshDevices = new() { Content = new FontIcon { Glyph = "\uE72C", FontSize = 16 } };
    private readonly ToggleSwitch _autoListen = new();
    private readonly CheckBox _launchAtSignIn = new() { Content = "Launch PocketMic when I sign in to Windows" };
    private readonly NumberBox _startupDelay = new() { Header = "Sign-in start delay (seconds)", Minimum = 0, Maximum = ReceiverStartup.MaximumDelaySeconds, SmallChange = 5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
    private readonly CheckBox _waitForNetwork = new() { Content = "Wait up to 60 seconds for a network at sign-in" };
    private readonly TextBlock _startupRegistrationStatus = Text("", caption: true);
    private readonly WindowsStartupRegistration _startupRegistration = WindowsStartupRegistration.ForCurrentProcess();
    private readonly CancellationTokenSource _startupCancellation = new();
    private bool _reflectingStartup;
    private readonly TextBox _port = new() { Header = "UDP audio port", MaxLength = 5 };
    private readonly PasswordBox _key = new() { Header = "Pairing key", PasswordRevealMode = PasswordRevealMode.Peek };
    private readonly ComboBox _addresses = new() { Header = "PC address (recommended address is labelled)", HorizontalAlignment = HorizontalAlignment.Stretch };
    private PairingAddress[] _addressChoices = Array.Empty<PairingAddress>();
    private string? _selectedAddress;
    private readonly CheckBox _automaticBuffer = new() { Content = "Automatic buffer (slider is the minimum)" };
    private readonly Slider _buffer = new() { Header = "Jitter buffer", Minimum = 40, Maximum = 300, StepFrequency = 10, TickFrequency = 20 };
    private readonly TextBlock _effectiveBuffer = Text("", caption: true);
    private readonly ToggleSwitch _voice = new() { Header = "Voice enhancement" };
    private readonly Slider _strength = new() { Header = "Desktop strength", Minimum = 0, Maximum = 100, StepFrequency = 1 };
    private readonly TextBlock _voiceDetails = Text("", caption: true);
    private readonly Button _start = new() { Content = "Start receiver", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button _route = new();
    private readonly TextBlock _routeLabel = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _routeDescription = Text("", caption: true);
    private readonly TextBlock _status = Text("Stopped");
    private readonly TextBlock _source = Text("Start the receiver to listen for your phone.", caption: true);
    private readonly TextBlock _stats = Text("No packets received yet", caption: true);
    private readonly TextBlock _link = Text("Link: inactive", caption: true);
    private readonly TextBlock _analyticsSummary = Text("Start a session to collect diagnostics.", caption: true);
    private readonly InfoBar _notice = new() { IsClosable = true, IsOpen = false };
    private readonly List<WindowStats> _history = new();
    private readonly List<MetricChart> _charts = new();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly AppWindow _appWindow;
    private readonly IntPtr _hwnd;
    private Drawing.Icon? _icon;
    private bool _loading = true;
    private bool _reflecting;
    private bool _busy;
    private bool _exiting;
    private bool _closed;
    private bool _showRequested;
    private long _run;
    private Task? _stopTask;

    private sealed record Device(int Number, string Name, string? DisplayName = null)
    {
        public override string ToString() => DisplayName ?? Name;
    }

    private static readonly string[] CableNames = { "CABLE Input", "VoiceMeeter Input", "VoiceMeeter Aux Input", "Virtual Cable", "PocketMic" };

    // Keep the native frame for resizing, corners and shadow. Only suppress its
    // one-pixel color in normal themes. Windows retains control of Mica fallbacks.
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    private void ApplyFrame(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        const int DwmwaBorderColor = 34;
        const uint DefaultColor = 0xffffffff, NoColor = 0xfffffffe;
        uint color = Forms.SystemInformation.HighContrast ? DefaultColor : NoColor;
        // Unsupported composition environments retain their default frame.
        _ = DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(window),
            DwmwaBorderColor, ref color, sizeof(uint));
    }

    private readonly Microsoft.UI.Dispatching.DispatcherQueue _ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

    private void ContrastChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
    {
        if (args.Category is not (Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.VisualStyle)) return;
        _ui.TryEnqueue(() =>
        {
            if (_closed) return;
            ApplyFrame(this);
            UpdateCaptionButtons();
            var previous = _icon;
            _tray.Icon = _icon = MicrophoneTray.Create();
            previous?.Dispose();
            if (_quick is not null) ApplyFrame(_quick);
        });
    }

    private void UpdateCaptionButtons()
    {
        if (_closed || !AppWindowTitleBar.IsCustomizationSupported()) return;
        var bar = _appWindow.TitleBar;
        bool useSystem = Forms.SystemInformation.HighContrast;
        bool dark = _root.ActualTheme == ElementTheme.Dark;
        var ink = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        bar.ButtonForegroundColor = useSystem ? null : ink;
        bar.ButtonInactiveForegroundColor = useSystem ? null :
            Windows.UI.Color.FromArgb(160, ink.R, ink.G, ink.B);
        bar.ButtonHoverForegroundColor = useSystem ? null : ink;
        bar.ButtonPressedForegroundColor = useSystem ? null : ink;
        bar.ButtonHoverBackgroundColor = useSystem ? null :
            Windows.UI.Color.FromArgb(24, ink.R, ink.G, ink.B);
        bar.ButtonPressedBackgroundColor = useSystem ? null :
            Windows.UI.Color.FromArgb(40, ink.R, ink.G, ink.B);
    }

    public MainWindow()
    {
        _ownedRoute = _routing.Recover();
#if POCKETMIC_DICTATION
        Title = PreviewDictation.Title;
#else
        Title = "PocketMic Receiver";
#endif
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));
        var area = Forms.Screen.FromHandle(_hwnd).WorkingArea;
        double scale = Math.Max(1, GetDpiForWindow(_hwnd) / 96d);
        _appWindow.Resize(new SizeInt32(Math.Min(area.Width, (int)(620 * scale)),
            Math.Min(area.Height, (int)(740 * scale))));
        AutomationProperties.SetName(_back, "Back to receiver");
        ToolTipService.SetToolTip(_back, "Back to receiver");
        var heading = Text("Advanced settings");
        heading.Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"];
        heading.VerticalAlignment = VerticalAlignment.Center;
        _settingsHeader = Row(_back, heading);
        BuildContent();
        _root.ActualThemeChanged += (_, _) => UpdateCaptionButtons();
        _root.Loaded += (_, _) => UpdateCaptionButtons();
        ApplyFrame(this);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += ContrastChanged;
        PopulateDevices();
        RestoreSettings();
        SubscribeToEngine();
        CreateTray();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, PrepareQuickPanel);
        _appWindow.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            _appWindow.Hide();
        };
        Closed += (_, _) =>
        {
            _closed = true;
#if POCKETMIC_DICTATION
            _typingShortcut?.Dispose();
            ReleaseModel();
            _bar?.Dispose();
#endif
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= ContrastChanged;
            DismissQuickPanel();

            _startupCancellation.Cancel();
            _tray.Visible = false;
            _quick?.Close();
            _tray.Dispose();
            _icon?.Dispose();
        };
        _loading = false;
        ConfigureBuffer();
        DescribeRoute();
        CheckDeviceSelection();
    }

    private static TextBlock Text(string text, bool caption = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources[caption ? "ReceiverCaption" : "BodyTextBlockStyle"],
    };

    private static Border Card(UIElement child) => new()
    {
        Style = (Style)Application.Current.Resources["ReceiverCardStyle"], Child = child,
    };

    private void BuildContent()
    {
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        var titleBar = new Grid { Height = 40, Padding = new Thickness(24, 0, 140, 0) };
#if POCKETMIC_DICTATION
        titleBar.Children.Add(new TextBlock { Text = Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
#else
        titleBar.Children.Add(new TextBlock { Text = "PocketMic", VerticalAlignment = VerticalAlignment.Center });
#endif
        _root.Children.Add(titleBar);
        SetTitleBar(titleBar);
        var body = new StackPanel { Spacing = 12, MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetLiveSetting(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        body.Children.Add(_settingsHeader);
        _back.Click += (_, _) =>
        {
#if POCKETMIC_DICTATION
            if (_returnToSpeech) { OpenDictation(); return; }
#endif
            ShowHome();
        };
        _home.Children.Add(Identity(_status, _source, SettingsButton()));
        body.Children.Add(_notice);
        body.Children.Add(_home);
        _start.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        _start.HorizontalAlignment = HorizontalAlignment.Stretch;
        var qr = Command("Pair phone", "\uED14");
        ToolTipService.SetToolTip(qr, "Show pairing QR code");
        qr.Click += async (_, _) => await ShowQrAsync();
        _home.Children.Add(ActionPair(_start, qr, equalWidths: true));
        var startup = Text("Manual · Start the receiver to let your phone connect.", caption: true);
        _autoListen.Toggled += (_, _) => startup.Text = _autoListen.IsOn
            ? "Auto · Listen when PocketMic opens."
            : "Manual · Start the receiver to let your phone connect.";
        var startupRow = SwitchRow("\uE823", "Receiver startup", _autoListen, startup);
#if POCKETMIC_DICTATION
        _home.Children.Add(BuildDictationPanel());
        body.Children.Add(_speechPanel);
#endif
        var outputs = new StackPanel { Spacing = 10 };
        var playback = new Grid { ColumnSpacing = 8 };
        playback.ColumnDefinitions.Add(new ColumnDefinition());
        playback.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        playback.Children.Add(_output);
        Grid.SetColumn(_refreshDevices, 1);
        _refreshDevices.VerticalAlignment = VerticalAlignment.Bottom;
        outputs.Children.Add(playback);
        AutomationProperties.SetName(_refreshDevices, "Refresh devices");
        ToolTipService.SetToolTip(_refreshDevices, "Refresh devices");
        _refreshDevices.Click += (_, _) => RefreshDevices();
        _refreshDevices.HorizontalAlignment = HorizontalAlignment.Left;
        playback.Children.Add(_refreshDevices);
        outputs.Children.Add(_routeDescription);
        _route.HorizontalAlignment = HorizontalAlignment.Stretch;
        _route.Content = _routeLabel;
        outputs.Children.Add(_route);

        _monitor.Header = null;
        outputs.Children.Add(SwitchRow("\uE767", "Listen through speakers", _monitor));
        AutomationProperties.SetName(_monitorOutput, "Monitor through");
        outputs.Children.Add(_monitorOutput);
        _home.Children.Add(Card(outputs));
        _home.Children.Add(Card(startupRow));
        var connection = new StackPanel { Spacing = 5 };
        connection.Children.Add(_link); connection.Children.Add(_stats);
        var pairing = new StackPanel { Spacing = 12 };
        pairing.Children.Add(Text("Scan the PC code with PocketMic, or enter the same pairing key manually on both devices."));
        pairing.Children.Add(_addresses);
        _addresses.DisplayMemberPath = nameof(PairingAddress.Label);
        _addresses.SelectionChanged += (_, _) =>
        {
            if (_addresses.SelectedItem is PairingAddress selected) _selectedAddress = selected.Address;
        };
        var refresh = new Button { Content = "Refresh PC addresses" };
        refresh.Click += (_, _) => RefreshAddresses();
        pairing.Children.Add(refresh);
        var copy = new Button { Content = "Copy selected address" };
        copy.Click += (_, _) =>
        {
            var address = _addresses.SelectedItem as PairingAddress;
            if (address is null) { Notice("No LAN address", "Connect this PC to your private network."); return; }
            try
            {
                var data = new DataPackage(); data.SetText(address.Address); Clipboard.SetContent(data);
            }
            catch (Exception error) when (error is ExternalException or InvalidOperationException)
            { Notice("Could not copy address", "The clipboard is busy. Try again, or copy the address from the list."); }
        };
        var help = new Button { Content = "Connection help" };
        help.Click += (_, _) => FirewallSupport.Show(_engine.IsRunning ? _settings.Port :
            int.TryParse(_port.Text, out var helpPort) ? helpPort : _settings.Port);
        pairing.Children.Add(help);
        pairing.Children.Add(copy); pairing.Children.Add(_port); pairing.Children.Add(_key);
        pairing.Children.Add(Text("The port and pairing key can be edited while the receiver is stopped.", caption: true));
        void SavePairing()
        {
            if (_loading || !_port.IsEnabled) return;
            if (!int.TryParse(_port.Text, out var port) || port is < ControlProtocol.MinAudioPort or > ControlProtocol.MaxAudioPort)
                Notice("Invalid port", "Use an audio port from 1 to 65534.");
            else if (_key.Password.Length < 8)
                Notice("Pairing key too short", "Use at least eight characters on both devices.");
            else SaveSettings();
        }
        _port.LostFocus += (_, _) => SavePairing();
        _key.LostFocus += (_, _) => SavePairing();
        pairing.Children.Add(_startInTray);
        _startInTray.Checked += (_, _) => SaveSettings();
        _startInTray.Unchecked += (_, _) => SaveSettings();
        static Grid Section(string icon, string title) => Row(Decoration(icon, 17),
            new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] });
        pairing.Children.Insert(0, Section("\uED14", "Pairing and startup"));
        var signIn = new StackPanel { Spacing = 10 };
        signIn.Children.Add(Section("\uE823", "Windows sign-in"));
        signIn.Children.Add(_launchAtSignIn);
        signIn.Children.Add(_startupRegistrationStatus);
        signIn.Children.Add(_startupDelay);
        signIn.Children.Add(_waitForNetwork);
        _advanced.Children.Add(Card(signIn));
        _advanced.Children.Add(Card(pairing));
        var processing = new StackPanel { Spacing = 12 };
        processing.Children.Add(Section("\uE9D9", "Audio processing"));
        processing.Children.Add(_automaticBuffer); processing.Children.Add(_buffer); processing.Children.Add(_effectiveBuffer);
        processing.Children.Add(_voice); processing.Children.Add(_strength); processing.Children.Add(_voiceDetails);
        _advanced.Children.Add(Card(processing));
        connection.Children.Insert(0, Section("\uE701", "Connection"));
        _advanced.Children.Add(Card(connection));
        var diagnostics = new StackPanel { Spacing = 12 };
        diagnostics.Children.Add(new TextBlock { Text = "Session diagnostics", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] });
        diagnostics.Children.Add(_analyticsSummary);
        AddChart(diagnostics, "Loss (%)", window => window.LossPercent);
        AddChart(diagnostics, "Jitter p95 (ms)", window => window.InterarrivalP95Ms);
        AddChart(diagnostics, "Buffer depth (ms)", window => window.BufferDepthAvgMs);
        var export = new Button { Content = "Export session report" };
        export.Click += async (_, _) => await ExportAsync();
        diagnostics.Children.Add(export); _advanced.Children.Add(Card(diagnostics));
        body.Children.Add(_advanced);
        _advanced.Children.Add(Text("For calls, choose CABLE Input in PocketMic and CABLE Output as the microphone in your calling app.", caption: true));
        _scroll.Content = body;
        _scroll.Padding = new Thickness(18, 8, 18, 18);
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Grid.SetRow(_scroll, 1); _root.Children.Add(_scroll);
        _advanced.Visibility = _settingsHeader.Visibility = Visibility.Collapsed;
        // Root, ScrollViewer and body have no opaque brush: the system Mica canvas shows through.
        Content = _root;
        _start.Click += async (_, _) => { _startupCancellation.Cancel(); await ToggleAsync(); };
        _route.Click += (_, _) => ChangeRoute();
        _output.SelectionChanged += (_, _) =>
        {
            ToolTipService.SetToolTip(_output, _output.SelectedItem?.ToString());
            if (!_loading) { DescribeRoute(); CheckDeviceSelection(); SaveSettings(); }
        };
        _monitor.Toggled += (_, _) => ChangeMonitor();
        _monitorOutput.SelectionChanged += (_, _) =>
        {
            ToolTipService.SetToolTip(_monitorOutput, _monitorOutput.SelectedItem?.ToString());
            ChangeMonitorDevice();
        };
        _autoListen.Toggled += (_, _) => { if (!_loading) SaveSettings(); };
        _launchAtSignIn.Checked += (_, _) => ChangeStartupRegistration();
        _launchAtSignIn.Unchecked += (_, _) => ChangeStartupRegistration();
        _startupDelay.ValueChanged += (_, _) => { if (!_loading) SaveSettings(); };
        _waitForNetwork.Checked += (_, _) => { if (!_loading) SaveSettings(); };
        _waitForNetwork.Unchecked += (_, _) => { if (!_loading) SaveSettings(); };
        _autoListen.Toggled += (_, _) => { if (!_loading && !_autoListen.IsOn) _startupCancellation.Cancel(); };
        _automaticBuffer.Checked += (_, _) => ConfigureBuffer();
        _automaticBuffer.Unchecked += (_, _) => ConfigureBuffer();
        _buffer.ValueChanged += (_, _) => ConfigureBuffer();
        _voice.Toggled += (_, _) => ChangeVoice(selectPreset: false);
        _strength.ValueChanged += (_, _) => ChangeVoice(selectPreset: true);
    }

    private void RestoreSettings()
    {
        if (_settings.EnsurePairingKey()) _settings.Save();
        _port.Text = _settings.Port.ToString(CultureInfo.InvariantCulture); _key.Password = _settings.PairingKey;
        _startInTray.IsChecked = _settings.StartMinimized;
        _autoListen.IsOn = _settings.AutoListen;
        _startupDelay.Value = Math.Clamp(_settings.StartupDelaySeconds, 0, ReceiverStartup.MaximumDelaySeconds);
        _waitForNetwork.IsChecked = _settings.WaitForNetworkOnStartup;
        RefreshStartupRegistration();
        _automaticBuffer.IsChecked = _settings.AutomaticBuffering;
        _buffer.Value = Math.Clamp(_settings.PrebufferMilliseconds, 40, 300);
        _voice.IsOn = _settings.VoiceEnhance; _strength.Value = Math.Clamp(_settings.VoiceStrength, 0, 100);
        _monitor.IsOn = _settings.MonitorEnabled;
        _engine.VoiceEnabled = _settings.VoiceEnhance; _engine.VoiceStrength = (float)_strength.Value / 100;
        UpdateVoiceText(); _strength.IsEnabled = _voice.IsOn;
        RefreshAddresses();
    }

    private void RefreshStartupRegistration()
    {
        _reflectingStartup = true;
        try
        {
            var state = _startupRegistration.Read();
            _launchAtSignIn.IsChecked = state == StartupRegistrationState.ThisCopy;
            _startupRegistrationStatus.Text = state == StartupRegistrationState.OtherCopy
                ? "Another PocketMic copy owns Windows startup. Change it from that copy or Windows Startup apps."
                : state == StartupRegistrationState.ThisCopy
                    ? "Registered for this Windows user. Windows Startup apps can also disable it. Keep this app in its current folder."
                    : "Off. Enabling this registers only this copy for your Windows user.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { _launchAtSignIn.IsEnabled = false; _startupRegistrationStatus.Text = "Windows startup settings are unavailable."; }
        finally { _reflectingStartup = false; }
    }

    private void ChangeStartupRegistration()
    {
        if (_loading || _reflectingStartup) return;
        try { _startupRegistration.SetEnabled(_launchAtSignIn.IsChecked == true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        { Notice("Windows startup unchanged", error.Message, InfoBarSeverity.Warning); }
        RefreshStartupRegistration();
    }

    internal async void Start(bool show, bool startup)
    {
        _showRequested |= show;
        if (_showRequested || (!startup && !_settings.StartMinimized)) PresentWindow();
        try
        {
            if (_settings.AutoListen)
            {
                var ready = await new ReceiverStartup().WaitAsync(startup && !show, _settings.StartupDelaySeconds,
                    _settings.WaitForNetworkOnStartup, message => _status.Text = message, _startupCancellation.Token);
                if (!ready) { ShowReceiver(); return; }
                if (_closed || _exiting || !_settings.AutoListen || _engine.IsRunning) return;
                await ToggleAsync();
                if (!_engine.IsRunning) { ShowReceiver(); return; }
            }
            if (!_showRequested && !_exiting && (startup || _settings.StartMinimized) && (!_settings.AutoListen || _engine.IsRunning)) _appWindow.Hide();
        }
        catch (OperationCanceledException) { if (!_closed && !_exiting && !_engine.IsRunning) _status.Text = "Stopped"; }
    }

    private void ShowSettings()
    {
        if (_closed || _exiting) return;
        DismissQuickPanel();
#if POCKETMIC_DICTATION
        if (_advanced.Visibility != Visibility.Visible)
            _returnToSpeech = _speechPanel.Visibility == Visibility.Visible;
        _speechPanel.Visibility = Visibility.Collapsed;
        var backLabel = _returnToSpeech ? "Back to dictation" : "Back to receiver";
        AutomationProperties.SetName(_back, backLabel);
        ToolTipService.SetToolTip(_back, backLabel);
#endif
        _home.Visibility = Visibility.Collapsed;
        _settingsHeader.Visibility = _advanced.Visibility = Visibility.Visible;
        _showRequested = true;
        PresentWindow();
        _scroll.ChangeView(null, 0, null, true);
        _back.Focus(FocusState.Programmatic);
    }

    private void ShowHome()
    {
        if (_home.Visibility == Visibility.Visible) return;
#if POCKETMIC_DICTATION
        _speechPanel.Visibility = Visibility.Collapsed;
        _returnToSpeech = false;
#endif
        _settingsHeader.Visibility = _advanced.Visibility = Visibility.Collapsed;
        _home.Visibility = Visibility.Visible;
        _scroll.ChangeView(null, 0, null, true);
        _start.Focus(FocusState.Programmatic);
    }

    internal void ShowReceiver()
    {
        ShowHome();
        DismissQuickPanel();
        _showRequested = true;
        PresentWindow();
    }

    private void PresentWindow()
    {
        if (_closed || _exiting) return;
        _appWindow.Show(); if (IsIconic(_hwnd)) ShowWindow(_hwnd, 9);
        Activate(); SetForegroundWindow(_hwnd);
    }

    private void CreateTray()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "PocketMic.ico");
        try { _appWindow.SetIcon(iconPath); }
        catch (Exception error) when (error is IOException or ArgumentException or ExternalException)
        { /* The tray glyph is independent of the packaged window icon. */ }
        _icon = MicrophoneTray.Create();
        _tray.Icon = _icon; _tray.Text = "PocketMic Receiver";
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show PocketMic", null, (_, _) => DispatcherQueue.TryEnqueue(ShowReceiver));
#if POCKETMIC_DICTATION
        _tray.Text = PreviewDictation.Title;
        menu.Items.Add("Open dictation", null, (_, _) => DispatcherQueue.TryEnqueue(OpenDictation));
        var speechAction = menu.Items.Add("Start dictation", null, (_, _) => DispatcherQueue.TryEnqueue(ToggleDictation));
        menu.Opening += (_, _) =>
        {
            speechAction.Visible = _dictationOwner != null;
            speechAction.Text = _dictationAction.Content.ToString();
            speechAction.Enabled = _dictationAction.IsEnabled && !_exiting && !_managingModels;
        };
#endif
        menu.Items.Add("Pair phone", null, (_, _) => DispatcherQueue.TryEnqueue(async () => { ShowReceiver(); await ShowQrAsync(); }));
        menu.Items.Add("Advanced settings", null, (_, _) => DispatcherQueue.TryEnqueue(ShowSettings));
        MicrophoneTray.AddSettings(menu);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => RequestExit());
        var toggle = new Forms.ToolStripMenuItem();
        toggle.Click += async (_, _) =>
        {
            await ToggleAsync();
            if (!_closed && !_exiting && !_appWindow.IsVisible && _quick?.AppWindow.IsVisible != true)
            {
                if (_notice.IsOpen) ToggleQuickPanel();
                else _tray.ShowBalloonTip(2500, "PocketMic", _engine.IsRunning
                    ? "Receiver started. Waiting for phone audio." : "Receiver stopped.", Forms.ToolTipIcon.Info);
            }
        };
        menu.Items.Insert(1, toggle);
        menu.Items.Insert(2, new Forms.ToolStripMenuItem("Quick controls", null,
            (_, _) => DispatcherQueue.TryEnqueue(ToggleQuickPanel)));
        menu.Opening += (_, _) =>
        {
            toggle.Text = _engine.IsRunning ? "Stop receiver" : "Start receiver";
            toggle.Enabled = _start.IsEnabled && !_exiting;
        };
        void UpdateTray()
        {
            var text = $"{Title} · {_status.Text}";
#if POCKETMIC_DICTATION
            if (_dictationOwner != null) text = (_typingTarget != null ? "Typing · " : "Dictation active · ") + text;
#endif
            _tray.Text = text.Length > 120 ? text[..119] + "…" : text;
        }
        UpdateTray();
#if POCKETMIC_DICTATION
        _updateDictationTray = UpdateTray;
#endif
        _status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            if (!_closed) UpdateTray();
        });
        _tray.ContextMenuStrip = menu;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) TrayClick();
        };
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowReceiver();
        };
        menu.Opening += (_, _) => DismissQuickPanel();
        _tray.Visible = true;
    }

    internal void RequestExit() => DispatcherQueue.TryEnqueue(async () => await ExitAsync());

    private async Task ExitAsync()
    {
        if (_exiting || _closed) return;
        _exiting = true; _start.IsEnabled = false;
        DismissQuickPanel();

        _startupCancellation.Cancel();
        try
        {
#if POCKETMIC_DICTATION
            if (!await ConfirmDictationExitAsync())
            {
                _exiting = false;
                _start.IsEnabled = !_busy;
                return;
            }
#endif
            await StopAsync();
            if (_ownedRoute is { } route && !_routing.TryRestore(route, onlyIfStillTarget: true, out var error))
            {
                // The pairing dialog may already own the XAML dialog slot during exit.
                Forms.MessageBox.Show(error, "Check Windows microphone settings",
                    Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
            }
            _ownedRoute = null; SaveSettings(); _tray.Visible = false; Close();
        }
        catch (Exception error)
        { _exiting = false; ShowReceiver(); Notice("Could not exit cleanly", error.Message, InfoBarSeverity.Error); _start.IsEnabled = true; }
    }

    private void RefreshDevices()
    {
        if (_engine.IsRunning || _exiting) return;
        _loading = true;
        try
        {
            PopulateDevices();
            RefreshAddresses();
        }
        finally { _loading = false; }
        DescribeRoute();
        CheckDeviceSelection();
    }

    private bool CheckDeviceSelection()
    {
        if (_output.SelectedItem is not Device)
        {
            Notice("Playback output disconnected", "Reconnect it and refresh devices, or select another playback output.");
            return false;
        }
        if (_monitor.IsOn && _monitorOutput.SelectedItem is not Device)
        {
            Notice("Monitor disconnected", "Choose a speaker or switch off speaker monitoring.");
            return false;
        }
        if (_notice.Title is "Playback output disconnected" or "Monitor disconnected") _notice.IsOpen = false;
        return true;
    }

    private void PopulateDevices()
    {
        var outputName = preserveSelection ? (_output.SelectedItem as Device)?.Name ?? _settings.OutputDevice : _settings.OutputDevice;
        var monitorName = preserveSelection ? (_monitorOutput.SelectedItem as Device)?.Name ?? _settings.MonitorDevice : _settings.MonitorDevice;
        var devices = new List<Device> { new(-1, "Windows default output") };
        try
        {
            var renders = DefaultDeviceSwitcher.ActiveRenderNames();
            for (var index = 0; index < WaveOut.DeviceCount; index++)
                try
                {
                    var name = WaveOut.GetCapabilities(index).ProductName;
                    devices.Add(new Device(index, name, CaptureEndpointMatcher.ResolveWaveOutName(name, renders)));
                }
                catch (NAudio.MmException) { }
        }
        catch (NAudio.MmException) { }
        _output.ItemsSource = devices; _monitorOutput.ItemsSource = devices.ToList();
        // A missing saved cable must never silently send phone audio to speakers.
        bool Cable(Device d) => CableNames.Any(hint => d.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));
        _output.PlaceholderText = "Choose playback output";
        _monitorOutput.PlaceholderText = "Choose monitor speakers";
        _output.SelectedItem = string.IsNullOrEmpty(_settings.OutputDevice)
            ? devices.FirstOrDefault(Cable) ?? devices[0]
            : devices.FirstOrDefault(d => d.Name == _settings.OutputDevice);
        _monitorOutput.SelectedItem = string.IsNullOrEmpty(_settings.MonitorDevice)
            ? devices.FirstOrDefault(d => d.Number >= 0 && !Cable(d)) ?? devices[0]
            : devices.FirstOrDefault(d => d.Name == _settings.MonitorDevice);
    }

    private void ChangeMonitor()
    {
        if (_loading || _reflecting) return;
        if (_monitor.IsOn && _monitorOutput.SelectedItem is null)
        {
            Reflect(() => _monitor.IsOn = false);
            Notice("Monitor disconnected", "Choose speakers before enabling monitoring.");
            return;
        }
        if (!_monitor.IsOn && _notice.Title == "Monitor disconnected") _notice.IsOpen = false;
        if (_engine.IsRunning)
        {
            _engine.MonitorEnabled = _monitor.IsOn;
            if (_monitor.IsOn && !_engine.MonitorEnabled)
            {
                Reflect(() => _monitor.IsOn = false);
                Notice("Monitor output unavailable", _engine.LastMonitorError ?? "Select a different speaker output.");
            }
        }
        SaveSettings();
    }

    private void ChangeMonitorDevice()
    {
        if (_loading || _reflecting || _monitorOutput.SelectedItem is not Device selected) return;
        CheckDeviceSelection();
        // An unavailable device must be replaceable before attempting to enable monitoring again.
        if (!_engine.IsRunning)
        {
            _settings.MonitorDevice = selected.Name;
            _settings.Save();
            return;
        }
        if (!_engine.TrySetMonitorDevice(selected.Number, out var error))
        {
            Reflect(() => _monitorOutput.SelectedItem = _monitorOutput.Items.Cast<Device>()
                .FirstOrDefault(device => device.Number == _engine.MonitorDeviceNumber) ?? _monitorOutput.Items[0]);
            Notice("Monitor output unchanged", error); return;
        }
        _settings.MonitorDevice = selected.Name;
        _settings.Save();
    }

    private void ConfigureBuffer()
    {
        if (_loading) return;
        _engine.ConfigureBuffering(_automaticBuffer.IsChecked == true, (int)_buffer.Value);
        _effectiveBuffer.Text = $"Effective playback prebuffer: {_engine.PrebufferMilliseconds} ms · trim above {_engine.HighWaterMilliseconds} ms";
        SaveSettings();
    }

    private void ChangeVoice(bool selectPreset)
    {
        _strength.IsEnabled = _voice.IsOn;
        if (_loading || _reflecting) return;
        _engine.VoiceEnabled = _voice.IsOn;
        if (selectPreset) _engine.SelectVoicePreset((float)_strength.Value / 100);
        UpdateVoiceText(); SaveSettings();
    }

    private void UpdateVoiceText() => _voiceDetails.Text = _voice.IsOn
        ? $"Desktop strength: {_strength.Value:F0}% · move Strength to replace phone Custom DSP"
        : "Voice enhancement off — raw microphone audio";

    private void SaveSettings()
    {
        if (_loading) return;
        if (int.TryParse(_port.Text, out var port) && port is >= ControlProtocol.MinAudioPort and <= ControlProtocol.MaxAudioPort) _settings.Port = port;
        if (_key.Password.Length >= 8) _settings.PairingKey = _key.Password;
        _settings.StartupDelaySeconds = double.IsFinite(_startupDelay.Value)
            ? (int)Math.Clamp(_startupDelay.Value, 0, ReceiverStartup.MaximumDelaySeconds) : 10;
        _settings.WaitForNetworkOnStartup = _waitForNetwork.IsChecked == true;
        if (_output.SelectedItem is Device playback) _settings.OutputDevice = playback.Name;
        _settings.MonitorEnabled = _monitor.IsOn; _settings.AutoListen = _autoListen.IsOn;
        _settings.StartMinimized = _startInTray.IsChecked == true;
        _settings.AutomaticBuffering = _automaticBuffer.IsChecked == true;
        _settings.PrebufferMilliseconds = (int)_buffer.Value; _settings.VoiceEnhance = _engine.DesktopDspState.Enabled;
        _settings.VoiceStrength = (int)Math.Round(_engine.DesktopDspState.Strength * 100); _settings.MinimizeToTray = true; _settings.Save();
    }

    private async Task ToggleAsync()
    {
        if (_busy || _exiting || _stopTask is not null) return;
        _busy = true; _start.IsEnabled = false;
        try
        {
            if (_engine.IsRunning) { await StopAsync(); return; }
            _notice.IsOpen = false;
            // WaveOut indices can change while the receiver is in the tray.
            RefreshDevices();
            if (!CheckDeviceSelection()) return;
            if (!int.TryParse(_port.Text, out var port) || port is < ControlProtocol.MinAudioPort or > ControlProtocol.MaxAudioPort)
            { Notice("Invalid audio port", "Choose an audio port from 1 to 65534."); return; }
            if (_key.Password.Length < 8)
            { Notice("Pairing key required", "Use the same key on the phone and PC (at least 8 characters)."); return; }
            _run++; _history.Clear(); foreach (var chart in _charts) chart.Draw(_history);
            _analyticsSummary.Text = "Collecting this session’s diagnostics…";
            _engine.ConfigureBuffering(_automaticBuffer.IsChecked == true, (int)_buffer.Value);
            _engine.Start(new EngineOptions(port, _key.Password, (_output.SelectedItem as Device)?.Number ?? -1,
                (_monitorOutput.SelectedItem as Device)?.Number ?? -1, _monitor.IsOn,
                ReceiverFrontEnd.Modern, ReceiverBuild.VersionOf(typeof(MainWindow).Assembly)));
            _port.IsEnabled = _key.IsEnabled = _refreshDevices.IsEnabled = _output.IsEnabled = false;
            _link.Text = "Link: waiting…"; _start.Content = "Stop receiver"; _source.Text = "Phone: waiting…"; SaveSettings();
            WarnIfVpnActive();
        }
        catch (Exception error)
        {
            try { await StopAsync(); }
            catch (Exception stopError) { Notice("Could not stop receiver", stopError.Message, InfoBarSeverity.Error); return; }
            Notice("Could not start receiver", error.Message, InfoBarSeverity.Error);
        }
        finally { _busy = false; if (!_exiting) _start.IsEnabled = true; }
    }

    private async Task StopAsync()
    {
        if (_stopTask is not null) { await _stopTask; return; }
        _start.IsEnabled = false;
#if POCKETMIC_DICTATION
        EndPhoneSession("Receiver stopped");
#endif
        _stopTask = _engine.StopAsync();
        try { await _stopTask; }
        finally { _stopTask = null; if (!_closed) _start.IsEnabled = !_busy && !_exiting; }
        if (_closed) return;
        _port.IsEnabled = _key.IsEnabled = _refreshDevices.IsEnabled = _output.IsEnabled = true;
        _link.Text = "Link: inactive"; _start.Content = "Start receiver"; _status.Text = "Stopped"; _source.Text = "Start the receiver to listen for your phone."; ShowStats(_engine.Stats);
    }

    private void SubscribeToEngine()
    {
        _engine.StatusChanged += (_, value) => Post(() => _status.Text = value.Message, requireRunning: true);
        _engine.PhoneAddressChanged += (_, endpoint) => Post(() => _source.Text = $"Phone: {endpoint}", requireRunning: true);
        _engine.StatsUpdated += (_, stats) => Post(() => ShowStats(stats), requireRunning: true);
        _engine.LinkQualityChanged += (_, value) => Post(() => _link.Text =
            $"Link: {value.Tier} · {value.Action} · recommends {value.Prebuffer} ms / {value.ConcealmentPackets} concealment packets", requireRunning: true);
        _engine.DspConfigReceived += (_, dsp) => Post(() =>
        {
            Reflect(() => _voice.IsOn = dsp.Enabled); _strength.IsEnabled = dsp.Enabled;
            _voiceDetails.Text = $"Custom from phone · HPF {dsp.HighPassHz} Hz · gate {dsp.Gate:P0} · compressor {dsp.Compressor:P0} · presence {dsp.PresenceDb:F1} dB";
        }, requireRunning: true);
        _engine.DspReleased += (_, _) => Post(() =>
        {
            Reflect(() => _voice.IsOn = _engine.VoiceEnabled);
            Reflect(() => _strength.Value = Math.Clamp(_engine.VoiceStrength * 100, 0, 100));
            _strength.IsEnabled = _voice.IsOn;
            UpdateVoiceText();
        });
        _engine.MonitorStarted += (_, _) =>
        {
            var openedDevice = _engine.MonitorDeviceNumber;
            Post(() =>
            {
                if (!_engine.MonitorEnabled || _engine.MonitorDeviceNumber != openedDevice) return;
                _settings.MonitorDevice = _monitorOutput.Items.Cast<Device>().FirstOrDefault(device => device.Number == openedDevice)?.Name ?? "";
                _settings.Save();
            }, requireRunning: true);
        };
        _engine.MonitorFailed += (_, message) => Post(() =>
        {
            Reflect(() => _monitor.IsOn = false);
            _settings.MonitorEnabled = false; _settings.Save(); Notice("Monitor output unavailable", message);
        }, requireRunning: true);
        _engine.Fault += (_, message) => Post(async () =>
        {
            if (_exiting || !_engine.IsRunning) return;
            try { await StopAsync(); Notice("Receiver stopped", message, InfoBarSeverity.Error); }
            catch (Exception error) { Notice("Could not stop receiver", error.Message, InfoBarSeverity.Error); }
        });
        _engine.AnalyticsWindowClosed += (_, window) => Post(() =>
        {
            if (window.WindowKind == "10s")
            {
                if (_history.Count == 180) _history.RemoveAt(0);
                _history.Add(window); foreach (var chart in _charts) chart.Draw(_history);
            }
            _analyticsSummary.Text = $"{window.WindowKind} · loss {window.LossPercent:F2}% · jitter p95 {window.InterarrivalP95Ms:F1} ms · buffer {window.BufferDepthAvgMs:F1} ms · dropped analytics {window.DroppedSamples}";
        });
    }

    private void Post(Action action, bool requireRunning = false)
    {
        var run = _run;
        DispatcherQueue.TryEnqueue(() =>
        { if (!_closed && run == _run && (!requireRunning || _engine.IsRunning)) action(); });
    }

    private void Reflect(Action action)
    {
        _reflecting = true; try { action(); } finally { _reflecting = false; }
    }

    private void ShowStats(EngineStats stats)
    {
        _stats.Text = $"Packets {stats.Packets:N0} · lost {stats.Lost:N0} · late {stats.Late:N0} · rejected {stats.Rejected:N0} · trimmed {stats.Trimmed:N0} · queued {stats.BufferedMilliseconds:F0} ms";
        _effectiveBuffer.Text = $"Effective prebuffer: {_engine.PrebufferMilliseconds} ms · trim above {_engine.HighWaterMilliseconds} ms";
    }

    private void SetRouteLabel(string value)
    {
        _routeLabel.Text = value;
        AutomationProperties.SetName(_route, value);
    }

    private void DescribeRoute()
    {
        if (_ownedRoute is not null)
        {
            SetRouteLabel("Restore previous Windows microphone"); _route.IsEnabled = true;
            _routeDescription.Text = _ownedRoute.Recovered ? "An earlier session left a microphone route. Restore only roles still using the cable." : "PocketMic owns a reversible Windows microphone assignment. Restore it before routing another cable."; return;
        }
        if (_output.SelectedItem is null)
        {
            _route.IsEnabled = false;
            SetRouteLabel("Choose a playback output");
            _routeDescription.Text = "The saved playback device is unavailable.";
            return;
        }
        if ((_output.SelectedItem as Device)?.Number == -2)
        {
            _route.IsEnabled = false; _route.Content = "Use PocketMic as Windows microphone";
            _routeDescription.Text = "The saved playback output is unavailable. Connect it or choose another output."; return;
        }
        var name = (_output.SelectedItem as Device) is { Number: >= 0 } device ? device.Name : DefaultDeviceSwitcher.DefaultRenderFriendlyName();
        var endpoint = name is null ? null : DefaultDeviceSwitcher.ResolveCaptureForRenderName(name).Endpoint;
        _route.IsEnabled = endpoint is not null; SetRouteLabel("Use PocketMic as Windows microphone");
        _routeDescription.Text = endpoint is null ? "Choose speakers for a test, or a recognized virtual cable to route audio into other apps."
            : $"In calling apps, choose {endpoint.FriendlyName} as your microphone.";
    }

    private void ChangeRoute()
    {
        if (_ownedRoute is { } route)
        {
            if (_routing.TryRestore(route, onlyIfStillTarget: false, out var restoreError)) _ownedRoute = null;
            else Notice("Microphone restore failed", restoreError, InfoBarSeverity.Error);
            DescribeRoute(); return;
        }
        var selected = _output.SelectedItem as Device;
        if (selected is null)
        {
            _route.IsEnabled = false;
            SetRouteLabel("Choose a playback output");
            _routeDescription.Text = "The saved playback device is unavailable.";
            return;
        }
        var name = selected is { Number: >= 0 } ? selected.Name : DefaultDeviceSwitcher.DefaultRenderFriendlyName();
        var endpoint = name is null ? null : DefaultDeviceSwitcher.ResolveCaptureForRenderName(name).Endpoint;
        if (endpoint is null) { DescribeRoute(); return; }
        if (!_routing.TryRouteTo(endpoint.Id, out _ownedRoute, out var error)) Notice("Microphone routing failed", error, InfoBarSeverity.Error);
        DescribeRoute();
    }

    private bool _pairing;

    private async Task ShowQrAsync()
    {
        if (_pairing || _exiting || _closed) return;
        _pairing = true;
        var version = 0;
        try
        {
            if (!_root.IsLoaded || _root.XamlRoot is null)
            {
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnLoaded(object sender, RoutedEventArgs args) => ready.TrySetResult(true);
                _root.Loaded += OnLoaded;
                try { await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(3))); }
                finally { _root.Loaded -= OnLoaded; }
                if (_exiting || _closed) return;
                if (!_root.IsLoaded || _root.XamlRoot is null)
                {
                    Notice("Pairing is not ready", "Wait for the receiver window to open, then choose Pair phone again.");
                    return;
                }
            }
            RefreshAddresses();
            var addresses = _addressChoices;
            if (addresses.Length == 0 || !int.TryParse(_port.Text, out var port) || port is < 1 or > 65534 || _key.Password.Length < 8)
            { Notice("Pairing is not ready", "Connect to a LAN and enter a valid port and pairing key."); return; }
            WarnIfVpnActive();
            var key = _key.Password;
            var choice = new ComboBox { Header = "PC address", ItemsSource = addresses, DisplayMemberPath = nameof(PairingAddress.Label), HorizontalAlignment = HorizontalAlignment.Stretch };
            choice.SelectedItem = addresses.FirstOrDefault(address => address.Address == _selectedAddress) ?? addresses[0];
            _selectedAddress = ((PairingAddress)choice.SelectedItem).Address;
            var image = new Image { MaxWidth = 320, Height = 320, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch };
            image.SizeChanged += (_, args) => image.Height = Math.Min(320, Math.Max(1, args.NewSize.Width));
            AutomationProperties.SetName(image, "Pairing QR code; scan with PocketMic on your phone");
            async Task RenderAsync()
            {
                var request = ++version;
                using var generator = new QRCodeGenerator();
                var selected = (PairingAddress)choice.SelectedItem;
                using var data = generator.CreateQrCode($"pmic://{selected.Address}:{port}/{key}", QRCodeGenerator.ECCLevel.M);
                using var code = new PngByteQRCode(data);
                var bytes = code.GetGraphic(8); // Opaque black/white modules and quiet zone.
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0))) { writer.WriteBytes(bytes); await writer.StoreAsync(); }
                stream.Seek(0); var bitmap = new BitmapImage(); await bitmap.SetSourceAsync(stream);
                if (request == version) image.Source = bitmap;
            }
            choice.SelectionChanged += async (_, _) =>
            {
                if (choice.SelectedItem is PairingAddress selected)
                {
                    _selectedAddress = selected.Address;
                    _addresses.SelectedItem = _addressChoices.FirstOrDefault(address => address.Address == selected.Address);
                }
                try { await RenderAsync(); }
                catch (Exception)
                {
                    version++; image.Source = null;
                    Notice("Could not create pairing code", "Try another PC address or reopen the pairing dialog.", InfoBarSeverity.Error);
                }
            };
            await RenderAsync();
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(choice); content.Children.Add(image);
            content.Children.Add(Text("Scan this code in PocketMic. The image remains black and white in every Windows theme.", caption: true));
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "Pair your phone", Content = content, CloseButtonText = "Done" };
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            // QR inputs contain the pairing key; never surface generator or stream exception details.
            Notice("Could not show pairing code", "Finish any open dialog and try pairing again.", InfoBarSeverity.Error);
        }
        finally { version++; _pairing = false; }
    }

    private async Task ExportAsync()
    {
        var session = _engine.AnalyticsSessionPath;
        if (session is null || !File.Exists(session)) { Notice("No session recorded", "Start the receiver and collect some audio first."); return; }
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(session), SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("Markdown report", new List<string> { ".md" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            if (file is not null) SessionReportWriter.WriteMarkdown(session, file.Path);
        }
        catch (Exception error) { Notice("Could not export report", error.Message, InfoBarSeverity.Error); }
    }

    private void Notice(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Warning)
    {
        _notice.Title = title; _notice.Message = message; _notice.Severity = severity; _notice.IsOpen = true;
        if (!_exiting && !_closed && _tray.Visible && !_appWindow.IsVisible &&
            _quick?.AppWindow.IsVisible != true && severity == InfoBarSeverity.Error)
            _tray.ShowBalloonTip(5000, "PocketMic · " + title, "Open Quick controls to review the problem.", Forms.ToolTipIcon.Error);
    }

    private void RefreshAddresses()
    {
        var previous = _addresses.SelectedItem is PairingAddress current ? current.Address : _selectedAddress;
        _addressChoices = PairingAddressRanker.LocalChoices().ToArray();
        _addresses.ItemsSource = _addressChoices;
        _addresses.SelectedItem = _addressChoices.FirstOrDefault(address => address.Address == previous) ??
            _addressChoices.FirstOrDefault(address => address.IsPhysical && address.HasDefaultGateway) ?? _addressChoices.FirstOrDefault();
        _selectedAddress = (_addresses.SelectedItem as PairingAddress)?.Address;
        if (_addressChoices.Length == 0) _addresses.PlaceholderText = "No active IPv4 addresses";
    }

    private void WarnIfVpnActive()
    {
        var vpns = VpnDetector.ActiveVpnAdapters();
        if (vpns.Count > 0)
            Notice("VPN may block your phone", $"A VPN is active ({string.Join(", ", vpns)}). Many VPNs block LAN connections; turn it off or enable LAN access if your phone can't connect.");
    }

    private void AddChart(StackPanel target, string label, Func<WindowStats, double> value)
    {
        var chart = new MetricChart(label, value); _charts.Add(chart); target.Children.Add(chart.Content);
        chart.Canvas.SizeChanged += (_, _) => chart.Draw(_history);
    }

    private sealed class MetricChart
    {
        public StackPanel Content { get; } = new() { Spacing = 4 };
        public Canvas Canvas { get; } = new() { Height = 48, HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly Polyline _line = new() { Style = (Style)Application.Current.Resources["ReceiverChartLineStyle"] };
        private readonly TextBlock _label;
        private readonly string _name;
        private readonly Func<WindowStats, double> _value;
        public MetricChart(string name, Func<WindowStats, double> value)
        {
            _name = name; _value = value; _label = Text(name + " · waiting…", caption: true);
            Content.Children.Add(_label); Content.Children.Add(Canvas); Canvas.Children.Add(_line);
            AutomationProperties.SetName(Canvas, name + " trend");
        }
        public void Draw(IReadOnlyList<WindowStats> windows)
        {
            var points = new PointCollection(); var width = Math.Max(1, Canvas.ActualWidth);
            var peak = Math.Max(0.01, windows.Count == 0 ? 1 : windows.Max(_value) * 1.1);
            for (var index = 0; index < windows.Count; index++) points.Add(new Point(index * width / Math.Max(1, windows.Count - 1), 46 - Math.Clamp(_value(windows[index]) / peak, 0, 1) * 44));
            _line.Points = points; _label.Text = windows.Count == 0 ? _name + " · waiting…" : $"{_name} · {_value(windows[^1]):F2}";
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(IntPtr window);
}
