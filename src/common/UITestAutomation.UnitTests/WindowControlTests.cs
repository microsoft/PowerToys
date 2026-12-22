// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public sealed class WindowControlTests
{
    private static readonly string[] ExpectedCaptionClickActions = ["check", "move", "check", "click"];

    [TestMethod]
    public void CaptionHitTestUsesTheOwnedChildRatherThanTheClientRoot()
    {
        var root = new IntPtr(1);
        var child = new IntPtr(2);
        Assert.IsNull(WindowControl.GetCaptionRejection(
            root,
            child,
            _ => root,
            _ => throw new AssertFailedException("A non-transparent child must not walk to its parent."),
            target => (target == child ? 2 : 1, null)));
    }

    [TestMethod]
    public void CaptionHitTestWalksParentsThroughTransparentChildrenToCaption()
    {
        var root = new IntPtr(1);
        var dock = new IntPtr(2);
        var ribbon = new IntPtr(3);
        var parents = new Dictionary<IntPtr, IntPtr>
        {
            [ribbon] = dock,
            [dock] = root,
        };

        Assert.IsNull(WindowControl.GetCaptionRejection(
            root,
            ribbon,
            _ => root,
            child => parents[child],
            target => (target == root ? 2 : -1, null)));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(20)]
    public void CaptionHitTestRejectsTransparentChildWhenAncestorReturnsNonCaption(int hit)
    {
        var root = new IntPtr(1);
        var child = new IntPtr(2);
        Assert.IsNotNull(WindowControl.GetCaptionRejection(
            root,
            child,
            _ => root,
            target => target == child ? root : IntPtr.Zero,
            target => (target == child ? -1 : hit, null)));
    }

    [TestMethod]
    public void CaptionHitTestStopsAtRootWhenRootIsTransparent()
    {
        var root = new IntPtr(1);
        var child = new IntPtr(2);
        Assert.IsNotNull(WindowControl.GetCaptionRejection(
            root,
            child,
            _ => root,
            target => target == child ? root : throw new AssertFailedException("Must not walk past the root window."),
            _ => (-1, null)));
    }

    [TestMethod]
    public void CaptionHitTestRejectsTransparentChainWithNoParent()
    {
        var root = new IntPtr(1);
        var child = new IntPtr(2);
        Assert.IsNotNull(WindowControl.GetCaptionRejection(
            root,
            child,
            _ => root,
            _ => IntPtr.Zero,
            _ => (-1, null)));
    }

    [TestMethod]
    public void CaptionHitTestRejectsAnotherWindowsCaption()
    {
        var rejection = WindowControl.GetCaptionRejection(
            new IntPtr(1),
            new IntPtr(2),
            _ => new IntPtr(3),
            _ => throw new AssertFailedException("A foreign window must not be walked."),
            _ => throw new AssertFailedException("A foreign window must not be hit-tested or clicked."));
        Assert.IsNotNull(rejection);
        Assert.Contains("root mismatch", rejection);
    }

    [TestMethod]
    [DataRow(null, "WM_NCHITTEST=0")]
    [DataRow(1460, "timed out")]
    [DataRow(5, "Win32 error 5")]
    public void CaptionHitTestDistinguishesNowhereFromTimeoutAndFailure(int? error, string expected)
    {
        var window = new IntPtr(1);
        var rejection = WindowControl.GetCaptionRejection(window, window, _ => window, _ => IntPtr.Zero, _ => (0, error));
        Assert.IsNotNull(rejection);
        Assert.Contains(expected, rejection);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(20)]
    public void CaptionHitTestRejectsClientContentAndCaptionButtons(int hit)
    {
        var window = new IntPtr(1);
        Assert.IsNotNull(WindowControl.GetCaptionRejection(window, window, _ => window, _ => IntPtr.Zero, _ => (hit, null)));
    }

    [TestMethod]
    public void CaptionRecoveryDoesNotClickCoveredOrNonCaptionPoints()
    {
        Assert.IsFalse(WindowControl.TryClickExposedCaption(
            (0, 0, 800, 600),
            (_, _) => "covered",
            (_, _) => throw new AssertFailedException("No safe caption was found; the pointer must not move."),
            () => Assert.Fail("No safe caption was found; no click is allowed."),
            message => Assert.Contains("covered", message)));
    }

    [TestMethod]
    public void CaptionRecoveryRechecksOwnershipAfterMovingBeforeOneClick()
    {
        var actions = new List<string>();
        Assert.IsTrue(WindowControl.TryClickExposedCaption(
            (0, 0, 800, 600),
            (_, _) =>
            {
                actions.Add("check");
                return null;
            },
            (_, _) =>
            {
                actions.Add("move");
                return true;
            },
            () => actions.Add("click"),
            _ => Assert.Fail("A successful click should not log diagnostics.")));
        CollectionAssert.AreEqual(ExpectedCaptionClickActions, actions);
    }

    [TestMethod]
    public void CaptionRecoveryTriesAnotherPointAfterOwnershipChanges()
    {
        var moves = new List<(int X, int Y)>();
        var checks = new List<(int X, int Y)>();
        var clicks = 0;
        Assert.IsTrue(WindowControl.TryClickExposedCaption(
            (0, 0, 800, 600),
            (x, y) =>
            {
                checks.Add((x, y));
                return moves.Count == 1 && moves[0] == (x, y) ? "covered" : null;
            },
            (x, y) =>
            {
                moves.Add((x, y));
                return true;
            },
            () => clicks++,
            _ => Assert.Fail("Recovered probes should not produce failure logs.")));

        Assert.HasCount(2, moves);
        Assert.AreNotEqual(moves[0], moves[1]);
        CollectionAssert.AreEqual(new[] { moves[0], moves[0], moves[1], moves[1] }, checks);
        Assert.AreEqual(1, clicks);
    }

    [TestMethod]
    public void CaptionRecoveryReportsRejectedPointsOnceWithoutClicking()
    {
        var logs = new List<string>();
        var checks = 0;
        Assert.IsFalse(WindowControl.TryClickExposedCaption(
            (0, 0, 800, 20),
            (_, _) => (++checks) switch
            {
                1 => null,
                2 => "root mismatch",
                3 => "WM_NCHITTEST=1",
                _ => "timed out",
            },
            (_, _) => true,
            () => Assert.Fail("No caption remained exposed."),
            logs.Add));

        Assert.HasCount(1, logs);
        Assert.Contains("(600,12) post-move recheck: root mismatch", logs[0]);
        Assert.Contains("(400,12) WM_NCHITTEST=1", logs[0]);
        Assert.Contains("(200,12) timed out", logs[0]);
    }

    [TestMethod]
    public void CaptionRecoveryDoesNotClickWhenPointerDoesNotSettle()
    {
        var moves = 0;
        var logs = new List<string>();
        Assert.IsFalse(WindowControl.TryClickExposedCaption(
            (0, 0, 800, 600),
            (_, _) => null,
            (_, _) =>
            {
                moves++;
                return false;
            },
            () => Assert.Fail("The pointer did not reach the verified caption point."),
            logs.Add));
        Assert.AreEqual(1, moves);
        Assert.Contains("pointer did not settle", logs.Single());
    }

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(1, false)]
    [DataRow(2, true)]
    [DataRow(3, true)]
    [DataRow(4, false)]
    [DataRow(5, false)]
    [DataRow(6, false)]
    public void KeyboardFocusRequiresTheExpectedClassWithinTheExpectedWindow(int focusedWindow, bool expected)
    {
        var windows = new Dictionary<IntPtr, (IntPtr Parent, string ClassName)>
        {
            [new(2)] = (new(1), "SHELLDLL_DefView"),
            [new(3)] = (new(2), "DirectUIHWND"),
            [new(4)] = (new(1), "NamespaceTreeControl"),
            [new(5)] = (new(6), "SHELLDLL_DefView"),
            [new(6)] = (IntPtr.Zero, "CabinetWClass"),
        };

        var actual = WindowControl.IsKeyboardFocusWithinClass(
            new IntPtr(1),
            "shelldll_defview",
            new IntPtr(focusedWindow),
            child => windows[child].Parent,
            child => windows[child].ClassName);

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void KeyboardFocusRejectsAnUnspecifiedWindow()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => WindowControl.IsKeyboardFocusWithinClass(IntPtr.Zero, "SHELLDLL_DefView"));
    }

    [TestMethod]
    public void KeyboardFocusRejectsAnUnspecifiedClass()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => WindowControl.IsKeyboardFocusWithinClass(new IntPtr(1), string.Empty));
    }
}
