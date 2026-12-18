// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
public sealed class AuthenticatedStreamTests
{
    private const string PairingKey = "SYNTHETIC-STREAM-TEST";

    [TestMethod]
    [DataRow(false, PairingKey)]
    [DataRow(true, PairingKey)]
    [DataRow(false, "短鍵")]
    public async Task PartialReadsPreserveBothDirectionsAndAuthenticatedEndOfStream(bool isClipboard, string pairingKey)
    {
        await WithSession(
            (client, server, _, _) =>
            {
                client.Write("abc"u8);
                client.Write("defgh"u8);
                client.CompleteWriting();
                AssertPayload(server, "abcdefgh"u8);

                server.Write("reply"u8);
                server.CompleteWriting();
                AssertPayload(client, "reply"u8);
            },
            isClipboard,
            pairingKey);
    }

    [TestMethod]
    public async Task ReconnectingWithTheSameKeyRenewsBothHandshakes()
    {
        byte[] firstClient = [];
        byte[] firstServer = [];
        await WithSession((_, _, client, server) =>
        {
            firstClient = client.InitialWrite;
            firstServer = server.InitialWrite;
        });

        await WithSession((client, server, clientTransport, serverTransport) =>
        {
            CollectionAssert.AreNotEqual(firstClient, clientTransport.InitialWrite);
            CollectionAssert.AreNotEqual(firstServer, serverTransport.InitialWrite);
            client.Write("new"u8);
            client.CompleteWriting();
            AssertPayload(server, "new"u8);
        });
    }

    [TestMethod]
    public async Task DifferentPairingKeysFailOnBothSides()
    {
        await AssertRejected<IOException>("OTHER-SYNTHETIC-KEY", serverClipboard: false);
    }

    [TestMethod]
    public async Task DifferentChannelPurposesCannotEstablishASession()
    {
        await AssertRejected<InvalidDataException>(PairingKey, serverClipboard: true);
    }

