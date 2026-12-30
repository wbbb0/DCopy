using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using WinRT.Interop;

namespace directory_copy;

public sealed partial class MainWindow : Window
{
    private const int ChunkCharLimit = 2_000_000;
    private const string PasteEndMarker = "DCOPY_END";
    private const int LockedWindowWidth = 760;
    private const int InitialWindowHeight = 620;
    private const int MinWindowHeight = 420;
    private const int MaxWindowHeight = 1200;
    private const int GwlpWndProc = -4;
    private const int GwlStyle = -16;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const uint WmSizing = 0x0214;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmSysCommand = 0x0112;
    private const int ScSize = 0xF000;
    private const int ScMinimize = 0xF020;
    private const int ScMaximize = 0xF030;
    private static readonly IntPtr HwndTopMost = new(-1);

    private readonly ObservableCollection<ChunkViewModel> _chunks = new();
    private readonly WndProcDelegate _windowProcDelegate;
    private AppWindow? _appWindow;
    private IntPtr _hwnd;
    private IntPtr _oldWndProc;
    private bool _isWorking;
    private bool _exitRequested;

    public MainWindow()
    {
        _windowProcDelegate = WndProc;
        InitializeComponent();
        ChunkListView.ItemsSource = _chunks;
        InitializeWindow();
    }

    public void QueuePaths(IReadOnlyList<string> paths, bool? gitOnly)
    {
        _ = DispatcherQueue.TryEnqueue(async () => await PackagePathsAsync(paths, gitOnly));
    }

