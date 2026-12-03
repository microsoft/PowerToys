// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.UI.ViewModels;

namespace ViewModelTests;

[TestClass]
public sealed class PowerScriptOperationModuleTests
{
    [TestMethod]
    public void PickerGroupsByModuleIdAndPreservesHostOrder()
    {
        var templates = JsonSerializer.Deserialize<PowerScriptOperationTemplate[]>("""
            [
              {"id":"powertoys:z.list","moduleId":"z","group":"Tools","commandId":"z.list"},
              {"id":"powertoys:a.list","moduleId":"a","group":"Tools","commandId":"a.list"},
              {"id":"powertoys:z.get","moduleId":"Z","group":"Tools","commandId":"z.get"}
            ]
            """);

        var modules = PowerScriptOperationModule.FromTemplates(templates);

        Assert.AreEqual(2, modules.Count);
        Assert.AreEqual("z", modules[0].Id);
        Assert.AreEqual("a", modules[1].Id);
        Assert.AreEqual("Tools", modules[0].Name);
        CollectionAssert.AreEqual(new[] { templates[0], templates[2] }, modules[0].Operations.ToArray());
        CollectionAssert.AreEqual(new[] { templates[1] }, modules[1].Operations.ToArray());
    }

    [DataTestMethod]
    [DataRow("other", "Other", "POWERTOYS:TOOLS.LIST", "other.list")]
    [DataRow("other", "Other", "other", "TOOLS.LIST")]
    [DataRow("tools", "Conflicting name", "other", "tools.get")]
    [DataRow(" ", "Other", "other", "other.list")]
    public void PickerRejectsAmbiguousOrIncompleteCatalogue(string moduleId, string group, string id, string commandId)
    {
        var first = new PowerScriptOperationTemplate { ModuleId = "tools", Group = "Tools", Id = "powertoys:tools.list", CommandId = "tools.list" };
        var other = new PowerScriptOperationTemplate { ModuleId = moduleId, Group = group, Id = id, CommandId = commandId };

        Assert.ThrowsException<ArgumentException>(() => PowerScriptOperationModule.FromTemplates(new[] { first, other }));
    }
}