    [TestMethod]
    public async Task MatchingRolesCannotEstablishASession()
    {
        await AssertRejected<InvalidDataException>(PairingKey, serverClipboard: false, sameRole: true);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void UnsupportedProtocolStopsAfterTheInitialWrite(bool legacyFormat)
    {
        byte[] hello = InitialHello(isClient: true, isClipboard: false);
        byte[] clipboardHello = InitialHello(isClient: true, isClipboard: true);

        // The version ends the common prefix immediately before the channel purpose.
        int prefixLength = hello.AsSpan().CommonPrefixLength(clipboardHello);
        hello[legacyFormat ? 0 : prefixLength - 1] ^= 1;
        using var incoming = new BlockingCollection<byte>(new ConcurrentQueue<byte>(hello));
        using var outgoing = new BlockingCollection<byte>();
        using var transport = new Loopback(incoming, outgoing);
        incoming.CompleteAdding();
        Assert.ThrowsExactly<UnsupportedProtocolVersionException>(() => AuthenticatedStream.Open(transport, false, false, PairingKey));
        Assert.IsTrue(outgoing.IsAddingCompleted);
        CollectionAssert.AreEqual(transport.InitialWrite, outgoing.ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void IncompleteSetupClosesTheTransport(bool isClient)
    {
        _ = InitialHello(isClient, isClipboard: false);
    }

    [TestMethod]
    public async Task DisposalWithoutCompletionIsNotAuthenticatedEndOfStream()
    {
        await WithSession((client, server, _, _) =>
        {
            client.Dispose();
            Assert.Throws<IOException>(() => server.ReadByte());
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AlteredRecordFailsBeforeReturningAnyData(bool reverse)
    {
        await WithDirection(reverse, (sender, receiver, transport) =>
        {
            byte[] record = transport.StageRecord(sender);
            record[^1] ^= 1;
            transport.Write(record);
            Assert.Throws<IOException>(() => receiver.ReadByte());
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RepeatedRecordIsNotDeliveredTwice(bool reverse)
    {
        await WithDirection(reverse, (sender, receiver, transport) =>
        {
            byte[] record = transport.StageRecord(sender);
            transport.Write(record);
            transport.Write(record);
            Assert.AreEqual(42, receiver.ReadByte());
            Assert.Throws<IOException>(() => receiver.ReadByte());
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PreviousSessionRecordFailsAtTheSamePositionAfterReconnect(bool reverse)
    {
        byte[] previous = [];
        await WithDirection(reverse, (sender, _, transport) => previous = transport.StageRecord(sender));
        await WithDirection(reverse, (sender, receiver, transport) =>
        {
            CollectionAssert.AreNotEqual(previous, transport.StageRecord(sender));
            transport.Write(previous);
            Assert.Throws<IOException>(() => receiver.ReadByte());
        });
    }

    private static byte[] InitialHello(bool isClient, bool isClipboard)
    {
        using var incoming = new BlockingCollection<byte>();
        using var outgoing = new BlockingCollection<byte>();
        using var transport = new Loopback(incoming, outgoing);
        incoming.Add(42);
        incoming.CompleteAdding();
        Assert.ThrowsExactly<EndOfStreamException>(() => AuthenticatedStream.Open(transport, isClient, isClipboard, PairingKey));
        Assert.IsTrue(outgoing.IsAddingCompleted);
        return transport.InitialWrite;
    }

    private static void AssertPayload(Stream stream, ReadOnlySpan<byte> expected)
    {
        var actual = new byte[expected.Length];
        int offset = 0;
        while (offset < actual.Length)
        {
            int count = stream.Read(actual, offset, Math.Min(2, actual.Length - offset));
            Assert.IsTrue(count > 0);
            offset += count;
        }

        CollectionAssert.AreEqual(expected.ToArray(), actual);
        Assert.AreEqual(0, stream.Read(actual, 0, actual.Length));
    }

    private static Task WithDirection(bool reverse, Action<AuthenticatedStream, AuthenticatedStream, Loopback> check)
    {
        return WithSession((client, server, requests, replies) =>
        {
            if (reverse)
            {
                check(server, client, replies);
            }
            else
            {
                check(client, server, requests);
            }
        });
    }

    private static async Task WithSession(Action<AuthenticatedStream, AuthenticatedStream, Loopback, Loopback> check, bool isClipboard = false, string pairingKey = PairingKey)
    {
        using var requests = new BlockingCollection<byte>();
        using var replies = new BlockingCollection<byte>();
        using var clientTransport = new Loopback(replies, requests);
        using var serverTransport = new Loopback(requests, replies);
        var sessions = await Task.WhenAll(
            Task.Run(() => AuthenticatedStream.Open(clientTransport, true, isClipboard, pairingKey)),
            Task.Run(() => AuthenticatedStream.Open(serverTransport, false, isClipboard, pairingKey)));
        using var client = sessions[0];
        using var server = sessions[1];
        check(client, server, clientTransport, serverTransport);
    }

    private static async Task AssertRejected<TException>(string serverKey, bool serverClipboard, bool sameRole = false)
        where TException : Exception
    {
        using var requests = new BlockingCollection<byte>();
        using var replies = new BlockingCollection<byte>();
        using var client = new Loopback(replies, requests);
        using var server = new Loopback(requests, replies);
        await Task.WhenAll(
            Task.Run(() => Assert.ThrowsExactly<TException>(() => AuthenticatedStream.Open(client, true, false, PairingKey))),
            Task.Run(() => Assert.ThrowsExactly<TException>(() => AuthenticatedStream.Open(server, sameRole, serverClipboard, serverKey))));
        Assert.IsFalse(client.CanWrite);
        Assert.IsFalse(server.CanWrite);
    }

    private sealed class Loopback(BlockingCollection<byte> incoming, BlockingCollection<byte> outgoing) : Stream
    {
        private List<byte>? staged;

        public byte[] InitialWrite { get; private set; } = [];

        public override bool CanRead => !outgoing.IsAddingCompleted;

        public override bool CanWrite => !outgoing.IsAddingCompleted;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public byte[] StageRecord(AuthenticatedStream sender)
        {
            // Group all transport writes for one synthetic message without parsing its framing.
            staged = [];
            sender.WriteByte(42);
            sender.Flush();
            byte[] record = staged.ToArray();
            staged = null;
            Assert.IsTrue(record.Length > 0);
            return record;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0)
            {
                return 0;
            }

            if (incoming.TryTake(out buffer[offset], TimeSpan.FromSeconds(10)))
            {
                return 1;
            }

            return incoming.IsCompleted ? 0 : throw new TimeoutException("Synthetic peer did not respond.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            var bytes = buffer.AsSpan(offset, count);
            if (InitialWrite.Length == 0)
            {
                InitialWrite = bytes.ToArray();
            }

            if (staged != null)
            {
                staged.AddRange(bytes);
                return;
            }

            foreach (byte value in bytes)
            {
                outgoing.Add(value);
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                outgoing.CompleteAdding();
            }

            base.Dispose(disposing);
        }
    }
}
