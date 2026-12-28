// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// NONCLIENTMETRICSW.
    /// </summary>
    internal struct NonClientMetrics
    {
        public uint CbSize;
        public int IBorderWidth;
        public int IScrollWidth;
        public int IScrollHeight;
        public int ICaptionWidth;
        public int ICaptionHeight;
        public LogFont LfCaptionFont;
        public int ISmCaptionWidth;
        public int ISmCaptionHeight;
        public LogFont LfSmCaptionFont;
        public int IMenuWidth;
        public int IMenuHeight;
        public LogFont LfMenuFont;
        public LogFont LfStatusFont;
        public LogFont LfMessageFont;
        public int IPaddedBorderWidth;
    }
}
