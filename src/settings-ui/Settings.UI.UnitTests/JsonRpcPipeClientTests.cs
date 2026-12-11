// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class JsonRpcPipeClientTests
    {
        private static readonly string[] MultiByteEchoArguments =
        {
            "host-" + char.ConvertFromUtf32(0x00E9) + "-" + char.ConvertFromUtf32(0x03B1) + "-" + char.ConvertFromUtf32(0x4E2D),
            "key-" + char.ConvertFromUtf32(0x00FC) + "-" + char.ConvertFromUtf32(0x65E5) + "-" + char.ConvertFromUtf32(0x1F511),
        };

        [TestMethod]
        public async Task CaseInsensitiveContentLengthAndExtraHeadersAreAccepted()
        {
            const string body = """{"jsonrpc":"2.0","id":1,"result":"ok"}""";
            var bodyBytes = Encoding.UTF8.GetBytes(body);
            var header = string.Create(
                CultureInfo.InvariantCulture,
                $"X-Custom: ignored\r\ncontent-length:   {bodyBytes.Length}  \r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n");

            using var stream = new RecordingResponseStream(CombineBytes(Encoding.ASCII.GetBytes(header), bodyBytes));
            using var client = new JsonRpcPipeClient(stream);

            var result = await client.InvokeStringAsync("GetCurrentPairingKey");

            Assert.AreEqual("ok", result);
        }

        [TestMethod]
        public async Task MultiByteUtf8ContentLengthIsCalculatedAndParsedInBytes()
        {
            var expectedResult = "result-" + char.ConvertFromUtf32(0x00E9) + "-" + char.ConvertFromUtf32(0x03B1) + "-" + char.ConvertFromUtf32(0x4E2D) + "-" + char.ConvertFromUtf32(0x1F510);
            var responseBody = $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":\"{expectedResult}\"}}";
            var responseBodyBytes = Encoding.UTF8.GetBytes(responseBody);
            Assert.IsTrue(responseBodyBytes.Length > responseBody.Length);

            using var stream = new RecordingResponseStream(FrameMessage(responseBodyBytes));
            using var client = new JsonRpcPipeClient(stream);

            var result = await client.InvokeStringAsync("Echo", MultiByteEchoArguments);

            Assert.AreEqual(expectedResult, result);

            var (headerLength, requestBodyBytes) = ParseSingleFramedMessage(stream.GetWrittenBytes());
            Assert.AreEqual(requestBodyBytes.Length, headerLength);
            using var document = JsonDocument.Parse(requestBodyBytes.AsMemory());
            Assert.AreEqual("2.0", document.RootElement.GetProperty("jsonrpc").GetString());
            Assert.AreEqual(1, document.RootElement.GetProperty("id").GetInt32());
            Assert.AreEqual("Echo", document.RootElement.GetProperty("method").GetString());
            var parameters = document.RootElement.GetProperty("params");
            Assert.AreEqual(2, parameters.GetArrayLength());
            Assert.AreEqual(MultiByteEchoArguments[0], parameters[0].GetString());
            Assert.AreEqual(MultiByteEchoArguments[1], parameters[1].GetString());
        }

        [DataTestMethod]
        [DataRow(1)]
        [DataRow(3)]
        [DataRow(7)]
        [DataRow(80)]
        [DataRow(int.MaxValue)]
        public async Task PartialChunkedStreamReadsSucceedAcrossHeaderAndBodyBoundaries(int chunkSize)
        {
            var first = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"result":"first-value"}"""));
            var second = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":2,"result":"second-value"}"""));

            using var stream = new RecordingResponseStream(CombineBytes(first, second), chunkSize);
            using var client = new JsonRpcPipeClient(stream);

            Assert.AreEqual("first-value", await client.InvokeStringAsync("First"));
            Assert.AreEqual("second-value", await client.InvokeStringAsync("Second"));
        }

        [DataTestMethod]
        [DataRow("")]
        [DataRow("Content-Length: 10")]
        [DataRow("Content-Length: 10\r")]
        [DataRow("Content-Length: 10\r\n")]
        [DataRow("Content-Length: 50\r\n\r\n{\"jsonrpc\":\"2.0\"")]
        public async Task TruncatedBodyAndPrematureEofThrowIOException(string rawResponse)
        {
            using var stream = new RecordingResponseStream(Encoding.UTF8.GetBytes(rawResponse));
            using var client = new JsonRpcPipeClient(stream);

            await Assert.ThrowsExceptionAsync<IOException>(() => client.InvokeVoidAsync("Reconnect"));
        }

        [DataTestMethod]
        [DataRow("MalformedHeader\r\n\r\n{}")]
        [DataRow(": 2\r\n\r\n{}")]
        [DataRow("Content-Length: 2\n\n{}")]
        [DataRow("Content-Length: 2\rX\r\n\r\n{}")]
        [DataRow("Content-Type: application/json\r\n\r\n{}")]
        [DataRow("Content-Length: 2\r\ncontent-length: 2\r\n\r\n{}")]
        [DataRow("Content-Length: 0\r\n\r\n")]
        [DataRow("Content-Length: -5\r\n\r\n")]
        [DataRow("Content-Length: abc\r\n\r\n")]
        [DataRow("Content-Length: 1048577\r\n\r\n")]
        [DataRow("Content-Length: 99999999999999999999\r\n\r\n")]
        public async Task MalformedHeaderAndOversizeContentLengthThrowInvalidDataException(string rawResponse)
        {
            using var stream = new RecordingResponseStream(Encoding.UTF8.GetBytes(rawResponse));
            using var client = new JsonRpcPipeClient(stream);

            await Assert.ThrowsExceptionAsync<InvalidDataException>(() => client.InvokeVoidAsync("Reconnect"));
        }

        [TestMethod]
        public async Task ExcessiveHeaderCountAndHeaderLineLengthThrowInvalidDataException()
        {
            var manyHeaders = new StringBuilder();
            for (var i = 0; i < 33; i++)
            {
                manyHeaders.Append(CultureInfo.InvariantCulture, $"X-Header-{i}: value\r\n");
            }

            manyHeaders.Append("Content-Length: 2\r\n\r\n{}");

            using (var stream = new RecordingResponseStream(Encoding.ASCII.GetBytes(manyHeaders.ToString())))
            using (var client = new JsonRpcPipeClient(stream))
            {
                await Assert.ThrowsExceptionAsync<InvalidDataException>(() => client.InvokeVoidAsync("Reconnect"));
            }

            var oversizedHeader = $"X-Long: {new string('a', 5000)}\r\nContent-Length: 2\r\n\r\n{{}}";
            using (var stream = new RecordingResponseStream(Encoding.ASCII.GetBytes(oversizedHeader)))
            using (var client = new JsonRpcPipeClient(stream))
            {
                await Assert.ThrowsExceptionAsync<InvalidDataException>(() => client.InvokeVoidAsync("Reconnect"));
            }
        }

        [DataTestMethod]
        [DataRow("not-valid-json")]
        [DataRow("[]")]
        [DataRow("""{"id":1,"result":"ok"}""")]
        [DataRow("""{"jsonrpc":2,"id":1,"result":"ok"}""")]
        [DataRow("""{"jsonrpc":"1.0","id":1,"result":"ok"}""")]
        [DataRow("""{"jsonrpc":"2.0","result":"ok"}""")]
        [DataRow("""{"jsonrpc":"2.0","id":99,"result":"ok"}""")]
        [DataRow("""{"jsonrpc":"2.0","id":null,"result":"ok"}""")]
        [DataRow("""{"jsonrpc":"2.0","id":1}""")]
        [DataRow("""{"jsonrpc":"2.0","id":1,"result":123}""")]
        public async Task InvalidJsonAndMismatchedResponseEnvelopeThrowInvalidDataException(string responseBody)
        {
            using var stream = new RecordingResponseStream(FrameMessage(Encoding.UTF8.GetBytes(responseBody)));
            using var client = new JsonRpcPipeClient(stream);

            await Assert.ThrowsExceptionAsync<InvalidDataException>(() => client.InvokeStringAsync("GetCurrentPairingKey"));
        }

        [TestMethod]
        public async Task InvokeStringAsyncReturnsNullAndEmptyStringResults()
        {
            var responses = CombineBytes(
                FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"result":null}""")),
                FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":2,"result":""}""")));

            using var stream = new RecordingResponseStream(responses);
            using var client = new JsonRpcPipeClient(stream);

            Assert.IsNull(await client.InvokeStringAsync("GetCurrentPairingKey"));
            Assert.AreEqual(string.Empty, await client.InvokeStringAsync("GetCurrentPairingKey"));
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task FailedOrCanceledReadAfterPriorMessageDoesNotReplayStaleBuffer(bool cancelRead)
        {
            var first = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"result":"first"}"""));
            var third = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":3,"result":"third"}"""));
            using var cancellation = new CancellationTokenSource();

            async ValueTask<byte[]> FailSecondRead(CancellationToken cancellationToken)
            {
                if (cancelRead)
                {
                    await cancellation.CancelAsync().ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                throw new IOException("Transient read failure.");
            }

            using var stream = new ScriptedReadStream(
                _ => ValueTask.FromResult(first),
                FailSecondRead,
                _ => ValueTask.FromResult(third));
            using var client = new JsonRpcPipeClient(stream);

            Assert.AreEqual("first", await client.InvokeStringAsync("First"));

            if (cancelRead)
            {
                await Assert.ThrowsExceptionAsync<OperationCanceledException>(
                    () => client.InvokeStringAsync("Second", cancellationToken: cancellation.Token));
            }
            else
            {
                await Assert.ThrowsExceptionAsync<IOException>(() => client.InvokeStringAsync("Second"));
            }

            Assert.AreEqual("third", await client.InvokeStringAsync("Third"));
        }

        [TestMethod]
        public async Task ConcurrentOperationsOnSameClientThrowInvalidOperationException()
        {
            var first = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"result":"first"}"""));
            var second = FrameMessage(Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":2,"result":"second"}"""));
            var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async ValueTask<byte[]> BlockFirstRead(CancellationToken cancellationToken)
            {
                readStarted.TrySetResult();
                await releaseRead.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return first;
            }

            using var stream = new ScriptedReadStream(
                BlockFirstRead,
                _ => ValueTask.FromResult(second));
            using var client = new JsonRpcPipeClient(stream);

            try
            {
                var firstCall = client.InvokeStringAsync("First");
                await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.ThrowsException<InvalidOperationException>(() => client.Notify("Shutdown"));
                await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => client.NotifyAsync("Shutdown"));
                await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => client.InvokeVoidAsync("Reconnect"));

                releaseRead.SetResult();
                Assert.AreEqual("first", await firstCall.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.AreEqual("second", await client.InvokeStringAsync("Second"));
            }
            finally
            {
                releaseRead.TrySetResult();
            }
        }

        [TestMethod]
        public async Task JsonRpcErrorResponseThrowsJsonRpcRemoteExceptionWithDetails()
        {
            const string detailedError = """{"jsonrpc":"2.0","id":1,"error":{"code":-32000,"message":"Remote failure","data":{"type":"System.InvalidOperationException","message":"Remote failure"}}}""";
            using (var stream = new RecordingResponseStream(FrameMessage(Encoding.UTF8.GetBytes(detailedError))))
            using (var client = new JsonRpcPipeClient(stream))
            {
                var exception = await Assert.ThrowsExceptionAsync<JsonRpcRemoteException>(() => client.InvokeVoidAsync("Reconnect"));
                Assert.AreEqual(-32000, exception.ErrorCode);
                Assert.AreEqual("Remote failure", exception.Message);
                Assert.AreEqual("System.InvalidOperationException", exception.RemoteTypeName);
            }

            const string minimalError = """{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"message":"Method not found"}}""";
            using (var stream = new RecordingResponseStream(FrameMessage(Encoding.UTF8.GetBytes(minimalError))))
            using (var client = new JsonRpcPipeClient(stream))
            {
                var exception = await Assert.ThrowsExceptionAsync<JsonRpcRemoteException>(() => client.InvokeVoidAsync("Unknown"));
                Assert.AreEqual(-32601, exception.ErrorCode);
                Assert.AreEqual("Method not found", exception.Message);
                Assert.IsNull(exception.RemoteTypeName);
            }

            const string nullIdError = """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Invalid Request"}}""";
            using (var stream = new RecordingResponseStream(FrameMessage(Encoding.UTF8.GetBytes(nullIdError))))
            using (var client = new JsonRpcPipeClient(stream))
            {
                var exception = await Assert.ThrowsExceptionAsync<JsonRpcRemoteException>(() => client.InvokeVoidAsync("Reconnect"));
                Assert.AreEqual(-32600, exception.ErrorCode);
                Assert.AreEqual("Invalid Request", exception.Message);
                Assert.IsNull(exception.RemoteTypeName);
            }
        }

        [TestMethod]
        public async Task ShutdownNotificationOmitsIdAndFlushesStream()
        {
            using (var syncStream = new RecordingResponseStream(Array.Empty<byte>()))
            using (var client = new JsonRpcPipeClient(syncStream))
            {
                client.Notify("Shutdown");

                Assert.AreEqual(1, syncStream.FlushCount);
                AssertShutdownNotification(syncStream.GetWrittenBytes());
            }

            using (var asyncStream = new RecordingResponseStream(Array.Empty<byte>()))
            using (var client = new JsonRpcPipeClient(asyncStream))
            {
                await client.NotifyAsync("Shutdown");

                Assert.AreEqual(1, asyncStream.FlushCount);
                AssertShutdownNotification(asyncStream.GetWrittenBytes());
            }
        }

        [TestMethod]
        public async Task DisposedClientRejectsRequestsAndNotifications()
        {
            using var stream = new RecordingResponseStream(Array.Empty<byte>());
            using var client = new JsonRpcPipeClient(stream);
            client.Dispose();

            Assert.ThrowsException<ObjectDisposedException>(() => client.Notify("Shutdown"));
            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => client.NotifyAsync("Shutdown"));
            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => client.InvokeVoidAsync("Reconnect"));
        }

        [TestMethod]
        public void DisposeRespectsLeaveOpenOption()
        {
            using (var ownedStream = new RecordingResponseStream(Array.Empty<byte>()))
            {
                using (var client = new JsonRpcPipeClient(ownedStream, leaveOpen: false))
                {
                    client.Dispose();
                    client.Dispose();
                }

                Assert.AreEqual(1, ownedStream.DisposeCount);
            }

            using (var sharedStream = new RecordingResponseStream(Array.Empty<byte>()))
            {
                using (var client = new JsonRpcPipeClient(sharedStream, leaveOpen: true))
                {
                    client.Dispose();
                }

                Assert.AreEqual(0, sharedStream.DisposeCount);
            }
        }

        [TestMethod]
        public void ParseMachineSocketStatesHandlesNullEmptyAndPartialEntries()
        {
            Assert.IsNull(InvokeParseMachineSocketStates("null"));

            var empty = InvokeParseMachineSocketStates("[]");
            Assert.IsNotNull(empty);
            Assert.AreEqual(0, empty.Length);

            var states = InvokeParseMachineSocketStates("""[{"Name":null,"Status":9},{"Status":4},{"Name":"PC-DEFAULT"}]""");
            Assert.IsNotNull(states);
            Assert.AreEqual(3, states.Length);

            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic)!;
            var stateType = contract.GetNestedType("MachineSocketState")!;
            var nameField = stateType.GetField("Name")!;
            var statusField = stateType.GetField("Status")!;

            Assert.IsNull(nameField.GetValue(states.GetValue(0)));
            Assert.AreEqual(9, (int)statusField.GetValue(states.GetValue(0))!);

            Assert.IsNull(nameField.GetValue(states.GetValue(1)));
            Assert.AreEqual(4, (int)statusField.GetValue(states.GetValue(1))!);

            Assert.AreEqual("PC-DEFAULT", nameField.GetValue(states.GetValue(2)));
            Assert.AreEqual(0, (int)statusField.GetValue(states.GetValue(2))!);
        }

        [DataTestMethod]
        [DataRow("{}")]
        [DataRow("123")]
        [DataRow("""["not-an-object"]""")]
        [DataRow("""[null]""")]
        [DataRow("""[{"Name":123,"Status":9}]""")]
        [DataRow("""[{"Name":"PC","Status":"Connected"}]""")]
        [DataRow("""[{"Name":"PC","Status":null}]""")]
        [DataRow("""[{"Name":"PC","Status":1.5}]""")]
        [DataRow("""[{"Name":"PC","Status":99999999999999999999}]""")]
        public void ParseMachineSocketStatesRejectsMalformedPayloads(string json)
        {
            var exception = Assert.ThrowsException<TargetInvocationException>(() => InvokeParseMachineSocketStates(json));
            Assert.IsInstanceOfType<InvalidDataException>(exception.InnerException);
        }

        [TestMethod]
        public async Task AsyncSemaphoreEnforcesMutualExclusionAndIdempotentDispose()
        {
            using var semaphore = new AsyncSemaphore(1);

            var first = await semaphore.EnterAsync();
            IDisposable? second = null;
            try
            {
                var secondTask = semaphore.EnterAsync();
                Assert.IsFalse(secondTask.IsCompleted);

                using (var cancellation = new CancellationTokenSource())
                {
                    var canceledTask = semaphore.EnterAsync(cancellation.Token);
                    await cancellation.CancelAsync();
                    await Assert.ThrowsAsync<OperationCanceledException>(() => canceledTask);
                }

                // Double-dispose must be idempotent and must not over-release the semaphore.
                first.Dispose();
                first.Dispose();

                second = await secondTask.WaitAsync(TimeSpan.FromSeconds(5));
                var thirdTask = semaphore.EnterAsync();
                Assert.IsFalse(thirdTask.IsCompleted);

                second.Dispose();
                using var third = await thirdTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                first.Dispose();
                second?.Dispose();
            }
        }

        [TestMethod]
        public async Task AsyncSemaphoreDisposeBeforeReleaserDoesNotThrowOnRelease()
        {
            using var semaphore = new AsyncSemaphore(1);
            using var lease = await semaphore.EnterAsync();

            semaphore.Dispose();
            semaphore.Dispose();

            // Disposing an outstanding lease after the semaphore is disposed must be a safe no-op.
            lease.Dispose();
            lease.Dispose();

            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => semaphore.EnterAsync());
        }

        private static Array? InvokeParseMachineSocketStates(string json)
        {
            var helperType = typeof(MouseWithoutBordersViewModel).GetNestedType("SyncHelper", BindingFlags.NonPublic)!;
            var parseMethod = helperType.GetMethod("ParseMachineSocketStates", BindingFlags.NonPublic | BindingFlags.Static)!;
            using var document = JsonDocument.Parse(json);
            return (Array?)parseMethod.Invoke(null, new object[] { document.RootElement });
        }

        private static void AssertShutdownNotification(byte[] framedBytes)
        {
            var (headerLength, bodyBytes) = ParseSingleFramedMessage(framedBytes);
            Assert.AreEqual(bodyBytes.Length, headerLength);
            using var document = JsonDocument.Parse(bodyBytes.AsMemory());
            var root = document.RootElement;
            Assert.AreEqual("2.0", root.GetProperty("jsonrpc").GetString());
            Assert.AreEqual("Shutdown", root.GetProperty("method").GetString());
            Assert.IsFalse(root.TryGetProperty("id", out _));
            Assert.AreEqual(JsonValueKind.Array, root.GetProperty("params").ValueKind);
            Assert.AreEqual(0, root.GetProperty("params").GetArrayLength());
        }

        private static byte[] FrameMessage(byte[] bodyBytes)
        {
            var header = string.Create(CultureInfo.InvariantCulture, $"Content-Length: {bodyBytes.Length}\r\n\r\n");
            return CombineBytes(Encoding.ASCII.GetBytes(header), bodyBytes);
        }

        private static byte[] CombineBytes(byte[] first, byte[] second)
        {
            var combined = new byte[first.Length + second.Length];
            Buffer.BlockCopy(first, 0, combined, 0, first.Length);
            Buffer.BlockCopy(second, 0, combined, first.Length, second.Length);
            return combined;
        }

        private static (int ContentLength, byte[] Body) ParseSingleFramedMessage(byte[] framedBytes)
        {
            var delimiter = "\r\n\r\n"u8;
            var delimiterIndex = framedBytes.AsSpan().IndexOf(delimiter);
            Assert.IsTrue(delimiterIndex > 0, "Expected CRLFCRLF header delimiter.");

            var headerText = Encoding.ASCII.GetString(framedBytes, 0, delimiterIndex);
            Assert.IsTrue(headerText.StartsWith("Content-Length: ", StringComparison.Ordinal));
            var length = int.Parse(headerText.AsSpan("Content-Length: ".Length), CultureInfo.InvariantCulture);

            var bodyStart = delimiterIndex + delimiter.Length;
            var body = new byte[framedBytes.Length - bodyStart];
            Buffer.BlockCopy(framedBytes, bodyStart, body, 0, body.Length);
            return (length, body);
        }

        private sealed class RecordingResponseStream : Stream
        {
            private readonly byte[] _responseBytes;
            private readonly int _maxReadChunkSize;
            private readonly MemoryStream _written = new();
            private int _readPosition;

            public RecordingResponseStream(byte[] responseBytes, int maxReadChunkSize = int.MaxValue)
            {
                _responseBytes = responseBytes;
                _maxReadChunkSize = maxReadChunkSize;
            }

            public int FlushCount { get; private set; }

            public int DisposeCount { get; private set; }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public byte[] GetWrittenBytes() => _written.ToArray();

            public override void Flush()
            {
                FlushCount++;
            }

            public override Task FlushAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FlushCount++;
                return Task.CompletedTask;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var available = _responseBytes.Length - _readPosition;
                if (available <= 0)
                {
                    return 0;
                }

                var bytesToCopy = Math.Min(Math.Min(count, available), _maxReadChunkSize);
                Buffer.BlockCopy(_responseBytes, _readPosition, buffer, offset, bytesToCopy);
                _readPosition += bytesToCopy;
                return bytesToCopy;
            }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var available = _responseBytes.Length - _readPosition;
                if (available <= 0)
                {
                    return ValueTask.FromResult(0);
                }

                var bytesToCopy = Math.Min(Math.Min(buffer.Length, available), _maxReadChunkSize);
                _responseBytes.AsSpan(_readPosition, bytesToCopy).CopyTo(buffer.Span);
                _readPosition += bytesToCopy;
                return ValueTask.FromResult(bytesToCopy);
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                _written.Write(buffer, offset, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                _written.Write(buffer);
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _written.Write(buffer.Span);
                return ValueTask.CompletedTask;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    DisposeCount++;
                    _written.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private sealed class ScriptedReadStream : Stream
        {
            private readonly Func<CancellationToken, ValueTask<byte[]>>[] _reads;
            private int _readIndex;

            public ScriptedReadStream(params Func<CancellationToken, ValueTask<byte[]>>[] reads)
            {
                _reads = reads;
            }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override Task FlushAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_readIndex >= _reads.Length)
                {
                    return 0;
                }

                var chunk = await _reads[_readIndex++](cancellationToken).ConfigureAwait(false);
                chunk.AsSpan().CopyTo(buffer.Span);
                return chunk.Length;
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.CompletedTask;
            }
        }
    }
}
