// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Keeps the last settled shell height while a content page loads and lays out.
/// A null height lets the expanded card fill the available space.
/// </summary>
internal sealed class CompactContentHeight
{
    private double? _height;
    private double? _pending;

    public double GetHeight(double available) => Math.Min(_height ?? available, available);

    // Restart the quiet period only when layout produces a different target.
    public bool Observe(double desired, double available)
    {
        var target = Math.Min(desired, available);
        if (target <= 0 || !double.IsFinite(target) || Math.Abs(target - GetHeight(available)) < 0.5)
        {
            Cancel();
            return false;
        }

        if (_pending is double previous && Math.Abs(target - previous) < 0.5)
        {
            return false;
        }

        _pending = target;
        return true;
    }

    public bool TryCommit()
    {
        if (_pending is not double height)
        {
            return false;
        }

        _height = height;
        Cancel();
        return true;
    }

    public void Cancel() => _pending = null;

    public bool Reset()
    {
        Cancel();
        var wasFitted = _height.HasValue;
        _height = null;
        return wasFitted;
    }
}
