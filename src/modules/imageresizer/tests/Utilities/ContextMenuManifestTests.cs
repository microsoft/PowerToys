// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics.Imaging;

namespace ImageResizer.Utilities
{
    [TestClass]
    public partial class ContextMenuManifestTests
    {
        private static readonly XNamespace Desktop5Namespace = "http://schemas.microsoft.com/appx/manifest/desktop/windows10/5";
        private static readonly XNamespace ComNamespace = "http://schemas.microsoft.com/appx/manifest/com/windows10";

        [GeneratedRegex(@"L""(\.[a-z0-9]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex WideExtensionLiteralRegex();

        [TestMethod]
        public void ManifestDoesNotRegisterWildcardItemType()
        {
            var manifest = LoadManifest();
            var itemTypes = GetRegisteredItemTypes(manifest);

            Assert.IsTrue(itemTypes.Count > 0, "Expected explicit image file extensions in AppxManifest.xml.");
            foreach (var itemType in itemTypes)
            {
                Assert.IsFalse(
                    itemType.Contains('*', StringComparison.Ordinal),
                    $"AppxManifest.xml must not register wildcard ItemType '{itemType}' to avoid spawning dllhost.exe on non-image files.");
            }
        }

        [TestMethod]
        public void ManifestHasUniqueWellFormedExtensionsBoundToComServerClsid()
        {
            var manifest = LoadManifest();
            var comClassId = manifest
                .Descendants(ComNamespace + "Class")
                .Select(element => element.Attribute("Id")?.Value)
                .Single();

            Assert.IsFalse(string.IsNullOrWhiteSpace(comClassId), "Expected COM server Class Id in AppxManifest.xml.");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var itemTypeElement in manifest.Descendants(Desktop5Namespace + "ItemType"))
            {
                var typeValue = itemTypeElement.Attribute("Type")?.Value;
                Assert.IsFalse(string.IsNullOrWhiteSpace(typeValue), "ItemType Type attribute must not be empty.");
                Assert.IsTrue(typeValue.StartsWith('.'), $"Expected file extension starting with '.', found '{typeValue}'.");
                Assert.IsTrue(seen.Add(typeValue), $"Duplicate ItemType '{typeValue}' in AppxManifest.xml.");

                var verb = itemTypeElement.Element(Desktop5Namespace + "Verb");
                Assert.IsNotNull(verb, $"ItemType '{typeValue}' is missing its Verb element.");
                Assert.AreEqual("ImageResizerCommand", verb.Attribute("Id")?.Value);
                Assert.IsTrue(
                    string.Equals(comClassId, verb.Attribute("Clsid")?.Value, StringComparison.OrdinalIgnoreCase),
                    $"ItemType '{typeValue}' Clsid '{verb.Attribute("Clsid")?.Value}' did not match COM class '{comClassId}'.");
            }
        }

        [TestMethod]
        public void ManifestCoversAllCodecHelperAndClassicRegistrationExtensions()
        {
            var manifestExtensions = new HashSet<string>(GetRegisteredItemTypes(LoadManifest()), StringComparer.OrdinalIgnoreCase);

            Guid[] encoderIds =
            [
                BitmapEncoder.JpegEncoderId,
                BitmapEncoder.PngEncoderId,
                BitmapEncoder.BmpEncoderId,
                BitmapEncoder.TiffEncoderId,
                BitmapEncoder.GifEncoderId,
                BitmapEncoder.JpegXREncoderId,
            ];

            foreach (var encoderId in encoderIds)
            {
                foreach (var ext in CodecHelper.GetSupportedExtensions(encoderId))
                {
                    Assert.IsTrue(
                        manifestExtensions.Contains(ext),
                        $"AppxManifest.xml is missing CodecHelper extension '{ext}'.");
                }
            }

            var classicExtensions = LoadClassicRegistrationExtensions();
            Assert.IsTrue(classicExtensions.Count >= 13, "Expected classic RuntimeRegistration.h image extensions.");
            foreach (var ext in classicExtensions)
            {
                Assert.IsTrue(
                    manifestExtensions.Contains(ext),
                    $"AppxManifest.xml is missing classic RuntimeRegistration.h extension '{ext}'.");
            }
        }

        [TestMethod]
        public void ManifestIncludesModernWicAndRawImageFormats()
        {
            var manifestExtensions = new HashSet<string>(GetRegisteredItemTypes(LoadManifest()), StringComparer.OrdinalIgnoreCase);

            string[] requiredModernAndRawExtensions =
            [
                ".ico", ".webp", ".heic", ".heif", ".hif", ".avif", ".avci", ".jxl", ".dds", ".emf", ".wmf",
                ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".raf", ".rw2",
            ];

            foreach (var ext in requiredModernAndRawExtensions)
            {
                Assert.IsTrue(
                    manifestExtensions.Contains(ext),
                    $"AppxManifest.xml is missing expected image format '{ext}'.");
            }
        }

        [TestMethod]
        public void ManifestExcludesNonImageExtensions()
        {
            var manifestExtensions = new HashSet<string>(GetRegisteredItemTypes(LoadManifest()), StringComparer.OrdinalIgnoreCase);

            string[] excludedExtensions =
            [
                "*", ".json", ".txt", ".exe", ".pdf", ".zip", ".dll", ".docx", ".xml", ".ps1", ".cs", ".cpp",
            ];

            foreach (var ext in excludedExtensions)
            {
                Assert.IsFalse(
                    manifestExtensions.Contains(ext),
                    $"AppxManifest.xml should not register non-image extension '{ext}'.");
            }
        }

        private static XDocument LoadManifest()
        {
            var manifestPath = Path.Combine(AppContext.BaseDirectory, "ContextMenuAppxManifest.xml");
            Assert.IsTrue(File.Exists(manifestPath), $"Manifest file not found at '{manifestPath}'.");
            return XDocument.Load(manifestPath);
        }

        private static List<string> GetRegisteredItemTypes(XDocument manifest)
            => manifest
                .Descendants(Desktop5Namespace + "ItemType")
                .Select(element => element.Attribute("Type")?.Value ?? string.Empty)
                .ToList();

        private static List<string> LoadClassicRegistrationExtensions()
        {
            var headerPath = Path.Combine(AppContext.BaseDirectory, "RuntimeRegistration.h");
            Assert.IsTrue(File.Exists(headerPath), $"RuntimeRegistration.h not found at '{headerPath}'.");

            var content = File.ReadAllText(headerPath);
            var markerIndex = content.IndexOf("systemFileAssocExtensions", StringComparison.Ordinal);
            Assert.IsTrue(markerIndex >= 0, "Could not locate systemFileAssocExtensions in RuntimeRegistration.h.");

            var openBrace = content.IndexOf('{', markerIndex);
            var closeBrace = content.IndexOf('}', openBrace);
            Assert.IsTrue(openBrace >= 0 && closeBrace > openBrace, "Could not parse systemFileAssocExtensions initializer.");

            var initializer = content[openBrace..closeBrace];
            return WideExtensionLiteralRegex()
                .Matches(initializer)
                .Select(match => match.Groups[1].Value)
                .ToList();
        }
    }
}
