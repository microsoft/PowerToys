// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// These adapters deliberately do not model OS success. Tests can inspect queued
// selection writes and placement requests; they cannot prove COM, focus or rendering.
// Keep the native field spelling and the small adapters together so their scope is
// reviewable; these exceptions apply to this test-only adapter file, not product code.
#pragma warning disable SA1135, SA1200, SA1307, SA1402, SA1403, SA1502, SA1649

using Peek.Common.Models;

namespace ManagedCommon
{
    internal static class Logger
    {
        public static void LogError(string message, Exception? exception = null) { }

        public static void LogWarning(string message) { }

        public static void LogInfo(string message) { }
    }
}

namespace Microsoft.UI.Dispatching
{
    public enum DispatcherQueuePriority
    {
        Low,
    }

    public sealed class DispatcherQueue
    {
        public static Queue<Action> Pending { get; } = new();

        public static DispatcherQueue GetForCurrentThread() => new();

        public bool TryEnqueue(DispatcherQueuePriority priority, Action callback) => TryEnqueue(callback);

        public bool TryEnqueue(Action callback)
        {
            Pending.Enqueue(callback);
            return true;
        }
    }
}

namespace Microsoft.UI.Xaml
{
    public sealed class DispatcherTimer
    {
        public static DispatcherTimer? LastCreated { get; private set; }

        public DispatcherTimer() => LastCreated = this;

        public event EventHandler<object>? Tick;

        public TimeSpan Interval { get; set; }

        public bool IsEnabled { get; private set; }

        public void Start() => IsEnabled = true;

        public void Stop() => IsEnabled = false;

        public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
    }

    public sealed class Application
    {
        public static Application Current => throw new NotSupportedException("No application or deletion in headless tests.");
    }

    public sealed class Window
    {
        public nint Handle { get; set; }
    }
}

namespace WinUIEx
{
    public static class WindowHelper
    {
        public static nint GetWindowHandle(this Microsoft.UI.Xaml.Window window) => window.Handle;
    }
}

namespace Peek.Common.Extensions
{
    internal static class ApplicationExtensions
    {
        public static T GetService<T>(this Microsoft.UI.Xaml.Application application) => throw new NotSupportedException();
    }
}

namespace Peek.Common.Helpers
{
    internal static class ResourceLoaderInstance
    {
        public static TestResources ResourceLoader { get; } = new();
    }

    internal sealed class TestResources
    {
        public string GetString(string key) => key;
    }

    internal static class ReadableStringHelper
    {
        public static string FormatResourceString(string key, string value) => $"{key}:{value}";
    }
}

namespace Peek.Common.Models
{
    public interface IFileSystemItem
    {
        string Name { get; }

        string Path { get; }
    }

    public record FileItem(string Path, string Name) : IFileSystemItem;

    public record FolderItem(string Path, string Name, string ParsingName) : IFileSystemItem;

    public sealed class IShellItemArray(params IFileSystemItem[] items)
    {
        public int Reads { get; private set; }

        public int GetCount() => items.Length;

        public IFileSystemItem GetItemAt(int index)
        {
            Reads++;
            return items[index];
        }
    }
}

namespace Peek.UI.Models
{
    public interface IUserSettings
    {
        bool ConfirmFileDelete { get; set; }
    }
}

namespace Peek.UI.Helpers
{
    internal static class FileExplorerHelper
    {
        public static IShellItemArray? Selection { get; set; }

        public static IShellItemArray? Folder { get; set; }

        public static object? View { get; set; }

        public static int FolderReads { get; set; }

        public static int RowSteps { get; set; } = 1;

        public static bool FailSelection { get; set; }

        public static List<IFileSystemItem> SelectionWrites { get; } = new();

        public static IShellItemArray? GetSelectedItems(Windows.Win32.Foundation.HWND hwnd) => Selection;

        public static IShellItemArray? GetItems(Windows.Win32.Foundation.HWND hwnd, out object? folderView)
        {
            FolderReads++;
            folderView = View;
            return Folder;
        }

        public static void SelectItem(object folderView, IFileSystemItem item)
        {
            if (FailSelection)
            {
                throw new InvalidOperationException("Controlled Shell failure");
            }

            SelectionWrites.Add(item);
        }

