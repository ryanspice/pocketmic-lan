#if POCKETMIC_DICTATION
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace PocketMicReceiver.WinUI;

internal sealed class TypingShortcut : Forms.NativeWindow, IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    private readonly Action pressed;

    internal TypingShortcut(Action pressed)
    {
        this.pressed = pressed;
        CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
    }

    internal bool Register() => RegisterHotKey(Handle, 1, 0x4003, (uint)Forms.Keys.D); // no repeat, Ctrl+Alt
    protected override void WndProc(ref Forms.Message message)
    {
        if (message.Msg == 0x312 && message.WParam == 1) pressed();
        else base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }
}

// Bind one shortcut session to one editable UI Automation element. No clipboard,
// focus activation, background-window messages or delayed replay on focus return.
internal sealed class TypingTarget
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    // Windows x64 INPUT union, with the KEYBDINPUT scan code and flags populated.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    private readonly nint window;
    private readonly int process;
    private readonly int[] identity;
    private bool started;
    private nint editHandle;
    private string? value;
    private int lastCaret = -1;
    private static (nint Window, nint Field, int Caret, int Process)? continuation;
    private TypingTarget(nint window, int process, int[] identity)
        => (this.window, this.process, this.identity) = (window, process, identity);

    private static TypingTarget? Inspect(nint expected, bool editing)
    {
        if (expected == 0 || GetForegroundWindow() != expected) return null;
        GetWindowThreadProcessId(expected, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        var field = AutomationElement.FocusedElement;
        if (field == null) return null;
        var info = field.Current;
        if (!info.HasKeyboardFocus || !info.IsEnabled || info.IsPassword ||
            (info.ControlType != ControlType.Edit && info.ControlType != ControlType.Document)) return null;
        if (field.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
        {
            if (((ValuePattern)value).Current.IsReadOnly) return null;
        }
        else if (!field.TryGetCurrentPattern(TextPattern.Pattern, out var text) ||
            ((TextPattern)text).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false)
            return null;
        var id = field.GetRuntimeId();
        if (id.Length == 0 || GetForegroundWindow() != expected) return null;
        var target = new TypingTarget(expected, info.ProcessId, id);
        string name = info.ClassName;
        if (name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase))
        {
            target.editHandle = info.NativeWindowHandle;
            if (editing && value is ValuePattern pattern) target.value = pattern.Current.Value;
        }
        return target;
    }

    internal static async Task<TypingTarget?> CaptureAsync(bool editing = false)
    {
        var window = GetForegroundWindow();
        try
        {
            // A hung accessibility provider must never stall receiver controls.
            return await Task.Run(() => Inspect(window, editing)).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception) { return null; }
    }

    private static bool ModifierHeld() =>
        GetAsyncKeyState(16) < 0 || GetAsyncKeyState(17) < 0 || GetAsyncKeyState(18) < 0 ||
        GetAsyncKeyState(91) < 0 || GetAsyncKeyState(92) < 0;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wp, nint lp, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wp, string lp, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetStyle(nint hwnd, int index);

    private int Caret()
    {
        if (editHandle == 0 || SendMessageTimeout(editHandle, 0xB0, 0, 0, 2, 100, out var range) == 0 ||
            range == -1 || (range & 65535) != ((range >> 16) & 65535)) return -1;
        return (int)(range & 65535);
    }

    // Never send Ctrl+Z, Backspace or Enter to an arbitrary app. Restrict edits
    // to a native text control with the same caret and a matching dictated suffix.
    internal async Task<bool> ApplyAsync(SpeechEdit edit, CancellationToken token)
    {
        if (edit.Remove.Length == 0 && !edit.Insert.Contains('\r'))
        {
            if (edit.Insert.Length == 0) return true;
            // Keep spacing between consecutive sessions only at the same caret.
            // Clearing a native editor during capture starts a new sentence at column zero.
            if (editHandle != 0 && Caret() == 0)
            {
                started = false;
                edit = edit with { Insert = edit.Insert.TrimStart(' ') };
            }
            if (!started && editHandle != 0 && continuation is { } last && last.Caret > 0 &&
                last == (window, editHandle, Caret(), process)) started = true;
            continuation = null;
            if (!await TypeAsync(edit.Insert, token)) return false;
            if (editHandle != 0)
            {
                await Task.Delay(40, token);
                lastCaret = Caret();
                continuation = (window, editHandle, lastCaret, process);
            }
            return true;
        }
        if (editHandle == 0 || GetForegroundWindow() != window) return false;
        continuation = null;
        var current = await CaptureAsync(edit.Remove.Length > 0);
        token.ThrowIfCancellationRequested();
        if (current == null || current.editHandle != editHandle || current.window != window ||
            current.process != process || !identity.SequenceEqual(current.identity) ||
            ModifierHeld() || GetForegroundWindow() != window) return false;
        var style = GetStyle(editHandle, -16);
        if ((style & 0x820) != 0 || (edit.Insert.Contains('\r') && (style & 4) == 0)) return false;
        int end = Caret();
        if (end < 0 || ((started || edit.Remove.Length > 0) && end != lastCaret)) return false;
        var remove = edit.Remove.Replace("\r", "\r\n");
        if (remove.Length != 0)
        {
            if (current.value == null || current.value.Length < end || end < remove.Length ||
                !current.value.AsSpan(0, end).EndsWith(remove.AsSpan(), StringComparison.Ordinal)) return false;
            if (SendMessageTimeout(editHandle, 0xB1, end - remove.Length, end, 2, 100, out _) == 0) return false;
        }
        if (GetForegroundWindow() != window ||
            SendMessageTimeout(editHandle, 0xC2, 1, edit.Insert.Replace("\r", "\r\n"), 2, 100, out _) == 0) return false;
        lastCaret = Caret();
        started = edit.Insert.Length > 0 && !edit.Insert.EndsWith('\r');
        return true;
    }

    internal async Task<bool> TypeAsync(string phrase, CancellationToken token)
    {
        var clean = new string(phrase.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray()).Trim();
        if (clean.Length == 0) return true;
        if ((started || phrase.StartsWith(' ')) && !".,;:!?)]}".Contains(clean[0])) clean = " " + clean;
        var keys = new Input[clean.Length * 2];
        for (int i = 0; i < clean.Length; i++)
        {
            keys[2*i] = new Input { Type = 1, Scan = clean[i], Flags = 4 };
            keys[2*i+1] = new Input { Type = 1, Scan = clean[i], Flags = 6 };
        }
        // The final phrase can arrive while the stop shortcut is still held.
        for (int i = 0; i < 20 && ModifierHeld(); i++) await Task.Delay(25, token);
        if (GetForegroundWindow() != window) return false;
        var current = await CaptureAsync();
        token.ThrowIfCancellationRequested();
        if (current == null || current.window != window || current.process != process ||
            !identity.SequenceEqual(current.identity) || ModifierHeld() || GetForegroundWindow() != window) return false;
        if (SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) != keys.Length) return false;
        started = true;
        return true;
    }
}
#endif
