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
            sender =>
            {
                using var source = new MemoryStream(payload);
                SocketStuff.WriteClipboardPayload(sender, source);
                sender.CompleteWriting();
            },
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
            sender =>
            {
                using var source = new MemoryStream(new byte[length]);
                SocketStuff.WriteClipboardPayload(sender, source);

                // Close TCP after the final data record, without completing the transfer.
            },
            receiver =>
            {
                using var destination = new MemoryStream();
                Assert.ThrowsException<EndOfStreamException>(() =>
                    Clipboard.ReceivePayload(receiver, destination, length, () => { }));
                Assert.AreEqual((long)length, destination.Length);
            });
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StagedFileReplacesExistingDestinationOnlyAfterAuthenticatedEnd(bool complete)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "received.bin");
        byte[] original = "existing"u8.ToArray();
        byte[] payload = RandomNumberGenerator.GetBytes(Common.NETWORK_STREAM_BUF_SIZE);
        _ = Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(path, original);
            await TransferAsync(
                false,
                sender =>
                {
                    using var source = new MemoryStream(payload);
                    SocketStuff.WriteClipboardPayload(sender, source);
                    if (complete)
                    {
                        sender.CompleteWriting();
                    }
                },
                receiver =>
                {
                    using var destination = new ReceivedDestinationFile(path, File.Delete, (from, to) => File.Move(from, to, overwrite: true));
                    bool Receive() => Clipboard.ReceivePayload(receiver, destination.Stream, payload.Length, () => { });

                    if (complete)
                    {
                        Assert.IsTrue(Receive());
                        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                        destination.Complete();
                    }
                    else
                    {
                        Assert.ThrowsException<EndOfStreamException>(() => Receive());
                        Assert.AreEqual(payload.LongLength, destination.Stream.Length);
                    }
                });

            CollectionAssert.AreEqual(complete ? payload : original, File.ReadAllBytes(path));
            Assert.AreEqual(1, Directory.GetFiles(directory).Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [DataTestMethod]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(32)]
    public async Task AuthenticatedEndDoesNotExcuseShortBodyOrLegacyPadding(int wireLength)
    {
        await TransferAsync(
            false,
            sender =>
            {
                using var source = new MemoryStream(new byte[wireLength]);
                SocketStuff.WriteClipboardPayload(sender, source);
                sender.CompleteWriting();
            },
            receiver =>
            {
                using var destination = new MemoryStream();
                Assert.IsFalse(Clipboard.ReceivePayload(receiver, destination, 3, () => { }));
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
