// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// TPMPARAMS: the part of the screen a menu is to stay clear of.
    /// </summary>
    internal struct TrackPopupMenuParameters
    {
        public uint CbSize;
        public Rect Exclude;
    }
}
