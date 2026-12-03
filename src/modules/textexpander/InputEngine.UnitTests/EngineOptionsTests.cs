// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class EngineOptionsTests
{
    [TestMethod]
    public void DefaultOptionsMatchExpectedValues()
    {
        EngineOptions options = EngineOptions.Default;

        Assert.AreEqual("auto", options.InjectionMode);
        Assert.AreEqual(5, options.ClipboardThresholdChars);
        Assert.IsTrue(options.AcceptRemappedInput);
        Assert.IsTrue(options.RequireWordBoundary);
        Assert.IsTrue(options.KeepTerminator);
    }

    [TestMethod]
    public void WithExpressionCreatesModifiedCopyWithoutMutatingDefault()
    {
        EngineOptions custom = EngineOptions.Default with
        {
            InjectionMode = "typing",
            ClipboardThresholdChars = 12,
            AcceptRemappedInput = false,
            RequireWordBoundary = false,
            KeepTerminator = false,
        };

        Assert.AreEqual("typing", custom.InjectionMode);
        Assert.AreEqual(12, custom.ClipboardThresholdChars);
        Assert.IsFalse(custom.AcceptRemappedInput);
        Assert.IsFalse(custom.RequireWordBoundary);
        Assert.IsFalse(custom.KeepTerminator);

        Assert.AreEqual("auto", EngineOptions.Default.InjectionMode);
        Assert.AreEqual(5, EngineOptions.Default.ClipboardThresholdChars);
        Assert.IsTrue(EngineOptions.Default.AcceptRemappedInput);
    }
}
