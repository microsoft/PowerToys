// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UtfUnknown;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class ArchiveEntryNameEncodingTests
    {
        // UTF.Unknown 2.6 picked ISO-8859-1 or IBM852 for these names because of the final Windows-1252 entry.
        // With 1 KB batching, 2.8 recognizes UTF-8 before that entry, so only the final name has a replacement
        // character. Inputs that fit in a single batch are unchanged.
        [TestMethod]
        [DataRow("Données/Résumé_été", "café.txt")]
        [DataRow("Übersicht/Größe_Maßnahmen", "Straße.txt")]
        public void DecodeZipEntryNames_LateWindows1252Entry_ShouldPreserveUtf8Names(string prefix, string lastName)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var cp437 = Encoding.GetEncoding(437, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

            // Mirror ArchivePreviewer's CP437 round trip for ZIP names without the UTF-8 flag.
            var keys = new List<string>();
            for (int i = 1; i <= 40; i++)
            {
                var name = prefix + "_" + i.ToString("D2", CultureInfo.InvariantCulture) + ".txt";
                keys.Add(cp437.GetString(Encoding.UTF8.GetBytes(name)));
            }

            keys.Add(cp437.GetString(Encoding.GetEncoding(1252).GetBytes(lastName)));

            var result = CharsetDetector.DetectFromBytes(cp437.GetBytes(string.Join("\n", keys)));
            var encoding = result.Detected?.Encoding ?? Encoding.UTF8;

            Assert.AreEqual(prefix + "_01.txt", encoding.GetString(cp437.GetBytes(keys[0])));
        }
    }
}
