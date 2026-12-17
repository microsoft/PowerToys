// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WordCount.Platform;

namespace WordCount.Core.UnitTests
{
    [TestClass]
    public sealed class NativeInputTests
    {
        [TestMethod]
        public void CopyInput_MatchesNativeLayout_AndBypassesCentralizedHook()
        {
            Assert.AreEqual(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<NativeMethods.Input>());
            var input = NativeMethods.Key(0x43, keyUp: true);
            Assert.AreEqual(1u, input.Type);
            Assert.AreEqual((ushort)0x43, input.Data.Keyboard.VirtualKey);
            Assert.AreEqual(2u, input.Data.Keyboard.Flags);
            Assert.AreEqual((nuint)0x110, input.Data.Keyboard.ExtraInfo);
        }
    }
}
