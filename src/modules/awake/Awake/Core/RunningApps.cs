// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Shell32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// Finds the apps that Awake can keep the computer awake for.
/// </summary>
internal static unsafe class RunningApps
{
    // The window of an app from the Store, and what Windows draws around it.
    private const string StoreWindow = "Windows.UI.Core.CoreWindow";
    private const string StoreFrame = "ApplicationFrameWindow";

    // The one in front comes first.
    private static readonly List<nint> Windows = [];

    /// <summary>
    /// Gets the apps with a window on any desktop, the one used last first.
    /// </summary>
    internal static List<RunningApp> Get()
    {
        // The desktop goes on when the windows of File Explorer are closed.
        Bridge.GetWindowThreadProcessId(Bridge.GetShellWindow(), out int desktop);
        HashSet<int> known = [desktop, Environment.ProcessId];
        List<RunningApp> apps = [];

        Windows.Clear();
        Bridge.EnumWindows(&OnWindow, 0);

        foreach (nint window in Windows.Where(IsOnTaskbar))
        {
            string title = GetTitle(window);
            string className = GetClassName(window);
            Bridge.GetWindowThreadProcessId(window, out int processId);
            Bridge.DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloak, sizeof(int));

            if (className == StoreFrame)
            {
                // The window of the app is in the frame, or next to it while the app is minimized.
                nint content = Bridge.FindWindowExW(window, 0, StoreWindow, null);
                Bridge.GetWindowThreadProcessId(content != 0 ? content : Bridge.FindWindowExW(0, 0, StoreWindow, title), out processId);
            }
            else if (cloak == DWM_CLOAKED_SHELL && className != StoreWindow)
            {
                // It is on another desktop. With apps from the Store, there are more reasons to hide a window.
                cloak = 0;
            }

            if (cloak == 0 && title.Length > 0 && known.Add(processId) && Open(processId, title) is RunningApp app)
            {
                apps.Add(app);
            }
        }

        // Only their windows tell apps with the same name apart.
        return [.. apps.Select(app => apps.Count(other => other.Name == app.Name) == 1 ? app : app with { Name = app.Title })];
    }

    /// <summary>
    /// Gets the processes of the program with this file name, with or without a window.
    /// </summary>
    internal static int[] Find(string fileName) =>
        [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(fileName)).Select(process => process.Id)];

    /// <summary>
    /// Gets the app of a process, or null if Awake may not wait for that.
    /// </summary>
    internal static RunningApp? Open(int processId, string title = "") =>
        Bridge.OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, false, processId) is nint process and not 0 ? Describe(process, title) : null;

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint lParam)
    {
        Windows.Add(window);
        return 1;
    }

    private static bool IsOnTaskbar(nint window)
    {
        nint style = Bridge.GetWindowLongPtrW(window, GWL_EXSTYLE);

        return Bridge.IsWindowVisible(window)
            && ((style & WS_EX_APPWINDOW) != 0 || ((style & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) == 0 && Bridge.GetWindow(window, GW_OWNER) == 0));
    }

    // The shell knows an app from the Store by its id, and any other by its file.
    private static RunningApp Describe(nint process, string title)
    {
        string path = GetPath(process);
        string? id = GetStoreId(process);
        string? name = null;
        ShFileInfo info = default, large = default;

        // An app that has just ended has no path anymore.
        if (path.Length > 0 && Bridge.SHParseDisplayName(id == null ? path : $@"shell:AppsFolder\{id}", 0, out nint item, 0, out _) == 0)
        {
            Bridge.SHGetFileInfoW(item, 0, out info, sizeof(ShFileInfo), SHGFI_PIDL | SHGFI_ICON | SHGFI_SMALLICON | SHGFI_DISPLAYNAME);
            Bridge.SHGetFileInfoW(item, 0, out large, sizeof(ShFileInfo), SHGFI_PIDL | SHGFI_ICON);
            Marshal.FreeCoTaskMem(item);
            name = id == null ? FileVersionInfo.GetVersionInfo(path).FileDescription : new(info.SzDisplayName);
        }

        name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name;
        return new(process, name.Length > 0 ? name : title, title, Path.GetFileName(path), info.HIcon, large.HIcon);
    }

    private static string GetTitle(nint window)
    {
        Span<char> title = stackalloc char[256];
        return new(title[..Bridge.GetWindowTextW(window, title, title.Length)]);
    }

    private static string GetClassName(nint window)
    {
        Span<char> name = stackalloc char[256];
        return new(name[..Bridge.GetClassNameW(window, name, name.Length)]);
    }

    private static string GetPath(nint process)
    {
        Span<char> path = stackalloc char[1024];
        int length = path.Length;
        return Bridge.QueryFullProcessImageNameW(process, 0, path, ref length) ? new(path[..length]) : string.Empty;
    }

    private static string? GetStoreId(nint process)
    {
        Span<char> id = stackalloc char[256];
        int length = id.Length;
        return Bridge.GetApplicationUserModelId(process, ref length, id) == 0 ? new(id[..(length - 1)]) : null;
    }
}
