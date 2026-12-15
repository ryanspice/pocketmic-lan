#if POCKETMIC_DICTATION
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Forms = System.Windows.Forms;

namespace PocketMicReceiver.WinUI;

public sealed partial class MainWindow
{
    private readonly StackPanel _speechPanel = new() { Spacing = 10, Visibility = Visibility.Collapsed };
    private readonly ComboBox _speechModel = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _speechStatus = Text("Capture off", caption: true);
    private readonly TextBox _transcript = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 200, MaxHeight = 340,
        PlaceholderText = "Your words will appear here. You can edit them as you go."
    };
    private readonly Button _dictationAction = new() { Content = "Start dictation", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _cancelSpeech = Command("Cancel", "\uE711");
    private readonly Button _models = Command("Manage models", "\uE896");
    private readonly Button _speechHeader = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private bool _returnToSpeech;
    private Button? _quickSpeech;
    private Action? _updateDictationTray;
    private CancellationTokenSource? _dictationOwner;
    private readonly ComboBox _speechInput = new() { Header = "Dictation input", HorizontalAlignment = HorizontalAlignment.Stretch };
    private Action? _speechCapture;
    private bool DirectPhone => _speechInput.SelectedIndex == 0;
    private string? _phoneStopReason;
    private bool _waitingForPhone;
    private bool _finishingSpeech, _managingModels, _discardSpeech;

    private TypingShortcut? _typingShortcut;
    private TypingTarget? _typingTarget;
    private bool _checkingTarget;
    private readonly ToggleSwitch _typeHere = new();

    private void TypingNotice(string message)
    {
        if (_closed || _exiting) return;
        _speechStatus.Text = message;
        if (!_tray.Visible || string.IsNullOrWhiteSpace(message)) return;
        try { _tray.ShowBalloonTip(2800, "PocketMic · Ctrl+Alt+D", message, Forms.ToolTipIcon.Info); }
        catch (InvalidOperationException) { /* The status remains available in Dictation. */ }
    }

    private UIElement BuildTypingSwitch()
    {
        var setting = Path.Combine(Path.GetDirectoryName(RecognitionPreference.FilePath)!, "type-here.txt");
        var row = SwitchRow("\uE765", "Type in another app", _typeHere,
            Text("Ctrl+Alt+D starts and stops phone dictation in the selected text field.", caption: true));
        bool restoring = true;
        _typeHere.Toggled += (_, _) =>
        {
            _typingShortcut?.Dispose();
            _typingShortcut = null;
            if (_typeHere.IsOn)
            {
                var shortcut = new TypingShortcut(() => DispatcherQueue.TryEnqueue(ToggleTyping));
                if (!shortcut.Register())
                {
                    shortcut.Dispose();
                    _typeHere.IsOn = false;
                    _speechStatus.Text = "Ctrl+Alt+D is unavailable. Close the other shortcut and retry.";
                    return;
                }
                _typingShortcut = shortcut;
            }
            if (restoring) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(setting)!);
                File.WriteAllText(setting, _typeHere.IsOn ? "on" : "off");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { _speechStatus.Text = "Shortcut changed for this session only."; }
        };
        try { _typeHere.IsOn = File.Exists(setting) && File.ReadAllText(setting) == "on"; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        restoring = false;
        return row;
    }

    private async void ToggleTyping()
    {
        if (_closed || _exiting || !_typeHere.IsOn || _checkingTarget || _managingModels) return;
        if (_dictationOwner != null)
        {
            if (_finishingSpeech) return;
            if (_speechCapture == null) { _discardSpeech = true; _dictationOwner.Cancel(); }
            else ToggleDictation();
            return;
        }
        if (!DirectPhone) { TypingNotice("Choose Phone · Direct in Dictation first."); return; }
        if (!_engine.IsRunning || _stopTask != null) { TypingNotice("Start the receiver first."); return; }
        _checkingTarget = true;
        var target = await TypingTarget.CaptureAsync();
        _checkingTarget = false;
        if (_closed || _exiting || !_typeHere.IsOn || _dictationOwner != null || _managingModels ||
            !DirectPhone || !_engine.IsRunning || _stopTask != null || !_dictationAction.IsEnabled) return;
        if (target == null) { TypingNotice("Click an editable, non-password field and try again."); return; }
        TypingNotice("Loading the speech model. Wait for the ready notification.");
        _typingTarget = target;
        ToggleDictation();
    }

    private Pack SpeechPack => _speechModel.SelectedIndex switch
    {
        3 => ModelStore.English, 2 => ModelStore.German, _ => ModelStore.Whisper
    };

    private UIElement BuildDictationPanel()
    {
        _speechModel.Items.Add("Whisper Large v3 Turbo · Deutsch");
        _speechModel.Items.Add("Whisper Large v3 Turbo · English");
        _speechModel.Items.Add("Parakeet · Deutsch (CPU)");
        _speechModel.Items.Add("Parakeet · English (CPU)");
        _speechModel.SelectedIndex = 3 - RecognitionPreference.Read(RecognitionPreference.FilePath);
        _speechModel.SelectionChanged += (_, _) =>
        {
            ReleaseModel();
            if (_speechModel.SelectedIndex >= 0)
                _speechStatus.Text = RecognitionPreference.Save(RecognitionPreference.FilePath, 3 - _speechModel.SelectedIndex)
                    ? "Capture off" : "Could not save model preference.";
        };
        AutomationProperties.SetName(_speechModel, "Speech model and language");
        AutomationProperties.SetName(_transcript, "Editable transcript");
        AutomationProperties.SetLiveSetting(_speechStatus, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _speechHeader.Click += (_, _) => OpenDictation();
        _dictationAction.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        _speechModel.Header = "Model and language";
        _dictationAction.Click += (_, _) => ToggleDictation();
        _cancelSpeech.Click += (_, _) =>
        {
            _discardSpeech = true;
            _dictationOwner?.Cancel();
        };
        _models.Click += async (_, _) => await ManageModelsAsync();
        var copy = Command("Copy text", "\uE8C8");
        var clear = Command("Clear", "\uE894");
        var save = Command("Save as…", "\uE74E");
        copy.IsEnabled = save.IsEnabled = clear.IsEnabled = false;
        _transcript.TextChanged += (_, _) =>
            copy.IsEnabled = save.IsEnabled = clear.IsEnabled = _transcript.Text.Length > 0;
        var confirm = new Button { Content = "Clear all text" };
        var flyout = new Flyout { Content = confirm };
        clear.Flyout = flyout;
        confirm.Click += (_, _) => { flyout.Hide(); _transcript.Text = ""; };
        save.Click += async (_, _) =>
        {
            var snapshot = _transcript.Text;
            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker
                {
                    SuggestedFileName = $"PocketMic-{DateTime.Now:yyyy-MM-dd-HHmm}",
                    SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
                };
                picker.FileTypeChoices.Add("Text document", new System.Collections.Generic.List<string> { ".txt" });
                WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                var file = await picker.PickSaveFileAsync();
                if (file != null) await Windows.Storage.FileIO.WriteTextAsync(file, snapshot);
            }
            catch { Notice("Could not save transcript", "Try a different folder or use Copy text."); }
        };
        copy.Click += (_, _) =>
        {
            try
            {
                var data = new DataPackage();
                data.SetText(_transcript.Text);
                Clipboard.SetContent(data);
                Clipboard.Flush();
            }
            catch { Notice("Copy failed", "Select the transcript and press Ctrl+C."); }
        };
        _speechInput.Items.Add("Phone · Direct");
        _speechInput.Items.Add("Virtual cable · CABLE Output");
        _speechInput.SelectedIndex = 0;
        var hint = Text("", caption: true);
        void ExplainInput() => hint.Text = DirectPhone
            ? "Only your phone is transcribed. Playback stays on the selected output."
            : "Everything sent to CABLE Output can be transcribed, even with the receiver stopped.";
        ExplainInput();
        _speechInput.SelectionChanged += (_, _) => { ExplainInput(); _speechStatus.Text = "Capture off"; };
        var back = new Button { Content = Decoration("\uE72B", 16), Padding = new Thickness(9) };
        AutomationProperties.SetName(back, "Back to receiver");
        ToolTipService.SetToolTip(back, "Back to receiver");
        back.Click += (_, _) => ShowHome();
        var heading = Text("Dictation");
        heading.Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"];
        _speechPanel.Children.Add(Row(back, new StackPanel { Children = { heading, _speechStatus } }, SettingsButton()));
        var setup = new StackPanel { Spacing = 8 };
        setup.Children.Add(_speechInput);
        setup.Children.Add(hint);
        setup.Children.Add(_speechModel);
        setup.Children.Add(BuildTypingSwitch());
        _speechPanel.Children.Add(Card(setup));
        _speechPanel.Children.Add(ActionPair(_dictationAction, _models, true));
        _speechPanel.Children.Add(_cancelSpeech);
        _speechPanel.Children.Add(_draft);
        _speechPanel.Children.Add(BuildSpeechOptions());
        var title = Text("Transcript");
        title.VerticalAlignment = VerticalAlignment.Center;
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        _speechPanel.Children.Add(Row(Decoration("\uE8A5", 16), title, clear));
        _speechPanel.Children.Add(_transcript);
        _speechPanel.Children.Add(ActionPair(copy, save, true));
        UpdateSpeechControls();
        return _speechHeader;
    }

    private void OpenDictation()
    {
        if (_closed || _exiting || _managingModels) return;
        DismissQuickPanel();
        _returnToSpeech = false;
        _home.Visibility = _advanced.Visibility = _settingsHeader.Visibility = Visibility.Collapsed;
        _speechPanel.Visibility = Visibility.Visible;
        _showRequested = true;
        PresentWindow();
        _scroll.ChangeView(null, 0, null, true);
        (_dictationAction.IsEnabled ? _dictationAction : _cancelSpeech).Focus(FocusState.Programmatic);
    }

    private UIElement QuickDictationControls(Button receiver)
    {
        var open = Command("Dictation", "\uE720");
        open.Click += (_, _) => OpenDictation();
        _quickSpeech = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
        _quickSpeech.Click += (_, _) => ToggleDictation();
        UpdateSpeechControls();
        return new StackPanel { Spacing = 6, Children = { ActionPair(open, receiver, equalWidths: true), _quickSpeech } };
    }

    private void UpdateSpeechControls()
    {
        bool active = _dictationOwner != null;
        _keepWarm.IsEnabled = _drafts.IsEnabled = _floating.IsEnabled = _commands.IsEnabled = _terms.IsEnabled =
            _typeHere.IsEnabled = _speechInput.IsEnabled = _models.IsEnabled = _speechModel.IsEnabled = !active && !_managingModels;
        _dictationAction.IsEnabled = !_managingModels && (!active || (_speechCapture != null && !_finishingSpeech));
        _dictationAction.Content = !active ? "Start dictation" : _finishingSpeech ? "Finishing…" :
            _speechCapture == null ? "Preparing…" : "Stop dictation";
        _cancelSpeech.IsEnabled = !_finishingSpeech;
        _cancelSpeech.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        _speechHeader.Content = "Open dictation" +
            (active ? _finishingSpeech ? " · Finishing" : _speechCapture == null ? " · Preparing" : _waitingForPhone ? " · Waiting for phone" : " · Listening" : "");
        if (_quickSpeech != null)
        {
            _quickSpeech.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            _quickSpeech.Content = _dictationAction.Content;
            _quickSpeech.IsEnabled = _dictationAction.IsEnabled;
        }
        _updateDictationTray?.Invoke();
    }

    private void EndPhoneSession(string reason)
    {
        if (!DirectPhone || _dictationOwner == null || _finishingSpeech || _discardSpeech) return;
        _phoneStopReason = reason;
        if (_speechCapture == null) _dictationOwner.Cancel();
        else ToggleDictation();
    }

    private Action ConnectPhone(SpeechBuffer queue)
    {
        if (!_engine.IsRunning || _stopTask != null)
            throw new InvalidOperationException("Start the receiver before dictating from your phone.");
        var owner = _dictationOwner!;
        var phone = new PhoneSpeechInput(queue, () => DispatcherQueue.TryEnqueue(() =>
        {
            if (_dictationOwner == owner) EndPhoneSession("Audio backlog full");
        }));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        bool? receiving = null;
        timer.Tick += (_, _) =>
        {
            if (_dictationOwner != owner || _finishingSpeech) return;
            long last = phone.LastFrame;
            if (last == 0) return;
            long gap = Environment.TickCount64 - last;
            if (gap >= 8000) { EndPhoneSession("Phone disconnected"); return; }
            if (receiving == (gap < 1500)) return;
            receiving = gap < 1500;
            _waitingForPhone = receiving != true;
            UpdateSpeechControls();
            _bar?.State(receiving == true ? "Listening" : "Phone paused");
            _speechStatus.Text = receiving == true ? "Listening · Phone only" : "Phone paused · Waiting for audio";
        };
        timer.Start();
        _engine.PhoneAudio += phone.Receive;
        return () =>
        {
            timer.Stop();
            _engine.PhoneAudio -= phone.Receive;
            phone.Stop();
        };
    }

    private async void ToggleDictation()
    {
        if (_closed || _exiting || !_dictationAction.IsEnabled) return;
        if (_dictationOwner != null)
        {
            _finishingSpeech = true;
            _bar?.State("Finishing…");
            _speechStatus.Text = "Finishing the last phrase…";
            UpdateSpeechControls();
            _dictationOwner.CancelAfter(TimeSpan.FromSeconds(60));
            try { _speechCapture!(); }
            catch { _dictationOwner.Cancel(); }
            return;
        }
        if (DirectPhone && (!_engine.IsRunning || _stopTask != null))
        {
            _speechStatus.Text = "Start the receiver first, then start dictation.";
            return;
        }
        _phoneStopReason = null;
        _waitingForPhone = false;
        using var owner = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _dictationOwner = owner;
        bool typing = _typingTarget != null;
        bool missed = false;
        _discardSpeech = false;
        UpdateSpeechControls();
        try
        {
            _speechStatus.Text = "Checking local models…";
            var pack = SpeechPack;
            var mode = RecognitionPreference.Mode(3 - _speechModel.SelectedIndex);
            var store = ModelStore.Default();
            _releaseModel.Stop();
            if (_floating.IsOn) { _bar = new ListeningBar(); _bar.Show(); }
            var composer = new SpeechComposer(_terms.Text, _commands.IsOn);
            SpeechEdit edit = new("", "");
            bool live = _drafts.IsOn;
            bool reuse = _keepWarm.IsOn && _warm.Available(mode, live);
            if (!reuse) ReleaseModel();
            var speech = reuse ? _warm.Speech : await Task.Run(() => store.ForDictation(pack, owner.Token));
            var vad = reuse ? _warm.Detector : await Task.Run(() => store.Find(ModelStore.Vad, owner.Token));
            owner.Token.ThrowIfCancellationRequested();
            if (speech == null || vad == null)
            {
                _speechStatus.Text = "Open Manage models to add " + (speech == null ? pack.Title : ModelStore.Vad.Title) + ".";
                return;
            }
            _speechStatus.Text = "Loading " + pack.Title + "…";
            owner.CancelAfter(TimeSpan.FromSeconds(pack == ModelStore.Whisper ? 180 : 60));
            await DictationCapture.Run(Path.GetFullPath("../dictation", AppContext.BaseDirectory), mode, owner,
                speech, vad.Path, input =>
                {
                    _speechCapture = input;
                    _bar?.State(DirectPhone ? "Waiting for phone" : "Listening · Cable");
                    if (typing) TypingNotice("Ready. Speak into your phone. Ctrl+Alt+D stops typing.");
                    _waitingForPhone = DirectPhone;
                    _speechStatus.Text = DirectPhone ? "Waiting for phone audio…" : "Listening · CABLE Output · " + speech.Source;
                    UpdateSpeechControls();
                }, phrase =>
                {
                    edit = composer.Apply(phrase, _transcript.Text, out var result);
                    _transcript.Text = result;
                    _transcript.SelectionStart = _transcript.Text.Length;
                }, () => _finishingSpeech, DirectPhone ? ConnectPhone : null, async phrase =>
                {
                    if (_typingTarget == null || _exiting || _closed) return;
                    if (await _typingTarget.ApplyAsync(edit, owner.Token)) return;
                    _typingTarget = null;
                    missed = true;
                    TypingNotice("Typing stopped. Check the transcript for unsent words.");
                    EndPhoneSession("Text field unavailable");
                }, _keepWarm.IsOn ? _warm : null, live ? text =>
                {
                    var corrected = composer.Correct(text);
                    _bar?.Draft(corrected);
                    _draft.Text = corrected;
                    _draft.Visibility = corrected.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                } : null, _bar == null ? null : _bar.Level);
            if (!_closed && _warm.Available(mode, live)) _releaseModel.Start();
            else ReleaseModel();
            _speechStatus.Text = (_phoneStopReason ?? "Stopped") + " · Capture off";
        }
        catch (OperationCanceledException)
        {
            _speechStatus.Text = _phoneStopReason != null && _speechCapture == null ? _phoneStopReason + " · Capture off" :
                _discardSpeech ? "Cancelled · Pending audio discarded" : "Dictation timed out. Try again.";
        }
        catch (InvalidOperationException error) { _speechStatus.Text = error.Message; }
        catch (Exception) { _speechStatus.Text = DirectPhone ? "Dictation stopped. Check the receiver package." : "Dictation stopped. Check the receiver package and VB-CABLE."; }
        finally
        {
            _bar?.Dispose();
            _bar = null;
            _draft.Text = "";
            _draft.Visibility = Visibility.Collapsed;
            _typingTarget = null;
            if (typing && !missed) TypingNotice(_speechStatus.Text);
            _speechCapture = null;
            _dictationOwner = null;
            _finishingSpeech = false;
            UpdateSpeechControls();
        }
    }

    private sealed record DialogOwner(IntPtr Handle) : Forms.IWin32Window;

    private async Task ManageModelsAsync()
    {
        if (_managingModels || _dictationOwner != null || _exiting) return;
        ReleaseModel();
        _managingModels = true;
        UpdateSpeechControls();
        try
        {
            var pack = SpeechPack;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // Keep the WinForms model library's message loop off the WinUI dispatcher.
            var thread = new Thread(() =>
            {
                try
                {
                    using var dialog = new ModelsDialog(ModelStore.Default(), pack);
                    dialog.ShowDialog(new DialogOwner(_hwnd));
                    done.SetResult();
                }
                catch (Exception error) { done.SetException(error); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            await done.Task;
            _speechStatus.Text = "Capture off";
        }
        catch { _speechStatus.Text = "Could not open the model library."; }
        finally { _managingModels = false; UpdateSpeechControls(); }
    }

    private async Task<bool> ConfirmDictationExitAsync()
    {
        if (_managingModels) return false;
        if (_dictationOwner == null && _transcript.Text.Length == 0) return true;
        // PresentWindow ignores activations during ExitAsync. Bring the owner
        // back explicitly so a hidden pairing or discard dialog can be resolved.
        _appWindow.Show();
        if (IsIconic(_hwnd)) ShowWindow(_hwnd, 9);
        Activate();
        if (_pairing)
        {
            Notice("Finish pairing first", "Close the pairing window, then exit again to review your transcript.");
            return false;
        }
        var choice = await new ContentDialog
        {
            XamlRoot = _root.XamlRoot, Title = "Exit PocketMic?",
            Content = "Exiting cancels pending dictation and discards the transcript. Stay to stop and copy it first.",
            PrimaryButtonText = "Exit and discard", CloseButtonText = "Stay", DefaultButton = ContentDialogButton.Close
        }.ShowAsync();
        if (choice != ContentDialogResult.Primary) return false;
        _dictationOwner?.Cancel();
        return true;
    }
}
#endif
