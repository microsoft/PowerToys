// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests
{
    [TestClass]
    public sealed class ThemeHelpersTests
    {
        [TestMethod]
        [DataRow(AppTheme.Dark, AppTheme.Dark)]
        [DataRow(AppTheme.Light, AppTheme.Light)]
        [DataRow((AppTheme)2, AppTheme.Light)]
        public void GetEffectiveAppTheme_ValidAndUnknownThemes_ShouldReturnExpectedTheme(AppTheme appTheme, AppTheme expected)
        {
            Assert.AreEqual(expected, ThemeHelpers.GetEffectiveAppTheme(() => appTheme));
        }

        [TestMethod]
        [DataRow(0x00000000u, AppTheme.Light, AppTheme.Dark)]
        [DataRow(0x00202020u, AppTheme.Light, AppTheme.Dark)]
        [DataRow(0x003B322Du, AppTheme.Light, AppTheme.Dark)]
        [DataRow(0x000000FEu, AppTheme.Light, AppTheme.Dark)]
        [DataRow(0x000000FFu, AppTheme.Dark, AppTheme.Light)]
        [DataRow(0x00EFFAFFu, AppTheme.Dark, AppTheme.Light)]
        [DataRow(0x00FFFFFFu, AppTheme.Dark, AppTheme.Light)]
        public void GetEffectiveAppTheme_WhenHighContrastIsEnabled_ShouldUseWindowColorBrightness(
            uint windowColorRef,
            AppTheme appTheme,
            AppTheme expected)
        {
            AppTheme result = ThemeHelpers.GetEffectiveAppTheme(() => windowColorRef, () => appTheme);

            Assert.AreEqual(expected, result);
        }

        [TestMethod]
        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Simulates missing Personalize registry key unboxing NullReferenceException from ThemeHelpers.GetAppTheme().")]
        public void GetEffectiveAppTheme_WhenThemeLookupThrowsExpectedException_ShouldFallbackToLight()
        {
            (string Name, Func<AppTheme> Lookup)[] failingLookups =
            [
                (nameof(NullReferenceException), () => throw new NullReferenceException()),
                (nameof(InvalidCastException), () => throw new InvalidCastException()),
                (nameof(SecurityException), () => throw new SecurityException()),
                (nameof(UnauthorizedAccessException), () => throw new UnauthorizedAccessException()),
                (nameof(IOException), () => throw new IOException()),
            ];

            foreach (var (name, lookup) in failingLookups)
            {
                Assert.AreEqual(AppTheme.Light, ThemeHelpers.GetEffectiveAppTheme(lookup), $"Expected fallback to light for {name}.");
            }
        }

        [TestMethod]
        public void GetEffectiveAppTheme_WhenThemeLookupThrowsUnexpectedException_ShouldPropagate()
        {
            Assert.ThrowsException<InvalidOperationException>(
                () => ThemeHelpers.GetEffectiveAppTheme(() => throw new InvalidOperationException("unexpected")));
        }

        [TestMethod]
        public void GetEffectiveAppTheme_WhenProviderIsNull_ShouldThrowArgumentNullException()
        {
            Assert.ThrowsException<ArgumentNullException>(() => ThemeHelpers.GetEffectiveAppTheme(null));
            Assert.ThrowsException<ArgumentNullException>(() => ThemeHelpers.GetEffectiveAppTheme(null, () => AppTheme.Light));
            Assert.ThrowsException<ArgumentNullException>(() => ThemeHelpers.GetEffectiveAppTheme(() => null, null));
        }

        [TestMethod]
        public void GetEffectiveAppTheme_LiveSystemQuery_ShouldReturnLightOrDark()
        {
            AppTheme theme = ThemeHelpers.GetEffectiveAppTheme();

            Assert.IsTrue(theme is AppTheme.Dark or AppTheme.Light);
        }

        [TestMethod]
        [DataRow(0, AppTheme.Dark)]
        [DataRow(1, AppTheme.Light)]
        [DataRow(null, AppTheme.Light)]
        [DataRow("0", AppTheme.Light)]
        [DataRow(0L, AppTheme.Light)]
        [DataRow(2, AppTheme.Light)]
        public void ParseAppTheme_ValidAndInvalidRegistryValues_ShouldReturnExpectedTheme(object value, AppTheme expected)
        {
            Assert.AreEqual(expected, ThemeHelpers.ParseAppTheme(value));
        }

        [TestMethod]
        public void ParseAppTheme_ArbitraryObject_ShouldReturnLight()
        {
            Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(new object()));
        }
    }
}
