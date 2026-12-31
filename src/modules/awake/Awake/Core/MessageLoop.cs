// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The one thread of Awake. It sleeps until its hidden window gets a message or something it waits for happens.
/// </summary>
internal static unsafe class MessageLoop
{
    private static readonly List<nint> Handles = [];
    private static readonly List<Action> Callbacks = [];

    private static uint _taskbarCreatedMessage;

    internal static nint Window { get; private set; }

    internal static void CreateWindow()
    {
        // Nobody types text here, and without input methods a menu opens faster.
        Bridge.ImmDisableIME(0);

        RegisterClass(Constants.TrayWindowId);
        Window = Bridge.CreateWindowExW(0, Constants.TrayWindowId, Constants.FullAppName, WS_POPUP, 0, 0, 0, 0, 0, 0, NativeLibrary.GetMainProgramHandle(), 0);
        if (Window == 0)
        {
            throw new Win32Exception();
        }

        if (Environment.IsPrivilegedProcess)
        {
            // Terminals without administrator rights may control this Awake, as they may change the settings file.
            Bridge.ChangeWindowMessageFilterEx(Window, RunningAwake.Message, MSGFLT_ALLOW, 0);
        }

        // Computers with Modern Standby tell only those who ask that they are awake again.
        Bridge.RegisterSuspendResumeNotification(Window, DEVICE_NOTIFY_WINDOW_HANDLE);

        _taskbarCreatedMessage = Bridge.RegisterWindowMessageW("TaskbarCreated");
    }

    /// <summary>
    /// Tells Windows about a class of windows whose messages arrive here. After the first time, that has no effect.
    /// </summary>
    internal static void RegisterClass(string name)
    {
        fixed (char* className = name)
        {
            Bridge.RegisterClassExW(new WndClassEx
            {
                CbSize = (uint)sizeof(WndClassEx),
                LpfnWndProc = &WindowProcedure,
                HInstance = NativeLibrary.GetMainProgramHandle(),
                HCursor = Bridge.LoadCursorW(0, IDC_ARROW),
                LpszClassName = className,
            });
        }
    }

    /// <summary>
    /// Calls back whenever the handle is signaled.
    /// </summary>
    internal static void WaitFor(nint handle, Action callback)
    {
        Handles.Add(handle);
        Callbacks.Add(callback);
    }

    internal static void StopWaitingFor(nint handle)
    {
        int index = Handles.IndexOf(handle);
        Handles.RemoveAt(index);
        Callbacks.RemoveAt(index);
    }

    /// <summary>
    /// Handles what happens until <see cref="Stop"/> is called.
    /// </summary>
    internal static void Run()
    {
        while (true)
        {
            while (Bridge.PeekMessageW(out Msg message, 0, 0, 0, PM_REMOVE))
            {
                if (message.Message == WM_QUIT)
                {
                    return;
                }

                if (!Flyout.HandleInput(message))
                {
                    Bridge.DispatchMessageW(message);
                }
            }

            Sleep();
        }
    }

    internal static void Stop(string reason)
    {
        Logger.LogInfo($"Exiting: {reason}.");

        // An open tray menu would swallow the message.
        Bridge.EndMenu();
        Bridge.PostQuitMessage(0);
    }

    // Until there is a message, or something Awake waits for has happened and been handled.
    private static void Sleep()
    {
        uint signaled;
        fixed (nint* handles = CollectionsMarshal.AsSpan(Handles))
        {
            signaled = Bridge.MsgWaitForMultipleObjectsEx(Handles.Count, handles, INFINITE, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        }

        if (signaled == WAIT_FAILED)
        {
            throw new Win32Exception();
        }

        if (signaled < Handles.Count)
        {
            try
            {
                Callbacks[(int)signaled]();
            }
            catch (Exception e)
            {
                // Whatever it was, the computer has to stay awake.
                Logger.LogError($"Could not handle what handle {signaled} reported.", e);
            }
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            // While the hidden window is being created, its handle is not known yet.
            bool isHidden = Window == 0 || window == Window;

            if ((isHidden ? HandleMessage(message, wParam, lParam) : Flyout.HandleMessage(message, wParam, lParam)) is nint result)
            {
                return result;
            }
        }
        catch (Exception e)
        {
            Logger.LogError($"Could not handle message 0x{message:X4}.", e);
        }

        return Bridge.DefWindowProcW(window, message, wParam, lParam);
    }

    // Returns null for what Windows is to handle.
    private static nint? HandleMessage(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case TrayIcon.CallbackMessage:
                TrayIcon.OnNotification(wParam, lParam);
                return 0;

            case RunningAwake.Message:
                return RunningAwake.OnMessage((TrayCommands)(uint)wParam, lParam);

            case WM_COMMAND:
                Manager.OnTrayCommand((TrayCommands)((uint)wParam & 0xFFFF));
                return 0;

            case WM_GETTEXT when wParam > 0:
                // Another Awake asks how things stand.
                Manager.Tick();
                ReadOnlySpan<char> text = TrayIcon.Text.AsSpan(0, Math.Min(TrayIcon.Text.Length, (int)wParam - 1));
                text.CopyTo(new Span<char>((char*)lParam, text.Length));
                ((char*)lParam)[text.Length] = '\0';
                return text.Length;

            case WM_MEASUREITEM:
                TrayMenu.Measure(ref *(MeasureItem*)lParam);
                return 1;

            case WM_DRAWITEM:
                TrayMenu.Draw(*(DrawItem*)lParam);
                return 1;

            case WM_TIMER when wParam == Manager.TimerId:
                Manager.Tick();
                return 0;

            case WM_TIMER when wParam == TrayIcon.TimerId:
                TrayIcon.Show();
                return 0;

            case WM_TIMER when wParam == Screen.TimerId:
                Screen.TurnOff();
                return 0;

            case WM_ENTERIDLE:
                // The open tray menu would now wait for messages only. Wait for everything else as well, then wake it.
                Sleep();
                Bridge.PostMessageW(Window, WM_NULL, 0, 0);
                return 0;

            case WM_TIMECHANGE:
                Manager.OnTimeChanged();
                break;

            case WM_POWERBROADCAST when (uint)wParam is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND or PBT_APMPOWERSTATUSCHANGE or PBT_POWERSETTINGCHANGE:
                Manager.ReapplyAwakeState();
                break;

            case WM_WTSSESSION_CHANGE when (uint)wParam is WTS_SESSION_LOCK or WTS_SESSION_UNLOCK:
                Manager.OnScreenLocked((uint)wParam == WTS_SESSION_LOCK);
                break;

            case WM_DISPLAYCHANGE:
            case WM_SETTINGCHANGE when wParam == SPI_SETWORKAREA:
                TrayIcon.Load();
                break;

            case WM_SYSCOMMAND when ((uint)wParam & 0xFFF0) == SC_CLOSE:
                // Alt+F4 while the window still has the focus the tray menu needed.
                return 0;

            case WM_CLOSE:
                Stop("the window was closed");
                return 0;

            case WM_ENDSESSION when wParam != 0:
                // Windows may end Awake right after this, and every user of the computer shares the power plan.
                Lid.Ignore(false);
                Stop("Windows asked for it");
                return 0;

            default:
                if (message == _taskbarCreatedMessage)
                {
                    TrayIcon.OnTaskbarCreated();
                }

                break;
        }

        return null;
    }
}
