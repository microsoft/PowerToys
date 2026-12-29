// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Awake.Core.Native.User32;

namespace Awake.Core.Native.UxTheme
{
    /// <summary>
    /// DTTOPTS: how DrawThemeTextEx draws a text.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DttOpts
    {
        public uint DwSize;
        public uint DwFlags;
        public uint CrText;
        public uint CrBorder;
        public uint CrShadow;
        public int ITextShadowType;
        public Point PtShadowOffset;
        public int IBorderSize;
        public int IFontPropId;
        public int IColorPropId;
        public int IStateId;
        public int FApplyOverlay;
        public int IGlowSize;
        public nint PfnDrawTextCallback;
        public nint LParam;
    }
}
