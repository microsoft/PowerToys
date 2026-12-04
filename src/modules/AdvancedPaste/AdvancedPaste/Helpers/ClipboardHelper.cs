// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace AdvancedPaste.Helpers;

internal static class ClipboardHelper
{
    private const string PowerScriptResultFormat = "PowerToys.AdvancedPaste.PowerScriptResult";

    internal static void CopyResult(DataPackage result)
    {
        Clipboard.SetContent(result);
        Flush();
    }

    internal static async Task<uint> CopyAndIdentifyPowerScriptResultAsync(DataPackage result)
    {
        // Flushing can itself advance the clipboard sequence. Identify our write before trusting the new number.
        var marker = Guid.NewGuid().ToByteArray();
        result.SetData(PowerScriptResultFormat, new MemoryStream(marker, writable: false).AsRandomAccessStream());
        CopyResult(result);
        var sequence = NativeMethods.GetClipboardSequenceNumber();
        var current = Clipboard.GetContent();
        if (!current.Contains(PowerScriptResultFormat) || await current.GetDataAsync(PowerScriptResultFormat) is not IRandomAccessStream stream)
        {
            return 0;
        }

        using var reader = new DataReader(stream.GetInputStreamAt(0));
        if (await reader.LoadAsync((uint)marker.Length) != marker.Length)
        {
            return 0;
        }

        var actual = new byte[marker.Length];
        reader.ReadBytes(actual);
        return marker.AsSpan().SequenceEqual(actual) ? sequence : 0;
    }

    internal static async Task TryCopyPasteAsync(DataPackage dataPackage, Action onCopied)
    {
        Logger.LogTrace();

        bool hasUsableData = await dataPackage.GetView().HasUsableDataAsync();
        Logger.LogInfo($"Clipboard output validation completed: usable={hasUsableData}.");
        if (hasUsableData)
        {
            Clipboard.SetContent(dataPackage);
            Logger.LogInfo("Clipboard output assigned; flushing.");
            bool flushed = await FlushAsync();
            Logger.LogInfo($"Clipboard output flush completed: flushed={flushed}.");
            onCopied();
            SendPasteKeyCombination();
        }
    }

    internal static void SetTextContent(string text)
    {
        Logger.LogTrace();

        if (!string.IsNullOrEmpty(text))
        {
            DataPackage output = new();
            output.SetText(text);
            Clipboard.SetContentWithOptions(output, null);

            Flush();
        }
    }

    internal static void SetImageContent(RandomAccessStreamReference image)
    {
        Logger.LogTrace();

        if (image is not null)
        {
            DataPackage output = new();
            output.SetBitmap(image);
            Clipboard.SetContentWithOptions(output, null);

            Flush();
        }
    }

    private static bool Flush()
    {
        // TODO(stefan): For some reason Flush() fails from time to time when directly activated via hotkey.
        // Calling inside a loop makes it work.
        const int maxAttempts = 5;
        for (int i = 1; i <= maxAttempts; i++)
        {
            try
            {
                Clipboard.Flush();
                return true;
            }
            catch (Exception ex)
            {
                if (i == maxAttempts)
                {
                    Logger.LogError($"{nameof(Clipboard)}.{nameof(Flush)}() failed", ex);
                }
            }
        }

        return false;
    }

    private static async Task<bool> FlushAsync()
    {
        // This should run on the UI thread to avoid the "calling application is not the owner of the data on the clipboard" error.
        return await Task.Factory.StartNew(Flush, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    internal static void SendPasteKeyCombination()
    {
        Logger.LogTrace();

        SendSingleKeyboardInput((short)VirtualKey.LeftControl, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.RightControl, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.LeftWindows, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.RightWindows, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.LeftShift, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.RightShift, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.LeftMenu, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.RightMenu, (uint)NativeMethods.KeyEventF.KeyUp);

        // Send Ctrl + V
        SendSingleKeyboardInput((short)VirtualKey.Control, (uint)NativeMethods.KeyEventF.KeyDown);
        SendSingleKeyboardInput((short)VirtualKey.V, (uint)NativeMethods.KeyEventF.KeyDown);
        SendSingleKeyboardInput((short)VirtualKey.V, (uint)NativeMethods.KeyEventF.KeyUp);
        SendSingleKeyboardInput((short)VirtualKey.Control, (uint)NativeMethods.KeyEventF.KeyUp);

        Logger.LogInfo("Paste sent");
    }

    // Function to send a single key event
    private static void SendSingleKeyboardInput(short keyCode, uint keyStatus)
    {
        UIntPtr ignoreKeyEventFlag = (UIntPtr)0x5555;

        NativeMethods.INPUT inputShift = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUTTYPE.INPUT_KEYBOARD,
            data = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = keyCode,
                    dwFlags = keyStatus,

                    // Any keyevent with the extraInfo set to this value will be ignored by the keyboard hook and sent to the system instead.
                    dwExtraInfo = ignoreKeyEventFlag,
                },
            },
        };

        NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[] { inputShift };
        _ = NativeMethods.SendInput(1, inputs, NativeMethods.INPUT.Size);
    }
}
