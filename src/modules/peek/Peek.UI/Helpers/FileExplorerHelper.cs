// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

using Peek.Common.Models;
using Peek.UI.Extensions;
using Peek.UI.Native;
using SHDocVw;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

using IFolderView = Peek.Common.Models.IFolderView;
using IServiceProvider = Peek.Common.Models.IServiceProvider;
using IShellItemArray = Peek.Common.Models.IShellItemArray;

namespace Peek.UI.Helpers
{
    public static class FileExplorerHelper
    {
        // TODO(#51651): these casts to [ComImport] shell interfaces use built-in COM interop, which is not
        // AOT/trimming-safe. Suppressed until this helper moves to CsWin32/ComWrappers-based interop.
#pragma warning disable CsWinRT1033
        internal static IShellItemArray? GetSelectedItems(HWND foregroundWindowHandle)
        {
            return GetItemsInternal(foregroundWindowHandle, onlySelectedFiles: true, out _);
        }

        internal static IShellItemArray? GetItems(HWND foregroundWindowHandle, out object? folderView)
        {
            return GetItemsInternal(foregroundWindowHandle, onlySelectedFiles: false, out folderView);
        }

        private static IShellItemArray? GetItemsInternal(HWND foregroundWindowHandle, bool onlySelectedFiles, out object? folderView)
        {
            folderView = null;

            // If the caret is visible, we assume the user is typing and we don't want to interfere with that
            if (CaretVisible(foregroundWindowHandle))
            {
                return null;
            }
            else if (foregroundWindowHandle.IsDesktopWindow())
            {
                return GetItemsFromDesktop(foregroundWindowHandle, onlySelectedFiles, out folderView);
            }
            else
            {
                return GetItemsFromFileExplorer(foregroundWindowHandle, onlySelectedFiles, out folderView);
            }
        }

        private static IShellItemArray? GetItemsFromDesktop(HWND foregroundWindowHandle, bool onlySelectedFiles, out object? folderView)
        {
            const int SWC_DESKTOP = 8;
            const int SWFO_NEEDDISPATCH = 1;

            var shell = new Shell32.Shell();
            ShellWindows shellWindows = shell.Windows();

            object? oNull1 = null;
            object? oNull2 = null;

            var serviceProvider = (IServiceProvider)shellWindows.FindWindowSW(ref oNull1, ref oNull2, SWC_DESKTOP, out int pHWND, SWFO_NEEDDISPATCH);
            var shellBrowser = (IShellBrowser)serviceProvider.QueryService(PInvoke_PeekUI.SID_STopLevelBrowser, typeof(IShellBrowser).GUID);

            IShellItemArray? shellItemArray = GetShellItemArray(shellBrowser, onlySelectedFiles, out folderView);
            return shellItemArray;
        }

        private static IShellItemArray? GetItemsFromFileExplorer(HWND foregroundWindowHandle, bool onlySelectedFiles, out object? folderView)
        {
            folderView = null;
            IShellItemArray? shellItemArray = null;

            var activeTab = foregroundWindowHandle.GetActiveTab();

            var shell = new Shell32.Shell();
            ShellWindows shellWindows = shell.Windows();
            foreach (IWebBrowserApp webBrowserApp in shellWindows)
            {
                if (webBrowserApp.Document is Shell32.IShellFolderViewDual2 shellFolderView)
                {
                    var folderTitle = shellFolderView.Folder.Title;

                    if (webBrowserApp.HWND == foregroundWindowHandle)
                    {
                        var serviceProvider = (IServiceProvider)webBrowserApp;
                        var shellBrowser = (IShellBrowser)serviceProvider.QueryService(PInvoke_PeekUI.SID_STopLevelBrowser, typeof(IShellBrowser).GUID);
                        shellBrowser.GetWindow(out IntPtr shellBrowserHandle);

                        if (activeTab == shellBrowserHandle)
                        {
                            shellItemArray = GetShellItemArray(shellBrowser, onlySelectedFiles, out folderView);
                            return shellItemArray;
                        }
                    }
                }
            }

            return shellItemArray;
        }

        private static IShellItemArray? GetShellItemArray(IShellBrowser shellBrowser, bool onlySelectedFiles, out object? folderView)
        {
            var shellViewObject = shellBrowser.QueryActiveShellView();
            var shellView = shellViewObject as IFolderView;
            folderView = shellView;
            if (shellView != null)
            {
                var selectionFlag = onlySelectedFiles ? (uint)_SVGIO.SVGIO_SELECTION : (uint)_SVGIO.SVGIO_ALLVIEW;
                shellView.ItemCount(selectionFlag, out var countItems);
                if (countItems > 0)
                {
                    shellView.Items(selectionFlag, typeof(IShellItemArray).GUID, out var items);
                    return items as IShellItemArray;
                }
            }

            return null;
        }

