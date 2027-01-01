// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Nodes;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class AdaptiveCardThemeTokensTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SemanticColors_OnlyOverrideExplicitAdaptiveCardChannels(bool dark)
    {
        var defaults = dark ? AdaptiveCardThemeTokens.Dark("#FF60CDFF") : AdaptiveCardThemeTokens.Light("#FF0067C0");
        Assert.AreSame(defaults, defaults.WithSemanticColors(null));
        var tokens = defaults.WithSemanticColors(new ThemeSemanticColorsDefinition
        {
            Info = new() { Background = "#40123456" },
            Warning = new() { Foreground = "#80432100" },
            Error = new() { Foreground = "#FF990033", Background = "#40AA2200" },
            Success = new() { Foreground = "#FF22AA33", Background = "#20228822" },
            Neutral = new() { Foreground = "#FF777777", Background = "#FF666666" },
        });

        Assert.AreEqual(
            defaults with
            {
                AccentBackground = "#40123456",
                Warning = "#80432100",
                Attention = "#FF990033",
                AttentionBackground = "#40AA2200",
                Good = "#FF22AA33",
                GoodBackground = "#20228822",
            },
            tokens);
    }

    [TestMethod]
    [DataRow("#FF123456", "#C0123456")]
    [DataRow("#40123456", "#30123456")]
    [DataRow("#00123456", "#00123456")]
    public void AdaptiveHostConfig_RespectsAlphaForSubtleText(string foreground, string subtle)
    {
        var tokens = AdaptiveCardThemeTokens.Light("#FF005599").WithSemanticColors(new()
        {
            Info = new() { Foreground = foreground },
            Warning = new() { Background = "#60FFFF00" },
        });
        var styles = JsonNode.Parse(AdaptiveHostConfigJson.Create(tokens))!["containerStyles"]!;
        var accent = styles["warning"]!["foregroundColors"]!["accent"]!;
        Assert.AreEqual(foreground, accent["default"]!.GetValue<string>());
        Assert.AreEqual(subtle, accent["subtle"]!.GetValue<string>());
        Assert.AreEqual("#60FFFF00", styles["warning"]!["backgroundColor"]!.GetValue<string>());
        Assert.AreEqual("#00000000", styles["default"]!["backgroundColor"]!.GetValue<string>());
    }
}
