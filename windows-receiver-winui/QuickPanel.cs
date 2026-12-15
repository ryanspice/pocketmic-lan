using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Forms = System.Windows.Forms;

namespace PocketMicReceiver.WinUI;

public sealed partial class MainWindow
{
    private Window? _quick;
    private long _dismissed = -1000;
    private Action? _syncQuick;
    private ToggleSwitch? _quickReceiver;

    private void DismissQuickPanel() => _quick?.AppWindow.Hide();

    private void PrepareQuickPanel()
    {
        if (_closed || _exiting || _quick != null) return;
        _quick = CreateQuickPanel();
        _syncQuick!();
        PositionQuickPanel(_quick);
    }

    private void TrayClick()
    {
        if (_closed || _exiting) return;
        // A click on the tray can deactivate the flyout before the shell delivers MouseClick.
        if (Environment.TickCount64 - _dismissed < 120) return;
        ToggleQuickPanel();
    }

    private Button SettingsButton()
    {
        var button = new Button { Content = Decoration("\uE713", 17), Padding = new Thickness(9) };
        AutomationProperties.SetName(button, "Advanced settings");
        ToolTipService.SetToolTip(button, "Advanced settings");
        button.Click += (_, _) => ShowSettings();
        return button;
    }

    private static Grid Row(UIElement left, FrameworkElement center, FrameworkElement? right = null)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(left);
        Grid.SetColumn(center, 1);
        grid.Children.Add(center);
        if (right != null)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
        }
        return grid;
    }

    private static Grid Identity(TextBlock heading, TextBlock detail, FrameworkElement? action = null)
    {
        heading.Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"];
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        labels.Children.Add(heading);
        labels.Children.Add(detail);
        var badge = new Border
        {
            Style = (Style)Application.Current.Resources["MicBadge"],
            Child = new FontIcon { Glyph = "\uE720", FontSize = 21,
                Style = (Style)Application.Current.Resources["MicGlyph"] }
        };
        AutomationProperties.SetAccessibilityView(badge, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return Row(badge, labels, action);
    }

    private static Grid SwitchRow(string glyph, string label, ToggleSwitch toggle, TextBlock? detail = null)
    {
        AutomationProperties.SetName(toggle, label);
        toggle.OnContent = toggle.OffContent = "";
        toggle.MinWidth = 0;
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(Text(label));
        if (detail != null)
        {
            labels.Children.Add(detail);
            AutomationProperties.GetDescribedBy(toggle).Add(detail);
        }
        return Row(Decoration(glyph, 18), labels, toggle);
    }

    private static FontIcon Decoration(string glyph, double size)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = size };
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return icon;
    }

    private static Button Command(string label, string glyph)
    {
        var content = Row(Decoration(glyph, 15), Text(label));
        content.ColumnSpacing = 8;
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, label);
        return button;
    }

    // Measure the native button templates at the current text scale. Keep actions
    // together when they fit and stack them before either caption is clipped.
    private static Grid ActionPair(Button first, Button second, bool equalWidths = false)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        var leading = new ColumnDefinition();
        var trailing = new ColumnDefinition();
        grid.ColumnDefinitions.Add(leading);
        grid.ColumnDefinitions.Add(trailing);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(first);
        grid.Children.Add(second);
        bool? stacked = null;
        void Update()
        {
            if (grid.ActualWidth <= 0) return;
            var unconstrained = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
            first.Measure(unconstrained);
            second.Measure(unconstrained);
            double left = first.DesiredSize.Width, right = second.DesiredSize.Width;
            double required = equalWidths ? 2 * Math.Max(left, right) : left + right;
            bool vertical = required + 8 > grid.ActualWidth;
            if (stacked == vertical) return;
            stacked = vertical;
            leading.Width = vertical || equalWidths ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            trailing.Width = vertical ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            grid.ColumnSpacing = vertical ? 0 : 8;
            grid.RowSpacing = vertical ? 8 : 0;
            Grid.SetColumn(second, vertical ? 0 : 1);
            Grid.SetRow(second, vertical ? 1 : 0);
        }
        Grid.SetColumn(second, 1);
        grid.SizeChanged += (_, _) => Update();
        return grid;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    private static Forms.Screen NotificationScreen()
    {
        // NotifyIcon doesn't expose its shell identifier. Use the notification area
        // even for keyboard activation, when the pointer may be on another display.
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero) return Forms.Screen.PrimaryScreen ?? Forms.Screen.FromPoint(Forms.Cursor.Position);
        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        return Forms.Screen.FromHandle(tray == IntPtr.Zero ? taskbar : tray);
    }

    private void ToggleQuickPanel()
    {
        if (_exiting || _closed) return;
        if (_quick?.AppWindow.IsVisible == true) { _quick.AppWindow.Hide(); return; }
        _quick ??= CreateQuickPanel();
        _syncQuick!();
        PositionQuickPanel(_quick);
        _quick.AppWindow.Show();
        _quick.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(_quick));
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && _quick?.AppWindow.IsVisible == true)
                _quickReceiver?.Focus(FocusState.Programmatic);
        });
    }

    private static void PositionQuickPanel(Window panel)
    {
        var window = panel.AppWindow;
        var screen = NotificationScreen();
        var area = screen.WorkingArea;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(panel);
        // Only re-anchor when the shell moves displays. Avoid collapsing and
        // rebuilding the composition surface every time the panel reopens.
        if (Forms.Screen.FromHandle(hwnd).DeviceName != screen.DeviceName)
            window.MoveAndResize(new RectInt32(area.Left + area.Width / 2, area.Top + area.Height / 2, 1, 1));
        double scale = Math.Max(1, GetDpiForWindow(hwnd) / 96d);
        int Dip(int value) => (int)Math.Round(value * scale);
        int pad = Dip(10);
        int width = Math.Min(Dip(376), area.Width - 2 * pad);
        var body = (StackPanel)((ScrollViewer)panel.Content).Content;
        body.Measure(new Windows.Foundation.Size(Math.Max(1, width / scale - 16), double.PositiveInfinity));
        int height = Math.Min(Dip((int)Math.Ceiling(body.DesiredSize.Height) + 10), area.Height - 2 * pad);
        int x = area.Left > screen.Bounds.Left ? area.Left + pad : area.Right - pad - width;
        int y = area.Top > screen.Bounds.Top ? area.Top + pad : area.Bottom - pad - height;
        var position = window.Position;
        var size = window.Size;
        if (position.X != x || position.Y != y || size.Width != width || size.Height != height)
            window.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private Window CreateQuickPanel()
    {
        var panel = new Window { Title = "PocketMic controls", SystemBackdrop = new MicaBackdrop() };
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        panel.AppWindow.SetPresenter(presenter);
        panel.AppWindow.IsShownInSwitchers = false;
        ApplyFrame(panel);
        var body = new StackPanel { Padding = new Thickness(16), Spacing = 8 };
        var status = Text("", caption: true);
        body.Children.Add(Identity(Text("PocketMic"), status, SettingsButton()));
        var alert = new InfoBar { IsClosable = true };
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(alert, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        body.Children.Add(alert);
        var receiver = _quickReceiver = new ToggleSwitch();
        receiver.Loaded += (_, _) =>
        {
            if (panel.AppWindow.IsVisible) receiver.Focus(FocusState.Programmatic);
        };
        var monitor = new ToggleSwitch();
        var voice = new ToggleSwitch();
        var output = Text("", caption: true);
        var speakers = Text("", caption: true);
        var preset = Text("", caption: true);
        foreach (var label in new[] { output, speakers, preset, status })
        {
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTipService.SetToolTip(label, new ToolTip { Content = label.Text });
        }
        var audio = new StackPanel { Spacing = 10 };
        audio.Children.Add(SwitchRow("\uE720", "Receiver", receiver, output));
        audio.Children.Add(SwitchRow("\uE767", "Listen through speakers", monitor, speakers));
        body.Children.Add(Card(audio));
        var effects = new StackPanel { Spacing = 4 };
        effects.Children.Add(SwitchRow("\uE9D9", "Voice enhancement", voice, preset));
        var strength = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1 };
        AutomationProperties.SetName(strength, "Desktop voice strength");
        effects.Children.Add(strength);
        body.Children.Add(Card(effects));
        var open = Command("Open app", "\uE8A7");
#if POCKETMIC_DICTATION
        ToolTipService.SetToolTip(open, "Open PocketMic");
        body.Children.Add(QuickDictationControls(open));
#else
        body.Children.Add(open);
#endif
        var scroll = new ScrollViewer { Content = body };
        panel.Content = scroll;
        body.SizeChanged += (_, _) =>
        {
            if (!_closed && panel.AppWindow.IsVisible)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_closed && _quick == panel && panel.AppWindow.IsVisible) PositionQuickPanel(panel);
                });
        };
        static void Caption(TextBlock label, string value)
        {
            if (label.Text == value) return;
            label.Text = value;
            AutomationProperties.SetName(label, value);
            ((ToolTip)ToolTipService.GetToolTip(label)).Content = value;
        }
        bool syncing = false;
        alert.CloseButtonClick += (_, _) => _notice.IsOpen = false;
        void Sync()
        {
            syncing = true;
            try
            {
                Caption(status, _status.Text);
                if (_notice.IsOpen)
                {
                    alert.Title = _notice.Title;
                    alert.Message = _notice.Message;
                    alert.Severity = _notice.Severity;
                }
                alert.IsOpen = _notice.IsOpen;
                receiver.IsOn = _engine.IsRunning;
                receiver.IsEnabled = _start.IsEnabled;
                Caption(output, _output.SelectedItem?.ToString() ?? "Select a playback output");
                Caption(speakers, _monitorOutput.SelectedItem?.ToString() ?? "Select speakers");
                monitor.IsOn = _monitor.IsOn;
                voice.IsOn = _voice.IsOn;
                strength.Visibility = voice.IsOn ? Visibility.Visible : Visibility.Collapsed;
                strength.Value = _strength.Value;
                Caption(preset, !voice.IsOn ? "Off" :
                    _voiceDetails.Text.StartsWith("Custom", StringComparison.Ordinal)
                        ? "Custom from phone" : $"Desktop strength · {strength.Value:F0}%");
            }
            finally { syncing = false; }
        }
        _syncQuick = Sync;
        receiver.Toggled += async (_, _) =>
        {
            if (syncing || receiver.IsOn == _engine.IsRunning) return;
            receiver.IsEnabled = false;
            await ToggleAsync();
            if (!_closed) Sync();
        };
        monitor.Toggled += (_, _) => { if (!syncing) { _monitor.IsOn = monitor.IsOn; Sync(); } };
        voice.Toggled += (_, _) => { if (!syncing) { _voice.IsOn = voice.IsOn; Sync(); } };
        strength.ValueChanged += (_, _) => { if (!syncing) { _strength.Value = strength.Value; Sync(); } };
        open.Click += (_, _) => ShowReceiver();
        // Coalesce changes from the engine and main window after rollback handlers finish.
        bool pending = false;
        void Changed(DependencyObject sender, DependencyProperty property)
        {
            if (pending || _closed || !panel.AppWindow.IsVisible) return;
            pending = DispatcherQueue.TryEnqueue(() =>
            {
                pending = false;
                if (!_closed && _quick == panel && panel.AppWindow.IsVisible) Sync();
            });
        }
        var watched = new (DependencyObject Control, DependencyProperty Property)[]
        {
            (_status, TextBlock.TextProperty), (_notice, InfoBar.IsOpenProperty), (_notice, InfoBar.TitleProperty),
            (_notice, InfoBar.MessageProperty), (_notice, InfoBar.SeverityProperty),
            (_start, Control.IsEnabledProperty), (_start, ContentControl.ContentProperty),
            (_output, ComboBox.SelectedItemProperty), (_monitorOutput, ComboBox.SelectedItemProperty),
            (_monitor, ToggleSwitch.IsOnProperty), (_voice, ToggleSwitch.IsOnProperty),
            (_strength, Slider.ValueProperty), (_voiceDetails, TextBlock.TextProperty)
        };
        var tokens = Array.ConvertAll(watched, item =>
            item.Control.RegisterPropertyChangedCallback(item.Property, Changed));
        panel.Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) return;
            if (_closed || !panel.AppWindow.IsVisible) return;
            _dismissed = Environment.TickCount64;
            panel.AppWindow.Hide();
        };
        panel.AppWindow.Closing += (_, e) =>
        {
            if (_closed) return;
            e.Cancel = true;
            panel.AppWindow.Hide();
        };
        panel.Closed += (_, _) =>
        {
            for (int i = 0; i < watched.Length; i++)
                watched[i].Control.UnregisterPropertyChangedCallback(watched[i].Property, tokens[i]);
            _quick = null;
            _syncQuick = null;
            _quickReceiver = null;
        };
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) => { panel.AppWindow.Hide(); e.Handled = true; };
        scroll.KeyboardAccelerators.Add(escape);
        return panel;
    }
}
