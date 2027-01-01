// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class PinToDockDialogPresenterTests
{
    [TestMethod]
    [DataRow(false, DisplayName = "Dock flyout summons the hidden palette before showing the dialog")]
    [DataRow(true, DisplayName = "Visible palette keeps its current position")]
    public async Task ShowAsync_ConfirmsOnVisibleHostBeforePinning(bool visible)
    {
        var host = new Mock<IHostWindow>();
        host.SetupGet(window => window.IsVisibleToUser).Returns(() => visible);
        var messenger = new StrongReferenceMessenger();
        var events = new List<string>();
        var expected = new PinToDockMessage("provider", "command", true, Side: DockPinSide.End, ShowTitles: false, ShowSubtitles: true, MonitorDeviceId: "second");
        var expectedEvents = visible ? new[] { "dialog", "pin" } : new[] { "show", "dialog", "pin" };
        messenger.Register<ShowWindowMessage>(this, (_, message) =>
        {
            Assert.AreEqual(IntPtr.Zero, message.Hwnd);
            events.Add("show");
            visible = true;
        });
        messenger.Register<PinToDockMessage>(this, (_, message) =>
        {
            Assert.AreEqual(expected, message);
            events.Add("pin");
        });

        await PinToDockDialogPresenter.ShowAsync(host.Object, messenger, () =>
        {
            Assert.IsTrue(host.Object.IsVisibleToUser);
            events.Add("dialog");
            return Task.FromResult<PinToDockMessage?>(expected);
        });

        CollectionAssert.AreEqual(expectedEvents, events);
    }

    [TestMethod]
    public async Task ShowAsync_CanceledDialogDoesNotPin()
    {
        var host = Mock.Of<IHostWindow>(window => window.IsVisibleToUser);
        var messenger = new StrongReferenceMessenger();
        messenger.Register<PinToDockMessage>(this, (_, _) => Assert.Fail("Cancel must not change the Dock."));
        var requested = false;

        await PinToDockDialogPresenter.ShowAsync(host, messenger, () =>
        {
            requested = true;
            return Task.FromResult<PinToDockMessage?>(null);
        });

        Assert.IsTrue(requested);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShowAsync_UnavailableHostDoesNotOpenInvisibleDialog(bool hasHost)
    {
        var messenger = new StrongReferenceMessenger();
        var showCount = 0;
        messenger.Register<ShowWindowMessage>(this, (_, _) => showCount++);
        messenger.Register<PinToDockMessage>(this, (_, _) => Assert.Fail("A hidden dialog cannot confirm a pin."));

        await PinToDockDialogPresenter.ShowAsync(hasHost ? Mock.Of<IHostWindow>() : null, messenger, () =>
        {
            Assert.Fail("The host is still hidden.");
            return Task.FromResult<PinToDockMessage?>(null);
        });

        Assert.AreEqual(hasHost ? 1 : 0, showCount);
    }
}