    public void ShowFromTray()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(ShowFromTray);
            return;
        }

        _appWindow?.Show();
        ApplyTopMost();
        Activate();
    }

    public void RequestExit()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(RequestExit);
            return;
        }

        _exitRequested = true;
        Close();
    }

    public void ShowStatusMessage(string message, InfoBarSeverity severity)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(() => ShowStatusMessage(message, severity));
            return;
        }

        ShowFromTray();
        SetStatus(message, severity);
    }

    private void InitializeWindow()
    {
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow.Title = "DCopy";
        _appWindow.Resize(new SizeInt32(LockedWindowWidth, InitialWindowHeight));

        var iconPath = AppAssets.GetAssetPath("ClipboardApp.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        _appWindow.Closing += AppWindow_Closing;
        _oldWndProc = SetWindowLongPtr(_hwnd, GwlpWndProc, Marshal.GetFunctionPointerForDelegate(_windowProcDelegate));
        ApplyWindowChromeRules();
        ApplyTopMost();
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested)
        {
            return;
        }

        args.Cancel = true;
        sender.Hide();
    }

    private IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmSysCommand)
        {
            var command = (int)wParam & 0xFFF0;
            if (command is ScMinimize or ScMaximize or ScSize)
            {
                return IntPtr.Zero;
            }
        }

        if (message == WmGetMinMaxInfo)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.ptMinTrackSize.X = LockedWindowWidth;
            info.ptMaxTrackSize.X = LockedWindowWidth;
            info.ptMinTrackSize.Y = MinWindowHeight;
            info.ptMaxTrackSize.Y = MaxWindowHeight;
            Marshal.StructureToPtr(info, lParam, fDeleteOld: false);
            return IntPtr.Zero;
        }

        if (message == WmSizing)
        {
            ClampSizingRect(wParam, lParam);
            return new IntPtr(1);
        }

        return CallWindowProc(_oldWndProc, hWnd, message, wParam, lParam);
    }

    private static void ClampSizingRect(IntPtr sizingEdge, IntPtr rectPointer)
    {
        var rect = Marshal.PtrToStructure<WindowRect>(rectPointer);
        var edge = (SizingEdge)sizingEdge.ToInt32();

        if (edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft)
        {
            rect.Left = rect.Right - LockedWindowWidth;
        }
        else
        {
            rect.Right = rect.Left + LockedWindowWidth;
        }

        var height = rect.Bottom - rect.Top;
        if (height < MinWindowHeight)
        {
            if (edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight)
            {
                rect.Top = rect.Bottom - MinWindowHeight;
            }
            else
            {
                rect.Bottom = rect.Top + MinWindowHeight;
            }
        }
        else if (height > MaxWindowHeight)
        {
            if (edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight)
            {
                rect.Top = rect.Bottom - MaxWindowHeight;
            }
            else
            {
                rect.Bottom = rect.Top + MaxWindowHeight;
            }
        }

        Marshal.StructureToPtr(rect, rectPointer, fDeleteOld: false);
    }

    private void ApplyWindowChromeRules()
    {
        var style = GetWindowLongPtr(_hwnd, GwlStyle).ToInt64();
        style &= ~WsMinimizeBox;
        style &= ~WsMaximizeBox;
        _ = SetWindowLongPtr(_hwnd, GwlStyle, new IntPtr(style));
        _ = SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
    }

    private void ApplyTopMost()
    {
        if (_hwnd != IntPtr.Zero)
        {
            _ = SetWindowPos(_hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize);
        }
    }

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_isWorking || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "打包到剪切板";
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsContentVisible = true;
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_isWorking)
        {
            return;
        }

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items
                .Select(item => item.Path)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToList();

            await PackagePathsAsync(paths);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task PackagePathsAsync(IReadOnlyList<string> paths, bool? gitOnly = null)
    {
        var normalizedPaths = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalizedPaths.Count == 0)
        {
            SetStatus("没有可用路径", InfoBarSeverity.Error);
            return;
        }

        SetWorking(true);
        _chunks.Clear();
        CopyNextButton.IsEnabled = false;
        CopyAllButton.IsEnabled = false;
        var gitChangesOnly = gitOnly ?? (GitChangesOnlyCheckBox.IsChecked == true);
        SummaryText.Text = gitChangesOnly ? "正在读取 Git 修改" : "正在压缩";
        SetStatus(
            gitChangesOnly ? $"正在从 {normalizedPaths.Count} 个路径筛选 Git 修改" : $"正在处理 {normalizedPaths.Count} 个路径",
            InfoBarSeverity.Informational);

        try
        {
            DcopyPackage package;
            if (gitChangesOnly)
            {
                var inputs = await GitChangedFileSelector.CreatePackageInputsAsync(normalizedPaths);
                package = await Task.Run(() => DcopyPackageBuilder.Create(inputs, ChunkCharLimit));
            }
            else
            {
                package = await Task.Run(() => DcopyPackageBuilder.Create(normalizedPaths, ChunkCharLimit));
            }

            foreach (var chunk in package.Chunks)
            {
                _chunks.Add(new ChunkViewModel(chunk, package.Name));
            }

            CopyNextButton.IsEnabled = _chunks.Count > 0;
            CopyAllButton.IsEnabled = _chunks.Count > 0;
            SummaryText.Text = $"{package.Name} · {_chunks.Count} 个分片";
            SetStatus(
                $"压缩完成：tar {FormatBytes(package.TarBytes)}，zstd {FormatBytes(package.CompressedBytes)}，文本 {FormatBytes(package.EncodedLength)}",
                InfoBarSeverity.Success);

            if (_chunks.Count > 0)
            {
                CopyChunk(_chunks[0], autoCopied: true);
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = "拖入文件或文件夹";
            SetStatus(ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetWorking(false);
        }
    }

    private void CopyNextButton_Click(object sender, RoutedEventArgs e)
    {
        var next = _chunks.FirstOrDefault(chunk => !chunk.Copied) ?? _chunks.FirstOrDefault();
        if (next is not null)
        {
            CopyChunk(next, autoCopied: false);
        }
    }

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_chunks.Count == 0)
        {
            return;
        }

        var payload = string.Join("\n\n", _chunks.Select(chunk => chunk.Payload));
        SetClipboardTextForPaste(payload);

        foreach (var chunk in _chunks)
        {
            chunk.MarkCopied();
        }

        SetStatus($"已复制全部 {_chunks.Count} 个分片", InfoBarSeverity.Success);
    }

    private void CopyChunkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChunkViewModel chunk })
        {
            CopyChunk(chunk, autoCopied: false);
        }
    }

    private void CopyChunk(ChunkViewModel chunk, bool autoCopied)
    {
        SetClipboardTextForPaste(chunk.Payload);
        chunk.MarkCopied();

        var prefix = autoCopied ? "已自动复制" : "已复制";
        SetStatus($"{prefix} {chunk.IndexText}", InfoBarSeverity.Success);
    }

    private static void SetClipboardText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    private static void SetClipboardTextForPaste(string text)
    {
        SetClipboardText($"{text.TrimEnd()}\n{PasteEndMarker}\n");
    }

    private void SetWorking(bool isWorking)
    {
        _isWorking = isWorking;
        Root.AllowDrop = !isWorking;
        DropZone.AllowDrop = !isWorking;
        WorkProgress.Visibility = isWorking ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string message, InfoBarSeverity severity)
    {
        StatusInfo.Message = message;
        StatusInfo.Severity = severity;
        StatusInfo.IsOpen = true;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newLong)
    {
        if (IntPtr.Size == 8)
        {
            return SetWindowLongPtr64(hWnd, index, newLong);
        }

        return new IntPtr(SetWindowLong32(hWnd, index, newLong.ToInt32()));
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index)
    {
        if (IntPtr.Size == 8)
        {
            return GetWindowLongPtr64(hWnd, index);
        }

        return new IntPtr(GetWindowLong32(hWnd, index));
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    private enum SizingEdge
    {
        Left = 1,
        Right = 2,
        Top = 3,
        TopLeft = 4,
        TopRight = 5,
        Bottom = 6,
        BottomLeft = 7,
        BottomRight = 8
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point ptReserved;
        public Point ptMaxSize;
        public Point ptMaxPosition;
        public Point ptMinTrackSize;
        public Point ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}
