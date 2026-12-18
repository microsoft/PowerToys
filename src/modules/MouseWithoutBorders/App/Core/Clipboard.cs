// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using Microsoft.PowerToys.Telemetry;
using MouseWithoutBorders.Class;

using SystemClipboard = System.Windows.Forms.Clipboard;

// <summary>
//     Clipboard related routines.
// </summary>
// <history>
//     2008 created by Truong Do (ductdo).
//     2009-... modified by Truong Do (TruongDo).
//     2023- Included in PowerToys.
// </history>
namespace MouseWithoutBorders.Core;

internal static class Clipboard
{
    private static readonly char[] Comma = new char[] { ',' };
    private static readonly char[] Star = new char[] { '*' };
    private static readonly char[] NullSeparator = new char[] { '\0' };

    internal const uint BIG_CLIPBOARD_DATA_TIMEOUT = 30000;
    private const uint MAX_CLIPBOARD_DATA_SIZE_CAN_BE_SENT_INSTANTLY_TCP = 1024 * 1024; // 1MB
    private const uint MAX_CLIPBOARD_FILE_SIZE_CAN_BE_SENT = 100 * 1024 * 1024; // 100MB
    private const int TEXT_HEADER_SIZE = 12;
    private const int DATA_SIZE = 48;
    private const string TEXT_TYPE_SEP = "{4CFF57F7-BEDD-43d5-AE8F-27A61E886F2F}";
    private static readonly object LastDragDropFileLock = new();
    private static long lastClipboardEventTime;
    private static string lastMachineWithClipboardData;
    private static string lastDragDropFile;
    private static LocalPathLease lastDragDropFileLease;
    private static bool lastDragDropFileIsDirectory;
    private static bool lastDragDropFileRequiresLease;
    private static bool lastDragDropFileIsTransient;
    private static bool lastDragDropFileReleaseRequested;
    private static bool lastDragDropFileTransferCompleted;
    private static int lastDragDropFileActiveTransfers;
    private static long lastDragDropFileGeneration;
    private static ITimer lastDragDropFileReleaseTimer;
    private static long nextTransientDragValidationGeneration;
    private static long pendingTransientDragValidationGeneration;
    private static bool pendingTransientDragReleaseRequested;
#pragma warning disable SA1307 // Accessible fields should begin with upper-case letter
    internal static long clipboardCopiedTime;
#pragma warning restore SA1307

    internal static TimeSpan TransientLeaseReleaseTimeout { get; set; } = TimeSpan.FromSeconds(30);

    internal static ID LastIDWithClipboardData { get; set; }

    internal static string LastDragDropFile
    {
        get
        {
            lock (LastDragDropFileLock)
            {
                return Clipboard.lastDragDropFile;
            }
        }

        set => SetLastDragDropFile(value, null);
    }

    internal static bool IsClipboardFileSizeSupported(long length)
    {
        return length <= MAX_CLIPBOARD_FILE_SIZE_CAN_BE_SENT;
    }

    internal static void SetLastDragDropFile(
        string path,
        LocalPathLease lease,
        bool isDirectory = false,
        bool requiresLease = false,
        bool isTransient = false)
    {
        LocalPathLease previousLease;
        ITimer previousTimer;

        lock (LastDragDropFileLock)
        {
            previousLease = lastDragDropFileLease;
            previousTimer = lastDragDropFileReleaseTimer;
            lastDragDropFileGeneration++;
            lastDragDropFile = path;
            lastDragDropFileLease = lease;
            lastDragDropFileIsDirectory = isDirectory;
            lastDragDropFileRequiresLease = requiresLease;
            lastDragDropFileIsTransient = isTransient;
            lastDragDropFileReleaseRequested = false;
            lastDragDropFileTransferCompleted = false;
            lastDragDropFileActiveTransfers = 0;
            lastDragDropFileReleaseTimer = null;
            pendingTransientDragValidationGeneration = 0;
            pendingTransientDragReleaseRequested = false;
        }

        previousTimer?.Dispose();
        previousLease?.Dispose();
    }

    internal static long BeginTransientDragFileValidation()
    {
        lock (LastDragDropFileLock)
        {
            pendingTransientDragValidationGeneration = ++nextTransientDragValidationGeneration;
            pendingTransientDragReleaseRequested = false;
            return pendingTransientDragValidationGeneration;
        }
    }

    internal static bool TrySetValidatedTransientDragFile(
        long validationGeneration,
        string path,
        LocalPathLease lease)
    {
        LocalPathLease previousLease = null;
        ITimer previousTimer = null;

        lock (LastDragDropFileLock)
        {
            if (pendingTransientDragValidationGeneration != validationGeneration
                || pendingTransientDragReleaseRequested)
            {
                if (pendingTransientDragValidationGeneration == validationGeneration)
                {
                    pendingTransientDragValidationGeneration = 0;
                    pendingTransientDragReleaseRequested = false;
                }

                return false;
            }

            previousLease = lastDragDropFileLease;
            previousTimer = lastDragDropFileReleaseTimer;
            pendingTransientDragValidationGeneration = 0;
            pendingTransientDragReleaseRequested = false;
            lastDragDropFileGeneration++;
            lastDragDropFile = path;
            lastDragDropFileLease = lease;
            lastDragDropFileIsDirectory = false;
            lastDragDropFileRequiresLease = false;
            lastDragDropFileIsTransient = true;
            lastDragDropFileReleaseRequested = false;
            lastDragDropFileTransferCompleted = false;
            lastDragDropFileActiveTransfers = 0;
            lastDragDropFileReleaseTimer = null;
        }

        previousTimer?.Dispose();
        previousLease?.Dispose();
        return true;
    }

    internal static void CancelTransientDragFileValidation(long validationGeneration)
    {
        lock (LastDragDropFileLock)
        {
            if (pendingTransientDragValidationGeneration == validationGeneration)
            {
                pendingTransientDragValidationGeneration = 0;
                pendingTransientDragReleaseRequested = false;
            }
        }
    }

    internal static bool TryAcquireLastDragDropFile(
        out string path,
        out LocalPathLease lease,
        out bool isDirectory,
        out bool requiresLease)
    {
        lock (LastDragDropFileLock)
        {
            path = lastDragDropFile;
            lease = lastDragDropFileLease?.Acquire();
            isDirectory = lastDragDropFileIsDirectory;
            requiresLease = lastDragDropFileRequiresLease;

            if (lease != null && lastDragDropFileIsTransient)
            {
                lastDragDropFileActiveTransfers++;
            }
        }

        return path != null;
    }

