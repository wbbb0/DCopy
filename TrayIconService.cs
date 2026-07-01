using Microsoft.Win32;
using System;
using System.IO;
using System.Runtime.InteropServices;
using WinRT.Interop;

namespace directory_copy;

internal sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1;
    private const uint CallbackMessage = 0x8001;
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint LrDefaultSize = 0x00000040;
    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint MfUnchecked = 0x00000000;
    private const uint TpmRightButton = 0x00000002;
    private const uint TpmReturnCommand = 0x00000100;
    private const int GwlpWndProc = -4;
    private const uint WmSettingChange = 0x001A;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;
    private const uint MenuShow = 1001;
    private const uint MenuStartup = 1002;
    private const uint MenuExit = 1003;

    private readonly MainWindow _window;
    private readonly Action _exit;
    private readonly IntPtr _hwnd;
    private readonly WndProcDelegate _wndProcDelegate;
    private IntPtr _oldWndProc;
    private IntPtr _iconHandle;
    private bool _iconAdded;
    private bool _disposed;

    public TrayIconService(MainWindow window, Action exit)
    {
        _window = window;
        _exit = exit;
        _hwnd = WindowNative.GetWindowHandle(window);
        _wndProcDelegate = WndProc;
        _oldWndProc = SetWindowLongPtr(_hwnd, GwlpWndProc, Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));
        AddIcon();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_iconAdded)
        {
            var data = CreateNotifyIconData(0);
            _ = Shell_NotifyIcon(NimDelete, ref data);
            _iconAdded = false;
        }

        if (_oldWndProc != IntPtr.Zero)
        {
            _ = SetWindowLongPtr(_hwnd, GwlpWndProc, _oldWndProc);
            _oldWndProc = IntPtr.Zero;
        }

        if (_iconHandle != IntPtr.Zero)
        {
            _ = DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == CallbackMessage)
        {
            var eventCode = (uint)((long)lParam & 0xFFFF);
            if (eventCode == WmLButtonUp)
            {
                _window.ShowFromTray();
                return IntPtr.Zero;
            }

            if (eventCode == WmRButtonUp || eventCode == WmContextMenu)
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
        }
        else if (message == WmSettingChange)
        {
            UpdateIcon();
        }

        return CallWindowProc(_oldWndProc, hWnd, message, wParam, lParam);
    }

    private void AddIcon()
    {
        var nextIcon = LoadThemeIcon();
        if (nextIcon == IntPtr.Zero)
        {
            return;
        }

        _iconHandle = nextIcon;
        var data = CreateNotifyIconData(NifMessage | NifIcon | NifTip);
        data.hIcon = _iconHandle;
        _iconAdded = Shell_NotifyIcon(NimAdd, ref data);
    }

    private void UpdateIcon()
    {
        if (!_iconAdded)
        {
            AddIcon();
            return;
        }

        var nextIcon = LoadThemeIcon();
        if (nextIcon == IntPtr.Zero)
        {
            return;
        }

        var previousIcon = _iconHandle;
        _iconHandle = nextIcon;

        var data = CreateNotifyIconData(NifIcon);
        data.hIcon = _iconHandle;
        if (Shell_NotifyIcon(NimModify, ref data) && previousIcon != IntPtr.Zero)
        {
            _ = DestroyIcon(previousIcon);
        }
    }

    private IntPtr LoadThemeIcon()
    {
        var iconName = IsSystemLightTheme() ? "ClipboardTrayDark.ico" : "ClipboardTrayLight.ico";
        var iconPath = AppAssets.GetAssetPath(iconName);
        if (!File.Exists(iconPath))
        {
            return IntPtr.Zero;
        }

        return LoadImage(IntPtr.Zero, iconPath, ImageIcon, 0, 0, LrLoadFromFile | LrDefaultSize);
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _ = AppendMenu(menu, MfString, MenuShow, "显示窗口");
            var startupFlags = MfString | (StartupManager.IsEnabled() ? MfChecked : MfUnchecked);
            _ = AppendMenu(menu, startupFlags, MenuStartup, "开机自启");
            _ = AppendMenu(menu, MfSeparator, 0, null);
            _ = AppendMenu(menu, MfString, MenuExit, "退出");

            _ = SetForegroundWindow(_hwnd);
            _ = GetCursorPos(out var point);
            var command = TrackPopupMenuEx(menu, TpmRightButton | TpmReturnCommand, point.X, point.Y, _hwnd, IntPtr.Zero);

            if (command == MenuShow)
            {
                _window.ShowFromTray();
            }
            else if (command == MenuStartup)
            {
                try
                {
                    StartupManager.SetEnabled(!StartupManager.IsEnabled());
                }
                catch (Exception ex)
                {
                    _window.ShowStatusMessage($"自启设置失败：{ex.Message}", Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
                }
            }
            else if (command == MenuExit)
            {
                _exit();
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    private NotifyIconData CreateNotifyIconData(uint flags)
    {
        return new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            szTip = "DCopy",
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };
    }

    private static bool IsSystemLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var value = key?.GetValue("SystemUsesLightTheme");
        return value is int intValue && intValue != 0;
    }

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newLong)
    {
        if (IntPtr.Size == 8)
        {
            return SetWindowLongPtr64(hWnd, index, newLong);
        }

        return new IntPtr(SetWindowLong32(hWnd, index, newLong.ToInt32()));
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}
