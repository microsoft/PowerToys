// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class JsonRpcPipeClient : IDisposable
    {
        internal const int MaxMessageSizeBytes = 1024 * 1024;

        private const int MaxHeaderCount = 32;
        private const int MaxHeaderLineLength = 4096;
        private const int ReadBufferSize = 4096;

        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly byte[] _readBuffer = new byte[ReadBufferSize];
        private int _readOffset;
        private int _readCount;
        private int _nextRequestId;
        private int _inFlight;
        private int _disposed;

        public JsonRpcPipeClient(Stream stream, bool leaveOpen = true)
        {
            ArgumentNullException.ThrowIfNull(stream);

            _stream = stream;
            _leaveOpen = leaveOpen;
        }

        public void Notify(string methodName, string?[]? arguments = null)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ArgumentException.ThrowIfNullOrEmpty(methodName);

            BeginOperation();
            try
            {
                var frame = SerializeMessage(requestId: null, methodName, arguments);
                _stream.Write(frame.AsSpan());
                _stream.Flush();
            }
            finally
            {
                EndOperation();
            }
        }

        public async Task NotifyAsync(string methodName, string?[]? arguments = null, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ArgumentException.ThrowIfNullOrEmpty(methodName);

            BeginOperation();
            try
            {
                var frame = SerializeMessage(requestId: null, methodName, arguments);
                await _stream.WriteAsync(frame.AsMemory(), cancellationToken).ConfigureAwait(false);
                await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                EndOperation();
            }
        }

        public async Task InvokeVoidAsync(string methodName, string?[]? arguments = null, CancellationToken cancellationToken = default)
        {
            using var document = await SendRequestAsync(methodName, arguments, cancellationToken).ConfigureAwait(false);
        }

        public async Task<string?> InvokeStringAsync(string methodName, string?[]? arguments = null, CancellationToken cancellationToken = default)
        {
            using var document = await SendRequestAsync(methodName, arguments, cancellationToken).ConfigureAwait(false);
            var result = document.RootElement.GetProperty("result");
            return result.ValueKind switch
            {
                JsonValueKind.String => result.GetString(),
                JsonValueKind.Null => null,
                _ => throw new InvalidDataException("Expected a JSON string result in JSON-RPC response."),
            };
        }

        public async Task<TResult> InvokeAsync<TResult>(
            string methodName,
            Func<JsonElement, TResult> parseResult,
            string?[]? arguments = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(parseResult);

            using var document = await SendRequestAsync(methodName, arguments, cancellationToken).ConfigureAwait(false);
            var result = document.RootElement.GetProperty("result");
            return parseResult(result);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (!_leaveOpen)
            {
                _stream.Dispose();
            }
        }

        private static byte[] SerializeMessage(int? requestId, string methodName, string?[]? arguments)
        {
            var bodyWriter = new ArrayBufferWriter<byte>(128);
            using (var jsonWriter = new Utf8JsonWriter(bodyWriter))
            {
                jsonWriter.WriteStartObject();
                jsonWriter.WriteString("jsonrpc", "2.0");
                if (requestId.HasValue)
                {
                    jsonWriter.WriteNumber("id", requestId.Value);
                }

                jsonWriter.WriteString("method", methodName);
                jsonWriter.WriteStartArray("params");
                if (arguments != null)
                {
                    foreach (var argument in arguments)
                    {
                        if (argument is null)
                        {
                            jsonWriter.WriteNullValue();
                        }
                        else
                        {
                            jsonWriter.WriteStringValue(argument);
                        }
                    }
                }

                jsonWriter.WriteEndArray();
                jsonWriter.WriteEndObject();
            }

            var bodySpan = bodyWriter.WrittenSpan;
            var header = string.Create(CultureInfo.InvariantCulture, $"Content-Length: {bodySpan.Length}\r\n\r\n");
            var headerByteCount = Encoding.ASCII.GetByteCount(header);
            var frame = new byte[headerByteCount + bodySpan.Length];
            Encoding.ASCII.GetBytes(header.AsSpan(), frame.AsSpan());
            bodySpan.CopyTo(frame.AsSpan(headerByteCount));
            return frame;
        }

        private static void ValidateResponseEnvelope(JsonElement root, int expectedRequestId)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("JSON-RPC response root must be a JSON object.");
            }

            if (!root.TryGetProperty("jsonrpc", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.String ||
                !string.Equals(versionElement.GetString(), "2.0", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Missing or unsupported JSON-RPC version in response.");
            }

            var hasError = root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind != JsonValueKind.Null;

            if (!root.TryGetProperty("id", out var idElement))
            {
                throw new InvalidDataException("JSON-RPC response is missing an id.");
            }

            if (idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt32(out var responseId))
            {
                if (responseId != expectedRequestId)
                {
                    throw new InvalidDataException("JSON-RPC response id does not match the request id.");
                }
            }
            else if (idElement.ValueKind == JsonValueKind.Null)
            {
                if (!hasError)
                {
                    throw new InvalidDataException("JSON-RPC response has a null id without an error.");
                }
            }
            else
            {
                throw new InvalidDataException("JSON-RPC response id has an unexpected type.");
            }

            if (hasError)
            {
                throw CreateRemoteException(errorElement);
            }

            if (!root.TryGetProperty("result", out _))
            {
                throw new InvalidDataException("JSON-RPC response is missing both result and error.");
            }
        }

        private static JsonRpcRemoteException CreateRemoteException(JsonElement errorElement)
        {
            if (errorElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("JSON-RPC error property must be a JSON object.");
            }

            var errorCode = 0;
            if (errorElement.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.Number)
            {
                codeElement.TryGetInt32(out errorCode);
            }

            string? errorMessage = null;
            if (errorElement.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String)
            {
                errorMessage = messageElement.GetString();
            }

            string? remoteTypeName = null;
            if (errorElement.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object)
            {
                if ((dataElement.TryGetProperty("type", out var typeElement) || dataElement.TryGetProperty("TypeName", out typeElement)) &&
                    typeElement.ValueKind == JsonValueKind.String)
                {
                    remoteTypeName = typeElement.GetString();
                }
            }

            return new JsonRpcRemoteException(errorMessage ?? string.Empty, errorCode, remoteTypeName);
        }

        private async Task<JsonDocument> SendRequestAsync(string methodName, string?[]? arguments, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ArgumentException.ThrowIfNullOrEmpty(methodName);

            BeginOperation();
            try
            {
                var requestId = ++_nextRequestId;
                var frame = SerializeMessage(requestId, methodName, arguments);
                await _stream.WriteAsync(frame.AsMemory(), cancellationToken).ConfigureAwait(false);
                await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);

                var contentLength = await ReadHeadersAsync(cancellationToken).ConfigureAwait(false);
                var body = new byte[contentLength];
                await ReadExactBytesAsync(body, cancellationToken).ConfigureAwait(false);

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(body.AsMemory());
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException("Invalid JSON payload in JSON-RPC response.", ex);
                }

                try
                {
                    ValidateResponseEnvelope(document.RootElement, requestId);
                    return document;
                }
                catch
                {
                    document.Dispose();
                    throw;
                }
            }
            finally
            {
                EndOperation();
            }
        }

        private void BeginOperation()
        {
            if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent JSON-RPC operations on the same client are not supported.");
            }
        }

        private void EndOperation()
        {
            Volatile.Write(ref _inFlight, 0);
        }

        private async Task<int> ReadHeadersAsync(CancellationToken cancellationToken)
        {
            var lineBuffer = new byte[MaxHeaderLineLength];
            int? contentLength = null;
            var headerCount = 0;

            while (true)
            {
                var lineLength = await ReadHeaderLineAsync(lineBuffer, headerCount > 0, cancellationToken).ConfigureAwait(false);
                if (lineLength == 0)
                {
                    break;
                }

                headerCount++;
                if (headerCount > MaxHeaderCount)
                {
                    throw new InvalidDataException("JSON-RPC response contains too many headers.");
                }

                var line = Encoding.ASCII.GetString(lineBuffer, 0, lineLength).AsSpan();
                var colonIndex = line.IndexOf(':');
                if (colonIndex <= 0)
                {
                    throw new InvalidDataException("Malformed JSON-RPC header: expected 'Name: Value'.");
                }

                var headerName = line[..colonIndex];
                if (headerName.Equals("Content-Length".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    if (contentLength.HasValue)
                    {
                        throw new InvalidDataException("Duplicate Content-Length header in JSON-RPC response.");
                    }

                    var headerValue = line[(colonIndex + 1)..].Trim();
                    if (!int.TryParse(headerValue, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLength) ||
                        parsedLength <= 0 ||
                        parsedLength > MaxMessageSizeBytes)
                    {
                        throw new InvalidDataException("Invalid or out-of-range Content-Length header in JSON-RPC response.");
                    }

                    contentLength = parsedLength;
                }
            }

            if (!contentLength.HasValue)
            {
                throw new InvalidDataException("Missing Content-Length header in JSON-RPC response.");
            }

            return contentLength.Value;
        }

        private async Task<int> ReadHeaderLineAsync(byte[] lineBuffer, bool anyByteRead, CancellationToken cancellationToken)
        {
            var length = 0;
            while (true)
            {
                var value = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
                if (value == -1)
                {
                    var message = anyByteRead || length > 0
                        ? "The JSON-RPC stream ended unexpectedly while reading response headers."
                        : "The JSON-RPC stream ended before a response was received.";
                    throw new IOException(message);
                }

                if (value == '\r')
                {
                    var next = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
                    if (next == -1)
                    {
                        throw new IOException("The JSON-RPC stream ended unexpectedly while reading response headers.");
                    }

                    if (next != '\n')
                    {
                        throw new InvalidDataException("Malformed JSON-RPC header: expected LF after CR.");
                    }

                    return length;
                }

                if (value == '\n')
                {
                    throw new InvalidDataException("Malformed JSON-RPC header: expected CRLF line terminator.");
                }

                if (length >= lineBuffer.Length)
                {
                    throw new InvalidDataException("JSON-RPC header line exceeds maximum allowed length.");
                }

                lineBuffer[length++] = (byte)value;
            }
        }

        private async ValueTask<int> ReadByteAsync(CancellationToken cancellationToken)
        {
            if (_readOffset < _readCount)
            {
                return _readBuffer[_readOffset++];
            }

            _readOffset = 0;
            _readCount = 0;
            var bytesRead = await _stream.ReadAsync(_readBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                return -1;
            }

            _readCount = bytesRead;
            return _readBuffer[_readOffset++];
        }

        private async Task ReadExactBytesAsync(byte[] destination, CancellationToken cancellationToken)
        {
            var offset = 0;
            var buffered = _readCount - _readOffset;
            if (buffered > 0)
            {
                var toCopy = Math.Min(buffered, destination.Length);
                Buffer.BlockCopy(_readBuffer, _readOffset, destination, 0, toCopy);
                _readOffset += toCopy;
                offset += toCopy;
            }

            while (offset < destination.Length)
            {
                var bytesRead = await _stream.ReadAsync(destination.AsMemory(offset, destination.Length - offset), cancellationToken).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    throw new IOException("The JSON-RPC stream ended before the response body was complete.");
                }

                offset += bytesRead;
            }
        }
    }
}