    internal static void RequestLastDragDropFileReleaseAfterSend() =>
        RequestLastDragDropFileReleaseAfterSend(TimeProvider.System);

    internal static void RequestLastDragDropFileReleaseAfterSend(TimeProvider timeProvider)
    {
        LocalPathLease ownerLeaseToRelease = null;
        ITimer timerToDispose = null;

        lock (LastDragDropFileLock)
        {
            if (pendingTransientDragValidationGeneration != 0)
            {
                pendingTransientDragReleaseRequested = true;
            }

            if (!lastDragDropFileIsTransient)
            {
                return;
            }

            lastDragDropFileReleaseRequested = true;
            if (lastDragDropFileTransferCompleted && lastDragDropFileActiveTransfers == 0)
            {
                ownerLeaseToRelease = ClearLastDragDropFileLocked(out timerToDispose);
            }
            else if (lastDragDropFileReleaseTimer == null)
            {
                long generation = lastDragDropFileGeneration;
                lastDragDropFileReleaseTimer = timeProvider.CreateTimer(
                    ReleaseExpiredTransientDragFile,
                    generation,
                    TransientLeaseReleaseTimeout,
                    Timeout.InfiniteTimeSpan);
            }
        }

        timerToDispose?.Dispose();
        ownerLeaseToRelease?.Dispose();
    }

    internal static void CompleteLastDragDropFileSend(LocalPathLease lease)
    {
        if (lease == null)
        {
            return;
        }

        LocalPathLease ownerLeaseToRelease = null;
        ITimer timerToDispose = null;

        lock (LastDragDropFileLock)
        {
            if (!lastDragDropFileIsTransient
                || !ReferenceEquals(lastDragDropFileLease, lease)
                || lastDragDropFileActiveTransfers == 0)
            {
                return;
            }

            lastDragDropFileActiveTransfers--;
            lastDragDropFileTransferCompleted = true;
            if (lastDragDropFileReleaseRequested && lastDragDropFileActiveTransfers == 0)
            {
                ownerLeaseToRelease = ClearLastDragDropFileLocked(out timerToDispose);
            }
        }

        timerToDispose?.Dispose();
        ownerLeaseToRelease?.Dispose();
    }

    private static void ReleaseExpiredTransientDragFile(object state)
    {
        long generation = (long)state;
        LocalPathLease ownerLeaseToRelease = null;
        ITimer timerToDispose = null;

        lock (LastDragDropFileLock)
        {
            if (generation == lastDragDropFileGeneration
                && lastDragDropFileIsTransient
                && lastDragDropFileReleaseRequested
                && lastDragDropFileActiveTransfers == 0)
            {
                ownerLeaseToRelease = ClearLastDragDropFileLocked(out timerToDispose);
            }
        }

        timerToDispose?.Dispose();
        ownerLeaseToRelease?.Dispose();
    }

    private static LocalPathLease ClearLastDragDropFileLocked(out ITimer timer)
    {
        LocalPathLease ownerLease = lastDragDropFileLease;
        timer = lastDragDropFileReleaseTimer;
        lastDragDropFile = null;
        lastDragDropFileLease = null;
        lastDragDropFileIsDirectory = false;
        lastDragDropFileRequiresLease = false;
        lastDragDropFileIsTransient = false;
        lastDragDropFileReleaseRequested = false;
        lastDragDropFileTransferCompleted = false;
        lastDragDropFileActiveTransfers = 0;
        lastDragDropFileReleaseTimer = null;
        return ownerLease;
    }

    internal static string LastMachineWithClipboardData
    {
        get => Clipboard.lastMachineWithClipboardData;
        set => Clipboard.lastMachineWithClipboardData = value;
    }

    private static long LastClipboardEventTime
    {
        get => Clipboard.lastClipboardEventTime;
        set => Clipboard.lastClipboardEventTime = value;
    }

    private static IntPtr NextClipboardViewer { get; set; }

    internal static bool IsClipboardDataImage { get; private set; }

    internal static byte[] LastClipboardData { get; private set; }

    private static object lastClipboardObject = string.Empty;

    internal static bool HasSwitchedMachineSinceLastCopy { get; set; }

