// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.UI.ViewModels;

namespace ViewModelTests;

[TestClass]
public class PowerScriptCliArgumentTests
{
    private static readonly string[] StringChoiceLabels = { "fast", "full" };
    private static readonly string[] CliModuleIds = { "settings", "awake" };

    [TestMethod]
    [DataRow("Advanced Paste: transform text locally", "Transform text locally")]
    [DataRow("Advanced Paste: AI: summarize text", "AI: summarize text")]
    [DataRow("Query: list actions", "Query: list actions")]
    public void ActionLabelRemovesOnlyTheSelectedModulePrefix(string name, string expected)
    {
        var template = new PowerScriptOperationTemplate { Group = "Advanced Paste", Name = name };
        Assert.AreEqual(expected, template.ActionLabel);
    }

    [TestMethod]
    public void CliModulesGroupInterleavedActionsWithoutLosingTheirOrder()
    {
        var first = new PowerScriptOperationTemplate { Id = "settings-query", ModuleId = "settings", Group = "Settings" };
        var awake = new PowerScriptOperationTemplate { Id = "awake", ModuleId = "awake", Group = "Awake" };
        var second = new PowerScriptOperationTemplate
        {
            Id = "settings-state", ModuleId = "settings", Group = "Settings",
        };
        var modules = PowerScriptCliModule.FromTemplates(new[] { first, awake, second });

        CollectionAssert.AreEqual(CliModuleIds, modules.Select(module => module.Id).ToArray());
        CollectionAssert.AreEqual(new[] { first, second }, modules[0].Templates.ToArray());
    }

    [TestMethod]
    public void CliModulesRejectMissingOrConflictingMetadataInsteadOfPublishingBlankChoices()
    {
        Assert.ThrowsException<ArgumentException>(() => PowerScriptCliModule.FromTemplates(new[]
        {
            new PowerScriptOperationTemplate { Id = "query", Group = "Module" },
        }));
        Assert.ThrowsException<ArgumentException>(() => PowerScriptCliModule.FromTemplates(new[]
        {
            new PowerScriptOperationTemplate { Id = "query", ModuleId = "module", Group = "Module" },
            new PowerScriptOperationTemplate { Id = "change", ModuleId = "module", Group = "Different module" },
        }));
    }

