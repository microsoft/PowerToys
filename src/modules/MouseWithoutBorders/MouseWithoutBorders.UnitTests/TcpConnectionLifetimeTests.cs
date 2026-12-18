// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;
using MouseWithoutBorders.Exceptions;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class TcpConnectionLifetimeTests
{
    private const string PairingKey = "SYNTHETIC-LIFETIME-PAIRING-KEY";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);
    private string? previousKey;
    private uint previousMagic;
    private int previousReopen;
    private bool previousReadError;
    private bool previousInvalidKey;
    private bool previousClientInvalidKey;

    [TestInitialize]
    public void InitializeSyntheticFraming()
    {
        previousKey = Encryption.MyKey;
        previousMagic = Encryption.MagicNumber;
        previousReopen = InitAndCleanup.PleaseReopenSocket;
        previousReadError = InitAndCleanup.ReopenSocketDueToReadError;
        previousInvalidKey = SocketStuff.InvalidKeyFound;
        previousClientInvalidKey = SocketStuff.InvalidKeyFoundOnClientSocket;
        Encryption.MyKey = PairingKey;
        Encryption.MagicNumber = 0x12340000;
        InitAndCleanup.PleaseReopenSocket = 0;
        InitAndCleanup.ReopenSocketDueToReadError = false;
        SocketStuff.InvalidKeyFound = false;
        SocketStuff.InvalidKeyFoundOnClientSocket = false;
    }

    [TestCleanup]
    public void RestoreState()
    {
        Encryption.MyKey = previousKey;
        Encryption.MagicNumber = previousMagic;
        InitAndCleanup.PleaseReopenSocket = previousReopen;
        InitAndCleanup.ReopenSocketDueToReadError = previousReadError;
        SocketStuff.InvalidKeyFound = previousInvalidKey;
        SocketStuff.InvalidKeyFoundOnClientSocket = previousClientInvalidKey;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RealMutualSetupIdentifiesPeersBeforeOrdinaryDuplexData(bool extended)
    {
        using var pair = await MessagePair.Create();
        await pair.Open();
        Assert.AreEqual("SYNTHETIC-B", pair.PeerAtClient!.MachineName);
        Assert.AreEqual((ID)202, pair.PeerAtClient.Src);
        Assert.AreEqual("SYNTHETIC-A", pair.PeerAtServer!.MachineName);
        Assert.AreEqual((ID)101, pair.PeerAtServer.Src);
        DATA sent = Message(extended, 11);
        SocketStuff.WriteMessageFrame(pair.Client.MessageStream, sent.Bytes);
        DATA received = SocketStuff.TcpReceiveData(pair.Server, out int count);
        Assert.AreEqual(Package.PACKAGE_SIZE, count);
        Assert.AreEqual(sent.Type, received.Type);
        Assert.AreEqual(11, received.Id);
        SocketStuff.WriteMessageFrame(pair.Server.MessageStream, Message(extended, 12).Bytes);
        Assert.AreEqual(12, SocketStuff.TcpReceiveData(pair.Client, out _).Id);
    }

    [TestMethod]
    public async Task StreamIsUnavailableBeforeAuthenticationAndCannotBeReopened()
    {
        using var pair = await MessagePair.Create();
        Assert.ThrowsException<IOException>(() => _ = pair.Client.MessageStream);
        Assert.AreEqual(0, pair.ServerSocket.Available);
        await pair.Open();
        Assert.ThrowsException<InvalidOperationException>(() => pair.Client.OpenMessageConnection());
        SocketStuff.WriteMessageFrame(pair.Client.MessageStream, Message(false, 20).Bytes);
        Assert.AreEqual(20, SocketStuff.TcpReceiveData(pair.Server, out _).Id);
    }

    [TestMethod]
    public async Task RetiringAnAuthenticatedConnectionPreservesParallelTrafficAndReconnect()
    {
        using var first = await MessagePair.Create();
        using var survivor = await MessagePair.Create();
        await Task.WhenAll(first.Open(), survivor.Open()).WaitAsync(Deadline);
        AuthenticatedStream oldStream = first.Client.MessageStream;
        first.Client.Retire();
        first.Client.Dispose();
        first.Client.Status = SocketStatus.Connected;
        Assert.AreNotEqual(SocketStatus.Connected, first.Client.Status);
        Assert.IsTrue(first.ClientSocket.SafeHandle.IsClosed);
        Assert.ThrowsException<ObjectDisposedException>(() => _ = first.Client.MessageStream);
        Assert.IsFalse(oldStream.CanWrite);
        SocketStuff.WriteMessageFrame(survivor.Client.MessageStream, Message(false, 30).Bytes);
        Assert.AreEqual(30, SocketStuff.TcpReceiveData(survivor.Server, out _).Id);
        using var replacement = await MessagePair.Create();
        await replacement.Open();
        Assert.AreNotSame(oldStream, replacement.Client.MessageStream);
        SocketStuff.WriteMessageFrame(replacement.Client.MessageStream, Message(false, 31).Bytes);
        Assert.AreEqual(31, SocketStuff.TcpReceiveData(replacement.Server, out _).Id);
        SocketStuff.WriteMessageFrame(survivor.Server.MessageStream, Message(false, 32).Bytes);
        Assert.AreEqual(32, SocketStuff.TcpReceiveData(survivor.Client, out _).Id);
        Assert.AreEqual(PairingKey, Encryption.MyKey);
    }

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(16, false)]
    [DataRow(48, false)]
    [DataRow(0, true)]
    [DataRow(48, true)]
    public async Task AuthenticatedEndRejectsPartialFramesAndUsesExistingReconnectGate(int partialLength, bool allowReconnect)
    {
        using var pair = await MessagePair.Create();
        await pair.Open();
        byte[] frame = Message(true, 40).Bytes;
        SocketStuff.WriteMessageFrame(pair.Client.MessageStream, frame);
        Assert.AreEqual(40, SocketStuff.TcpReceiveData(pair.Server, out _).Id);
        pair.Client.MessageStream.Write(frame, 0, partialLength);
        pair.Client.MessageStream.CompleteWriting();
        InitAndCleanup.ReopenSocketDueToReadError = allowReconnect;
        Assert.ThrowsException<ExpectedSocketException>(() => SocketStuff.TcpReceiveData(pair.Server, out _));
        Assert.IsTrue(pair.Server.IsRetired);
        Assert.AreEqual(allowReconnect ? InitAndCleanup.REOPEN_WHEN_WSAECONNRESET : 0, InitAndCleanup.PleaseReopenSocket);
        Assert.IsFalse(InitAndCleanup.ReopenSocketDueToReadError);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AbruptEofInNestedReaderUsesSameRetirementGate(bool allowReconnect)
    {
        using var pair = await MessagePair.Create();
        await pair.Open();
        InitAndCleanup.ReopenSocketDueToReadError = allowReconnect;
        pair.ClientSocket.Shutdown(SocketShutdown.Send);
        Assert.ThrowsException<ExpectedSocketException>(() => SocketStuff.TcpReceiveData(pair.Server, out _));
        Assert.IsTrue(pair.Server.IsRetired);
        Assert.AreEqual(allowReconnect ? InitAndCleanup.REOPEN_WHEN_WSAECONNRESET : 0, InitAndCleanup.PleaseReopenSocket);
        Assert.IsFalse(InitAndCleanup.ReopenSocketDueToReadError);
    }

    [TestMethod]
    public async Task PausedAuthenticatedMessageReadContinuesWithoutReconnect()
    {
        using var pair = await MessagePair.Create();
        await pair.Open();
        AuthenticatedStream sameStream = pair.Server.MessageStream;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DATA> read = Task.Run(() =>
        {
            started.SetResult();
            return SocketStuff.TcpReceiveData(pair.Server, out _);
        });
        await started.Task;
        Assert.IsFalse(read.IsCompleted);
        Assert.IsFalse(pair.Server.IsRetired);
        SocketStuff.WriteMessageFrame(pair.Client.MessageStream, Message(false, 51).Bytes);
        Assert.AreEqual(51, (await read.WaitAsync(Deadline)).Id);
        Assert.AreSame(sameStream, pair.Server.MessageStream);
    }

    [TestMethod]
    public async Task ProductFrameCanSpanMultipleAuthenticatedRecords()
    {
        using var pair = await MessagePair.Create();
        await pair.Open();
        byte[] frame = Message(true, 61).Bytes;
        SocketStuff.WriteMessageFrame(pair.Client.MessageStream, frame);
        Assert.AreEqual(61, SocketStuff.TcpReceiveData(pair.Server, out _).Id);
        Task<DATA> read = Task.Run(() => SocketStuff.TcpReceiveData(pair.Server, out _));
        foreach (byte[] chunk in frame.Chunk(3))
        {
            pair.Client.MessageStream.Write(chunk);
        }

        Assert.AreEqual(61, (await read.WaitAsync(Deadline)).Id);
        Assert.IsFalse(pair.Server.IsRetired);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WrongKeyCannotPublishAProductMessageConnection(bool productIsClient)
    {
        using var pair = await MessagePair.Create();
        TcpSk product = productIsClient ? pair.Client : pair.Server;
        Socket peerSocket = productIsClient ? pair.ServerSocket : pair.ClientSocket;
        Task<DATA> setup = Task.Run(() => SocketStuff.OpenMessageConnection(product, "SYNTHETIC-PRODUCT", (ID)101));
        Task<AuthenticatedStream> peer = Task.Run(() => AuthenticatedStream.Open(
            new NetworkStream(peerSocket, ownsSocket: true), !productIsClient, false, "DIFFERENT-SYNTHETIC-KEY"));
        await ObserveFailure(setup, peer);
        Assert.IsFalse(setup.IsCompletedSuccessfully);
        Assert.IsFalse(peer.IsCompletedSuccessfully);
        Assert.IsTrue(product.IsRetired);
        Assert.ThrowsException<ObjectDisposedException>(() => _ = product.MessageStream);
        Assert.AreEqual(0U, product.MachineId);
        Assert.AreNotEqual(SocketStatus.Connected, product.Status);
        Assert.IsFalse(SocketStuff.InvalidKeyFound, "Pure setup must not publish global/UI peer state.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AuthenticatedPeerMustProvideValidIdentificationBeforeControl(bool malformedIdentity)
    {
        using var pair = await MessagePair.Create();
        Task<DATA> setup = Task.Run(() => SocketStuff.OpenMessageConnection(pair.Server, "SYNTHETIC-B", (ID)202));
        using var peer = await Task.Run(() => AuthenticatedStream.Open(
            new NetworkStream(pair.ClientSocket, ownsSocket: true), true, false, PairingKey)).WaitAsync(Deadline);
        DATA firstMessage = malformedIdentity
            ? new DATA { Type = PackageType.Handshake, Src = ID.NONE, MachineName = "SYNTHETIC-A" }
            : Message(false, 71);
        SocketStuff.WriteMessageFrame(peer, firstMessage.Bytes);
        DATA localHello = SocketStuff.ReadMessageFrame(peer, out _);
        Assert.AreEqual(PackageType.Handshake, localHello.Type);
        await Assert.ThrowsExceptionAsync<InvalidDataException>(async () => await setup.WaitAsync(Deadline));
        Assert.IsTrue(pair.Server.IsRetired);
        Assert.AreEqual(0U, pair.Server.MachineId);
        Assert.AreNotEqual(SocketStatus.Connected, pair.Server.Status);
    }

    [TestMethod]
    public async Task TruncatedUnauthenticatedSetupCannotExposeADataStream()
    {
        using var pair = await MessagePair.Create();
        Task<DATA> setup = Task.Run(() => SocketStuff.OpenMessageConnection(pair.Server, "SYNTHETIC-B", (ID)202));
        pair.ClientSocket.Shutdown(SocketShutdown.Send);
        await Assert.ThrowsExceptionAsync<EndOfStreamException>(async () => await setup.WaitAsync(Deadline));
        Assert.IsTrue(pair.Server.IsRetired);
        Assert.ThrowsException<ObjectDisposedException>(() => _ = pair.Server.MessageStream);
        Assert.IsFalse(SocketStuff.InvalidKeyFound);
    }

    [TestMethod]
    public async Task FailedOutgoingKeyStatusSurvivesRetirementSweep()
    {
        using var pair = await MessagePair.Create();
        pair.Client.Retire();
        var owner = (SocketStuff)RuntimeHelpers.GetUninitializedObject(typeof(SocketStuff));
        owner.TcpSocketsLock = new();
        typeof(SocketStuff).GetProperty(nameof(SocketStuff.TcpSockets), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(owner, new List<TcpSk> { pair.Client });
        typeof(SocketStuff).GetMethod("UpdateTcpSockets", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(owner, new object[] { pair.Client, SocketStatus.InvalidKey });
        Assert.AreEqual(SocketStatus.InvalidKey, pair.Client.Status);
        CollectionAssert.Contains(owner.TcpSockets, pair.Client);
        Assert.IsTrue(SocketStuff.InvalidKeyFoundOnClientSocket);

        var previousOwner = Common.Sk;
        try
        {
            Common.Sk = owner;
            Common.CloseAnUnusedSocket();
            CollectionAssert.Contains(owner.TcpSockets, pair.Client);
            pair.Client.BirthTime = Common.GetTick() - SocketStuff.CONNECT_TIMEOUT - 1;
            Common.CloseAnUnusedSocket();
            CollectionAssert.DoesNotContain(owner.TcpSockets, pair.Client);
        }
        finally
        {
            Common.Sk = previousOwner;
        }
    }

    private static DATA Message(bool extended, int id) => new()
    {
        Type = extended ? PackageType.ClipboardText : PackageType.Hi,
        Src = (ID)101,
        Des = (ID)202,
        Id = id,
        MachineName = "SYNTHETIC",
    };

    private static async Task ObserveFailure(params Task[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks).WaitAsync(Deadline);
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch
        {
            Assert.IsTrue(tasks.All(task => task.IsCompleted));
        }
    }

    private sealed class MessagePair : IDisposable
    {
        private readonly TcpClient client;
        private readonly TcpClient server;

        private MessagePair(TcpClient client, TcpClient server)
        {
            this.client = client;
            this.server = server;
            Client = new TcpSk(true, client.Client, SocketStatus.Connecting, "SYNTHETIC-B");
            Server = new TcpSk(false, server.Client, SocketStatus.Connecting, "SYNTHETIC-A");
        }

        internal TcpSk Client { get; }

        internal TcpSk Server { get; }

        internal Socket ClientSocket => client.Client;

        internal Socket ServerSocket => server.Client;

        internal DATA? PeerAtClient { get; private set; }

        internal DATA? PeerAtServer { get; private set; }

        internal static async Task<MessagePair> Create()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(1);
            var client = new TcpClient(AddressFamily.InterNetwork);
            Task<TcpClient> accept = listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            return new(client, await accept);
        }

        internal async Task Open()
        {
            Task<DATA> clientSetup = Task.Run(() => SocketStuff.OpenMessageConnection(Client, "SYNTHETIC-A", (ID)101));
            Task<DATA> serverSetup = Task.Run(() => SocketStuff.OpenMessageConnection(Server, "SYNTHETIC-B", (ID)202));
            await Task.WhenAll(clientSetup, serverSetup).WaitAsync(Deadline);
            PeerAtClient = clientSetup.Result;
            PeerAtServer = serverSetup.Result;
        }

        public void Dispose()
        {
            Client.Dispose();
            Server.Dispose();
            client.Dispose();
            server.Dispose();
        }
    }
}