    internal static bool CheckClipboardEx(ByteArrayOrString data, bool isFilePath)
    {
        Logger.LogDebug($"{nameof(CheckClipboardEx)}: ShareClipboard = {Setting.Values.ShareClipboard}, TransferFile = {Setting.Values.TransferFile}, data = {data}.");
        Logger.LogDebug($"{nameof(CheckClipboardEx)}: {nameof(Setting.Values.OneWayClipboardMode)} = {Setting.Values.OneWayClipboardMode}.");

        if (!Setting.Values.ShareClipboard)
        {
            return false;
        }

        if (Common.RunWithNoAdminRight && Setting.Values.OneWayClipboardMode)
        {
            return false;
        }

        if (Common.GetTick() - LastClipboardEventTime < 1000)
        {
            Logger.LogDebug("GetTick() - lastClipboardEventTime < 1000");
            LastClipboardEventTime = Common.GetTick();
            return false;
        }

        LastClipboardEventTime = Common.GetTick();

        try
        {
            IsClipboardDataImage = false;
            LastClipboardData = null;
            LastDragDropFile = null;
            GC.Collect();

            string stringData = null;
            byte[] byteData = null;

            if (data.IsByteArray)
            {
                byteData = data.GetByteArray();
            }
            else
            {
                stringData = data.GetString();
            }

            if (stringData != null)
            {
                if (!HasSwitchedMachineSinceLastCopy)
                {
                    if (lastClipboardObject is string lastStringData && lastStringData.Equals(stringData, StringComparison.OrdinalIgnoreCase))
                    {
                        Logger.LogDebug("CheckClipboardEx: Same string data.");
                        return false;
                    }
                }

                HasSwitchedMachineSinceLastCopy = false;

                if (isFilePath)
                {
                    Logger.LogDebug("Clipboard contains FileDropList");

                    if (!Setting.Values.TransferFile)
                    {
                        Logger.LogDebug("TransferFile option is unchecked.");
                        return false;
                    }

                    string filePath = stringData;
                    if (!LocalPathLease.TryCreate(filePath, out LocalPathLease lease))
                    {
                        Logger.Log("CheckClipboardEx: Rejected non-local or unstable path: " + filePath);
                    }
                    else if (!lease.IsDirectory && lease.Length <= MAX_CLIPBOARD_FILE_SIZE_CAN_BE_SENT)
                    {
                        Logger.LogDebug("Clipboard contains: " + filePath);
                        lease.Dispose();
                        SetLastDragDropFile(filePath, null, requiresLease: true);
                        Common.SendClipboardBeat();
                        Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_BIG_CLIPBOARD, -1, Common.ICON_BIG_CLIPBOARD, -1 });
                    }
                    else
                    {
                        if (lease.IsDirectory)
                        {
                            Logger.LogDebug("Clipboard contains a directory: " + filePath);
                            lease.Dispose();
                            SetLastDragDropFile(filePath, null, isDirectory: true);
                            Common.SendClipboardBeat();
                        }
                        else
                        {
                            lease.Dispose();
                            LastDragDropFile = filePath + " - File too big (greater than 100MB), please drag and drop the file instead!";
                            Common.SendClipboardBeat();
                            Logger.Log("Clipboard: File too big: " + filePath);
                        }

                        Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
                    }
                }
                else
                {
                    byte[] texts = Common.GetBytesU(stringData);

                    using MemoryStream ms = new();
                    using (DeflateStream s = new(ms, CompressionMode.Compress, true))
                    {
                        s.Write(texts, 0, texts.Length);
                    }

                    Logger.LogDebug("Plain/Zip = " + texts.Length.ToString(CultureInfo.CurrentCulture) + "/" +
                        ms.Length.ToString(CultureInfo.CurrentCulture));

                    LastClipboardData = ms.GetBuffer();
                }
            }
            else if (byteData != null)
            {
                if (!HasSwitchedMachineSinceLastCopy)
                {
                    if (lastClipboardObject is byte[] lastByteData && Enumerable.SequenceEqual(lastByteData, byteData))
                    {
                        Logger.LogDebug("CheckClipboardEx: Same byte[] data.");
                        return false;
                    }
                }

                HasSwitchedMachineSinceLastCopy = false;

                Logger.LogDebug("Clipboard contains image");
                IsClipboardDataImage = true;
                LastClipboardData = byteData;
            }
            else
            {
                Logger.LogDebug("*** Clipboard contains something else!");
                return false;
            }

            lastClipboardObject = data;