        internal static int GetStepsToNextRow(object folderView, int offset)
        {
            var view = (IFolderView)folderView;
            view.GetCurrentViewMode(out var viewMode);
            ((IFolderView2)folderView).GetGroupBy(out var groupBy, out _);

            // Other views have one item per row or fill columns first, and groups have rows of their own.
            if ((FOLDERVIEWMODE)viewMode is not (FOLDERVIEWMODE.FVM_ICON or FOLDERVIEWMODE.FVM_SMALLICON or FOLDERVIEWMODE.FVM_THUMBNAIL or FOLDERVIEWMODE.FVM_TILE) || groupBy.fmtid != Guid.Empty)
            {
                return 1;
            }

            ((Common.Models.IShellView)folderView).GetWindow(out var viewWindow);
            var automation = (IUIAutomation)new CUIAutomation();
            var itemsView = automation.ElementFromHandle(new HWND(viewWindow)).FindFirst(TreeScope.TreeScope_Descendants, automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ClassNamePropertyId, "UIItemsView"));
            if (itemsView?.GetCurrentPattern(UIA_PATTERN_ID.UIA_GridPatternId) is not IUIAutomationGridPattern grid)
            {
                return 1;
            }

            view.GetFocusedItem(out var index);
            view.ItemCount((uint)_SVGIO.SVGIO_ALLVIEW, out var count);
            var columns = grid.CurrentColumnCount;
            if (offset < 0)
            {
                return index < columns ? 0 : columns;
            }

            // Like File Explorer, go to the last item when the last row is shorter.
            return index / columns == (count - 1) / columns ? 0 : Math.Min(columns, count - 1 - index);
        }

        internal static unsafe void SelectItem(object folderView, Common.Models.IShellItem item)
        {
            const _SVSIF flags = _SVSIF.SVSI_SELECT | _SVSIF.SVSI_DESELECTOTHERS | _SVSIF.SVSI_ENSUREVISIBLE | _SVSIF.SVSI_FOCUSED | _SVSIF.SVSI_NOTAKEFOCUS;

            var itemIdList = IntPtr.Zero;
            var itemUnknown = Marshal.GetIUnknownForObject(item);
            try
            {
                Marshal.ThrowExceptionForHR(NativeMethods.SHGetIDListFromObject(itemUnknown, out itemIdList));
                var childId = PInvoke_PeekUI.ILFindLastID((ITEMIDLIST*)itemIdList);
                ((IFolderView)folderView).SelectAndPositionItems(1, (IntPtr)(&childId), IntPtr.Zero, (uint)flags);
            }
            finally
            {
                Marshal.FreeCoTaskMem(itemIdList);
                Marshal.Release(itemUnknown);
            }
        }
#pragma warning restore CsWinRT1033

        /// <summary>
        /// Heuristic to decide whether the user is actively typing so we should suppress Peek activation.
        /// Current logic:
        ///  - If the focused control class name contains "Edit" or "Input" (e.g. Explorer search box or in-place rename), return true.
        ///  - Otherwise fall back to the legacy GUI_CARETBLINKING flag (covers other text contexts where class name differs but caret blinks).
        ///  - If we fail to retrieve GUI thread info, we default to false (do not suppress) to avoid blocking activation due to transient failures.
        /// NOTE: This intentionally no longer walks ancestor chains; any Edit/Input focus inside the same top-level Explorer/Desktop window is treated as typing.
        /// </summary>
        private static unsafe bool CaretVisible(HWND hwnd)
        {
            GUITHREADINFO gi = new() { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
            if (!PInvoke_PeekUI.GetGUIThreadInfo(0, ref gi))
            {
                return false; // fail open (allow activation)
            }

            // Quick sanity: restrict to same top-level window (match prior behavior)
            if (gi.hwndActive != hwnd)
            {
                return false;
            }

            HWND focus = gi.hwndFocus;
            if (focus == HWND.Null)
            {
                return false;
            }

            // Get focused window class (96 chars buffer; GetClassNameW bounds writes). Treat any class containing
            // "Edit" or "Input" as a text field (search / titlebar) and suppress Peek.
            Span<char> buf = stackalloc char[96];
            fixed (char* p = buf)
            {
                int len = PInvoke_PeekUI.GetClassName(focus, p, buf.Length);
                if (len > 0)
                {
                    var focusClass = new string(p, 0, len);
                    if (focusClass.Contains("Edit", StringComparison.OrdinalIgnoreCase) || focusClass.Contains("Input", StringComparison.OrdinalIgnoreCase))
                    {
                        return true; // treat any Edit/Input focus as typing.
                    }
                    else
                    {
                        ManagedCommon.Logger.LogDebug($"Peek suppression: focus class{focusClass}");
                    }
                }
            }

            // Fallback: original caret blinking heuristic for other text-entry contexts
            return (gi.flags & GUITHREADINFO_FLAGS.GUI_CARETBLINKING) != 0;
        }
    }
}
