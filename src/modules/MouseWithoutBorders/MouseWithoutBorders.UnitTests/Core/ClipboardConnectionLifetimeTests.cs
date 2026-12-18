// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests.Core;

[TestClass]
public sealed class ClipboardConnectionLifetimeTests
{
    [TestMethod]
    public void QueuedClipboardConnectHonorsClosedOwnerBeforeAddressLookup()
    {
        var owner = (SocketStuff)RuntimeHelpers.GetUninitializedObject(typeof(SocketStuff));
        using var lifetime = new CancellationTokenSource();
        typeof(SocketStuff).GetField("<ConnectionLifetime>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(owner, lifetime.Token);
        lifetime.Cancel();

        var error = Assert.ThrowsException<OperationCanceledException>(() => Clipboard.ConnectToRemoteClipboardSocket("127.0.0.1", owner));
        Assert.AreEqual(lifetime.Token, error.CancellationToken);
    }

    [TestMethod]
    public void OnlyLocalShutdownSuppressesInterruptedSocketErrors()
    {
        using var lifetime = new CancellationTokenSource();
        var interrupted = new IOException("Read interrupted", new SocketException((int)SocketError.OperationAborted));
        Assert.IsFalse(Clipboard.IsConnectionCancellation(interrupted, lifetime.Token));

        lifetime.Cancel();
        Assert.IsTrue(Clipboard.IsConnectionCancellation(interrupted, lifetime.Token));
        Assert.IsTrue(Clipboard.IsConnectionCancellation(new ObjectDisposedException(nameof(Socket)), lifetime.Token));
        Assert.IsFalse(Clipboard.IsConnectionCancellation(new SocketException((int)SocketError.ConnectionRefused), lifetime.Token));
        Assert.IsFalse(Clipboard.IsConnectionCancellation(new IOException("Destination write failed"), lifetime.Token));
    }
}