            if (LastClipboardData != null && LastClipboardData.Length > 0)
            {
                if (LastClipboardData.Length > MAX_CLIPBOARD_DATA_SIZE_CAN_BE_SENT_INSTANTLY_TCP)
                {
                    Common.SendClipboardBeat();
                    Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_BIG_CLIPBOARD, -1, Common.ICON_BIG_CLIPBOARD, -1 });
                }
                else
                {
                    Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_SMALL_CLIPBOARD, -1, -1, -1 });
                    SendClipboardDataUsingTCP(LastClipboardData, IsClipboardDataImage);
                }

                return true;
            }
        }
        catch (Exception e)
        {
            Logger.Log(e);
        }

        return false;
    }

    private static void SendClipboardDataUsingTCP(byte[] bytes, bool image)
    {
        if (Common.Sk == null)
        {
            return;
        }

        new Task(() =>
        {
            // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
            // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
            using var asyncFlowControl = ExecutionContext.SuppressFlow();

            System.Threading.Thread thread = Thread.CurrentThread;
            thread.Name = $"{nameof(SendClipboardDataUsingTCP)}.{thread.ManagedThreadId}";
            Thread.UpdateThreads(thread);
            int l = bytes.Length;
            int index = 0;
            int len;
            DATA package = new();
            byte[] buf = new byte[Package.PACKAGE_SIZE_EX];
            int dataStart = Package.PACKAGE_SIZE_EX - DATA_SIZE;

            while (true)
            {
                if ((index + DATA_SIZE) > l)
                {
                    len = l - index;
                    Array.Clear(buf, 0, Package.PACKAGE_SIZE_EX);
                }
                else
                {
                    len = DATA_SIZE;
                }

                Array.Copy(bytes, index, buf, dataStart, len);
                package.Bytes = buf;

                package.Type = image ? PackageType.ClipboardImage : PackageType.ClipboardText;
                package.Des = ID.ALL;
                Common.SkSend(package, (uint)Common.MachineID);

                index += DATA_SIZE;
                if (index >= l)
                {
                    break;
                }
            }

            package.Type = PackageType.ClipboardDataEnd;
            package.Des = ID.ALL;
            Common.SkSend(package, (uint)Common.MachineID);
        }).Start();
    }

    internal static void ReceiveClipboardDataUsingTCP(DATA data, bool image, TcpSk tcp)
    {
        try
        {
            if (Common.Sk == null || Common.RunOnLogonDesktop || Common.RunOnScrSaverDesktop)
            {
                return;
            }

            MemoryStream m = new();
            int dataStart = Package.PACKAGE_SIZE_EX - DATA_SIZE;
            m.Write(data.Bytes, dataStart, DATA_SIZE);
            int unexpectedCount = 0;

            bool done = false;
            do
            {
                data = SocketStuff.TcpReceiveData(tcp, out int err);

                switch (data.Type)
                {
                    case PackageType.ClipboardImage:
                    case PackageType.ClipboardText:
                        m.Write(data.Bytes, dataStart, DATA_SIZE);
                        break;

                    case PackageType.ClipboardDataEnd:
                        done = true;
                        break;

                    default:
                        Receiver.ProcessPackage(data, tcp);
                        if (++unexpectedCount > 100)
                        {
                            Logger.Log("ReceiveClipboardDataUsingTCP: unexpectedCount > 100!");
                            done = true;
                        }

                        break;
                }
            }
            while (!done);

            LastClipboardEventTime = Common.GetTick();

            if (image)
            {
                Image im = Image.FromStream(m);
                Clipboard.SetImage(im);
                LastClipboardEventTime = Common.GetTick();
            }
            else
            {
                Clipboard.SetClipboardData(m.GetBuffer());
                LastClipboardEventTime = Common.GetTick();
            }

            m.Dispose();

            Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_SMALL_CLIPBOARD, -1, Common.ICON_SMALL_CLIPBOARD, -1 });
        }
        catch (Exception e)
        {
            Logger.Log("ReceiveClipboardDataUsingTCP: " + Logger.FormatException(e));
        }
    }

    private static readonly SemaphoreSlim ClipboardReceiveGate = new(initialCount: 1, maxCount: 1);

    internal static void GetRemoteClipboard(string postAction)
    {
        if (!Common.RunOnLogonDesktop && !Common.RunOnScrSaverDesktop)
        {
            if (Clipboard.LastMachineWithClipboardData == null ||
                Clipboard.LastMachineWithClipboardData.Length < 1)
            {
                return;
            }

            new Task(() =>
            {
                // SuppressFlow fixes an issue on service mode, where the helper process can't get enough permissions to be started again.
                // More details can be found on: https://github.com/microsoft/PowerToys/pull/36892
                using var asyncFlowControl = ExecutionContext.SuppressFlow();

                System.Threading.Thread thread = Thread.CurrentThread;
                thread.Name = $"{nameof(ConnectAndGetData)}.{thread.ManagedThreadId}";
                Thread.UpdateThreads(thread);
                ConnectAndGetData(postAction);
            }).Start();
        }
    }

    private static void ConnectAndGetData(object postAction)
    {
        SocketStuff owner = Common.Sk;
        if (owner == null)
        {
            Logger.Log("ConnectAndGetData: Sk == null!");
            return;
        }

        string remoteMachine;
        TcpClient clipboardTcpClient = null;
        string postAct = (string)postAction;

        Logger.LogDebug("ConnectAndGetData.postAction: " + postAct);

        ClipboardPostAction clipboardPostAct = postAct.Contains("mspaint,") ? ClipboardPostAction.Mspaint
            : postAct.Equals("desktop", StringComparison.OrdinalIgnoreCase) ? ClipboardPostAction.Desktop
            : ClipboardPostAction.Other;

        try
        {
            remoteMachine = postAct.Contains("mspaint,") ? postAct.Split(Comma)[1] : Clipboard.LastMachineWithClipboardData;

            remoteMachine = remoteMachine.Trim();

            owner.ConnectionLifetime.ThrowIfCancellationRequested();
            if (!Common.IsConnectedByAClientSocketTo(remoteMachine, owner))
            {
                owner.ConnectionLifetime.ThrowIfCancellationRequested();
                Logger.Log($"No potential inbound connection from {Logger.MaskName(Common.MachineName)} to {Logger.MaskName(remoteMachine)}, ask for a push back instead.");
                ID machineId = MachineStuff.MachinePool.ResolveID(remoteMachine);

                if (machineId != ID.NONE)
                {
                    Common.SkSend(
                        new DATA()
                        {
                            Type = PackageType.ClipboardAsk,
                            Des = machineId,
                            MachineName = Common.MachineName,
                            PostAction = clipboardPostAct,
                        },
                        null,
                        owner);
                }
                else
                {
                    Logger.Log($"Unable to resolve {Logger.MaskName(remoteMachine)} to its long IP.");
                }

                return;
            }

            Common.ShowToolTip("Connecting to " + remoteMachine, 2000, ToolTipIcon.Info, Setting.Values.ShowClipNetStatus, logText: "Connecting to " + Logger.MaskName(remoteMachine));

            clipboardTcpClient = ConnectToRemoteClipboardSocket(remoteMachine, owner);
        }
        catch (Exception e) when (IsConnectionCancellation(e, owner.ConnectionLifetime))
        {
            Logger.LogDebug("Clipboard connection canceled.");
            return;
        }
        catch (ThreadAbortException)
        {
            Logger.Log("The current thread is being aborted (1).");
            if (clipboardTcpClient != null && clipboardTcpClient.Connected)
            {
                clipboardTcpClient.Client.Close();
            }

            return;
        }
        catch (Exception e)
        {
            Logger.Log(e);
            Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
            {
                Common.ICON_BIG_CLIPBOARD,
                -1, Common.ICON_BIG_CLIPBOARD, -1,
            });
            Common.ShowToolTip(e.Message, 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: Logger.FormatException(e));
            return;
        }

        bool clientPushData = false;

        Socket socket = clipboardTcpClient.Client;
        using (clipboardTcpClient)
        using (owner.ConnectionLifetime.Register(static state => ((Socket)state).Dispose(), socket))
        using (AuthenticatedStream stream = ShakeHand(ref remoteMachine, socket, isClient: true, ref clientPushData, ref clipboardPostAct, owner))
        {
            if (stream != null && !owner.ConnectionLifetime.IsCancellationRequested)
            {
                ReceiveAndProcessClipboardData(remoteMachine, stream, postAct, owner.ConnectionLifetime);
            }
        }
    }

    internal static void ReceiveAndProcessClipboardData(string remoteMachine, AuthenticatedStream stream, string postAct, CancellationToken lifetime)
    {
        if (!ExecuteClipboardReceive(
                () => ReceiveAndProcessClipboardDataCore(remoteMachine, stream, postAct, lifetime),
                waitMilliseconds: 3000))
        {
            Logger.Log("Rejecting clipboard transfer because the previous transfer is still active.");
        }
    }

    private static void ReceiveAndProcessClipboardDataCore(string remoteMachine, AuthenticatedStream stream, string postAct, CancellationToken lifetime)
    {
        ReceivedDestinationFile destinationFile = null;
        Stream m = null;

        void CloseDestinationFile()
        {
            destinationFile?.Dispose();
            destinationFile = null;
            m?.Close();
            m = null;
        }

        void DeleteDestinationFile(string path)
        {
            try
            {
                bool success;
                if (Common.RunOnLogonDesktop || Common.RunOnScrSaverDesktop)
                {
                    File.Delete(path);
                    success = true;
                }
                else
                {
                    success = Launch.ImpersonateLoggedOnUserAndDoSomething(() => File.Delete(path));
                }

                if (!success)
                {
                    Logger.Log($"Could not delete incomplete destination file: {path}");
                }
            }
            catch (Exception e)
            {
                Logger.Log(e);
            }
        }

        void CommitDestinationFile(string sourcePath, string destinationPath)
        {
            bool success;
            if (Common.RunOnLogonDesktop || Common.RunOnScrSaverDesktop)
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                success = true;
            }
            else
            {
                success = Launch.ImpersonateLoggedOnUserAndDoSomething(() => File.Move(sourcePath, destinationPath, overwrite: true));
            }

            if (!success)
            {
                throw new IOException($"Could not replace destination file: {destinationPath}");
            }
        }

        void CreateDestinationFile(string path)
        {
            destinationFile = new ReceivedDestinationFile(path, DeleteDestinationFile, CommitDestinationFile);
            m = destinationFile.Stream;
        }

        try
        {
            byte[] header = new byte[1024];
            string fileName = null;
            string tempFile = "data", savingFolder = string.Empty;
            Common.ToggleIconsIndex = 0;
            int rv;

            if ((rv = stream.ReadEx(header, 0, header.Length)) < header.Length)
            {
                Logger.Log("Reading header failed: " + rv.ToString(CultureInfo.CurrentCulture));
                Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
                {
                    Common.ICON_BIG_CLIPBOARD,
                    -1, -1, -1,
                });
                return;
            }

            fileName = Common.GetStringU(header).Replace("\0", string.Empty);
            Logger.LogDebug("Header: " + fileName);
            string[] headers = fileName.Split(Star);

            if (headers.Length < 2 || !long.TryParse(headers[0], out long dataSize) || dataSize < 0)
            {
                Logger.Log(string.Format(
                    CultureInfo.CurrentCulture,
                    "Reading header failed: {0}:{1}",
                    headers.Length,
                    fileName));
                Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
                {
                    Common.ICON_BIG_CLIPBOARD,
                    -1, -1, -1,
                });
                return;
            }

            fileName = headers[1];

            Logger.LogDebug(string.Format(
                CultureInfo.CurrentCulture,
                "Receiving {0}:{1} from {2}...",
                Path.GetFileName(fileName),
                dataSize,
                remoteMachine));
            Common.ShowToolTip(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "Receiving {0} from {1}...",
                    Path.GetFileName(fileName),
                    remoteMachine),
                5000,
                ToolTipIcon.Info,
                Setting.Values.ShowClipNetStatus);
            if (fileName.StartsWith("image", StringComparison.CurrentCultureIgnoreCase) ||
                fileName.StartsWith("text", StringComparison.CurrentCultureIgnoreCase))
            {
                m = new MemoryStream();
            }
            else
            {
                // Create received files in the same context that the destination folder is created
                // in. For per-user storage (the user's Desktop) that means as the logged-on user, so
                // the file ends up owned by that user and inherits the folder's permissions. On the
                // logon/screen-saver desktop the storage lives under Program Files where there is no
                // interactive user to impersonate, so create the file directly.
                bool TryCreateDestinationFile(string path)
                {
                    CloseDestinationFile();

                    bool success = false;
                    try
                    {
                        if (Common.RunOnLogonDesktop || Common.RunOnScrSaverDesktop)
                        {
                            CreateDestinationFile(path);
                            success = true;
                        }
                        else
                        {
                            success = Launch.ImpersonateLoggedOnUserAndDoSomething(() =>
                            {
                                CreateDestinationFile(path);
                            });
                        }

                        if (!success || m == null)
                        {
                            CloseDestinationFile();
                            Logger.Log(string.Format(
                                CultureInfo.CurrentCulture,
                                "Could not create destination file: {0}",
                                path));
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Log(e);
                        CloseDestinationFile();
                    }

                    return success && m != null;
                }

                if (postAct.Equals("desktop", StringComparison.OrdinalIgnoreCase))
                {
                    // Create the folder and open the file in a single impersonated scope so both
                    // are owned by the logged-on user. This branch always targets the user's Desktop.
                    CloseDestinationFile();
                    bool success = false;
                    try
                    {
                        success = Launch.ImpersonateLoggedOnUserAndDoSomething(() =>
                        {
                            savingFolder = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + "\\MouseWithoutBorders\\";
                            tempFile = savingFolder + Path.GetFileName(fileName);

                            if (!Directory.Exists(savingFolder))
                            {
                                _ = Directory.CreateDirectory(savingFolder);
                            }

                            CreateDestinationFile(tempFile);
                        });
                    }
                    catch (Exception e)
                    {
                        Logger.Log(e);
                        CloseDestinationFile();
                    }

                    if (!success || m == null)
                    {
                        CloseDestinationFile();
                        string destinationPath = tempFile.Equals("data", StringComparison.Ordinal)
                            ? Path.GetFileName(fileName)
                            : tempFile;
                        Logger.Log(string.Format(
                            CultureInfo.CurrentCulture,
                            "Could not create desktop destination file while impersonating the logged-on user: {0}",
                            destinationPath));
                        Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
                        Common.ShowToolTip("Could not create the destination file.", 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
                        return;
                    }
                }
                else if (postAct.Contains("mspaint"))
                {
                    tempFile = Common.GetMyStorageDir() + @"ScreenCapture-" +
                        remoteMachine + ".png";
                    if (!TryCreateDestinationFile(tempFile))
                    {
                        Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
                        Common.ShowToolTip("Could not create the destination file.", 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
                        return;
                    }
                }
                else
                {
                    tempFile = Common.GetMyStorageDir();
                    tempFile += Path.GetFileName(fileName);
                    if (!TryCreateDestinationFile(tempFile))
                    {
                        Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
                        Common.ShowToolTip("Could not create the destination file.", 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
                        return;
                    }
                }

                Logger.Log("==> " + tempFile);
            }

            Common.ShowToolTip(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "Receiving {0} from {1}...",
                    Path.GetFileName(fileName),
                    remoteMachine),
                5000,
                ToolTipIcon.Info,
                Setting.Values.ShowClipNetStatus);

            void ReportProgress()
            {
                if (Common.ToggleIcons == null)
                {
                    Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
                    {
                                Common.ICON_SMALL_CLIPBOARD,
                                -1, Common.ICON_SMALL_CLIPBOARD, -1,
                    });
                }

                string text = string.Format(CultureInfo.CurrentCulture, "{0}KB received: {1}", m.Length / 1024, Path.GetFileName(fileName));

                Common.DoSomethingInUIThread(() =>
                {
                    Common.MainForm.SetTrayIconText(text);
                });
            }

            if (!ReceivePayload(stream, m, dataSize, ReportProgress, destinationFile, lifetime))
            {
                Logger.Log($"Received incomplete file: expected {dataSize} bytes, wrote {m.Length} bytes.");
                CloseDestinationFile();
                Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
                Common.ShowToolTip("Could not receive the complete destination file.", 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
                return;
            }

            if (m != null && fileName != null)
            {
                long receivedLength = dataSize;
                Logger.LogDebug(receivedLength.ToString(CultureInfo.CurrentCulture) + " bytes received.");
                Clipboard.LastClipboardEventTime = Common.GetTick();
                string toolTipText = null;
                string sizeText = receivedLength >= 1024
                    ? (receivedLength / 1024).ToString(CultureInfo.CurrentCulture) + "KB"
                    : receivedLength.ToString(CultureInfo.CurrentCulture) + "Bytes";

                PowerToysTelemetry.Log.WriteEvent(new MouseWithoutBorders.Telemetry.MouseWithoutBordersClipboardFileTransferEvent());

                if (fileName.StartsWith("image", StringComparison.CurrentCultureIgnoreCase))
                {
                    Clipboard.SetImage(Image.FromStream(m));
                    toolTipText = string.Format(
                        CultureInfo.CurrentCulture,
                        "{0} {1} from {2} is in Clipboard.",
                        sizeText,
                        "image",
                        remoteMachine);
                }
                else if (fileName.StartsWith("text", StringComparison.CurrentCultureIgnoreCase))
                {
                    byte[] data = (m as MemoryStream).GetBuffer();
                    toolTipText = string.Format(
                        CultureInfo.CurrentCulture,
                        "{0} {1} from {2} is in Clipboard.",
                        sizeText,
                        "text",
                        remoteMachine);
                    Clipboard.SetClipboardData(data);
                }
                else if (tempFile != null)
                {
                    if (postAct.Equals("desktop", StringComparison.OrdinalIgnoreCase))
                    {
                        toolTipText = string.Format(
                            CultureInfo.CurrentCulture,
                            "{0} {1} received from {2}!",
                            sizeText,
                            Path.GetFileName(fileName),
                            remoteMachine);

                        _ = Launch.ImpersonateLoggedOnUserAndDoSomething(() =>
                        {
                            ProcessStartInfo startInfo = new();
                            startInfo.UseShellExecute = true;
                            startInfo.WorkingDirectory = savingFolder;
                            startInfo.FileName = savingFolder;
                            startInfo.Verb = "open";
                            _ = Process.Start(startInfo);
                        });
                    }
                    else if (postAct.Contains("mspaint"))
                    {
                        m.Close();
                        m = null;
                        Common.OpenImage(tempFile);
                        toolTipText = string.Format(
                            CultureInfo.CurrentCulture,
                            "{0} {1} from {2} is in Mspaint.",
                            sizeText,
                            Path.GetFileName(tempFile),
                            remoteMachine);
                    }
                    else
                    {
                        StringCollection filePaths = new()
                        {
                            tempFile,
                        };
                        Clipboard.SetFileDropList(filePaths);
                        toolTipText = string.Format(
                            CultureInfo.CurrentCulture,
                            "{0} {1} from {2} is in Clipboard.",
                            sizeText,
                            Path.GetFileName(fileName),
                            remoteMachine);
                    }
                }

                if (!string.IsNullOrWhiteSpace(toolTipText))
                {
                    Common.ShowToolTip(toolTipText, 5000, ToolTipIcon.Info, Setting.Values.ShowClipNetStatus);
                }

                Common.DoSomethingInUIThread(() =>
                {
                    Common.MainForm.UpdateNotifyIcon();
                });
            }
        }
        catch (Exception e) when (IsConnectionCancellation(e, lifetime))
        {
            Logger.LogDebug("Clipboard transfer ended with its connection.");
        }
        catch (ThreadAbortException)
        {
            Logger.Log("The current thread is being aborted (3).");
        }
        catch (EndOfStreamException e)
        {
            Logger.Log($"{nameof(ReceiveAndProcessClipboardData)}: {Logger.FormatException(e)}");
            Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_ERROR, -1, Common.ICON_ERROR, -1 });
            Common.ShowToolTip("Could not receive the complete destination file.", 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus);
        }
        catch (Exception e)
        {
            if (e is IOException)
            {
                string log = $"{nameof(ReceiveAndProcessClipboardData)}: Exception accessing the socket: {e.InnerException?.GetType()}/{e.Message}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                Logger.Log(log);
            }
            else
            {
                Logger.Log(e);
            }

            Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
            {
                Common.ICON_BIG_CLIPBOARD,
                -1, Common.ICON_BIG_CLIPBOARD, -1,
            });
            Common.ShowToolTip(e.Message, 1000, ToolTipIcon.Info, Setting.Values.ShowClipNetStatus, logText: Logger.FormatException(e));
        }
        finally
        {
            CloseDestinationFile();
        }
    }

    internal static bool ReceivePayload(
        AuthenticatedStream stream,
        Stream memoryDestination,
        long expectedLength,
        Action reportProgress,
        ReceivedDestinationFile destinationFile = null,
        CancellationToken lifetime = default)
    {
        Stream destination = destinationFile?.Stream ?? memoryDestination;
        byte[] buffer = new byte[Common.NETWORK_STREAM_BUF_SIZE];
        long receivedCount = 0;
        while (receivedCount < expectedLength)
        {
            int count = (int)Math.Min(buffer.Length, expectedLength - receivedCount);
            int read = stream.ReadEx(buffer, 0, count);
            if (read != count)
            {
                return false;
            }

            destination.Write(buffer, 0, read);
            receivedCount += read;
            reportProgress();
        }

        // Require the authenticated end marker even for empty files before publishing.
        if (stream.Read(buffer, 0, 1) != 0 || destination.Length != expectedLength)
        {
            return false;
        }

        lifetime.ThrowIfCancellationRequested();
        if (destinationFile != null)
        {
            destinationFile.Complete();
        }
        else
        {
            destination.Flush();
        }

        return true;
    }

    internal static bool ExecuteClipboardReceive(Action receiveAction, int waitMilliseconds)
    {
        if (!ClipboardReceiveGate.Wait(waitMilliseconds))
        {
            return false;
        }

        try
        {
            receiveAction();
            return true;
        }
        finally
        {
            ClipboardReceiveGate.Release();
        }
    }

    internal static void FinishClipboardRequest(AuthenticatedStream stream, bool isClient, bool clientPushData)
    {
        // Only the payload sender has any further writes after identification.
        bool sendsPayload = isClient ? clientPushData : !clientPushData;
        if (!sendsPayload)
        {
            stream.CompleteWriting();
        }
        else if (stream.ReadByte() != -1)
        {
            throw new IOException("Unexpected data after clipboard request.");
        }
    }

    internal static bool IsConnectionCancellation(Exception error, CancellationToken lifetime)
    {
        if (!lifetime.IsCancellationRequested)
        {
            return false;
        }

        // NetworkStream can wrap the socket error raised by local disposal.
        if (error is IOException { InnerException: not null })
        {
            error = error.InnerException;
        }

        return error is OperationCanceledException or ObjectDisposedException or EndOfStreamException ||
            error is SocketException { SocketErrorCode: SocketError.OperationAborted or SocketError.Interrupted or SocketError.ConnectionAborted or SocketError.NotSocket };
    }

    internal static AuthenticatedStream ShakeHand(ref string remoteName, Socket s, bool isClient, ref bool clientPushData, ref ClipboardPostAction postAction, SocketStuff owner)
    {
        const int CLIPBOARD_HANDSHAKE_TIMEOUT = 30;
        bool handShaken = false;
        AuthenticatedStream stream = null;

        try
        {
            owner.ConnectionLifetime.ThrowIfCancellationRequested();
            s.SendTimeout = s.ReceiveTimeout = CLIPBOARD_HANDSHAKE_TIMEOUT * 1000;
            s.NoDelay = true;
            s.SendBufferSize = s.ReceiveBufferSize = 1024000;

            string remoteLogName = Logger.MaskEndpoint((System.Net.IPEndPoint)s.RemoteEndPoint);
            stream = AuthenticatedStream.Open(s, isClient, isClipboard: true);
            DATA package = new()
            {
                Type = clientPushData ? PackageType.ClipboardPush : PackageType.Clipboard,
                PostAction = postAction,
                Src = Common.MachineID,
                MachineName = Common.MachineName,
            };

            byte[] buf = new byte[Package.PACKAGE_SIZE_EX];

            Logger.LogDebug($"{nameof(ShakeHand)}: Writing header package.");
            stream.Write(package.Bytes, 0, Package.PACKAGE_SIZE_EX);

            Logger.LogDebug($"{nameof(ShakeHand)}: Sent: clientPush={clientPushData}, postAction={postAction}.");

            Logger.LogDebug($"{nameof(ShakeHand)}: Reading header package.");

            int bytesReceived = stream.ReadEx(buf, 0, Package.PACKAGE_SIZE_EX);
            package.Bytes = buf;

            string name = "Unknown";

            if (bytesReceived == Package.PACKAGE_SIZE_EX)
            {
                if (package.Type == PackageType.Clipboard || (!isClient && package.Type == PackageType.ClipboardPush))
                {
                    name = package.MachineName;
                    remoteLogName = Logger.MaskName(name);

                    Logger.LogDebug($"{nameof(ShakeHand)}: Connection from {Logger.MaskName(name)}:{package.Src}");

                    if ((!isClient || string.Equals(remoteName, name, StringComparison.OrdinalIgnoreCase))
                        && package.Src is not ID.NONE and not ID.ALL
                        && package.Src != Common.MachineID
                        && MachineStuff.MachinePool.ResolveID(name) == package.Src
                        && Common.IsConnectedTo(package.Src, owner))
                    {
                        remoteName = name;
                        if (!isClient)
                        {
                            clientPushData = package.Type == PackageType.ClipboardPush;
                            postAction = package.PostAction;
                        }

                        FinishClipboardRequest(stream, isClient, clientPushData);
                        Logger.LogDebug($"{nameof(ShakeHand)}: Received: clientPush={clientPushData}, postAction={postAction}.");
                        handShaken = true;
                    }
                    else
                    {
                        Logger.LogDebug($"{nameof(ShakeHand)}: No active connection to the machine: {Logger.MaskName(name)}.");
                    }
                }
                else
                {
                    Logger.LogDebug($"{nameof(ShakeHand)}: Unexpected package type: {package.Type}.");
                }
            }
            else
            {
                Logger.LogDebug($"{nameof(ShakeHand)}: BytesTransferred != PACKAGE_SIZE_EX: {bytesReceived}");
            }

            if (!handShaken && !owner.ConnectionLifetime.IsCancellationRequested)
            {
                string msg = $"Clipboard connection rejected: {name}:{remoteName}/{package.Src}";
                string log = $"Clipboard connection rejected: {Logger.MaskName(name)}:{remoteLogName}/{package.Src}";
                Logger.Log(log);
                Common.ShowToolTip(msg, 3000, ToolTipIcon.Warning, logText: log);
                Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE] { Common.ICON_BIG_CLIPBOARD, -1, -1, -1 });
            }
        }
        catch (Exception e) when (IsConnectionCancellation(e, owner.ConnectionLifetime))
        {
            Logger.LogDebug("Clipboard handshake canceled.");
        }
        catch (UnsupportedProtocolVersionException e)
        {
            Logger.Log(e);
            owner.ReportProtocolMismatch(isClient);
        }
        catch (ThreadAbortException)
        {
            Logger.Log($"{nameof(ShakeHand)}: The current thread is being aborted.");
        }
        catch (Exception e)
        {
            if (e is IOException)
            {
                string log = $"{nameof(ShakeHand)}: Exception accessing the socket: {Logger.FormatException(e)}. (This is expected when the remote machine closes the connection during desktop switch or reconnection.)";
                Logger.Log(log);
            }
            else
            {
                Logger.Log(e);
            }

            Common.SetToggleIcon(new int[Common.TOGGLE_ICONS_SIZE]
            {
                Common.ICON_BIG_CLIPBOARD,
                -1, Common.ICON_BIG_CLIPBOARD, -1,
            });
            Common.MainForm.UpdateNotifyIcon();
            Common.ShowToolTip(e.Message, 1000, ToolTipIcon.Warning, Setting.Values.ShowClipNetStatus, logText: Logger.FormatException(e));
        }
        finally
        {
            if (!handShaken)
            {
                stream?.Dispose();
            }
        }

        return handShaken ? stream : null;
    }

    internal static TcpClient ConnectToRemoteClipboardSocket(string remoteMachine, SocketStuff owner)
    {
        CancellationToken lifetime = owner.ConnectionLifetime;
        lifetime.ThrowIfCancellationRequested();
        TcpClient clipboardTcpClient = new(AddressFamily.InterNetworkV6);
        try
        {
            clipboardTcpClient.Client.DualMode = true;
            Common.DoSomethingInUIThread(() => Common.MainForm.ChangeIcon(Common.ICON_SMALL_CLIPBOARD));

            System.Net.IPAddress ip = Common.GetConnectedClientSocketIPAddressFor(remoteMachine, owner);
            Logger.LogDebug($"{nameof(ConnectToRemoteClipboardSocket)}Connecting to {Logger.MaskName(remoteMachine)}:{Logger.MaskAddress(ip)}:{owner.TcpPort}...");

            ValueTask connect = ip != null
                ? clipboardTcpClient.ConnectAsync(ip, owner.TcpPort, lifetime)
                : clipboardTcpClient.ConnectAsync(remoteMachine, owner.TcpPort, lifetime);
            connect.AsTask().GetAwaiter().GetResult();
            lifetime.ThrowIfCancellationRequested();

            Logger.LogDebug($"Connected from {Logger.MaskEndpoint((System.Net.IPEndPoint)clipboardTcpClient.Client.LocalEndPoint)}. Getting data...");
            return clipboardTcpClient;
        }
        catch
        {
            clipboardTcpClient.Dispose();
            throw;
        }
    }

    private static void SetClipboardData(byte[] data)
    {
        if (data == null || data.Length <= 0)
        {
            Logger.Log("data is null or empty!");
            return;
        }

        if (data.Length > 1024000)
        {
            Common.ShowToolTip(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "Decompressing {0} clipboard data ...",
                    (data.Length / 1024).ToString(CultureInfo.CurrentCulture) + "KB"),
                5000,
                ToolTipIcon.Info,
                Setting.Values.ShowClipNetStatus);
        }

        string st = string.Empty;

        using (MemoryStream ms = new(data))
        {
            using DeflateStream s = new(ms, CompressionMode.Decompress, true);
            const int BufferSize = 1024000; // Buffer size should be big enough, this is critical to performance!

            int rv = 0;

            do
            {
                byte[] buffer = new byte[BufferSize];
                rv = s.ReadEx(buffer, 0, BufferSize);

                if (rv > 0)
                {
                    st += Common.GetStringU(buffer);
                }
                else
                {
                    break;
                }
            }
            while (true);
        }

        int textTypeCount = 0;
        string[] texts = st.Split(new string[] { TEXT_TYPE_SEP }, StringSplitOptions.RemoveEmptyEntries);
        string tmp;
        DataObject data1 = new();

        foreach (string txt in texts)
        {
            if (string.IsNullOrEmpty(txt.Trim(NullSeparator)))
            {
                continue;
            }

            tmp = txt[3..];

            if (txt.StartsWith("RTF", StringComparison.CurrentCultureIgnoreCase))
            {
                Logger.LogDebug(((double)tmp.Length / 1024).ToString("0.00", CultureInfo.InvariantCulture) + "KB of RTF <-");
                data1.SetData(DataFormats.Rtf, tmp);
            }
            else if (txt.StartsWith("HTM", StringComparison.CurrentCultureIgnoreCase))
            {
                Logger.LogDebug(((double)tmp.Length / 1024).ToString("0.00", CultureInfo.InvariantCulture) + "KB of HTM <-");
                data1.SetData(DataFormats.Html, tmp);
            }
            else if (txt.StartsWith("TXT", StringComparison.CurrentCultureIgnoreCase))
            {
                Logger.LogDebug(((double)tmp.Length / 1024).ToString("0.00", CultureInfo.InvariantCulture) + "KB of TXT <-");
                data1.SetData(DataFormats.UnicodeText, tmp);
            }
            else
            {
                if (textTypeCount == 0)
                {
                    Logger.LogDebug(((double)txt.Length / 1024).ToString("0.00", CultureInfo.InvariantCulture) + "KB of UNI <-");
                    data1.SetData(DataFormats.UnicodeText, txt);
                }

                Logger.Log("Invalid clipboard format received!");
            }

            textTypeCount++;
        }

        if (textTypeCount > 0)
        {
            Clipboard.SetDataObject(data1);
        }
    }

    private static void SetFileDropList(StringCollection filePaths)
    {
        Common.DoSomethingInUIThread(() =>
        {
            try
            {
                _ = IpcChannelHelper.Retry(
                    nameof(SystemClipboard.SetFileDropList),
                    () =>
                    {
                        SystemClipboard.SetFileDropList(filePaths);
                        return true;
                    },
                    (log) => Logger.TelemetryLogTrace(
                        log,
                        SeverityLevel.Information),
                    () => Clipboard.LastClipboardEventTime = Common.GetTick());
            }
            catch (ExternalException e)
            {
                Logger.Log(e);
            }
            catch (ThreadStateException e)
            {
                Logger.Log(e);
            }
            catch (ArgumentNullException e)
            {
                Logger.Log(e);
            }
            catch (ArgumentException e)
            {
                Logger.Log(e);
            }
        });
    }

    private static void SetImage(Image image)
    {
        Common.DoSomethingInUIThread(() =>
        {
            try
            {
                _ = IpcChannelHelper.Retry(
                    nameof(SystemClipboard.SetImage),
                    () =>
                {
                    SystemClipboard.SetImage(image);
                    return true;
                },
                    (log) => Logger.TelemetryLogTrace(log, SeverityLevel.Information),
                    () => Clipboard.LastClipboardEventTime = Common.GetTick());
            }
            catch (ExternalException e)
            {
                Logger.Log(e);
            }
            catch (ThreadStateException e)
            {
                Logger.Log(e);
            }
            catch (ArgumentNullException e)
            {
                Logger.Log(e);
            }
        });
    }

    internal static void SetText(string text)
    {
        Common.DoSomethingInUIThread(() =>
        {
            try
            {
                _ = IpcChannelHelper.Retry(
                    nameof(SystemClipboard.SetText),
                    () =>
                {
                    SystemClipboard.SetText(text);
                    return true;
                },
                    (log) => Logger.TelemetryLogTrace(log, SeverityLevel.Information),
                    () => Clipboard.LastClipboardEventTime = Common.GetTick());
            }
            catch (ExternalException e)
            {
                Logger.Log(e);
            }
            catch (ThreadStateException e)
            {
                Logger.Log(e);
            }
            catch (ArgumentNullException e)
            {
                Logger.Log(e);
            }
        });
    }

    private static void SetDataObject(DataObject dataObject)
    {
        Common.DoSomethingInUIThread(() =>
        {
            try
            {
                SystemClipboard.SetDataObject(dataObject, true, 10, 200);
            }
            catch (ExternalException e)
            {
                string dataFormats = string.Join(",", dataObject.GetFormats());
                Logger.Log($"{e.Message}: {dataFormats}");
            }
            catch (ThreadStateException e)
            {
                Logger.Log(e);
            }
            catch (ArgumentNullException e)
            {
                Logger.Log(e);
            }
        });
    }
}