        public static int GetStepsToNextRow(object folderView, int offset) => RowSteps;
    }

    internal static class DeleteErrorMessageHelper
    {
        public static void LogError(int result) => throw new NotSupportedException();

        public static string GetUserErrorMessage(string name, int result) => throw new NotSupportedException();
    }
}

namespace Peek.UI.Extensions
{
    internal static class ItemExtensions
    {
        public static IFileSystemItem ToIFileSystemItem(this IFileSystemItem item) => item;

        public static double GetMonitorScale(this Windows.Win32.Foundation.HWND hwnd) => Windows.Win32.PInvoke_PeekUI.Dpi / 96d;
    }
}

namespace Peek.UI.Native
{
    internal static class NativeMethods
    {
        public const int FOF_ALLOWUNDO = 0x40;
        public const int FOF_WANTNUKEWARNING = 0x4000;
        public const int FO_DELETE = 3;
        public const int ERROR_CANCELLED = 1223;
        public const int SHCNE_DELETE = 4;
        public const int SHCNF_PATH = 5;

        public struct SHFILEOPSTRUCT
        {
            public int wFunc;
            public string pFrom;
            public ushort fFlags;
            public nint hwnd;
        }

        public static int SHFileOperation(ref SHFILEOPSTRUCT operation) => throw new NotSupportedException("Never delete from headless tests.");

        public static void SHChangeNotify(int change, int flags, nint path, nint extra) => throw new NotSupportedException();
    }
}

namespace Windows.Win32.Foundation
{
    public readonly record struct HWND(nint Value)
    {
        public static explicit operator nint(HWND hwnd) => hwnd.Value;
    }

    public struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }
}

namespace Windows.Win32.Graphics.Gdi
{
    public enum MONITOR_FROM_FLAGS
    {
        MONITOR_DEFAULTTONEAREST = 2,
    }

    public struct MONITORINFO
    {
        public int cbSize;
        public Foundation.RECT rcMonitor;
        public Foundation.RECT rcWork;
    }
}

namespace Windows.Win32.UI.WindowsAndMessaging
{
    public enum SHOW_WINDOW_CMD
    {
        SW_MAXIMIZE = 3,
        SW_SHOWNORMAL = 1,
    }

    public enum SET_WINDOW_POS_FLAGS
    {
        SWP_NOACTIVATE = 0x10,
    }

    public struct WINDOWPLACEMENT
    {
        public SHOW_WINDOW_CMD showCmd;
    }
}

namespace Windows.Win32
{
    using Foundation;
    using Graphics.Gdi;
    using UI.WindowsAndMessaging;

    internal static class PInvoke_PeekUI
    {
        public static uint Dpi { get; set; } = 96;

        public static RECT Bounds { get; set; }

        public static MONITORINFO Monitor { get; set; }

        public static WINDOWPLACEMENT Placement { get; set; }

        public static int PlacementWrites { get; set; }

        public static (int X, int Y, int Width, int Height, SET_WINDOW_POS_FLAGS Flags) Positioned { get; private set; }

        public static bool GetWindowPlacement(HWND hwnd, ref WINDOWPLACEMENT placement)
        {
            placement = Placement;
            return true;
        }

        public static bool SetWindowPlacement(HWND hwnd, in WINDOWPLACEMENT placement)
        {
            PlacementWrites++;
            Placement = placement;
            return true;
        }

        public static nint MonitorFromWindow(HWND hwnd, MONITOR_FROM_FLAGS flags) => 1;

        public static bool GetMonitorInfo(nint monitor, ref MONITORINFO info)
        {
            info = Monitor;
            return true;
        }

        public static uint GetDpiForWindow(HWND hwnd) => Dpi;

        public static bool GetWindowRect(HWND hwnd, out RECT rect)
        {
            rect = Bounds;
            return true;
        }

        public static bool SetWindowPos(HWND hwnd, HWND after, int x, int y, int width, int height, SET_WINDOW_POS_FLAGS flags)
        {
            Positioned = (x, y, width, height, flags);
            return true;
        }
    }
}
