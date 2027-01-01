// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using ManagedCommon;
using PowerDisplay.Common.Services;

namespace PowerDisplay.Helpers;

/// <summary>
/// Hidden top-level window that listens for display, monitor-device, and session
/// events and forwards the ones that should trigger a rescan.
/// </summary>
/// <remarks>
/// A message-only window (<c>HWND_MESSAGE</c>) does not receive broadcast
/// <c>WM_DISPLAYCHANGE</c>. This class therefore uses a hidden, inactive tool
/// window so all three event families can share one HWND:
/// <list type="bullet">
/// <item><c>WM_DISPLAYCHANGE</c></item>
/// <item><c>WM_DEVICECHANGE</c> (<c>DBT_DEVICEARRIVAL</c>,
/// <c>DBT_DEVICEREMOVECOMPLETE</c>, <c>DBT_DEVNODES_CHANGED</c>) via
/// <c>RegisterDeviceNotification</c> for <c>GUID_DEVINTERFACE_MONITOR</c></item>
/// <item><c>WM_WTSSESSION_CHANGE</c> (<c>WTS_CONSOLE_CONNECT</c>,
/// <c>WTS_SESSION_UNLOCK</c>) via <c>WTSRegisterSessionNotification</c></item>
/// </list>
/// The window runs a dedicated STA thread with its own <c>GetMessage</c> loop
/// so delivery does not depend on the WinUI dispatcher pumping Win32 messages.
/// </remarks>
internal sealed partial class DisplayEventMessageWindow : IDisposable
{
    private readonly Action<string> _onEvent;
    private readonly string _className;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new(false);
    private readonly DisplayEventNative.WndProc _wndProc;

    private GCHandle _wndProcHandle;
    private IntPtr _hwnd;
    private IntPtr _hInstance;
    private IntPtr _deviceNotify;
    private uint _threadId;
    private bool _sessionNotificationRegistered;
    private bool _classRegistered;
    private bool _disposed;
    private Exception? _startError;

    /// <summary>
    /// Initializes a new instance of the <see cref="DisplayEventMessageWindow"/> class
    /// and starts its message thread.
    /// </summary>
    /// <param name="onEvent">Invoked on the message thread with a diagnostic reason string.</param>
    public DisplayEventMessageWindow(Action<string> onEvent)
    {
        _onEvent = onEvent ?? throw new ArgumentNullException(nameof(onEvent));
        _className = "PowerDisplay.DisplayEventWindow." + Guid.NewGuid().ToString("N");
        _wndProc = WindowProc;
        _wndProcHandle = GCHandle.Alloc(_wndProc);

        _thread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "PowerDisplay.DisplayEvents",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        if (!_started.Wait(TimeSpan.FromSeconds(5)))
        {
            Logger.LogWarning("[DisplayEventWindow] Timed out waiting for the message window to start");
        }
        else if (_startError is not null)
        {
            Logger.LogError($"[DisplayEventWindow] Failed to start: {_startError.Message}");
        }
        else if (_hwnd != IntPtr.Zero)
        {
            Logger.LogInfo("[DisplayEventWindow] Listening for WM_DISPLAYCHANGE, WM_DEVICECHANGE (GUID_DEVINTERFACE_MONITOR), and WM_WTSSESSION_CHANGE");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            DisplayEventNative.PostMessageW(hwnd, DisplayEventNative.WmClose, 0, 0);
        }
        else if (_threadId != 0)
        {
            DisplayEventNative.PostThreadMessageW(_threadId, DisplayEventNative.WmQuit, 0, 0);
        }

        if (!_thread.Join(TimeSpan.FromSeconds(3)))
        {
            Logger.LogWarning("[DisplayEventWindow] Message thread did not exit within 3s");
        }

        if (_wndProcHandle.IsAllocated)
        {
            _wndProcHandle.Free();
        }

        _started.Dispose();
        GC.SuppressFinalize(this);
    }

