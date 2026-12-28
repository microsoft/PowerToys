// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Moves the mouse pointer and clicks, with input that Windows cannot tell from a hand's.
    /// </summary>
    /// <remarks>
    /// The pointer is moved as a device moves it that reports where it is: a tablet, a touch
    /// screen, the pointer of a virtual machine. A device that reports how far it moved has
    /// Windows apply the pointer speed, and a movement of one unit need not move the pointer
    /// at all. Placing the pointer without any input does not do either: the notification
    /// area of Windows 11 tells a program that the pointer is on its icon only when input
    /// moved it there.
    /// </remarks>
    internal static unsafe class Pointer
    {
        private const int ApproachDistance = 40;
        private const int ApproachStep = 4;
        private const double ApproachStepMs = 10;

        private const int VirtualScreenLeft = 76;
        private const int VirtualScreenTop = 77;
        private const int VirtualScreenWidth = 78;
        private const int VirtualScreenHeight = 79;

        internal static Native.POINT Position
        {
            get
            {
                Native.POINT position;
                _ = Native.GetCursorPos(&position);
                return position;
            }
        }

        /// <summary>
        /// Tells whether the pointer is within an area of the screen.
        /// </summary>
        internal static bool IsIn(Native.RECT area)
        {
            Native.POINT place = Position;
            return place.X >= area.Left && place.X < area.Right && place.Y >= area.Top && place.Y < area.Bottom;
        }

        /// <summary>
        /// Puts the pointer somewhere without anything on the way seeing it move.
        /// </summary>
        internal static void MoveTo(Native.POINT place)
        {
            _ = Native.SetCursorPos(place.X, place.Y);
        }

        /// <summary>
        /// Brings the pointer to a place the way a hand does: from beside it, a few pixels at a
        /// time, so that what is there sees the pointer come and stay.
        /// </summary>
        internal static void Approach(int x, int y, PreciseSleeper sleeper)
        {
            _ = Native.SetCursorPos(x - ApproachDistance - ApproachStep, y);
            for (int offset = ApproachDistance; offset >= 0; offset -= ApproachStep)
            {
                sleeper.Sleep(ApproachStepMs);
                Move(x - offset, y);
            }

            sleeper.Sleep(2 * ApproachStepMs);
            Nudge(sleeper);
        }

        /// <summary>
        /// Moves the pointer by a pixel and back.
        /// </summary>
        internal static void Nudge(PreciseSleeper sleeper)
        {
            Native.POINT place = Position;
            Move(place.X + 1, place.Y);
            sleeper.Sleep(2 * ApproachStepMs);
            Move(place.X, place.Y);
        }

        /// <summary>
        /// Presses the right mouse button where the pointer is.
        /// </summary>
        internal static void PressRightButton()
        {
            Send(0, 0, Native.MouseEventRightDown);
        }

        /// <summary>
        /// Lets the right mouse button go.
        /// </summary>
        internal static void ReleaseRightButton()
        {
            Send(0, 0, Native.MouseEventRightUp);
        }

        // Moves the pointer to a pixel of the desktop. Windows takes the place as a fraction
        // of the desktop, in 65536 parts; the one sent lies a quarter into the pixel, so that
        // it is that pixel whether Windows rounds the fraction or cuts it off.
        private static void Move(int x, int y)
        {
            long width = Math.Max(1, Native.GetSystemMetrics(VirtualScreenWidth));
            long height = Math.Max(1, Native.GetSystemMetrics(VirtualScreenHeight));

            // A place beside the desktop, where the way to an icon at its edge begins, is its edge.
            long column = Math.Clamp(x - Native.GetSystemMetrics(VirtualScreenLeft), 0, width - 1);
            long row = Math.Clamp(y - Native.GetSystemMetrics(VirtualScreenTop), 0, height - 1);

            Send(
                (int)(((column * 65536) + 16384) / width),
                (int)(((row * 65536) + 16384) / height),
                Native.MouseEventMove | Native.MouseEventAbsolute | Native.MouseEventVirtualDesk);
        }

        private static void Send(int dx, int dy, uint flags)
        {
            Native.INPUT input = default;
            input.Type = Native.InputMouse;
            input.Mouse.Dx = dx;
            input.Mouse.Dy = dy;
            input.Mouse.Flags = flags;
            _ = Native.SendInput(1, &input, sizeof(Native.INPUT));
        }
    }
}
