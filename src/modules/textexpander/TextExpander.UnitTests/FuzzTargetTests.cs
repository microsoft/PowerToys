// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class FuzzTargetTests
{
    [TestMethod]
    [DataRow("{\"snippets\":[{}]}")]
    [DataRow("{\"snippets\":[{\"trigger\":\"\",\"replacement\":\"x\"}]}")]
    [DataRow("{\"snippets\":[{\"trigger\":null}]}")]
    [DataRow("{\"snippets\":[{}, {\"trigger\":\"a\",\"replacement\":\"one\"}, {\"trigger\":\"ba\",\"replacement\":\"two\"}]}")]
    public void SnippetFileFuzzingAcceptsIncompleteTriggers(string json)
        => global::TextExpander.FuzzTests.FuzzTests.FuzzSnippetFile(Encoding.UTF8.GetBytes(json));

    [TestMethod]
    [DataRow("Plain text with no variables")]
    [DataRow("Hi {{prompt:Name}}, today is {{date:yyyy-MM-dd}} $|$ {{clipboard:pick:email}}")]
    [DataRow("{{prompt?:Optional}} {{date:%Y-%m-%d %H:%M}} {{clipboard:link}}")]
    [DataRow("Unclosed {{prompt:open and {{date:unclosed and \u0003\u001B[31m \U0001F600")]
    [DataRow("")]
    public void ExpandSnippetFuzzingHandlesRepresentativeInputs(string snippet)
        => global::TextExpander.FuzzTests.FuzzTests.FuzzExpandSnippet(Encoding.UTF8.GetBytes(snippet));

    [TestMethod]
    [DataRow("Email you@example.com, call +44-20-7946-0018, visit https://example.com/a, total 1,234.56")]
    [DataRow("2026-11-02t10:30:45z, 192.168.1.10,8080, 01.23.45.67.89, +3.14159265")]
    [DataRow("\U0001F4E7you@example.com \U0001F517_https://example.com/a_\u001B[31m")]
    [DataRow("\u0000\u0003\u000F")]
    [DataRow("")]
    public void ClipboardPartsFuzzingHandlesRepresentativeCopies(string copy)
        => global::TextExpander.FuzzTests.FuzzTests.FuzzClipboardParts(Encoding.UTF8.GetBytes(copy));
}
