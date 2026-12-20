using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PurreIPTV.App.Controls;

/// <summary>
/// The black window that VLC draws into. VLC needs a real Win32 window, and WPF cannot draw on
/// top of one, so the controls of a film float in a window of their own. See PlayerControls.
/// </summary>
public sealed class VideoHost : HwndHost
{
    private const string ClassName = "PurreIPTV.Video";
    private static readonly IntPtr DefWindowProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW");
    private static bool registered;
    private IntPtr lastPosition = -1;
    private bool wasDouble;

    public event Action? Ready;
    public event Action? PointerMoved;
    public event Action? DoubleClicked;
    public event Action? Clicked;
    /// <summary>The mouse wheel: 1 for up, -1 for down.</summary>
    public event Action<int>? Wheel;

    /// <summary>Hides the mouse pointer while it rests on the picture.</summary>
    public bool HidePointer { get; set; }

    /// <summary>Lets you move the whole window by dragging the picture.</summary>
    public bool DragsWindow { get; set; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        if (!registered)
        {
            var info = new WndClassEx
            {
                Size = Marshal.SizeOf<WndClassEx>(),
                Style = 0x0008, // CS_DBLCLKS
                WndProc = DefWindowProc,
                Instance = GetModuleHandle(null),
                Cursor = LoadCursor(IntPtr.Zero, 32512),
                Background = GetStockObject(4), // BLACK_BRUSH
                ClassName = ClassName,
            };
            registered = RegisterClassEx(ref info) != 0;
        }
        const int childVisibleClip = 0x40000000 | 0x10000000 | 0x02000000;
        var handle = CreateWindowEx(0, ClassName, "", childVisibleClip, 0, 0, 1, 1, parent.Handle, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (handle == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        Dispatcher.BeginInvoke(() => Ready?.Invoke());
        return new HandleRef(this, handle);
    }

    protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

    protected override IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case 0x0200 when lParam != lastPosition: // WM_MOUSEMOVE, which Windows also sends when nothing moved
                lastPosition = lParam;
                PointerMoved?.Invoke();
                break;
            case 0x0201 when DragsWindow: // WM_LBUTTONDOWN, handed on as if the title bar was pressed
                ReleaseCapture();
                SendMessage(GetAncestor(hwnd, 2), 0xA1, 2, 0);
                handled = true;
                return 0;
            case 0x0203: // WM_LBUTTONDBLCLK
                wasDouble = true;
                DoubleClicked?.Invoke();
                break;
            case 0x0202: // WM_LBUTTONUP, which also comes after a double click
                if (!wasDouble) Clicked?.Invoke();
                wasDouble = false;
                break;
            case 0x020A: // WM_MOUSEWHEEL
                Wheel?.Invoke(Math.Sign((short)(wParam.ToInt64() >> 16)));
                handled = true;
                return 0;
            case 0x0020 when HidePointer: // WM_SETCURSOR
                SetCursor(IntPtr.Zero);
                handled = true;
                return 1;
        }
        return base.WndProc(hwnd, message, wParam, lParam, ref handled);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public int Size, Style;
        public IntPtr WndProc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx info);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int index);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
