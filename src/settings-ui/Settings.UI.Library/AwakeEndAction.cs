// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.Settings.UI.Library
{
    /// <summary>
    /// What the computer does when Awake stops because the time is up or the app has closed.
    /// </summary>
    public enum AwakeEndAction
    {
        NONE = 0,
        SIGN_OUT = 1,
        SLEEP = 2,
        SHUT_DOWN = 3,
        RESTART = 4,
    }
}
