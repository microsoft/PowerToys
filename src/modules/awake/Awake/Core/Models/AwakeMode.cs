// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// The mode Awake operates in. The values are the ones stored in the settings file and match
    /// Microsoft.PowerToys.Settings.UI.Library.AwakeMode.
    /// </summary>
    internal enum AwakeMode
    {
        PASSIVE = 0,
        INDEFINITE = 1,
        TIMED = 2,
        EXPIRABLE = 3,
    }
}
