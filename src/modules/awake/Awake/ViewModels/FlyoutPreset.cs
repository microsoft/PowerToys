// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.ViewModels
{
    /// <summary>
    /// One of the quick duration cards in the flyout (e.g. "30 min"). <see cref="Value"/> and
    /// <see cref="Unit"/> are the two lines shown on the card; <see cref="AccessibleName"/> is read
    /// by screen readers.
    /// </summary>
    public sealed record FlyoutPreset(uint Minutes, string Value, string Unit, string AccessibleName);
}
