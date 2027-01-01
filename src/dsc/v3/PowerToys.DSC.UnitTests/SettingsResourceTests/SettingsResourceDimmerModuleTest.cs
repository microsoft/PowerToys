// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PowerToys.DSC.UnitTests.SettingsResourceTests;

[TestClass]
public sealed class SettingsResourceDimmerModuleTest : SettingsResourceModuleTest<DimmerSettings>
{
    public SettingsResourceDimmerModuleTest()
        : base(nameof(ModuleType.Dimmer))
    {
    }

    protected override Action<DimmerSettings> GetSettingsModifier()
    {
        return s =>
        {
            s.Properties.Strength.Value = 70;
            s.Properties.TaskbarDimming.Value = 2;
        };
    }
}
