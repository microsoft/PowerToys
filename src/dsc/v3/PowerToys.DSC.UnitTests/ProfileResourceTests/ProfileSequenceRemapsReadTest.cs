// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.DSC.Models.FunctionData;

namespace PowerToys.DSC.UnitTests.ProfileResourceTests;

/// <summary>
/// How Set reads the key sequences stored in a profile file before it
/// replaces the file (<see cref="ProfileFunctionData.ReadSequenceRemaps"/>),
/// and how they are counted for the warning that gives their number.
/// Each test works on a file of its own in the temp folder; the Keyboard
/// Manager settings folder is not touched.
/// </summary>
[TestClass]
public sealed class ProfileSequenceRemapsReadTest
{
    private const string StoredList = /*lang=json,strict*/ """[{"originalKeys":"112","newRemapKeys":"65;66"},{"originalKeys":"113","newRemapKeys":"27;0x1A","note":"typo"}]""";

    private string _directory;
    private string _path;

    [TestInitialize]
    public void TestInitialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), "PowerToys.DSC.UnitTests", Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "default.json");
    }

    [TestCleanup]
    public void TestCleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestMethod]
    public void FileThatDoesNotExist_HasNoList()
    {
        Assert.IsNull(ProfileFunctionData.ReadSequenceRemaps(_path));
    }

    [TestMethod]
    public void StoredList_IsReturnedAsItIs()
    {
        File.WriteAllText(_path, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":" + StoredList + "}}");

        var list = ProfileFunctionData.ReadSequenceRemaps(_path);

        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(StoredList), list), list?.ToJsonString());
    }

    // A value of another type is not this resource's to judge: it is kept as it is.
    [TestMethod]
    public void StoredValueOfAnotherType_IsReturnedAsItIs()
    {
        File.WriteAllText(_path, /*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":"not a list"}}""");

        var value = ProfileFunctionData.ReadSequenceRemaps(_path);

        Assert.IsNotNull(value);
        Assert.AreEqual("not a list", value.GetValue<string>());
    }

    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":null}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[]}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":null}}""")]
    public void ProfileWithoutAList_HasNoList(string profile)
    {
        File.WriteAllText(_path, profile);

        Assert.IsNull(ProfileFunctionData.ReadSequenceRemaps(_path));
    }

    // "A file that cannot be read right now fails the operation": Set must
    // not write a profile without the list that is in a file it could not
    // open. Here the file is held open by someone else without sharing.
    [TestMethod]
    public void FileThatCannotBeOpened_Fails()
    {
        File.WriteAllText(_path, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":" + StoredList + "}}");

        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            AssertReadFails();
        }
    }

    // A file that is not valid JSON may still hold a list (written by hand,
    // with a slip further down): it is not treated as a file without one.
    [DataTestMethod]
    [DataRow("{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"}],}}")]
    [DataRow("{\"remapKeys\":{\"inProcessSequence\":[{\"originalKeys\":\"112\"")]
    [DataRow("not json")]
    public void FileThatIsNotJson_Fails(string content)
    {
        File.WriteAllText(_path, content);

        AssertReadFails();
    }

    // A file that holds nothing (no bytes, only NUL characters as a write
    // that was cut short leaves them, only white space, or a mix) has no
    // list that could be lost: it is read like a missing file, so that Set
    // can write over it.
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    [DataRow("nullsAndWhitespace")]
    public void FileThatHoldsNothing_HasNoList(string kind)
    {
        File.WriteAllText(_path, ContentThatHoldsNothing(kind));

        Assert.IsNull(ProfileFunctionData.ReadSequenceRemaps(_path));
    }

    // NUL characters after the JSON text are ignored, as the settings
    // library ignores them when get and test read the profile.
    [TestMethod]
    public void StoredList_FollowedByNulCharacters_IsReturnedAsItIs()
    {
        File.WriteAllText(_path, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":" + StoredList + "}}" + new string('\0', 64));

        var list = ProfileFunctionData.ReadSequenceRemaps(_path);

        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(StoredList), list), list?.ToJsonString());
    }

    // NUL characters inside the text are not padding: the file is not valid JSON.
    [TestMethod]
    public void NulCharactersInsideTheText_Fail()
    {
        File.WriteAllText(_path, "{\"remapKeys\":\0{\"inProcess\":[]}}");

        AssertReadFails();
    }

    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    [DataRow("nullsAndWhitespace")]
    public void ReadFileTextOrNothing_FileThatHoldsNothing_GivesNull(string kind)
    {
        File.WriteAllText(_path, ContentThatHoldsNothing(kind));

        Assert.IsNull(ProfileFunctionData.ReadFileTextOrNothing(_path));
    }

    [TestMethod]
    public void ReadFileTextOrNothing_GivesTheTextWithoutNulCharactersAtItsEnds()
    {
        File.WriteAllText(_path, "\0\0 {\"a\": 1}\r\n\0\0\0");

        Assert.AreEqual(" {\"a\": 1}\r\n", ProfileFunctionData.ReadFileTextOrNothing(_path));
    }

    // Anything else is something, valid JSON or not: it is for the caller to parse.
    [DataTestMethod]
    [DataRow("{}")]
    [DataRow("null")]
    [DataRow("x")]
    [DataRow(" 0 ")]
    public void ReadFileTextOrNothing_FileThatHoldsSomething_GivesItsText(string content)
    {
        File.WriteAllText(_path, content);

        Assert.AreEqual(content, ProfileFunctionData.ReadFileTextOrNothing(_path));
    }

    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    [DataRow("nullsAndWhitespace")]
    public void FileHoldsNothing_FileWithoutContent_IsTrue(string kind)
    {
        File.WriteAllText(_path, ContentThatHoldsNothing(kind));

        Assert.IsTrue(ProfileFunctionData.FileHoldsNothing(_path));
    }

    // A missing file is not a file that holds nothing (the callers tell the two apart).
    [TestMethod]
    public void FileHoldsNothing_MissingFile_IsFalse()
    {
        Assert.IsFalse(ProfileFunctionData.FileHoldsNothing(_path));
    }

    [DataTestMethod]
    [DataRow("{}")]
    [DataRow("null")]
    [DataRow("x")]
    public void FileHoldsNothing_FileWithContent_IsFalse(string content)
    {
        File.WriteAllText(_path, content);

        Assert.IsFalse(ProfileFunctionData.FileHoldsNothing(_path));
    }

    // When Set has to write the module's settings.json so that the engine
    // can resolve the active profile: the file is missing ...
    [TestMethod]
    public void ModuleSettingsNeedWriting_MissingFile_IsTrue()
    {
        Assert.IsTrue(ProfileFunctionData.ModuleSettingsNeedWriting(_path));
    }

    // ... or holds nothing ...
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    [DataRow("nullsAndWhitespace")]
    public void ModuleSettingsNeedWriting_FileWithoutContent_IsTrue(string kind)
    {
        File.WriteAllText(_path, ContentThatHoldsNothing(kind));

        Assert.IsTrue(ProfileFunctionData.ModuleSettingsNeedWriting(_path));
    }

    // ... or holds the JSON value null, which reads as "no settings".
    [DataTestMethod]
    [DataRow("null")]
    [DataRow(" null\r\n")]
    public void ModuleSettingsNeedWriting_JsonNull_IsTrue(string content)
    {
        File.WriteAllText(_path, content + new string('\0', 8));

        Assert.IsTrue(ProfileFunctionData.ModuleSettingsNeedWriting(_path));
    }

    // Settings that hold anything else are never replaced here: valid ones
    // are in use, and ones that cannot be parsed fail the verb before
    // (the name of the active profile may still be in them).
    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{"properties":{"activeConfiguration":{"value":"work"}}}""")]
    [DataRow(/*lang=json,strict*/ """{}""")]
    [DataRow("{\"properties\":{\"activeConfiguration\":{\"value\":\"work\"}")]
    [DataRow("nullx")]
    public void ModuleSettingsNeedWriting_FileWithContent_IsFalse(string content)
    {
        File.WriteAllText(_path, content);

        Assert.IsFalse(ProfileFunctionData.ModuleSettingsNeedWriting(_path));
    }

    // A file that cannot be read right now is not taken to be unusable.
    [TestMethod]
    public void ModuleSettingsNeedWriting_FileThatCannotBeOpened_IsFalse()
    {
        File.WriteAllText(_path, string.Empty);

        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.IsFalse(ProfileFunctionData.ModuleSettingsNeedWriting(_path));
            Assert.IsFalse(ProfileFunctionData.FileHoldsNothing(_path));
        }
    }

    private static string ContentThatHoldsNothing(string kind)
    {
        return kind switch
        {
            "empty" => string.Empty,
            "nulls" => new string('\0', 4096),
            "whitespace" => " \r\n\t",
            "nullsAndWhitespace" => "\0\0 \r\n\0\0\n",
            _ => throw new System.ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of content"),
        };
    }

    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """[]""")]
    [DataRow("\"text\"")]
    [DataRow(/*lang=json,strict*/ """12""")]
    [DataRow(/*lang=json,strict*/ """null""")]
    public void FileThatIsNotAJsonObject_Fails(string content)
    {
        File.WriteAllText(_path, content);

        AssertReadFails();
    }

    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":5}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":"text"}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":[{"inProcessSequence":[]}]}""")]
    public void RemapKeysThatIsNotAnObject_Fails(string content)
    {
        File.WriteAllText(_path, content);

        AssertReadFails();
    }

    // A member name that is there twice (a second block pasted in). What
    // the JSON reader does with it depends on its version: it takes one of
    // the two, or it refuses the file. Either is a defined outcome here: a
    // value, or the one exception Set reports. Nothing else comes out.
    [DataTestMethod]
    [DataRow("{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":[1],\"inProcessSequence\":[2]}}")]
    [DataRow("{\"remapKeys\":{\"inProcessSequence\":[1]},\"remapKeys\":{\"inProcessSequence\":[2]}}")]
    public void MemberNameThatIsThereTwice_GivesAValueOrFails(string content)
    {
        File.WriteAllText(_path, content);

        try
        {
            var list = ProfileFunctionData.ReadSequenceRemaps(_path);
            Assert.IsNotNull(list);
            Assert.AreEqual(1, list.AsArray().Count);
        }
        catch (InvalidDataException ex)
        {
            StringAssert.StartsWith(ex.Message, "default.json: ");
        }
    }

    // The number of key sequences in a profile file, for the warning that
    // says this resource does not show or change them: every entry of the
    // list counts, whatever it holds.
    [TestMethod]
    public void CountSequenceRemaps_GivesTheNumberOfEntries()
    {
        File.WriteAllText(_path, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":" + StoredList + "}}");

        Assert.AreEqual(2, ProfileFunctionData.CountSequenceRemaps(_path));
    }

    [TestMethod]
    public void CountSequenceRemaps_CountsEntriesOfAnyShape()
    {
        File.WriteAllText(_path, /*lang=json,strict*/ """{"remapKeys":{"inProcessSequence":[1,"text",null,{},{"originalKeys":"112","newRemapKeys":"65;66"}]}}""");

        Assert.AreEqual(5, ProfileFunctionData.CountSequenceRemaps(_path));
    }

    // No list, an empty one, or a value that is not a list: nothing to count.
    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":null}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[]}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":null}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":[]}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":"not a list"}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":{"originalKeys":"112","newRemapKeys":"65;66"}}}""")]
    public void CountSequenceRemaps_ProfileWithoutEntries_IsZero(string profile)
    {
        File.WriteAllText(_path, profile);

        Assert.AreEqual(0, ProfileFunctionData.CountSequenceRemaps(_path));
    }

    [TestMethod]
    public void CountSequenceRemaps_FileThatDoesNotExist_IsZero()
    {
        Assert.AreEqual(0, ProfileFunctionData.CountSequenceRemaps(_path));
    }

    // A file the list cannot be read from has no number to give; the
    // count does not fail (Set fails on such a file when it reads the list).
    [DataTestMethod]
    [DataRow("not json")]
    [DataRow("{\"remapKeys\":{\"inProcessSequence\":[{\"originalKeys\":\"112\"")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":5}""")]
    [DataRow("")]
    public void CountSequenceRemaps_FileTheListCannotBeReadFrom_IsZero(string content)
    {
        File.WriteAllText(_path, content);

        Assert.AreEqual(0, ProfileFunctionData.CountSequenceRemaps(_path));
    }

    [TestMethod]
    public void CountSequenceRemaps_FileThatCannotBeOpened_IsZero()
    {
        File.WriteAllText(_path, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":" + StoredList + "}}");

        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.AreEqual(0, ProfileFunctionData.CountSequenceRemaps(_path));
        }
    }

    private void AssertReadFails()
    {
        try
        {
            ProfileFunctionData.ReadSequenceRemaps(_path);
        }
        catch (InvalidDataException ex)
        {
            StringAssert.StartsWith(ex.Message, "default.json: ");
            return;
        }

        Assert.Fail("The list was read (or taken to be absent) from a file it cannot be read from.");
    }
}
