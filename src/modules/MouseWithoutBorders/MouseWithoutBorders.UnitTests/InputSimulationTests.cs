// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using Windows.UI.Input.Preview.Injection;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
public sealed class InputSimulationTests
{
    [TestMethod]
    [DataRow((int)NativeMethods.MOUSEEVENTF.LEFTDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.LEFTUP)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.RIGHTDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.RIGHTUP)]
    [DataRow((int)(NativeMethods.MOUSEEVENTF.MOVE | NativeMethods.MOUSEEVENTF.ABSOLUTE | NativeMethods.MOUSEEVENTF.LEFTDOWN))]
    [DataRow((int)NativeMethods.MOUSEEVENTF.MIDDLEDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.WHEEL)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.XDOWN)]
    public void MapMouseButtonFlagsForSystemSwap_WhenNotSwapped_LeavesFlagsUnchanged(int flags)
    {
        int result = InputSimulation.MapMouseButtonFlagsForSystemSwap(flags, buttonsSwapped: false);

        Assert.AreEqual(flags, result);
    }

    [TestMethod]
    [DataRow((int)NativeMethods.MOUSEEVENTF.LEFTDOWN, (int)NativeMethods.MOUSEEVENTF.RIGHTDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.LEFTUP, (int)NativeMethods.MOUSEEVENTF.RIGHTUP)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.RIGHTDOWN, (int)NativeMethods.MOUSEEVENTF.LEFTDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.RIGHTUP, (int)NativeMethods.MOUSEEVENTF.LEFTUP)]
    [DataRow((int)(NativeMethods.MOUSEEVENTF.LEFTDOWN | NativeMethods.MOUSEEVENTF.RIGHTUP), (int)(NativeMethods.MOUSEEVENTF.RIGHTDOWN | NativeMethods.MOUSEEVENTF.LEFTUP))]
    [DataRow((int)(NativeMethods.MOUSEEVENTF.MOVE | NativeMethods.MOUSEEVENTF.ABSOLUTE | NativeMethods.MOUSEEVENTF.LEFTDOWN), (int)(NativeMethods.MOUSEEVENTF.MOVE | NativeMethods.MOUSEEVENTF.ABSOLUTE | NativeMethods.MOUSEEVENTF.RIGHTDOWN))]
    [DataRow((int)NativeMethods.MOUSEEVENTF.MOVE, (int)NativeMethods.MOUSEEVENTF.MOVE)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.MIDDLEDOWN, (int)NativeMethods.MOUSEEVENTF.MIDDLEDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.MIDDLEUP, (int)NativeMethods.MOUSEEVENTF.MIDDLEUP)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.WHEEL, (int)NativeMethods.MOUSEEVENTF.WHEEL)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.HWHEEL, (int)NativeMethods.MOUSEEVENTF.HWHEEL)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.XDOWN, (int)NativeMethods.MOUSEEVENTF.XDOWN)]
    [DataRow((int)NativeMethods.MOUSEEVENTF.XUP, (int)NativeMethods.MOUSEEVENTF.XUP)]
    public void MapMouseButtonFlagsForSystemSwap_WhenSwapped_SwapsOnlyLeftAndRightButtons(int inputFlags, int expectedFlags)
    {
        int result = InputSimulation.MapMouseButtonFlagsForSystemSwap(inputFlags, buttonsSwapped: true);

        Assert.AreEqual(expectedFlags, result);
    }

    [TestMethod]
    public void MouseInputToInjectedInputMouseInfo_PreservesMappedButtonFlags()
    {
        var mouseInput = new NativeMethods.MOUSEINPUT
        {
            dx = 10,
            dy = 20,
            mouseData = 120,
            time = 5,
            dwFlags = InputSimulation.MapMouseButtonFlagsForSystemSwap(
                (int)(NativeMethods.MOUSEEVENTF.MOVE | NativeMethods.MOUSEEVENTF.LEFTDOWN),
                buttonsSwapped: true),
        };

        InjectedInputMouseInfo result = InputSimulation.MouseInputToInjectedInputMouseInfo(mouseInput);

        Assert.AreEqual(10, result.DeltaX);
        Assert.AreEqual(20, result.DeltaY);
        Assert.AreEqual(120u, result.MouseData);
        Assert.AreEqual(5u, result.TimeOffsetInMilliseconds);
        Assert.AreEqual(InjectedInputMouseOptions.Move | InjectedInputMouseOptions.RightDown, result.MouseOptions);
    }
}