    [TestMethod]
    [DataRow("""{"type":"integer","default":1}""", "1")]
    [DataRow("""{"type":"string","default":"literal path"}""", "\"literal path\"")]
    [DataRow("""{"type":"string","enum":["fast","full"],"default":"fast"}""", "\"fast\"")]
    public void ClearingAnInactiveCliChoicePreservesFixedArgumentValues(string schema, string expectedJson)
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter { Name = "value", Schema = JsonNode.Parse(schema).AsObject() },
            useInput: false);

        argument.SelectedChoice = null;

        Assert.AreEqual(expectedJson, argument.ToBinding()["value"].ToJsonString());
    }

    [TestMethod]
    public void CliChoiceChangesPreserveTypedBindingsAndNotifyTheSelection()
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter
            {
                Name = "mode",
                Schema = JsonNode.Parse("""{"type":"string","enum":["fast","full"],"default":"fast"}""").AsObject(),
            },
            useInput: false);
        var changed = new List<string>();
        argument.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        argument.SelectedChoice = "full";

        Assert.AreEqual("full", argument.ToBinding()["value"].GetValue<string>());
        CollectionAssert.Contains(changed, nameof(PowerScriptCliArgument.SelectedChoice));

        argument.SourceIndex = 1;
        Assert.AreEqual("input", argument.ToBinding()["source"].GetValue<string>());
        Assert.IsFalse(argument.ToBinding().ContainsKey("value"));
        argument.SourceIndex = 2;
        Assert.AreEqual("parameter", argument.ToBinding()["source"].GetValue<string>());
        Assert.IsFalse(argument.ToBinding().ContainsKey("value"));
    }

    [TestMethod]
    public void CliInputSelectionPreservesAskModeAndIndependentFixedAndDefaultDrafts()
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter
            {
                Name = "label", Schema = JsonNode.Parse("""{"type":"string"}""").AsObject(),
            },
            useInput: false);
        argument.Value.TextValue = "fixed text";
        argument.AskWhenRun = true;
        argument.UseDefaultValue = true;
        argument.DefaultValue.TextValue = "runtime default";
        argument.IsInput = true;
        Assert.AreEqual("input", argument.ToBinding()["source"].GetValue<string>());
        Assert.IsFalse(argument.ToBinding().ContainsKey("defaultValue"));

        argument.IsInput = false;
        Assert.IsTrue(argument.IsAsk);
        Assert.AreEqual("runtime default", argument.ToBinding()["defaultValue"].GetValue<string>());
        argument.AskWhenRun = false;
        Assert.AreEqual("fixed text", argument.ToBinding()["value"].GetValue<string>());
    }

    [TestMethod]
    public void OptionalFixedTextIsAnExplicitValueEvenWithoutANativeDefault()
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter
            {
                Name = "label", Schema = JsonNode.Parse("""{"type":"string"}""").AsObject(),
            },
            useInput: false);
        Assert.IsTrue(argument.TryValidateForCreate(out _));
        Assert.AreEqual(string.Empty, argument.ToBinding()["value"].GetValue<string>());
        argument.Value.TextValue = "provided";
        Assert.AreEqual("provided", argument.ToBinding()["value"].GetValue<string>());
    }

    [DataTestMethod]
    [DataRow("""{"type":"string"}""", true)]
    [DataRow("""{"type":"string","format":"file-path"}""", false)]
    [DataRow("""{"type":"integer","minimum":0}""", false)]
    public void EmptyFixedValuesCannotBypassRequiredPathOrNumericValidation(string schema, bool required)
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter
            {
                Name = "value", Required = required, Schema = JsonNode.Parse(schema).AsObject(),
            },
            useInput: false);
        Assert.IsFalse(argument.TryValidateForCreate(out _));
        Assert.ThrowsException<ArgumentException>(() => argument.ToBinding());
    }

    [TestMethod]
    public void CliAskDefaultsPreserveFalseAndCanBeExplicitlyRemoved()
    {
        var argument = new PowerScriptCliArgument(
            new PowerScriptOperationTemplateParameter
            {
                Name = "enabled", Schema = JsonNode.Parse("""{"type":"boolean","default":true}""").AsObject(),
            },
            useInput: false);
        argument.AskWhenRun = true;
        argument.DefaultValue.BooleanValue = false;
        Assert.IsFalse(argument.ToBinding()["defaultValue"].GetValue<bool>());
        argument.UseDefaultValue = false;
        Assert.IsFalse(argument.ToBinding()["useDefault"].GetValue<bool>());
        Assert.IsFalse(argument.ToBinding().ContainsKey("defaultValue"));
        argument.UseDefaultValue = true;
        Assert.IsFalse(argument.ToBinding()["defaultValue"].GetValue<bool>());
    }

    [TestMethod]
    [DataRow("""{"type":"boolean","default":false}""", "false")]
    [DataRow("""{"type":"boolean","default":true}""", "true")]
    [DataRow("""{"type":"integer","default":0}""", "0")]
    [DataRow("""{"type":"string","default":""}""", "\"\"")]
    [DataRow("""{"type":"string","enum":["fast","full"],"default":"fast"}""", "\"fast\"")]
    public void FixedBindingsPreserveTypedSchemaDefaults(string schema, string expectedJson)
    {
        var argument = new PowerScriptCliArgument(Definition("value", schema), useInput: false);
        Assert.AreEqual(expectedJson, argument.ToBinding()["value"].ToJsonString());
    }

    [TestMethod]
    [DataRow(null, "Text")]
    [DataRow("", "Text")]
    [DataRow(" ", "Text")]
    [DataRow("JSON", "")]
    [DataRow("JSON", "JSON")]
    public void BooleanChoiceLabelsMustBeDistinctAndNonEmpty(string trueLabel, string falseLabel)
    {
        var schema = new JsonObject
        {
            ["type"] = "boolean",
            ["x-ui"] = new JsonObject { ["control"] = "choice", ["trueLabel"] = trueLabel, ["falseLabel"] = falseLabel },
        };

        Assert.ThrowsException<ArgumentException>(() => new PowerScriptOperationParameter(
            new PowerScriptOperationTemplateParameter { Name = "json", Schema = schema }));
    }

    [TestMethod]
    public void StringChoicesRemainTypedStringsAndEnforceTheirContract()
    {
        var parameter = new PowerScriptOperationParameter(Definition("mode", """{"type":"string","enum":["fast","full"],"default":"fast"}"""));

        Assert.IsTrue(parameter.IsChoice);
        Assert.AreEqual("fast", parameter.TextValue);
        CollectionAssert.AreEqual(StringChoiceLabels, new List<string>(parameter.Choices));

        parameter.TextValue = "unknown";

        Assert.IsFalse(parameter.TryValidateForCreate(out _));

        parameter.TextValue = "full";

        Assert.AreEqual("full", parameter.GetValue().GetValue<string>());
    }

    [TestMethod]
    [DataRow("not a number")]
    [DataRow("-1")]
    [DataRow("11")]
    public void InvalidFixedIntegersBlockCreation(string text)
    {
        var argument = new PowerScriptCliArgument(Definition("count", """{"type":"integer","minimum":0,"maximum":10,"default":5}"""), useInput: false);
        argument.Value.TextValue = text;

        Assert.IsFalse(argument.TryValidateForCreate(out var error));
        Assert.IsFalse(string.IsNullOrEmpty(error));
    }

    [TestMethod]
    public void SchemaSnapshotIsUnaffectedByLaterCatalogueMutation()
    {
        var definition = Definition("count", """{"type":"integer","minimum":1,"maximum":10,"default":2}""");
        var parameter = new PowerScriptOperationParameter(definition);
        definition.Schema["minimum"] = 100;
        definition.Schema["default"] = 9;

        Assert.AreEqual("2", parameter.TextValue);
        Assert.IsTrue(parameter.TryValidateForCreate(out _));
        Assert.AreEqual(2, parameter.GetValue().GetValue<int>());

        parameter.TextValue = "5";

        Assert.IsTrue(parameter.TryValidateForCreate(out _), "Validation must use the original catalogue snapshot.");
    }

    private static PowerScriptOperationTemplateParameter Definition(string name, string schema, bool required = false) => new()
    {
        Name = name,
        Schema = JsonNode.Parse(schema).AsObject(),
        Required = required,
    };
}
