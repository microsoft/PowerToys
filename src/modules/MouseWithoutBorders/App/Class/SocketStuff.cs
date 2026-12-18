// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MouseWithoutBorders.Core;

// <summary>
//     Socket code.
// </summary>
// <history>
//     2008 created by Truong Do (ductdo).
//     2009-... modified by Truong Do (TruongDo).
//     2023- Included in PowerToys.
// </history>
using MouseWithoutBorders.Exceptions;

using Clipboard = MouseWithoutBorders.Core.Clipboard;
using Thread = MouseWithoutBorders.Core.Thread;

[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendData(System.Byte[])", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#Close()", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#CreateSocket(System.Boolean)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendData(System.Byte[],MouseWithoutBorders.IP)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendData(System.Object)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendFile(System.Net.Sockets.Socket,System.String)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#MainTCPRoutine(System.Net.Sockets.Socket,System.String)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#TCPServerThread(System.Object)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendClipboardData(System.Object)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#StartNewTcpClient(MouseWithoutBorders.MachineInf)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#StartNewTcpServer(System.Net.Sockets.Socket,System.String)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#UpdateTCPClients()", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#UpdateTcpSockets(System.Net.Sockets.Socket,MouseWithoutBorders.SocketStatus)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Usage", "CA2201:DoNotRaiseReservedExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#.ctor(System.Int32,System.Boolean)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Scope = "member", Target = "MouseWithoutBorders.SocketStuff.#SendData(System.Byte[],MouseWithoutBorders.IP,System.Int32)", Justification = "Dotnet port with style preservation")]
[module: SuppressMessage("Microsoft.Design", "CA1001:TypesThatOwnDisposableFieldsShouldBeDisposable", Scope = "type", Target = "MouseWithoutBorders.SocketStuff", Justification = "Dotnet port with style preservation")]

namespace MouseWithoutBorders.Class
{
    internal enum SocketStatus : int
    {
        NA = 0,
        Resolving = 1,
        Connecting = 2,
        Handshaking = 3,
        Error = 4,
        ForceClosed = 5,
        InvalidKey = 6,
        Timeout = 7,
        SendError = 8,
        Connected = 9,
    }

    internal class TcpSk : IDisposable
    {
        private readonly Socket connectionSocket;
        private int retired;
        private int disposed;
        private int opening;
        private SocketStatus status;
        private AuthenticatedStream messageStream;

        public TcpSk(bool isClient, Socket s, SocketStatus status, string machineName, IPAddress address = null)
        {
            IsClient = isClient;
            connectionSocket = s;
            Status = status;
            MachineName = machineName;
            Address = address;
            BirthTime = Common.GetTick();
        }

        public bool IsClient { get; }

        public Socket BackingSocket => connectionSocket;

        internal bool IsRetired => Volatile.Read(ref retired) != 0;

        public SocketStatus Status
        {
            get => Volatile.Read(ref retired) != 0 && status == SocketStatus.Connected ? SocketStatus.ForceClosed : status;
            set => status = value;
        }

        public string MachineName { get; set; }

        public long BirthTime { get; set; }

        public uint MachineId { get; set; }

        public IPAddress Address { get; set; }

        internal AuthenticatedStream MessageStream
        {
            get
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref retired) != 0, this);
                return Volatile.Read(ref messageStream) ?? throw new IOException("Message connection setup has not completed.");
            }
        }

        internal void OpenMessageConnection()
        {
            if (Interlocked.CompareExchange(ref opening, 1, 0) != 0)
            {
                throw new InvalidOperationException("Each message socket can be authenticated only once.");
            }

            AuthenticatedStream candidate = null;
            try
            {
                ObjectDisposedException.ThrowIf(IsRetired, this);
                candidate = AuthenticatedStream.Open(connectionSocket, IsClient, isClipboard: false);
                ObjectDisposedException.ThrowIf(IsRetired, this);
                Volatile.Write(ref messageStream, candidate);
                candidate = null;
                ObjectDisposedException.ThrowIf(IsRetired, this);
            }
            catch
            {
                Retire();
                candidate?.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Retire();
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            // Only the owning routine releases streams, outside the global socket
            // lock. Retire has already aborted IO without waiting for initialization.
            Interlocked.Exchange(ref messageStream, null)?.Dispose();
        }

        internal void Retire()
        {
            if (Interlocked.Exchange(ref retired, 1) == 0)
            {
                Status = SocketStatus.ForceClosed;

                // Abort pending IO without waiting on per-record stream locks.
                connectionSocket?.Dispose();
            }
        }
    }

    internal sealed class SocketStuff : IDisposable
    {
        private readonly int bASE_PORT;
        private CancellationTokenSource connectionLifetime = new();
        private TcpServer skClipboardServer;
        private TcpServer skMessageServer;
        internal object TcpSocketsLock = new();
        internal static bool InvalidKeyFound;
        internal static bool InvalidKeyFoundOnClientSocket;

        internal const int CONNECT_TIMEOUT = 60000;

        internal CancellationToken ConnectionLifetime { get; }

        internal List<TcpSk> TcpSockets
        {
            get; private set;

            // set { tcpSockets = value; }
        }

        internal int TcpPort
        {
            get;

            // set { tcpPort = value; }
        }

        private static bool firstRun;
        private readonly long connectTimeout;
        private static int restartCount;
        private int protocolWarningShown;

        internal SocketStuff(int port, bool byUser)
        {
            ConnectionLifetime = connectionLifetime.Token;
            Logger.LogDebug("SocketStuff started.");

            bASE_PORT = port;
            Encryption.Ran = new Random();

            Logger.LogDebug("Validating session...");

            if (!WinAPI.IsCurrentSessionAllowed())
            {
                if (Common.DesMachineID != Common.MachineID)
                {
                    MachineStuff.SwitchToMultipleMode(false, true);
                }

                if (!Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
                {
                    Common.MainForm.SetTrayIconText("Not physical console session.");
                    if (byUser)
                    {
                        Common.ShowToolTip("Not physical console session.", 5000);
                    }
                }

                Common.MMSleep(1);
                Logger.Log("Not physical console session.");

                throw new NotPhysicalConsoleException("Not physical console session.");
            }

            Logger.LogDebug("Creating socket list and mutex...");

            try
            {
                lock (TcpSocketsLock)
                {
                    TcpSockets = new List<TcpSk>();
                }

                bool dummy1 = Setting.Values.MatrixOneRow; // Reading from reg to variable
                dummy1 = Setting.Values.MatrixCircle;

                if (Setting.Values.IsMyKeyRandom)
                {
                    Setting.Values.MyKey = Encryption.MyKey;
                }

                Encryption.MagicNumber = Encryption.Get24BitHash(Encryption.MyKey);
                Package.PackageID = Setting.Values.PackageID;

                TcpPort = bASE_PORT;

                if (Common.SocketMutex == null)
                {
                    firstRun = true;
                    Common.SocketMutex = new Mutex(false, $"Global\\{Application.ProductName}-{FrmAbout.AssemblyVersion}-FF7CDABE-1015-0904-1103-24670FA5D16E");
                }

                Common.AcquireSocketMutex();
            }
            catch (AbandonedMutexException e)
            {
                Logger.TelemetryLogTrace($"{nameof(SocketStuff)}: {e.Message}", SeverityLevel.Warning);
            }

            WinAPI.GetScreenConfig();

            if (firstRun && Common.RunOnScrSaverDesktop)
            {
                firstRun = false;
            }

            // JUST_GOT_BACK_FROM_SCREEN_SAVER: For bug: monitor does not turn off after logon screen saver exits
            else if (!Common.RunOnScrSaverDesktop)
            {
                if (Setting.Values.LastX == Common.JUST_GOT_BACK_FROM_SCREEN_SAVER)
                {
                    MachineStuff.NewDesMachineID = Common.DesMachineID = Common.MachineID;
                }
                else
                {
                    // Common.Log("Getting IP: " + Setting.Values.DesMachineID.ToString(CultureInfo.CurrentCulture));
                    Common.LastX = Setting.Values.LastX;
                    Common.LastY = Setting.Values.LastY;

                    if (Common.RunOnLogonDesktop && Setting.Values.DesMachineID == (uint)ID.ALL)
                    {
                        MachineStuff.SwitchToMultipleMode(true, false);
                    }
                    else
                    {
                        MachineStuff.SwitchToMultipleMode(false, false);
                    }
                }
            }

            connectTimeout = Common.GetTick() + (CONNECT_TIMEOUT / 2);
            Exception openSocketErr;

            /*
             * The machine might be getting a new IP address from its DHCP server
             * for ex, when a laptop with a wireless connection just wakes up, might take long time:(
             * */

            Common.GetMachineName(); // IPs might have been changed
            InitAndCleanup.UpdateMachineTimeAndID();

            Logger.LogDebug("Creating sockets...");

            openSocketErr = CreateSocket();

            int sleepSecs = 0, errCode = 0;

            if (openSocketErr != null)
            {
                if (openSocketErr is SocketException)
                {
                    errCode = (openSocketErr as SocketException).ErrorCode;

                    switch (errCode)
                    {
                        case 0: // No error.
                            break;

                        case 10048: // WSAEADDRINUSE
                            sleepSecs = 10;

                            // It is reasonable to give a try on restarting MwB processes in other sessions.
                            if (restartCount++ < 5 && WinAPI.IsMyDesktopActive() && !Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
                            {
                                Logger.TelemetryLogTrace("Restarting the service dues to WSAEADDRINUSE.", SeverityLevel.Warning);
                                Program.StartService();
                                InitAndCleanup.PleaseReopenSocket = InitAndCleanup.REOPEN_WHEN_WSAECONNRESET;
                            }

                            break;

                        case 10049: // WSAEADDRNOTAVAIL
                            sleepSecs = 1;
                            break;

                        default:
                            sleepSecs = 5;
                            break;
                    }
                }
                else
                {
                    sleepSecs = 10;
                }

                if (!Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
                {
                    if (byUser)
                    {
                        Common.ShowToolTip(errCode.ToString(CultureInfo.CurrentCulture) + ": " + openSocketErr.Message, 5000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: $"{errCode}: {openSocketErr.GetType().Name}");
                    }
                }

                Common.MMSleep(sleepSecs);
                Common.ReleaseSocketMutex();
                throw new ExpectedSocketException(openSocketErr.Message);
            }
            else
            {
                restartCount = 0;

                if (!Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
                {
                    IpcHelper.EnsureIpcServer();
                }

                Common.MainForm.UpdateNotifyIcon();
            }
        }

        public void Dispose() => Close(false);

        internal void Close(bool sentWait)
        {
            // Bulk sockets aren't in TcpSockets. Stop pending setup and transfers
            // before releasing the desktop or reconnecting with different settings.
            using var lifetime = Interlocked.Exchange(ref connectionLifetime, null);
            if (lifetime == null)
            {
                return;
            }

            lifetime.Cancel();
            try
            {
                if (!Common.RunOnScrSaverDesktop)
                {
                    Setting.Values.LastX = Common.LastX;
                    Setting.Values.LastY = Common.LastY;
                    Setting.Values.PackageID = Package.PackageID;

                    // Common.Log("Saving IP: " + Setting.Values.DesMachineID.ToString(CultureInfo.CurrentCulture));
                    Setting.Values.DesMachineID = (uint)Common.DesMachineID;
                }

                _ = Common.ExecuteAndTrace(
                    "Closing sockets",
                    () =>
                    {
                        Logger.LogDebug($"Closing socket [{skMessageServer?.Name}].");
                        skMessageServer?.Close(); // The original ones, not the socket instances produced by the accept() method.
                        skMessageServer = null;

                        Logger.LogDebug($"Closing socket [{skClipboardServer?.Name}].");
                        skClipboardServer?.Close();
                        skClipboardServer = null;
                        try
                        {
                            // If these sockets are failed to be closed then the tool would not function properly, more logs are added for debugging.
                            lock (TcpSocketsLock)
                            {
                                int c = 0;

                                if (TcpSockets != null)
                                {
                                    Logger.LogDebug("********** Closing Sockets: " + TcpSockets.Count.ToString(CultureInfo.InvariantCulture));

                                    List<TcpSk> notClosedSockets = new();

                                    foreach (TcpSk t in TcpSockets)
                                    {
                                        if (t != null && t.BackingSocket != null && t.Status != SocketStatus.Resolving)
                                        {
                                            try
                                            {
                                                t.MachineName = "$*NotUsed*$";
                                                t.Status = t.Status >= 0 ? 0 : t.Status - 1;

                                                if (sentWait)
                                                {
                                                    t.BackingSocket.Close(1);
                                                }
                                                else
                                                {
                                                    t.BackingSocket.Close();
                                                }

                                                c++;

                                                continue;
                                            }
                                            catch (SocketException e)
                                            {
                                                string log = $"Socket.Close error: {e.GetType()}/{e.Message}. This is expected when the socket is already closed by remote host.";
                                                Logger.Log(log);
                                            }
                                            catch (ObjectDisposedException e)
                                            {
                                                string log = $"Socket.Close error: {e.GetType()}/{e.Message}. This is expected when the socket is already disposed.";
                                                Logger.Log(log);
                                            }
                                            catch (Exception e)
                                            {
                                                Logger.Log(e);
                                            }

                                            // If there was an error closing the socket:
                                            if ((int)t.Status > -5)
                                            {
                                                notClosedSockets.Add(t); // Try to give a few times to close the socket later on.
                                            }
                                        }
                                    }

                                    TcpSockets = notClosedSockets;
                                }

                                Logger.LogDebug("********** Sockets Closed: " + c.ToString(CultureInfo.CurrentCulture));
                            }
                        }
                        catch (Exception e)
                        {
                            Logger.Log(e);
                        }
                    },
                    TimeSpan.FromSeconds(3),
                    true);
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
            finally
            {
                Common.ReleaseSocketMutex();
            }
        }

        private Exception CreateSocket()
        {
            try
            {
                skMessageServer = new TcpServer(TcpPort + 1, new ParameterizedThreadStart(TCPServerThread));
                skClipboardServer = new TcpServer(TcpPort, new ParameterizedThreadStart(AcceptConnectionAndSendClipboardData));
            }
            catch (SocketException e)
            {
                Logger.Log(e);
                return e;
            }
            catch (Exception e)
            {
                Logger.Log(e);
                return e;
            }

            Logger.LogDebug("==================================================");
            return null;
        }

        private static int TcpSendData(TcpSk tcp, byte[] bytes)
        {
            try
            {
                WriteMessageFrame(tcp.MessageStream, bytes);
            }
            catch (ObjectDisposedException)
            {
                tcp.Retire();
                throw new ExpectedSocketException("The connection has been retired.");
            }
            catch (IOException e)
            {
                tcp.Retire();
                string log = $"{nameof(TcpSendData)}: Exception writing to the socket: {tcp.MachineName}: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                Logger.Log(log);

                throw e.InnerException is SocketException se ? new ExpectedSocketException(se) : new ExpectedSocketException(log);
            }

            return bytes.Length;
        }

        internal static void WriteMessageFrame(AuthenticatedStream stream, byte[] bytes)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (bytes.Length != Package.PACKAGE_SIZE && bytes.Length != Package.PACKAGE_SIZE_EX)
            {
                throw new InvalidDataException("A complete message frame is required.");
            }

            bytes[3] = (byte)((Encryption.MagicNumber >> 24) & 0xFF);
            bytes[2] = (byte)((Encryption.MagicNumber >> 16) & 0xFF);
            bytes[1] = 0;
            for (int i = 2; i < Package.PACKAGE_SIZE; i++)
            {
                bytes[1] = (byte)(bytes[1] + bytes[i]);
            }

            stream.Write(bytes, 0, bytes.Length);
        }

        private static void ProcessReceivedDataEx(byte[] buf)
        {
            int magic;
            byte checksum = 0;

            magic = (buf[3] << 24) + (buf[2] << 16);

            if (magic != (Encryption.MagicNumber & 0xFFFF0000))
            {
                Logger.Log("Magic number invalid!");
                buf[0] = (byte)PackageType.Invalid;
            }

            for (int i = 2; i < Package.PACKAGE_SIZE; i++)
            {
                checksum = (byte)(checksum + buf[i]);
            }

            if (buf[1] != checksum)
            {
                Logger.Log("Checksum invalid!");
                buf[0] = (byte)PackageType.Invalid;
            }

            buf[3] = buf[2] = buf[1] = 0;
        }

        internal static DATA TcpReceiveData(TcpSk tcp, out int bytesReceived)
        {
            try
            {
                return ReadMessageFrame(tcp.MessageStream, out bytesReceived);
            }
            catch (EndOfStreamException)
            {
                RetireAfterEof(tcp);
                throw;
            }
            catch (ObjectDisposedException)
            {
                tcp.Retire();
                throw new ExpectedSocketException("The connection has been retired.");
            }
            catch (IOException e)
            {
                tcp.Retire();
                string log = $"{nameof(TcpReceiveData)}: Exception reading from the socket: {tcp.MachineName}: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                Logger.Log(log);

                throw e.InnerException is SocketException se ? new ExpectedSocketException(se) : new ExpectedSocketException(log);
            }
        }

        internal static DATA ReadMessageFrame(AuthenticatedStream stream, out int bytesReceived)
        {
            ArgumentNullException.ThrowIfNull(stream);
            byte[] buffer = new byte[Package.PACKAGE_SIZE_EX];
            bytesReceived = stream.ReadEx(buffer, 0, Package.PACKAGE_SIZE);
            if (bytesReceived != Package.PACKAGE_SIZE)
            {
                throw new EndOfStreamException("The connection ended before a complete message header.");
            }

            ProcessReceivedDataEx(buffer);
            var package = new DATA(buffer);
            if (package.Type is 0 or PackageType.Invalid or PackageType.Error)
            {
                throw new InvalidDataException("The authenticated message frame is invalid.");
            }

            if (package.IsBigPackage)
            {
                bytesReceived = stream.ReadEx(buffer, Package.PACKAGE_SIZE, Package.PACKAGE_SIZE);
                if (bytesReceived != Package.PACKAGE_SIZE)
                {
                    throw new EndOfStreamException("The connection ended before a complete extended message.");
                }

                package.Bytes = buffer;
            }

            return package;
        }

        [DoesNotReturn]
        private static void RetireAfterEof(TcpSk tcp)
        {
            tcp.Retire();
            if (InitAndCleanup.ReopenSocketDueToReadError)
            {
                InitAndCleanup.PleaseReopenSocket = InitAndCleanup.REOPEN_WHEN_WSAECONNRESET;
                InitAndCleanup.ReopenSocketDueToReadError = false;
            }

            // Both the outer loop and nested clipboard reads terminate here;
            // neither caller can dispatch a partially received message.
            throw new ExpectedSocketException("The peer closed the connection before a complete message was received.");
        }

        private static void PreProcessData(PackageType type)
        {
            switch (type)
            {
                case PackageType.Keyboard:
                    Package.PackageSent.Keyboard++;
                    break;

                case PackageType.Mouse:
                    Package.PackageSent.Mouse++;
                    break;

                case PackageType.Heartbeat:
                case PackageType.Heartbeat_ex:
                    Package.PackageSent.Heartbeat++;
                    break;

                case PackageType.Hello:
                    Package.PackageSent.Hello++;
                    break;

                case PackageType.ByeBye:
                    Package.PackageSent.ByeBye++;
                    break;

                case PackageType.Matrix:
                    Package.PackageSent.Matrix++;
                    break;

                default:
                    byte subtype = (byte)((uint)type & 0x000000FF);
                    switch (subtype)
                    {
                        case (byte)PackageType.ClipboardText:
                            Package.PackageSent.ClipboardText++;
                            break;

                        case (byte)PackageType.ClipboardImage:
                            Package.PackageSent.ClipboardImage++;
                            break;

                        default:
                            // Common.Log("Send: Other type (1-17)");
                            break;
                    }

                    break;
            }
        }

        internal int TcpSend(TcpSk tcp, DATA data)
        {
            PreProcessData(data.Type);

            if (data.Src == ID.NONE)
            {
                data.Src = Common.MachineID;
            }

            byte[] dataAsBytes = data.Bytes;
            int rv = TcpSendData(tcp, dataAsBytes);
            if (rv < dataAsBytes.Length)
            {
                Logger.Log("TcpSend error! Length of sent data is unexpected.");
                UpdateTcpSockets(tcp, SocketStatus.SendError);
                throw new SocketException((int)SocketStatus.SendError);
            }

            return rv;
        }

        private void TCPServerThread(object param)
        {
            // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
            // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
            using var asyncFlowControl = ExecutionContext.SuppressFlow();

            try
            {
                TcpListener server = param as TcpListener;
                do
                {
                    Logger.LogDebug("TCPServerThread: Waiting for request...");
                    Socket s = server.AcceptSocket();

                    _ = Task.Run(() =>
                    {
                        try
                        {
                            AddSocket(s);
                        }
                        catch (Exception e)
                        {
                            Logger.Log(e);
                        }
                    });
                }
                while (true);
            }
            catch (InvalidOperationException e)
            {
                string log = $"TCPServerThread.AcceptSocket: The server socket could have been closed. {e.Message}";
                Logger.Log(log);
            }
            catch (SocketException e)
            {
                if (e.ErrorCode == (int)SocketError.Interrupted)
                {
                    Logger.Log("TCPServerThread.AcceptSocket: A blocking socket call was canceled.");
                }
                else
                {
                    Logger.Log(e);
                }
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
        }

        private static string GetMachineNameFromSocket(Socket socket)
        {
            string stringIP = socket.RemoteEndPoint.ToString();
            string name = null;

            try
            {
                // Remote machine has IP changed, update it.
                name = Dns.GetHostEntry((socket.RemoteEndPoint as IPEndPoint).Address).HostName;
            }
            catch (SocketException e)
            {
                Logger.Log($"{nameof(GetMachineNameFromSocket)}: {e.SocketErrorCode}");
                return stringIP;
            }

            // Remove the domain part.
            if (!string.IsNullOrEmpty(name))
            {
                int dotPos = name.IndexOf('.');

                if (dotPos > 0)
                {
                    Logger.LogDebug("Removing domain part from the full machine name: {0}.", Logger.MaskName(name));
                    name = name[..dotPos];
                }
            }

            return string.IsNullOrEmpty(name) ? stringIP : name;
        }

        private void AddSocket(Socket s)
        {
            string machineName = GetMachineNameFromSocket(s);
            Logger.Log($"New connection from client: [{Logger.MaskName(machineName)}].");
            TcpSk tcp = AddTcpSocket(false, s, SocketStatus.Connecting, machineName);
            StartNewTcpServer(tcp, machineName);
        }

        private void StartNewTcpServer(TcpSk tcp, string machineName)
        {
            void ServerThread()
            {
                // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
                // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
                using var asyncFlowControl = ExecutionContext.SuppressFlow();

                try
                {
                    // Receiving packages
                    MainTCPRoutine(tcp, machineName, false);
                }
                catch (Exception e)
                {
                    Logger.Log(e);
                }
            }

            Thread t = new(ServerThread, "TCP Server Thread " + tcp.BackingSocket.LocalEndPoint.ToString() + " : " + machineName);

            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        internal void UpdateTCPClients()
        {
            if (InvalidKeyFound)
            {
                return;
            }

            Logger.LogDebug("!!!!! UpdateTCPClients !!!!!");

            try
            {
                if (MachineStuff.MachineMatrix != null)
                {
                    Logger.LogDebug("MachineMatrix = " + string.Join(", ", MachineStuff.MachineMatrix.Select(Logger.MaskName)));

                    foreach (string st in MachineStuff.MachineMatrix)
                    {
                        string machineName = st.Trim();
                        if (!string.IsNullOrEmpty(machineName) &&
                            !machineName.Equals(Common.MachineName.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            bool found = false;

                            found = Common.IsConnectedByAClientSocketTo(machineName);

                            if (found)
                            {
                                Logger.LogDebug(Logger.MaskName(machineName) + " is already connected! ^^^^^^^^^^^^^^^^^^^^^");
                                continue;
                            }

                            StartNewTcpClient(machineName);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
        }

        // Returns the machines in the layout that have no connection in either direction and no connection attempt of this
        // machine's in progress. Returns none while a key mismatch is known, the same rule as UpdateTCPClients.
        internal static List<string> GetMachinesToRetry(bool invalidKeyFound, string[] machineMatrix, string thisMachineName, IReadOnlyList<(string MachineName, bool IsClient, SocketStatus Status, bool HasBackingSocket)> sockets)
        {
            List<string> machines = new();

            if (invalidKeyFound || machineMatrix == null)
            {
                return machines;
            }

            string thisMachine = thisMachineName?.Trim();

            foreach (string entry in machineMatrix)
            {
                if (string.IsNullOrWhiteSpace(entry))
                {
                    continue;
                }

                string machineName = entry.Trim();

                if (machineName.Equals(thisMachine, StringComparison.OrdinalIgnoreCase) || machines.Contains(machineName, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                // A connection either way is enough, and so is an attempt of this machine's that is still running.
                bool hasConnectionOrAttempt = sockets.Any(socket =>
                    socket.HasBackingSocket
                    && machineName.Equals(socket.MachineName?.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (socket.Status == SocketStatus.Connected
                        || (socket.IsClient && socket.Status is SocketStatus.Resolving or SocketStatus.Connecting or SocketStatus.Handshaking)));

                if (!hasConnectionOrAttempt)
                {
                    machines.Add(machineName);
                }
            }

            return machines;
        }

        // Called once a minute from FrmScreen.HelperTimer_Tick: starts a connection attempt to each machine that
        // GetMachinesToRetry returns. Every other reconnect waits for an event, such as a failed send or the other
        // machine connecting in.
        internal void RetryMachinesWithoutConnection()
        {
            // Close() clears skMessageServer. The key check that FrmScreen runs one minute after it opens the sockets can
            // close them on purpose and leave Common.Sk set, and this machine must not dial out again after that.
            if (skMessageServer == null)
            {
                return;
            }

            List<(string MachineName, bool IsClient, SocketStatus Status, bool HasBackingSocket)> sockets;

            lock (TcpSocketsLock)
            {
                sockets = TcpSockets.Where(t => t != null).Select(t => (t.MachineName, t.IsClient, t.Status, HasBackingSocket: t.BackingSocket != null)).ToList();
            }

            foreach (string machineName in GetMachinesToRetry(InvalidKeyFound, MachineStuff.MachineMatrix, Common.MachineName, sockets))
            {
                Logger.LogDebug($"{nameof(RetryMachinesWithoutConnection)}: {machineName}");
                StartNewTcpClient(machineName);
            }
        }

        private static readonly Dictionary<string, List<IPAddress>> BadIPs = new();
        private static readonly Lock BadIPsLock = new();

        private static bool IsBadIP(string machineName, IPAddress ip)
        {
            lock (BadIPsLock)
            {
                return BadIPs.ContainsKey(machineName) && BadIPs.TryGetValue(machineName, out List<IPAddress> ips) && ips.Contains(ip);
            }
        }

        private static void AddBadIP(string machineName, IPAddress ip)
        {
            if (!IsBadIP(machineName, ip))
            {
                lock (BadIPsLock)
                {
                    List<IPAddress> ips;

                    if (BadIPs.ContainsKey(machineName))
                    {
                        _ = BadIPs.TryGetValue(machineName, out ips);
                    }
                    else
                    {
                        ips = new List<IPAddress>();
                        BadIPs.Add(machineName, ips);
                    }

                    ips.Add(ip);
                }
            }
        }

        internal static void ClearBadIPs()
        {
            lock (BadIPsLock)
            {
                if (BadIPs.Count > 0)
                {
                    BadIPs.Clear();
                }
            }
        }

        internal void StartNewTcpClient(string machineName)
        {
            void ClientThread(object obj)
            {
                // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
                // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
                using var asyncFlowControl = ExecutionContext.SuppressFlow();

                IPHostEntry host;
                bool useName2IP = false;
                List<IPAddress> validAddresses = new();
                List<IPAddress> validatedAddresses = new();
                string validAddressesSt = string.Empty;

                // Add a dummy socket to show the status.
                Socket dummySocket = new(AddressFamily.Unspecified, SocketType.Stream, ProtocolType.Tcp);
                TcpSk dummyTcp = AddTcpSocket(true, dummySocket, SocketStatus.Resolving, machineName);

                Logger.LogDebug("Connecting to: " + Logger.MaskName(machineName));

                if (HasName2IpMappingRules(Setting.Values.Name2IpPolicyList, Setting.Values.Name2IP))
                {
                    string[] name2ip = GetName2IpMappingLines(Setting.Values.Name2IpPolicyList, Setting.Values.Name2IP);
                    string[] nameNip;

                    if (name2ip != null)
                    {
                        foreach (string st in name2ip)
                        {
                            nameNip = st.Split(BlankSeparator, StringSplitOptions.RemoveEmptyEntries);

                            if (nameNip != null && nameNip.Length >= 2 && nameNip[0].Trim().Equals(machineName, StringComparison.OrdinalIgnoreCase)
                                && IPAddress.TryParse(nameNip[1].Trim(), out IPAddress ip) && !validAddressesSt.Contains("[" + ip.ToString() + "]")
                                )
                            {
                                validatedAddresses.Add(ip);
                                validAddressesSt += "[" + ip.ToString() + "]";
                            }
                        }
                    }

                    if (validatedAddresses.Count > 0)
                    {
                        useName2IP = true;

                        Logger.LogDebug("Using both user-defined Name-to-IP mappings and DNS result for " + Logger.MaskName(machineName));

                        Common.ShowToolTip("Using both user-defined Name-to-IP mappings and DNS result for " + machineName, 3000, ToolTipIcon.Info, false, logText: "Using both user-defined Name-to-IP mappings and DNS result for " + Logger.MaskName(machineName));

                        if (!CheckForSameSubNet(validatedAddresses, machineName))
                        {
                            return;
                        }

                        foreach (IPAddress vip in validatedAddresses)
                        {
                            StartNewTcpClientThread(machineName, vip);
                        }

                        validatedAddresses.Clear();
                    }
                }

                try
                {
                    host = Dns.GetHostEntry(machineName);
                }
                catch (SocketException e)
                {
                    host = null;

                    UpdateTcpSockets(dummyTcp, SocketStatus.Timeout);

                    Common.ShowToolTip(e.Message + ": " + machineName, 10000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: $"{e.SocketErrorCode}: {Logger.MaskName(machineName)}");

                    Logger.Log($"{nameof(StartNewTcpClient)}.{nameof(Dns.GetHostEntry)}: {e.SocketErrorCode}");
                }

                UpdateTcpSockets(dummyTcp, SocketStatus.NA);

                if (!MachineStuff.InMachineMatrix(machineName))
                {
                    // While Resolving from name to IP, user may have changed the machine name and clicked on Apply.
                    return;
                }

                if (host != null)
                {
                    string ipLog = string.Empty;

                    foreach (IPAddress ip in host.AddressList)
                    {
                        ipLog += "<" + Logger.MaskAddress(ip) + ">";

                        if ((ip.AddressFamily == AddressFamily.InterNetwork || ip.AddressFamily == AddressFamily.InterNetworkV6) && !validAddressesSt.Contains("[" + ip.ToString() + "]"))
                        {
                            validAddresses.Add(ip);
                            validAddressesSt += "[" + ip.ToString() + "]";
                        }
                    }

                    Logger.LogDebug(Logger.MaskName(machineName) + ipLog);
                }

                if (validAddresses.Count > 0)
                {
                    if (!Setting.Values.ReverseLookup)
                    {
                        validatedAddresses = validAddresses;
                        ClearBadIPs();
                    }
                    else
                    {
                        foreach (IPAddress ip in validAddresses)
                        {
                            if (IsBadIP(machineName, ip))
                            {
                                Logger.Log($"Skip bad IP address: {Logger.MaskAddress(ip)}");
                                continue;
                            }

                            try
                            {
                                // Reverse lookup to validate the IP Address.
                                string hn = Dns.GetHostEntry(ip).HostName;

                                if (hn.StartsWith(machineName, StringComparison.CurrentCultureIgnoreCase) || hn.Equals(ip.ToString(), StringComparison.OrdinalIgnoreCase))
                                {
                                    validatedAddresses.Add(ip);
                                }
                                else
                                {
                                    Logger.Log($"DNS information of machine not matched: {Logger.MaskName(machineName)} => {Logger.MaskAddress(ip)} => {Logger.MaskName(hn)}.");
                                    AddBadIP(machineName, ip);
                                }
                            }
                            catch (SocketException se)
                            {
                                Logger.Log($"{nameof(StartNewTcpClient)}: DNS information of machine not matched: {Logger.MaskName(machineName)} => {Logger.MaskAddress(ip)} => {se.SocketErrorCode}.");
                                AddBadIP(machineName, ip);
                            }
                            catch (ArgumentException ae)
                            {
                                Logger.Log($"{nameof(StartNewTcpClient)}: DNS information of machine not matched: {Logger.MaskName(machineName)} => {Logger.MaskAddress(ip)} => {ae.GetType().Name} ({ae.HResult}).");
                                AddBadIP(machineName, ip);
                            }
                        }
                    }
                }

                if (validatedAddresses.Count > 0)
                {
                    if (!CheckForSameSubNet(validatedAddresses, machineName))
                    {
                        return;
                    }

                    foreach (IPAddress ip in validatedAddresses)
                    {
                        StartNewTcpClientThread(machineName, ip);
                    }
                }
                else
                {
                    Logger.Log("Cannot resolve IPv4 Addresses of machine: " + Logger.MaskName(machineName));

                    if (!useName2IP)
                    {
                        Common.ShowToolTip($"Cannot resolve IP Address of the remote machine: {machineName}.\r\nPlease fix your DNS or use the Mapping option in the Settings form.", 10000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: $"Cannot resolve IP Address of the remote machine: {Logger.MaskName(machineName)}.");
                    }
                }
            }

            Thread t = new(
                ClientThread, "StartNewTcpClient." + machineName);

            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private bool CheckForSameSubNet(List<IPAddress> validatedAddresses, string machineName)
        {
            if (!Setting.Values.SameSubNetOnly)
            {
                return true;
            }

            // Only support if IPv4 addresses found in both.
            IEnumerable<IPAddress> remoteIPv4Addresses = validatedAddresses.Where(addr => addr?.AddressFamily == AddressFamily.InterNetwork);

            if (!remoteIPv4Addresses.Any())
            {
                Logger.Log($"No IPv4 resolved from the remote machine: {Logger.MaskName(machineName)}.");
                return true;
            }

            List<IPAddress> localIPv4Addresses = GetMyIPv4Addresses().ToList();

            if (localIPv4Addresses.Count == 0)
            {
                Logger.Log($"No IPv4 resolved from the local machine: {Logger.MaskName(Common.MachineName)}");
                return true;
            }

            foreach (IPAddress remote in remoteIPv4Addresses)
            {
                foreach (IPAddress local in localIPv4Addresses)
                {
                    byte[] myIPAddressBytes = local.GetAddressBytes();
                    byte[] yourIPAddressBytes = remote.GetAddressBytes();

                    // Same WAN?
                    if (myIPAddressBytes[0] == yourIPAddressBytes[0] && myIPAddressBytes[1] == yourIPAddressBytes[1])
                    {
                        return true;
                    }
                }
            }

            Logger.Log($"Skip machine not in the same network: {Logger.MaskName(machineName)}.");

            return false;
        }

        private IEnumerable<IPAddress> GetMyIPv4Addresses()
        {
            try
            {
                IEnumerable<IPAddress> ip4addresses = NetworkInterface.GetAllNetworkInterfaces()?
                    .Where(networkInterface =>
                        (networkInterface.NetworkInterfaceType == NetworkInterfaceType.Ethernet || networkInterface.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                        && networkInterface.OperationalStatus == OperationalStatus.Up)
                        .SelectMany(ni => ni?.GetIPProperties()?.UnicastAddresses.Select(uni => uni?.Address))
                        .Where(addr => addr?.AddressFamily == AddressFamily.InterNetwork);

                return ip4addresses;
            }
            catch (Exception e)
            {
                Logger.Log(e);
                return Enumerable.Empty<IPAddress>();
            }
        }

        private void StartNewTcpClientThread(string machineName, IPAddress ip)
        {
            void NewTcpClient()
            {
                // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
                // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
                using var asyncFlowControl = ExecutionContext.SuppressFlow();

                TcpClient tcpClient = null;

                try
                {
                    tcpClient = new TcpClient(AddressFamily.InterNetworkV6);
                    tcpClient.Client.DualMode = true;

                    if (Common.IsConnectedByAClientSocketTo(machineName))
                    {
                        Logger.LogDebug(Logger.MaskName(machineName) + " is already connected by another client socket.");
                        return;
                    }

                    if (Common.IsConnectingByAClientSocketTo(machineName, ip))
                    {
                        Logger.LogDebug($"{Logger.MaskName(machineName)}:{Logger.MaskAddress(ip)} is already being connected by another client socket.");
                        return;
                    }

                    TcpSk tcp = AddTcpSocket(true, tcpClient.Client, SocketStatus.Connecting, machineName, ip);

                    // Update the other server socket's machine name based on this corresponding client socket.
                    UpdateTcpSockets(tcp, SocketStatus.Connecting);

                    Logger.LogDebug(string.Format(CultureInfo.CurrentCulture, "=====> Connecting to: {0}:{1}", Logger.MaskName(machineName), Logger.MaskAddress(ip)));

                    long timeoutLeft;

                    do
                    {
                        try
                        {
                            tcpClient.Connect(ip, TcpPort + 1);
                        }
                        catch (ObjectDisposedException)
                        {
                            // When user reconnects.
                            Logger.LogDebug($"tcpClient.Connect: The socket has already been disposed: {Logger.MaskName(machineName)}:{Logger.MaskAddress(ip)}");
                            return;
                        }
                        catch (SocketException e)
                        {
                            timeoutLeft = connectTimeout - Common.GetTick();

                            if (timeoutLeft > 0)
                            {
                                Logger.LogDebug($"tcpClient.Connect: {timeoutLeft}: {e.SocketErrorCode}");
                                Thread.Sleep(1000);
                                continue;
                            }
                            else
                            {
                                Logger.Log($"tcpClient.Connect: Unable to connect after a timeout: {Logger.MaskName(machineName)}:{Logger.MaskAddress(ip)} : {e.SocketErrorCode}");

                                string message = $"Connection timed out: {machineName}:{ip}";

                                Common.ShowToolTip(message, 5000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: $"Connection timed out: {Logger.MaskName(machineName)}:{Logger.MaskAddress(ip)}");

                                UpdateTcpSockets(tcp, SocketStatus.Timeout);
                                return;
                            }
                        }

                        break;
                    }
                    while (true);

                    Logger.LogDebug($"=====> Connected: {Logger.MaskEndpoint((IPEndPoint)tcpClient.Client.LocalEndPoint)} => {Logger.MaskName(machineName)}: {Logger.MaskAddress(ip)}");

                    // Sending/Receiving packages
                    MainTCPRoutine(tcp, machineName, true);
                }
                catch (ObjectDisposedException e)
                {
                    Logger.Log($"{nameof(StartNewTcpClientThread)}: The socket could have been closed/disposed due to machine switch: {e.Message}");
                }
                catch (SocketException e)
                {
                    // DHCP error, etc.
                    var localEndpoint = (IPEndPoint)tcpClient?.Client?.LocalEndPoint;
                    string localIP = localEndpoint?.ToString();

                    if (localIP != null && (localIP.StartsWith("169.254", StringComparison.InvariantCulture) || localIP.ToString().StartsWith("0.0", StringComparison.InvariantCulture)))
                    {
                        Common.ShowToolTip($"Error: The machine has limited connectivity on [{localIP}].", 5000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: $"Error: The machine has limited connectivity on [{Logger.MaskEndpoint(localEndpoint)}].");
                    }
                    else
                    {
                        Logger.TelemetryLogTrace($"{nameof(StartNewTcpClientThread)}: Error: {e.SocketErrorCode} on the IP Address: {Logger.MaskEndpoint(localEndpoint)}", SeverityLevel.Error);
                    }
                }
                catch (Exception e)
                {
                    Logger.Log(e);
                }
            }

            Thread t = new(NewTcpClient, "TCP Client Thread " + machineName + " " + ip.ToString());

            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private void FlagReopenSocketIfNeeded(Exception e)
        {
            /* SCENARIO: MachineA has MM blocked by firewall but MachineA can connect to MachineB so the tool would work normally (MM is not blocked by firewall in MachineB).
            * 1. a connection from A to B is working. Mouse/Keyboard is connected to A.
            * 2. User moves Mouse to B and lock B by Ctrl+Alt+L.
            * 3. B closes all sockets before switches to logon desktop. The client socket in A gets reset by B (the only connection between A and B).
            * 4. B is now on the logon desktop and tries to connect to A, connection fails since it is block by firewall in A.
            * 5. When the client socket gets reset in A, it should retry to connect to B => this is the fix implemented by few lines of code below.
            * */

            // WSAECONNRESET
            if (e is ExpectedSocketException se && se.ShouldReconnect)
            {
                InitAndCleanup.PleaseReopenSocket = InitAndCleanup.REOPEN_WHEN_WSAECONNRESET;
                Logger.Log($"MainTCPRoutine: {nameof(FlagReopenSocketIfNeeded)}");
            }
        }

        private long lastRemoteMachineID;
        internal static readonly string[] Separator = new string[] { "\r\n" };
        internal static readonly char[] BlankSeparator = new char[] { ' ' };

        internal static string[] GetName2IpMappingLines(string policyMappings, string userMappings)
        {
            string combinedMappings = policyMappings + Separator[0] + userMappings;
            return combinedMappings.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        }

        // Policy-defined rules apply on their own: Name2IP is empty when the user has no rules or a policy disables them.
        internal static bool HasName2IpMappingRules(string policyMappings, string userMappings)
        {
            return !string.IsNullOrEmpty(policyMappings) || !string.IsNullOrEmpty(userMappings);
        }

        internal static DATA OpenMessageConnection(TcpSk tcp, string localName, ID localId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(localName);
            if (localId is ID.NONE or ID.ALL)
            {
                throw new InvalidDataException("A local machine identity is required.");
            }

            try
            {
                tcp.OpenMessageConnection();
                int previousTimeout = tcp.BackingSocket.ReceiveTimeout;
                try
                {
                    tcp.BackingSocket.ReceiveTimeout = CONNECT_TIMEOUT;
                    var hello = new DATA { Type = PackageType.Handshake, Src = localId, MachineName = localName };
                    _ = TcpSendData(tcp, hello.Bytes);
                    DATA peer = TcpReceiveData(tcp, out int count);
                    if (count != Package.PACKAGE_SIZE || peer.Type != PackageType.Handshake ||
                        peer.Src is ID.NONE or ID.ALL || string.IsNullOrWhiteSpace(peer.MachineName))
                    {
                        throw new InvalidDataException("The authenticated peer did not provide a valid machine identification.");
                    }

                    return peer;
                }
                finally
                {
                    if (!tcp.IsRetired)
                    {
                        tcp.BackingSocket.ReceiveTimeout = previousTimeout;
                    }
                }
            }
            catch
            {
                tcp.Retire();
                throw;
            }
        }

        private void MainTCPRoutine(TcpSk tcp, string machineName, bool isClient)
        {
            try
            {
                RunTcpConnection(tcp, machineName, isClient);
            }
            finally
            {
                tcp.Dispose();
            }
        }

        internal void ReportProtocolMismatch(bool isClient)
        {
            if (isClient && !ConnectionLifetime.IsCancellationRequested && Interlocked.Exchange(ref protocolWarningShown, 1) == 0)
            {
                const string notice = "Update Mouse Without Borders on both computers to the same version. Keep your existing pairing key.";
                Logger.Log(notice);
                Common.ShowToolTip(notice, 10000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
            }
        }

        private void RunTcpConnection(TcpSk tcp, string machineName, bool isClient)
        {
            string remoteMachine = string.Empty;
            string strIP = string.Empty;
            ID remoteID = ID.NONE;

            TcpSk currentTcp = tcp;
            Socket currentSocket = currentTcp.BackingSocket;

            if (currentSocket == null)
            {
                Logger.LogDebug($"{nameof(MainTCPRoutine)}: The socket could have been closed/disposed by other threads.");
                return;
            }

            try
            {
                using var setup = ConnectionLifetime.Register(static state => ((TcpSk)state).Retire(), currentTcp);
                currentSocket.SendBufferSize = Package.PACKAGE_SIZE * 10000;
                currentSocket.ReceiveBufferSize = Package.PACKAGE_SIZE * 10000;
                currentSocket.NoDelay = true; // This is very interesting to know:(
                currentSocket.SendTimeout = 500;
                DATA peer = OpenMessageConnection(currentTcp, Common.MachineName, Common.MachineID);
                if (ConnectionLifetime.IsCancellationRequested || currentTcp.IsRetired)
                {
                    return;
                }

                strIP = Common.GetRemoteStringIP(currentSocket, true);
                remoteMachine = peer.MachineName;
                if (!string.Equals(machineName, remoteMachine, StringComparison.Ordinal))
                {
                    Logger.LogDebug($"Expected name {Logger.MaskName(machineName)}, authenticated peer identified as {Logger.MaskName(remoteMachine)}.");
                }

                remoteID = peer.Src;
                currentTcp.MachineName = remoteMachine;

                Logger.LogDebug($"MainTCPRoutine: Remote machineName/IP = {Logger.MaskName(remoteMachine)}/{Logger.MaskAddress(strIP)}");

                if (isClient && Common.IsConnectedByAClientSocketTo(remoteMachine))
                {
                    UpdateTcpSockets(currentTcp, SocketStatus.ForceClosed);
                    return;
                }

                if (remoteMachine.Equals(Common.MachineName, StringComparison.OrdinalIgnoreCase))
                {
                    UpdateTcpSockets(currentTcp, SocketStatus.NA);
                    return;
                }

                InvalidKeyFound = false;
                currentTcp.MachineId = (uint)remoteID;
                UpdateTcpSockets(currentTcp, SocketStatus.Connected);
                Logger.LogDebug($"Authenticated peer identified: {Logger.MaskName(remoteMachine)}:{Logger.MaskAddress(strIP)}, client={isClient}");

                if (Math.Abs(Common.GetTick() - Common.LastReconnectByHotKeyTime) < 5000)
                {
                    Common.ShowToolTip("Connected to " + remoteMachine, 1000, ToolTipIcon.Info, Setting.Values.ShowClipNetStatus, logText: "Connected to " + Logger.MaskName(remoteMachine));
                }

                Common.SendHeartBeat(initial: true);
                if (MachineStuff.MachinePool.TryFindMachineByName(remoteMachine, out MachineInf machineInfo))
                {
                    if (machineInfo.Name.Equals(MachineStuff.DesMachineName, StringComparison.OrdinalIgnoreCase))
                    {
                        MachineStuff.NewDesMachineID = Common.DesMachineID = remoteID;
                    }

                    _ = MachineStuff.MachinePool.TryUpdateMachineID(remoteMachine, remoteID, true);
                    MachineStuff.UpdateMachinePoolStringSetting();
                }
                else if (!Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
                {
                    Common.ShowToolTip("Connected to new machine " + remoteMachine, 1000, ToolTipIcon.Info, Setting.Values.ShowClipNetStatus, logText: "Connected to new machine " + Logger.MaskName(remoteMachine));
                }

                if (!isClient)
                {
                    MachineStuff.UpdateClientSockets("MainTCPRoutine");
                }
            }
            catch (UnsupportedProtocolVersionException e)
            {
                UpdateTcpSockets(currentTcp, SocketStatus.Error);
                ReportProtocolMismatch(isClient);
                Logger.Log(e);
                return;
            }
            catch (IOException e) when (e.InnerException is AuthenticationTagMismatchException)
            {
                UpdateTcpSockets(currentTcp, isClient ? SocketStatus.InvalidKey : SocketStatus.Error);
                Logger.Log("Peer authentication failed. Check that the existing security keys match.");
                Logger.Log(e);
                return;
            }
            catch (Exception e) when (e is CryptographicException or InvalidDataException)
            {
                UpdateTcpSockets(currentTcp, SocketStatus.Error);
                Logger.Log(e);
                return;
            }
            catch (SocketException e)
            {
                UpdateTcpSockets(currentTcp, SocketStatus.Error);
                FlagReopenSocketIfNeeded(new ExpectedSocketException(e));
                Logger.Log(e);
                return;
            }
            catch (ObjectDisposedException e)
            {
                UpdateTcpSockets(currentTcp, SocketStatus.ForceClosed);
                currentSocket.Close();
                Logger.Log($"{nameof(MainTCPRoutine)}: The socket could have been closed/disposed by other threads: {e.Message}");
                return;
            }
            catch (Exception e)
            {
                UpdateTcpSockets(currentTcp, SocketStatus.ForceClosed);
                FlagReopenSocketIfNeeded(e);
                currentSocket.Close();
                Logger.Log(e);
                return;
            }

            while (true)
            {
                try
                {
                    DATA package = TcpReceiveData(currentTcp, out int receivedCount);
                    if (currentTcp.IsRetired || ConnectionLifetime.IsCancellationRequested)
                    {
                        break;
                    }

                    if (receivedCount != Package.PACKAGE_SIZE ||
                        package.Type is PackageType.Error or PackageType.Invalid or PackageType.Handshake or PackageType.HandshakeAck)
                    {
                        throw new InvalidDataException("Unexpected data on an identified authenticated connection.");
                    }

                    // Control frames can repurpose Src; keep connection lifetime
                    // bound to the peer's authenticated initial identification.
                    if (lastRemoteMachineID != (long)remoteID)
                    {
                        _ = Interlocked.Exchange(ref lastRemoteMachineID, (long)remoteID);
                        Logger.LogDebug($"MainTCPRoutine: Remote machine = {Logger.MaskAddress(strIP)}/{lastRemoteMachineID}");
                    }

                    Receiver.ProcessPackage(package, currentTcp);
                }
                catch (Exception e)
                {
                    UpdateTcpSockets(currentTcp, SocketStatus.Error);
                    FlagReopenSocketIfNeeded(e);
                    currentSocket.Close();
                    Logger.Log(e);
                    break;
                }
            }

            if (remoteID != ID.NONE && ReferenceEquals(Common.Sk, this))
            {
                lock (TcpSocketsLock)
                {
                    if (!TcpSockets.Any(item => !ReferenceEquals(item, currentTcp) && !item.IsRetired &&
                        item.Status == SocketStatus.Connected && item.MachineId == (uint)remoteID))
                    {
                        _ = MachineStuff.RemoveDeadMachines(remoteID);
                    }
                }
            }
        }

        private void AcceptConnectionAndSendClipboardData(object param)
        {
            // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
            // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
            using var asyncFlowControl = ExecutionContext.SuppressFlow();

            TcpListener server = param as TcpListener;

            do
            {
                Logger.LogDebug("SendClipboardData: Waiting for request...");
                Socket s = null;

                try
                {
                    s = server.AcceptSocket();
                }
                catch (InvalidOperationException e)
                {
                    Logger.Log($"The clipboard socket could have been closed. {e.Message}");
                    break;
                }
                catch (SocketException e)
                {
                    if (e.ErrorCode == (int)SocketError.Interrupted)
                    {
                        Logger.Log("server.AcceptSocket: A blocking socket call was canceled.");
                        continue;
                    }
                    else
                    {
                        Logger.Log(e);
                        break;
                    }
                }
                catch (Exception e)
                {
                    Logger.Log(e);
                    break;
                }

                if (s != null)
                {
                    try
                    {
                        new Task(() =>
                        {
                            using Socket accepted = s;

                            // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
                            // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
                            using var asyncFlowControl = ExecutionContext.SuppressFlow();

                            System.Threading.Thread thread = Thread.CurrentThread;
                            thread.Name = $"{nameof(SendOrReceiveClipboardData)}.{thread.ManagedThreadId}";
                            Thread.UpdateThreads(thread);
                            SendOrReceiveClipboardData(accepted);
                        }).Start();
                    }
                    catch (Exception e)
                    {
                        s.Dispose();
                        Logger.Log(e);
                    }
                }
            }
            while (true);
        }

        private void SendOrReceiveClipboardData(Socket s)
        {
            var lifetime = ConnectionLifetime;
            using var registration = lifetime.Register(static state => ((Socket)state).Dispose(), s);
            try
            {
                var remoteSocketEndpoint = (IPEndPoint)s.RemoteEndPoint;
                string remoteEndPoint = remoteSocketEndpoint.ToString();
                Logger.LogDebug("SendClipboardData: Request accepted: " + Logger.MaskEndpoint((IPEndPoint)s.LocalEndPoint) + "/" + Logger.MaskEndpoint(remoteSocketEndpoint));

                bool clientPushData = false;
                ClipboardPostAction postAction = ClipboardPostAction.Other;
                using AuthenticatedStream stream = Clipboard.ShakeHand(ref remoteEndPoint, s, isClient: false, ref clientPushData, ref postAction, this);

                if (stream == null)
                {
                    return;
                }
                else
                {
                    Logger.LogDebug($"{nameof(SendOrReceiveClipboardData)}: Clipboard connection accepted: " + Logger.MaskName(remoteEndPoint));
                    Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_SMALL_CLIPBOARD, -1, -1, -1 });
                }

                lifetime.ThrowIfCancellationRequested();
                DragDrop.IsDropping = false;
                DragDrop.IsDragging = false;
                DragDrop.DragMachine = (ID)1;

                if (clientPushData)
                {
                    Clipboard.ReceiveAndProcessClipboardData(remoteEndPoint, stream, $"{postAction}", lifetime);
                }
                else
                {
                    SendClipboardData(stream);
                }
            }
            catch (Exception e) when (Clipboard.IsConnectionCancellation(e, lifetime))
            {
                Logger.LogDebug("Clipboard connection canceled.");
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
        }

        internal void SendClipboardData(AuthenticatedStream ecStream)
        {
            if (Common.RunWithNoAdminRight && Setting.Values.OneWayClipboardMode)
            {
                return;
            }

            byte[] header = new byte[1024];
            string headerString = string.Empty;
            if (Clipboard.TryAcquireLastDragDropFile(
                out string lastDragDropFile,
                out LocalPathLease pathLease,
                out bool isDirectory,
                out bool requiresLease))
            {
                string leaseValidationHeader = null;
                if (requiresLease)
                {
                    if (!LocalPathLease.TryCreate(lastDragDropFile, out pathLease))
                    {
                        leaseValidationHeader = $"{0}*{lastDragDropFile} not found or unavailable!";
                    }
                    else if (pathLease.IsDirectory)
                    {
                        pathLease.Dispose();
                        pathLease = null;
                        leaseValidationHeader = $"{0}*{lastDragDropFile} - Folder is not supported, zip it first!";
                    }
                    else if (!Clipboard.IsClipboardFileSizeSupported(pathLease.Length))
                    {
                        pathLease.Dispose();
                        pathLease = null;
                        leaseValidationHeader = $"{0}*{lastDragDropFile} - File too big (greater than 100MB), please drag and drop the file instead!";
                    }
                }

                using (pathLease)
                {
                    string fileName = null;
                    FileStream leasedFileStream = null;

                    try
                    {
                        if (leaseValidationHeader != null)
                        {
                            headerString = leaseValidationHeader;
                        }
                        else if (isDirectory)
                        {
                            headerString = $"{0}*{lastDragDropFile} - Folder is not supported, zip it first!";
                        }
                        else if (pathLease != null)
                        {
                            if (pathLease.IsDirectory)
                            {
                                headerString = $"{0}*{lastDragDropFile} - Folder is not supported, zip it first!";
                            }
                            else if (!Launch.ImpersonateLoggedOnUserAndDoSomething(() =>
                            {
                                try
                                {
                                    leasedFileStream = pathLease.OpenReadStream(Common.NETWORK_STREAM_BUF_SIZE);
                                }
                                catch (Exception e)
                                {
                                    Logger.Log(e);
                                }
                            })
                                || leasedFileStream == null)
                            {
                                return;
                            }
                            else
                            {
                                headerString = $"{leasedFileStream.Length}*{lastDragDropFile}";
                            }
                        }
                        else
                        {
                            if (!Launch.ImpersonateLoggedOnUserAndDoSomething(() =>
                            {
                                if (lastDragDropFile.Contains("- File too big"))
                                {
                                    headerString = $"{0}*{lastDragDropFile}";
                                }
                                else if (!File.Exists(lastDragDropFile))
                                {
                                    headerString = Directory.Exists(lastDragDropFile)
                                        ? $"{0}*{lastDragDropFile} - Folder is not supported, zip it first!"
                                        : $"{0}*{lastDragDropFile} not found!";
                                }
                                else
                                {
                                    fileName = lastDragDropFile;
                                    headerString = $"{new FileInfo(fileName).Length}*{fileName}";
                                }
                            }))
                            {
                                return;
                            }
                        }

                        Common.GetBytesU(headerString).CopyTo(header, 0);

                        ecStream.Write(header, 0, header.Length);

                        SendClipboardFilePayload(ecStream, leasedFileStream, fileName, ConnectionLifetime);
                    }
                    catch (IOException e)
                    {
                        string log = $"{nameof(SendClipboardData)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                        Logger.Log(log);
                    }
                    catch (SocketException e)
                    {
                        string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the connection is closed by the remote host.";
                        Logger.Log(log);
                    }
                    catch (ObjectDisposedException e)
                    {
                        string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the socket is disposed by a machine switch for ex..";
                        Logger.Log(log);
                    }
                    finally
                    {
                        leasedFileStream?.Dispose();
                        Clipboard.CompleteLastDragDropFileSend(pathLease);
                    }
                }
            }
            else if (!Clipboard.IsClipboardDataImage && Clipboard.LastClipboardData != null)
            {
                try
                {
                    byte[] data = Clipboard.LastClipboardData;

                    headerString = $"{data.Length}*{"text"}";
                    Common.GetBytesU(headerString).CopyTo(header, 0);

                    if (data != null)
                    {
                        ecStream.Write(header, 0, header.Length);
                        SendClipboardMemoryPayload(ecStream, data, ConnectionLifetime);
                    }
                }
                catch (IOException e)
                {
                    string log = $"{nameof(SendClipboardData)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                    Logger.Log(log);
                }
                catch (SocketException e)
                {
                    string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the connection is closed by the remote host.";
                    Logger.Log(log);
                }
                catch (ObjectDisposedException e)
                {
                    string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the socket is disposed by a machine switch for ex..";
                    Logger.Log(log);
                }
            }
            else if (Clipboard.LastClipboardData != null && Clipboard.LastClipboardData.Length > 0)
            {
                byte[] data = Clipboard.LastClipboardData;

                headerString = $"{data.Length}*{"image"}";
                Common.GetBytesU(headerString).CopyTo(header, 0);
                try
                {
                    ecStream.Write(header, 0, header.Length);
                    SendClipboardMemoryPayload(ecStream, data, ConnectionLifetime);
                }
                catch (IOException e)
                {
                    string log = $"{nameof(SendClipboardData)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                    Logger.Log(log);
                }
                catch (SocketException e)
                {
                    string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the connection is closed by the remote host.";
                    Logger.Log(log);
                }
                catch (ObjectDisposedException e)
                {
                    string log = $"{nameof(SendClipboardData)}: {e.GetType()}/{e.Message}. This is expected when the socket is disposed by a machine switch for ex..";
                    Logger.Log(log);
                }
            }
            else
            {
                Logger.Log("No data available in clipboard or LastDragDropFile!");
            }
        }

        internal static void SendClipboardFilePayload(AuthenticatedStream ecStream, Stream leasedFileStream, string fileName, CancellationToken lifetime = default)
        {
            // A diagnostic-only header must not authenticate as a successful empty file.
            bool sent = leasedFileStream != null
                ? SendFileEx(ecStream, leasedFileStream, lifetime)
                : !string.IsNullOrEmpty(fileName) && SendFile(ecStream, fileName, lifetime);
            if (sent)
            {
                ecStream.CompleteWriting();
                Logger.LogDebug("Clipboard file write completed.");
            }
        }

        private static bool SendFileEx(AuthenticatedStream ecStream, string fileName, CancellationToken lifetime)
        {
            try
            {
                using FileStream fileStream = File.OpenRead(fileName);
                return SendFileEx(ecStream, fileStream, lifetime);
            }
            catch (Exception e)
            {
                return HandleSendFileException(e);
            }
        }

        private static bool SendFileEx(AuthenticatedStream ecStream, Stream fileStream, CancellationToken lifetime)
        {
            try
            {
                WriteClipboardPayload(ecStream, fileStream);
                return true;
            }
            catch (Exception e) when (Clipboard.IsConnectionCancellation(e, lifetime))
            {
                Logger.LogDebug("Clipboard file write canceled.");
                return false;
            }
            catch (Exception e)
            {
                return HandleSendFileException(e);
            }
        }

        private static bool HandleSendFileException(Exception e)
        {
            if (e is IOException)
            {
                string log = $"{nameof(SendFileEx)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                Logger.Log(log);
            }
            else
            {
                Logger.Log(e);
            }

            Common.ShowToolTip(e.Message, 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: Logger.FormatException(e));
            return false;
        }

        private static bool SendFile(AuthenticatedStream ecStream, string fileName, CancellationToken lifetime)
        {
            bool r = false;

            if (Common.RunOnLogonDesktop || Common.RunOnScrSaverDesktop)
            {
                if (fileName.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\" + Common.BinaryName + @"\ScreenCaptures\", StringComparison.CurrentCultureIgnoreCase))
                {
                    r = SendFileEx(ecStream, fileName, lifetime);
                }
            }
            else
            {
                _ = Launch.ImpersonateLoggedOnUserAndDoSomething(() => { r = SendFileEx(ecStream, fileName, lifetime); });
            }

            return r;
        }

        private static void WriteClipboardPayload(AuthenticatedStream destination, Stream source)
        {
            byte[] buffer = new byte[Common.NETWORK_STREAM_BUF_SIZE];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                destination.Write(buffer, 0, read);
            }
        }

        internal static void SendClipboardMemoryPayload(AuthenticatedStream ecStream, byte[] data, CancellationToken lifetime = default)
        {
            try
            {
                ecStream.Write(data);
            }
            catch (Exception e) when (Clipboard.IsConnectionCancellation(e, lifetime))
            {
                Logger.LogDebug("Clipboard data write canceled.");
                return;
            }
            catch (Exception e)
            {
                if (e is IOException)
                {
                    string log = $"{nameof(SendClipboardMemoryPayload)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                    Logger.Log(log);
                }
                else
                {
                    Logger.Log(e);
                }

                Common.ShowToolTip(e.Message, 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: Logger.FormatException(e));
                return;
            }

            ecStream.CompleteWriting();
            Logger.LogDebug("Clipboard data write completed: " + data.Length.ToString(CultureInfo.InvariantCulture));
        }

        private TcpSk AddTcpSocket(bool isClient, Socket s, SocketStatus status, string machineName)
        {
            Common.CloseAnUnusedSocket();
            TcpSk tcp = new(isClient, s, status, machineName);

            lock (TcpSocketsLock)
            {
#if ENABLE_LEGACY_DOS_PROTECTION
                PreventDoS(TcpSockets);
#endif
                TcpSockets.Add(tcp);
            }

            return tcp;
        }

        private TcpSk AddTcpSocket(bool isClient, Socket s, SocketStatus status, string machineName, IPAddress ip)
        {
            Common.CloseAnUnusedSocket();
            TcpSk tcp = new(isClient, s, status, machineName, ip);

            lock (TcpSocketsLock)
            {
#if ENABLE_LEGACY_DOS_PROTECTION
                PreventDoS(TcpSockets);
#endif
                TcpSockets.Add(tcp);
            }

            return tcp;
        }

        private void UpdateTcpSockets(TcpSk tcp, SocketStatus status)
        {
            if (status == SocketStatus.InvalidKey)
            {
                InvalidKeyFound = true;
                if (tcp.IsClient)
                {
                    // Retire closes the failed socket first. Keep its outgoing
                    // bad-key result visible instead of sweeping it as ForceClosed.
                    tcp.Status = SocketStatus.InvalidKey;
                }
            }

            InvalidKeyFoundOnClientSocket = tcp.IsClient && InvalidKeyFound;

            try
            {
                lock (TcpSocketsLock)
                {
                    if (TcpSockets != null)
                    {
                        if (status == SocketStatus.Connected && tcp.IsClient)
                        {
                            List<TcpSk> tobeRemovedSockets = TcpSockets;

                            if (tcp.MachineId == Setting.Values.MachineId)
                            {
                                tcp = null;
                                Setting.Values.MachineId = Encryption.Ran.Next();
                                InitAndCleanup.UpdateMachineTimeAndID();
                                InitAndCleanup.PleaseReopenSocket = InitAndCleanup.REOPEN_WHEN_HOTKEY;

                                Logger.TelemetryLogTrace("MachineID conflict.", SeverityLevel.Information);
                            }
                            else
                            {
                                // Keep the first connected one.
                                tobeRemovedSockets = TcpSockets.Where(item => item.IsClient && !ReferenceEquals(item, tcp) && item.MachineName.Equals(tcp.MachineName, StringComparison.OrdinalIgnoreCase)).ToList();
                            }

                            foreach (TcpSk t in tobeRemovedSockets)
                            {
                                t.Status = SocketStatus.ForceClosed;
                                Logger.LogDebug($"Closing duplicated socket {Logger.MaskName(t.MachineName)}: {Logger.MaskAddress(t.Address)}");
                            }
                        }

                        List<TcpSk> toBeRemoved = new();

                        foreach (TcpSk t in TcpSockets)
                        {
                            if (t.Status is SocketStatus.Error or
                                SocketStatus.ForceClosed or

                                // SocketStatus.InvalidKey or
                                SocketStatus.NA or
                                SocketStatus.Timeout or
                                SocketStatus.SendError)
                            {
                                try
                                {
                                    if (t.BackingSocket != null)
                                    {
                                        t.MachineName = "$*NotUsed*$";
                                        t.Status = t.Status >= 0 ? 0 : t.Status - 1; // If error closing, the socket will be closed again at SocketStuff.Close().
                                        t.BackingSocket.Close();
                                    }

                                    toBeRemoved.Add(t);
                                }
                                catch (SocketException e)
                                {
                                    string log = $"{nameof(UpdateTcpSockets)}: {e.GetType()}/{e.Message}. This is expected when the connection is closed by the remote host.";
                                    Logger.Log(log);
                                }
                                catch (ObjectDisposedException e)
                                {
                                    string log = $"{nameof(UpdateTcpSockets)}: {e.GetType()}/{e.Message}. This is expected when the socket is disposed by a machine switch for ex..";
                                    Logger.Log(log);
                                }
                            }
                        }

                        if (tcp != null)
                        {
                            tcp.Status = status;

                            if (status == SocketStatus.Connected)
                            {
                                // Update the socket's machine name based on its corresponding client/server socket.
                                foreach (TcpSk t in TcpSockets)
                                {
                                    if (t.MachineId == tcp.MachineId && t.IsClient != tcp.IsClient)
                                    {
                                        if ((string.IsNullOrEmpty(tcp.MachineName) || tcp.MachineName.Contains('.') || tcp.MachineName.Contains(':'))
                                            && !(string.IsNullOrEmpty(t.MachineName) || t.MachineName.Contains('.') || t.MachineName.Contains(':')))
                                        {
                                            tcp.MachineName = t.MachineName;
                                        }
                                        else if ((string.IsNullOrEmpty(t.MachineName) || t.MachineName.Contains('.') || t.MachineName.Contains(':'))
                                            && !(string.IsNullOrEmpty(tcp.MachineName) || tcp.MachineName.Contains('.') || tcp.MachineName.Contains(':')))
                                        {
                                            t.MachineName = tcp.MachineName;
                                        }
                                    }
                                }

                                if (string.IsNullOrEmpty(tcp.MachineName) || tcp.MachineName.Contains('.') || tcp.MachineName.Contains(':'))
                                {
                                    tcp.MachineName = MachineStuff.NameFromID((ID)tcp.MachineId);
                                }

                                if (string.IsNullOrEmpty(tcp.MachineName) || tcp.MachineName.Contains('.') || tcp.MachineName.Contains(':'))
                                {
                                    tcp.MachineName = Common.GetRemoteStringIP(tcp.BackingSocket);
                                }
                            }
                        }
                        else
                        {
                            Logger.Log("UpdateTcpSockets.Exception: Socket not found!");
                        }

                        foreach (TcpSk t in toBeRemoved)
                        {
                            _ = TcpSockets.Remove(t);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
        }

        private void PreventDoS(List<TcpSk> sockets)
        {
            if (sockets.Count > 100)
            {
                TcpSk tcp;

                try
                {
                    string msg = Application.ProductName + " has been terminated, too many connections.";

                    for (int i = 0; i < 10; i++)
                    {
                        tcp = sockets[i * 10];

                        if (tcp != null)
                        {
                            msg += $"\r\n{Common.MachineName}{(tcp.IsClient ? "=>" : "<=")}{tcp.MachineName}:{tcp.Status}";
                        }
                    }

                    _ = Launch.CreateLowIntegrityProcess(
                        "\"" + Path.GetDirectoryName(Application.ExecutablePath) + "\\MouseWithoutBordersHelper.exe\"",
                        "InternalError" + " \"" + msg + "\"",
                        0,
                        false,
                        0,
                        (short)ProcessWindowStyle.Hidden);
                }
                finally
                {
                    Common.MainForm.Quit(true, false);
                }
            }
        }
    }
}