    private void MessageLoop()
    {
        try
        {
            _threadId = DisplayEventNative.GetCurrentThreadId();
            _hInstance = DisplayEventNative.GetModuleHandleW(null);

            var classNamePtr = Marshal.StringToHGlobalUni(_className);
            try
            {
                unsafe
                {
                var wndClass = new DisplayEventNative.WndClassEx
                {
                    CbSize = (uint)sizeof(DisplayEventNative.WndClassEx),
                    LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                    HInstance = _hInstance,
                    LpszClassName = classNamePtr,
                };

                if (DisplayEventNative.RegisterClassExW(in wndClass) == 0)
                {
                    _startError = new InvalidOperationException($"RegisterClassExW failed: 0x{DisplayEventNative.GetLastError():X}");
                    return;
                }

                _classRegistered = true;

                _hwnd = DisplayEventNative.CreateWindowExW(
                    DisplayEventNative.WsExNoActivate | DisplayEventNative.WsExToolWindow,
                    _className,
                    "PowerDisplay Display Events",
                    DisplayEventNative.WsPopup,
                    0,
                    0,
                    0,
                    0,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    _hInstance,
                    IntPtr.Zero);

                if (_hwnd == IntPtr.Zero)
                {
                    _startError = new InvalidOperationException($"CreateWindowExW failed: 0x{DisplayEventNative.GetLastError():X}");
                    return;
                }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(classNamePtr);
            }

            RegisterNotifications(_hwnd);
        }
        catch (Exception ex)
        {
            _startError = ex;
        }
        finally
        {
            _started.Set();
        }

        if (_hwnd == IntPtr.Zero)
        {
            CleanupRegistrations();
            return;
        }

        DisplayEventNative.Msg msg;
        while (DisplayEventNative.GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            DisplayEventNative.TranslateMessage(in msg);
            DisplayEventNative.DispatchMessageW(in msg);
        }

        CleanupRegistrations();
    }

    private unsafe void RegisterNotifications(IntPtr hwnd)
    {
        var filter = new DisplayEventNative.DevBroadcastDeviceInterface
        {
            Size = (uint)sizeof(DisplayEventNative.DevBroadcastDeviceInterface),
            DeviceType = DisplayEventNative.DbtDevTypDeviceInterface,
            ClassGuid = DisplayEventNative.GuidDevInterfaceMonitor,
        };

        _deviceNotify = DisplayEventNative.RegisterDeviceNotificationW(
            hwnd,
            (nint)(&filter),
            DisplayEventNative.DeviceNotifyWindowHandle);

        if (_deviceNotify == IntPtr.Zero)
        {
            Logger.LogWarning($"[DisplayEventWindow] RegisterDeviceNotification failed: 0x{DisplayEventNative.GetLastError():X}");
        }

        _sessionNotificationRegistered = DisplayEventNative.WTSRegisterSessionNotification(
            hwnd,
            DisplayEventNative.NotifyForThisSession);
        if (!_sessionNotificationRegistered)
        {
            Logger.LogWarning($"[DisplayEventWindow] WTSRegisterSessionNotification failed: 0x{DisplayEventNative.GetLastError():X}");
        }
    }

    private void CleanupRegistrations()
    {
        if (_deviceNotify != IntPtr.Zero)
        {
            DisplayEventNative.UnregisterDeviceNotification(_deviceNotify);
            _deviceNotify = IntPtr.Zero;
        }

        if (_sessionNotificationRegistered && _hwnd != IntPtr.Zero)
        {
            DisplayEventNative.WTSUnRegisterSessionNotification(_hwnd);
            _sessionNotificationRegistered = false;
        }

        if (_classRegistered)
        {
            DisplayEventNative.UnregisterClassW(_className, _hInstance);
            _classRegistered = false;
        }
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == DisplayEventNative.WmClose)
        {
            DisplayEventNative.DestroyWindow(hWnd);
            return IntPtr.Zero;
        }

        if (msg == DisplayEventNative.WmDestroy)
        {
            CleanupRegistrations();
            _hwnd = IntPtr.Zero;
            DisplayEventNative.PostThreadMessageW(DisplayEventNative.GetCurrentThreadId(), DisplayEventNative.WmQuit, 0, 0);
            return IntPtr.Zero;
        }

        if (!_disposed && DisplayEventFilter.ShouldRescan(msg, wParam))
        {
            try
            {
                _onEvent(DisplayEventFilter.Describe(msg, wParam));
            }
            catch (Exception ex)
            {
                Logger.LogError($"[DisplayEventWindow] Event callback failed: {ex.Message}");
            }
        }

        return DisplayEventNative.DefWindowProcW(hWnd, msg, wParam, lParam);
    }
}
