// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.UI.Helpers;
using PowerScripts.UI.ViewModels;

namespace ViewModelTests;

[TestClass]
public class PowerScriptMetadataTests
{
    [TestMethod]
    public void HostCliDetailsDiscloseTheExecutionBoundaryAndReviewedBindings()
    {
        var descriptor = JsonNode.Parse("""
            {
              "x-powerscript": {
                "capabilities": ["hostPowerToysCli"],
                "hostCli": {
                  "id": "fancyzones",
                  "bindings": {"Command": {"source": "fixed", "value": "get-monitors"}}
                }
              }
            }
            """)!.AsObject();
        var original = descriptor.ToJsonString();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key).SelectMany(section => section.Rows).ToDictionary(row => row.Key);
        Assert.AreEqual("PowerScripts_DetailsHostCli", rows["Capabilities"].Value);
        Assert.AreEqual("PowerScripts_DetailsHostCliBoundary", rows["HostCliBoundary"].Value);
        Assert.AreEqual("fancyzones", rows["HostCliRecipe"].Value);
        StringAssert.Contains(rows["HostCliBindings"].Value, "Command");
        StringAssert.Contains(rows["HostCliBindings"].Value, "fixed");
        StringAssert.Contains(rows["HostCliBindings"].Value, "get-monitors");
        Assert.AreEqual(original, descriptor.ToJsonString());
    }

    [TestMethod]
    public void MediaDetailsShowMimeTypesCollectionBoundsAndBothDirections()
    {
        var descriptor = JsonNode.Parse("""
            {
              "inputSchema":{"properties":{"image":{"type":"array","minItems":1,"maxItems":2,
                "items":{"type":"object","properties":{"mimeType":{"enum":["image/png","image/jpeg"]}}}}}},
              "outputSchema":{"properties":{"audio":{"type":"object",
                "properties":{"mimeType":{"enum":["audio/wav"]}}}}}
            }
            """)!.AsObject();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key).SelectMany(section => section.Rows).ToDictionary(row => row.Key);
        Assert.AreEqual("PowerScripts_DetailsImage", rows["Input"].Value);
        Assert.AreEqual("PowerScripts_DetailsAudio", rows["Output"].Value);
        StringAssert.Contains(rows["InputMediaTypes"].Value, "image/png");
        StringAssert.Contains(rows["InputMediaTypes"].Value, "image/jpeg");
        Assert.AreEqual("PowerScripts_DetailsYes", rows["InputMediaCollection"].Value);
        Assert.AreEqual("2", rows["InputMediaMaximum"].Value);
        Assert.AreEqual("PowerScripts_DetailsNo", rows["OutputMediaCollection"].Value);
        Assert.AreEqual("audio/wav", rows["OutputMediaTypes"].Value);
    }

    [TestMethod]
    public void ReadableDefaultsKeepZeroFalseEmptyAndNullDistinctFromMissing()
    {
        var descriptor = JsonNode.Parse("""
            {
              "title":"Example", "name":"example",
              "inputSchema":{"type":"object","additionalProperties":false,"properties":{"parameters":{
                "type":"object","additionalProperties":false,"required":["count"],"properties":{
                "count":{"type":"integer","default":0,"minimum":0,"maximum":5},
                "enabled":{"type":"boolean","default":false},
                "label":{"type":"string","default":""},
                "nullable":{"type":"string","default":null},
                "absent":{"type":"string"},
                "ratio":{"type":"number","default":1.5}
              }}}},
              "outputSchema":{"type":"object","additionalProperties":false,"properties":{"text":{"type":"string"}},"required":["text"]}
            }
            """)!.AsObject();
        var original = descriptor.ToJsonString();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key).SelectMany(section => section.Rows).ToDictionary(row => row.Key);
        Assert.AreEqual("0", rows["Parameter0_Default"].Value);
        Assert.AreEqual("PowerScripts_DetailsInteger", rows["Parameter0_Type"].Value);
        Assert.AreEqual("PowerScripts_DetailsYes", rows["Parameter0_Required"].Value);
        Assert.AreEqual("PowerScripts_DetailsNo", rows["Parameter1_Default"].Value);
        Assert.AreEqual("PowerScripts_DetailsEmptyText", rows["Parameter2_Default"].Value);
        Assert.AreEqual("PowerScripts_DetailsNull", rows["Parameter3_Default"].Value);
        Assert.AreEqual("PowerScripts_DetailsNotSpecified", rows["Parameter4_Default"].Value);
        Assert.AreEqual("PowerScripts_DetailsNumber", rows["Parameter5_Type"].Value);
        Assert.AreEqual("1.5", rows["Parameter5_Default"].Value);
        Assert.AreEqual(original, descriptor.ToJsonString(), "Presentation must never mutate authoritative metadata.");
    }

    [TestMethod]
    public void FileFiltersPrimaryInputAndScalarFileParametersHaveClearDifferentMeanings()
    {
        var descriptor = JsonNode.Parse("""
            {
              "inputSchema":{"type":"object","additionalProperties":false,"required":["files"],"properties":{
                "files":{"type":"array","minItems":1,"items":{"type":"string","x-powerscript":{"extensions":["*"]}}},
                "parameters":{"type":"object","additionalProperties":false,"properties":{
                  "destination":{"type":"string","format":"file-path"},
                  "mode":{"type":"string","enum":["fast","precise"],"default":"precise"}
                }}
              }},
              "outputSchema":{"type":"object","additionalProperties":false,"properties":{"files":{"type":"array","items":{"type":"string"}}},"required":["files"]}
            }
            """)!.AsObject();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key).SelectMany(section => section.Rows).ToDictionary(row => row.Key);
        Assert.AreEqual("PowerScripts_DetailsAllFiles", rows["Extensions"].Value);
        Assert.AreEqual("PowerScripts_DetailsNoLimit", rows["MaxFiles"].Value);
        Assert.AreEqual("PowerScripts_DetailsFiles", rows["Input"].Value);
        Assert.AreEqual("PowerScripts_DetailsFilePath", rows["Parameter0_Type"].Value);
        Assert.IsFalse(rows.ContainsKey("Parameter0_Role"));
        StringAssert.Contains(rows["Parameter1_Options"].Value, "fast");
        StringAssert.Contains(rows["Parameter1_Options"].Value, "precise");
    }

    [TestMethod]
    public void BuiltInOperationDisplaysNeitherAnInterpreterNorACustomCommand()
    {
        var descriptor = JsonNode.Parse("""{"x-execute":{"provider":"powertoys-cli"}}""")!.AsObject();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key, ".json")
            .SelectMany(section => section.Rows).ToDictionary(row => row.Key);

        Assert.AreEqual("PowerScripts_DetailsPowerToysOperation", rows["Runtime"].Value);
        Assert.AreEqual("PowerScripts_DetailsPowerToysOperationMode", rows["ExecutionMode"].Value);
        Assert.IsFalse(rows.ContainsKey("Command"));
        Assert.IsFalse(rows.ContainsKey("StandardInput"));
    }

    [TestMethod]
    public void AdvancedExecutionAndHintsRemainReadableWithoutDroppingArgumentBoundaries()
    {
        var descriptor = JsonNode.Parse("""
            {
              "inputSchema":{"type":"object","additionalProperties":false,"properties":{}},
              "outputSchema":{"type":"object","additionalProperties":false,"properties":{"text":{"type":"string","title":"Result text"}},"required":["text"]},
              "annotations":{"readOnlyHint":false,"destructiveHint":true},
              "x-execute":{"command":["python","script with spaces.py"],"stdin":"json","argMap":{"name":"--name"},"exitCodes":{"2":"Invalid input"}},
              "x-powerscript":{"capabilities":["network"]}
            }
            """)!.AsObject();
        var rows = PowerScriptMetadataDetails.Create(descriptor, key => key, ".py").SelectMany(section => section.Rows).ToDictionary(row => row.Key);
        Assert.AreEqual("Python", rows["Runtime"].Value);
        Assert.AreEqual("PowerScripts_DetailsCustom", rows["ExecutionMode"].Value);
        Assert.AreEqual("PowerScripts_DetailsNetwork", rows["Capabilities"].Value);
        Assert.IsFalse(rows.ContainsKey("Consumers"));
        Assert.IsFalse(rows.ContainsKey("Function"));
        StringAssert.Contains(rows["Command"].Value, "python");
        StringAssert.Contains(rows["Command"].Value, "script with spaces.py");
        StringAssert.Contains(rows["Command"].Value, System.Environment.NewLine);
        Assert.AreEqual("PowerScripts_DetailsJsonInput", rows["StandardInput"].Value);
        Assert.AreEqual("name: --name", rows["ArgumentMap"].Value);
        Assert.AreEqual("PowerScripts_DetailsNo", rows["Annotation_ReadOnlyHint"].Value);
        Assert.AreEqual("PowerScripts_DetailsYes", rows["Annotation_DestructiveHint"].Value);
        Assert.AreEqual("text", rows["Result0_Name"].Value);
        Assert.AreEqual("PowerScripts_DetailsYes", rows["Result0_Required"].Value);
    }

    [DataTestMethod]
    [DataRow(@"C:\scripts\my project\script.ps1")]
    [DataRow(@"C:\scripts\my project\script.py")]
    [DataRow(@"C:\scripts\my project\script.cmd")]
    public void ScriptEditorAlwaysRequestsEditNeverItsExecutableOpenAssociation(string path)
    {
        var start = PowerScriptFileEditor.CreateStartInfo(path, isMetadata: false);
        Assert.AreEqual(path, start.FileName);
        Assert.AreEqual("edit", start.Verb);
        Assert.IsTrue(start.UseShellExecute);
        Assert.AreEqual(string.Empty, start.Arguments);
    }

    [TestMethod]
    public void MetadataEditorRequestsEditInsteadOfTheDefaultJsonOpenAssociation()
    {
        var path = @"C:\scripts\my project\script.py.tool.json";
        var start = PowerScriptFileEditor.CreateStartInfo(path, isMetadata: true);
        Assert.AreEqual(path, start.FileName);
        Assert.AreEqual("edit", start.Verb);
        Assert.IsTrue(start.UseShellExecute);
        Assert.ThrowsException<System.ArgumentException>(() => PowerScriptFileEditor.CreateStartInfo(@"C:\scripts\script.py", isMetadata: true));
    }
}
