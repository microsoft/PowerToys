// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests.Core;

[TestClass]
public sealed class ClipboardBulkTransferTests
{
    [DataTestMethod]
    [DataRow(false, Common.NETWORK_STREAM_BUF_SIZE + 17)]
    [DataRow(true, 0)]
    [DataRow(true, 35)]
    [DataRow(false, 32)]
    public async Task PullAndReversePushAcceptOnlyPayloadBytes(bool push, int length)
    {
        byte[] payload = RandomNumberGenerator.GetBytes(length);
        await TransferAsync(
            push,
            sender => SocketStuff.SendClipboardMemoryPayload(sender, payload),
            receiver =>
            {
                using var destination = new MemoryStream();
                Assert.IsTrue(Clipboard.ReceivePayload(receiver, destination, length, () => { }));
                CollectionAssert.AreEqual(payload, destination.ToArray());
            });
    }

    [DataTestMethod]
    [DataRow(false, Common.NETWORK_STREAM_BUF_SIZE)]
    [DataRow(true, Common.NETWORK_STREAM_BUF_SIZE - Package.PACKAGE_SIZE)]
    [DataRow(true, Common.NETWORK_STREAM_BUF_SIZE)]
    [DataRow(false, 0)]
    public async Task CompleteBytesWithoutAuthenticatedEndAreRejected(bool push, int length)
    {
        await TransferAsync(
            push,
            sender => sender.Write(new byte[length]),
            receiver =>
            {
                using var destination = new MemoryStream();
                Assert.ThrowsException<EndOfStreamException>(() =>
                    Clipboard.ReceivePayload(receiver, destination, length, () => { }));
                Assert.AreEqual((long)length, destination.Length);
            });
    }

    [DataTestMethod]
    [DataRow(false, 0, true, false)]
    [DataRow(true, Common.NETWORK_STREAM_BUF_SIZE, true, false)]
    [DataRow(false, Common.NETWORK_STREAM_BUF_SIZE, false, false)]
    [DataRow(true, 0, false, false)]
    [DataRow(true, Common.NETWORK_STREAM_BUF_SIZE, true, true)]
    public async Task StagedFileRequiresAuthenticatedEndAndActiveLifetime(bool push, int length, bool complete, bool cancelAfterBody)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "received.bin");
        byte[] original = "existing"u8.ToArray();
        byte[] payload = RandomNumberGenerator.GetBytes(length);
        _ = Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(path, original);
            await TransferAsync(
                push,
                sender =>
                {
                    if (complete)
                    {
                        using var source = new MemoryStream(payload);
                        SocketStuff.SendClipboardFilePayload(sender, source, fileName: null);
                    }
                    else if (length == 0)
                    {
                        // A diagnostic header has neither a leased source nor a usable path.
                        SocketStuff.SendClipboardFilePayload(sender, leasedFileStream: null, fileName: null);
                    }
                    else
                    {
                        sender.Write(payload);
                    }
                },
                receiver =>
                {
                    using var destination = new ReceivedDestinationFile(path, File.Delete, (from, to) => File.Move(from, to, overwrite: true));
                    using var lifetime = new CancellationTokenSource();

                    void ReportProgress()
                    {
                        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                        if (cancelAfterBody && destination.Stream.Length == payload.Length)
                        {
                            lifetime.Cancel();
                        }
                    }

                    bool Receive() => Clipboard.ReceivePayload(
                        receiver,
                        null,
                        payload.Length,
                        ReportProgress,
                        destination,
                        lifetime.Token);

                    if (cancelAfterBody)
                    {
                        Assert.ThrowsException<OperationCanceledException>(() => Receive());
                        Assert.AreEqual(payload.LongLength, destination.Stream.Length);
                    }
                    else if (complete)
                    {
                        Assert.IsTrue(Receive());
                    }
                    else
                    {
                        Assert.ThrowsException<EndOfStreamException>(() => Receive());
                        Assert.AreEqual(payload.LongLength, destination.Stream.Length);
                    }
                });

            CollectionAssert.AreEqual(complete && !cancelAfterBody ? payload : original, File.ReadAllBytes(path));
            Assert.AreEqual(1, Directory.GetFiles(directory).Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [DataTestMethod]
    [DataRow(3, 2)]
    [DataRow(3, 4)]
    [DataRow(3, 32)]
    [DataRow(4, 8)]
    [DataRow(0, 1)]
    [DataRow(Common.NETWORK_STREAM_BUF_SIZE, Common.NETWORK_STREAM_BUF_SIZE + 1)]
    public async Task AuthenticatedEndDoesNotExcuseShortBodyOrLegacyPadding(int expectedLength, int wireLength)
    {
        await TransferAsync(
            false,
            sender => SocketStuff.SendClipboardMemoryPayload(sender, new byte[wireLength]),
            receiver =>
            {
                using var destination = new MemoryStream();
                Assert.IsFalse(Clipboard.ReceivePayload(receiver, destination, expectedLength, () => { }));
                Assert.AreEqual(wireLength < expectedLength ? 0L : expectedLength, destination.Length);
            });
    }

    private static async Task TransferAsync(bool push, Action<AuthenticatedStream> send, Action<AuthenticatedStream> receive)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var server = await listener.AcceptTcpClientAsync();
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        void Run(TcpClient peer, bool isClient, Action<AuthenticatedStream> transfer)
        {
            peer.ReceiveTimeout = peer.SendTimeout = 10000;
            using var stream = AuthenticatedStream.Open(peer.GetStream(), isClient, isClipboard: true, key);
            Clipboard.FinishClipboardRequest(stream, isClient, push);
            transfer(stream);
        }

        await Task.WhenAll(
            Task.Run(() => Run(client, true, push ? send : receive)),
            Task.Run(() => Run(server, false, push ? receive : send)));
    }
}
