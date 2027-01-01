// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace AdvancedPaste.Helpers;

internal readonly record struct PowerScriptPasteIntent(nint Target, uint InputSequence)
{
    internal async Task<bool> TryDeliverAsync(
        nint picker,
        Func<nint> foreground,
        Func<uint> sequence,
        Action hidePicker,
        Action showPickerWithoutActivation,
        Func<uint, Task<uint>> copyIfUnchanged,
        Action paste,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Target == 0 || Target == picker || InputSequence == 0 || sequence() != InputSequence)
        {
            return false;
        }

        var hidPicker = picker != 0 && foreground() == picker;
        if (hidPicker)
        {
            hidePicker();
        }

        var pasted = false;
        try
        {
            // Hiding the picker can reveal a different window. Never redirect focus to the old target.
            if (foreground() != Target || sequence() != InputSequence)
            {
                return false;
            }

            var resultSequence = await copyIfUnchanged(InputSequence);
            cancellationToken.ThrowIfCancellationRequested();
            if (resultSequence == 0 || sequence() != resultSequence || foreground() != Target)
            {
                return false;
            }

            paste();
            pasted = true;
            return true;
        }
        finally
        {
            if (hidPicker && !pasted && !cancellationToken.IsCancellationRequested)
            {
                showPickerWithoutActivation();
            }
        }
    }
}
