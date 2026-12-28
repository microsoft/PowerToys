// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Awake.Core.Settings;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

/// <summary>
/// Awake reads and writes its settings file with code of its own, so that it does not have to
/// load the settings library and a JSON serializer to start. The file is shared with the
/// Settings application and others, who go through <see cref="AwakeSettings"/> and
/// System.Text.Json. These tests hold the two against each other: what one writes, the other
/// writes, byte for byte, and what one takes or turns down, so does the other.
/// </summary>
[TestClass]
public class SettingsSerializerTests
{
    private const int MaximumMismatchesReported = 10;

    // What the settings library reads module settings with (SettingsUtils).
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        MaxDepth = 0,
        IncludeFields = true,
        TypeInfoResolver = SettingsSerializationContext.Default,
    };

    private static readonly JsonTypeInfo SettingsTypeInfo = ReadOptions.TypeInfoResolver!.GetTypeInfo(typeof(AwakeSettings), ReadOptions)!;

    [TestMethod]
    public void Serialize_DefaultSettings_WritesWhatTheSettingsLibraryWrites()
    {
        DateTimeOffset expiration = new(2026, 12, 27, 2, 28, 56, 123, TimeSpan.FromHours(1));

        AwakeSettings expected = new();
        expected.Properties.ExpirationDateTime = expiration;

        AwakeSettingsModel actual = new() { ExpirationDateTime = expiration };

        Assert.AreEqual(expected.ToJsonString(), Encoding.UTF8.GetString(SettingsSerializer.Serialize(actual)));
    }

    [TestMethod]
    public void Serialize_WritesTheFormatOfTheSettingsFile()
    {
        AwakeSettingsModel settings = new()
        {
            KeepDisplayOn = true,
            AllowDisplayOffWhileLocked = false,
            Mode = 2,
            IntervalHours = 1,
            IntervalMinutes = 30,
            ExpirationDateTime = new DateTimeOffset(2026, 12, 27, 2, 28, 56, TimeSpan.FromHours(-8)),
            Version = "0.98.0.0",
        };

        settings.SetTrayTime("Lunch", 2700);
        settings.SetTrayTime("Caf\u00E9 <b>", 60);

        const string Expected =
            "{\"properties\":{\"keepDisplayOn\":true,\"allowDisplayOffWhileLocked\":false,\"mode\":2,\"intervalHours\":1,\"intervalMinutes\":30," +
            "\"expirationDateTime\":\"2026-12-27T02:28:56-08:00\",\"customTrayTimes\":{\"Lunch\":2700,\"Caf\\u00E9 \\u003Cb\\u003E\":60}}," +
            "\"name\":\"Awake\",\"version\":\"0.98.0.0\"}";

        Assert.AreEqual(Expected, Encoding.UTF8.GetString(SettingsSerializer.Serialize(settings)));
    }

    [TestMethod]
    public void TryDeserialize_ReadsWhatTheSettingsLibraryWrites()
    {
        AwakeSettings written = new();
        written.Properties.KeepDisplayOn = true;
        written.Properties.AllowDisplayOffWhileLocked = false;
        written.Properties.Mode = AwakeMode.EXPIRABLE;
        written.Properties.IntervalHours = 12;
        written.Properties.IntervalMinutes = 34;
        written.Properties.ExpirationDateTime = new DateTimeOffset(2031, 2, 3, 4, 5, 6, 789, TimeSpan.FromHours(5.5));
        written.Properties.CustomTrayTimes["Lunch"] = 2700;
        written.Properties.CustomTrayTimes["Movie night"] = 10800;

        Assert.IsTrue(SettingsSerializer.TryDeserialize(Encoding.UTF8.GetBytes(written.ToJsonString()), out AwakeSettingsModel? read));

        AssertSameSettings(written, read);
    }

    [TestMethod]
    public void TryDeserialize_WithoutProperties_UsesTheDefaultsOfTheSettingsLibrary()
    {
        Assert.IsTrue(SettingsSerializer.TryDeserialize("{\"properties\":{}}"u8.ToArray(), out AwakeSettingsModel? read));

        AssertSameSettings(new AwakeSettings(), read);
    }

    [TestMethod]
    public void SettingsLibrary_HasNoPropertyAwakeDoesNotKnow()
    {
        // Every property of the settings gets a value that is not its default. What Awake reads
        // and writes again has to be what the settings library wrote: a property added to the
        // library and not to SettingsSerializer shows up here, as text that went missing.
        AwakeSettings settings = new();
        GiveEveryPropertyAnotherValue(settings);
        GiveEveryPropertyAnotherValue(settings.Properties);

        string expected = settings.ToJsonString();

        Assert.IsTrue(SettingsSerializer.TryDeserialize(Encoding.UTF8.GetBytes(expected), out AwakeSettingsModel? read), expected);
        Assert.AreEqual(expected, Encoding.UTF8.GetString(SettingsSerializer.Serialize(read)));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("{")]
    [DataRow("{\"properties\":null}")]
    [DataRow("{\"properties\":[]}")]
    [DataRow("{\"properties\":{\"mode\":\"TIMED\"}}")]
    [DataRow("{\"properties\":{\"mode\":1.0}}")]
    [DataRow("{\"properties\":{\"keepDisplayOn\":1}}")]
    [DataRow("{\"properties\":{\"keepDisplayOn\":null}}")]
    [DataRow("{\"properties\":{\"intervalHours\":-1}}")]
    [DataRow("{\"properties\":{\"intervalMinutes\":4294967296}}")]
    [DataRow("{\"properties\":{\"intervalMinutes\":\"5\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"tomorrow\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":null}}")]
    [DataRow("{\"properties\":{\"customTrayTimes\":{\"Lunch\":\"long\"}}}")]
    [DataRow("{\"properties\":{\"customTrayTimes\":[]}}")]
    [DataRow("{\"properties\":{},}")]
    [DataRow("{\"properties\":{}} x")]
    [DataRow("{\"properties\":{}}{}")]
    [DataRow("// settings\n{\"properties\":{}}")]
    [DataRow("{'properties':{}}")]
    [DataRow("{\"properties\":{\"mode\":1}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2024-02-29T24:00:01Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2024-02-29T24:01Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2024-02-29T24:00:00.0000001Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2024-02-29T25:00:00Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2024-02-30T24:00:00Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"9999-12-31T24:00:00Z\"}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"9999-12-31T24:00:00-14:00\"}}")]
    public void TryDeserialize_TurnsDownWhatTheSettingsLibraryTurnsDown(string document)
    {
        byte[] content = Encoding.UTF8.GetBytes(document);

        Assert.IsNull(ReadWithSettingsLibrary(content), "The settings library reads this document; the test is wrong about it.");
        Assert.IsFalse(SettingsSerializer.TryDeserialize(content, out _));
    }

    [TestMethod]
    [DataRow("{\"properties\":{\"mode\":1,\"keepDisplayOn\":true},\"name\":\"Awake\",\"version\":\"1.0\"}")]
    [DataRow(" {\r\n\t\"properties\" : { \"mode\" : 3 , \"expirationDateTime\" : \"2030-01-01T10:00:00+02:00\" } }\r\n")]
    [DataRow("{\"properties\":{\"mode\":7,\"intervalHours\":4294967295}}")]
    [DataRow("{\"properties\":{\"mode\":1},\"properties\":{\"keepDisplayOn\":true}}")]
    [DataRow("{\"properties\":{\"customTrayTimes\":{\"a\":1,\"b\":2,\"a\":3}}}")]
    [DataRow("{\"properties\":{\"customTrayTimes\":null}}")]
    [DataRow("{\"properties\":{\"somethingNew\":{\"a\":[1,2,{\"b\":null}]},\"mode\":2}}")]
    [DataRow("{\"Properties\":{\"mode\":2},\"properties\":{\"Mode\":2}}")]
    [DataRow("{\"propert\\u0069es\":{\"m\\u006Fde\":2}}")]
    [DataRow("{\"properties\":{\"expirationDateTime\":\"2030-01-01\"}}")]
    [DataRow("{\"properties\":{},\"name\":null,\"version\":null}")]
    [DataRow("{}")]
    public void TryDeserialize_ReadsWhatTheSettingsLibraryReads(string document)
    {
        AssertReadAlike(document);
    }

    [TestMethod]
    [DataRow("2024-02-29T24:00:00+00:00", "2024-03-01T00:00:00.0000000+00:00")]
    [DataRow("2024-02-29T24:00Z", "2024-03-01T00:00:00.0000000+00:00")]
    [DataRow("2024-12-31T24:00:00.0000000-08:00", "2025-01-01T00:00:00.0000000-08:00")]
    [DataRow("2024-02-28T24:00:00.00000009+05:30", "2024-02-29T00:00:00.0000000+05:30")]
    [DataRow("9999-12-30T24:00:00Z", "9999-12-31T00:00:00.0000000+00:00")]
    public void TryDeserialize_ReadsTheEndOfADayAsTheStartOfTheNext(string written, string expected)
    {
        // What System.Text.Json does from .NET 11 on. Awake has to read a settings file the
        // same way everything else that shares the file does.
        string document = "{\"properties\":{\"expirationDateTime\":\"" + written + "\"}}";

        AssertReadAlike(document);

        Assert.IsTrue(SettingsSerializer.TryDeserialize(Encoding.UTF8.GetBytes(document), out AwakeSettingsModel? read));
        Assert.AreEqual(expected, read!.ExpirationDateTime.ToString("o", CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void TryDeserialize_IgnoresNullCharactersAroundTheText()
    {
        // What a file system in trouble can leave in a settings file
        // (https://github.com/microsoft/PowerToys/issues/6413).
        AssertReadAlike("\0\0{\"properties\":{\"mode\":1}}\0\0\0\0");
    }

    [TestMethod]
    [DataRow(7)]
    [DataRow(8)]
    [DataRow(9)]
    public void TryDeserialize_ReadsAnyNumberOfTrayTimesAsTheSettingsLibraryDoes(int seed)
    {
        // Awake finds an interval that is named a second time by looking at each one it has,
        // and from a number of them on in an index. Either way the intervals have to come out
        // as the settings library has them: in the order in which their names first appeared,
        // each with the value that was given last.
        Random random = new(seed);

        for (int count = 0; count <= 120; count++)
        {
            StringBuilder document = new("{\"properties\":{\"customTrayTimes\":{");

            for (int i = 0; i < count; i++)
            {
                if (i != 0)
                {
                    document.Append(',');
                }

                // Few names for many entries: most entries change one that came before. Names
                // that differ in case only are different names.
                string name = (random.Next(2) == 0 ? "Interval " : "interval ") + random.Next((count / 3) + 1).ToString(CultureInfo.InvariantCulture);

                document.Append('"').Append(name).Append("\":").Append(random.Next().ToString(CultureInfo.InvariantCulture));
            }

            document.Append("}}}");

            AssertReadAlike(document.ToString());
        }
    }

    [TestMethod]
    public void SetTrayTime_KeepsTheOrderOfTheNamesAndTheLastValueOfEach()
    {
        Random random = new(5);
        AwakeSettingsModel model = new();
        Dictionary<string, uint> expected = [];

        // More than once: a model that held many intervals and was emptied is as good as new.
        foreach (int entries in new[] { 700, 9, 40, 0, 17 })
        {
            for (int i = 0; i < entries; i++)
            {
                string name = "Interval " + random.Next((entries / 3) + 1).ToString(CultureInfo.InvariantCulture);
                uint seconds = (uint)random.Next();

                model.SetTrayTime(name, seconds);
                expected[name] = seconds;

                Assert.HasCount(model.TrayTimeCount, expected);
            }

            CollectionAssert.AreEqual(expected.Keys.ToArray(), model.TrayTimeNames.AsSpan(0, model.TrayTimeCount).ToArray());
            CollectionAssert.AreEqual(expected.Values.ToArray(), model.TrayTimeSeconds.AsSpan(0, model.TrayTimeCount).ToArray());

            model.ClearTrayTimes();
            expected.Clear();

            Assert.AreEqual(0, model.TrayTimeCount);
        }
    }

    [TestMethod]
    [DataRow(11)]
    [DataRow(22)]
    [DataRow(33)]
    public void TryDeserialize_AgreesWithTheSettingsLibraryOnAnyDocument(int seed)
    {
        const int Rounds = 12000;

        SettingsDocumentGenerator generator = new(new Random(seed));
        List<string> mismatches = [];
        int accepted = 0;

        for (int round = 0; round < Rounds && mismatches.Count < MaximumMismatchesReported; round++)
        {
            byte[] document = generator.NextSettingsDocument();

            if (ReadWithSettingsLibrary(document) != null)
            {
                accepted++;
            }

            string? mismatch = CompareReading(document);
            if (mismatch != null)
            {
                mismatches.Add(mismatch);
            }
        }

        Assert.IsEmpty(mismatches, string.Join(Environment.NewLine, mismatches));

        // The documents were of both kinds, those to read and those to turn down.
        Assert.IsGreaterThan(Rounds / 4, accepted);
        Assert.IsLessThan(Rounds - (Rounds / 4), accepted);
    }

    [TestMethod]
    [DataRow(11)]
    [DataRow(22)]
    [DataRow(33)]
    public void Serialize_AgreesWithTheSettingsLibraryOnAnySettings(int seed)
    {
        const int Rounds = 12000;

        Random random = new(seed);
        SettingsDocumentGenerator generator = new(random);
        List<string> mismatches = [];

        for (int round = 0; round < Rounds && mismatches.Count < MaximumMismatchesReported; round++)
        {
            AwakeSettingsModel model = new();
            AwakeSettings library = new();

            model.KeepDisplayOn = library.Properties.KeepDisplayOn = random.Next(2) == 0;
            model.AllowDisplayOffWhileLocked = library.Properties.AllowDisplayOffWhileLocked = random.Next(2) == 0;

            // Any number can stand for the mode in the file.
            model.Mode = random.Next(6) == 0 ? random.Next(int.MinValue, int.MaxValue) : random.Next(0, 4);
            library.Properties.Mode = (AwakeMode)model.Mode;

            model.IntervalHours = library.Properties.IntervalHours = generator.NextUInt32();
            model.IntervalMinutes = library.Properties.IntervalMinutes = generator.NextUInt32();
            model.ExpirationDateTime = library.Properties.ExpirationDateTime = generator.NextDate();
            model.Name = library.Name = random.Next(8) == 0 ? null! : generator.NextText();
            model.Version = library.Version = random.Next(8) == 0 ? null! : generator.NextText();

            int trayTimes = random.Next(5);
            for (int i = 0; i < trayTimes; i++)
            {
                string name = generator.NextText();
                uint seconds = generator.NextUInt32();

                model.SetTrayTime(name, seconds);
                library.Properties.CustomTrayTimes[name] = seconds;
            }

            byte[] expected = Encoding.UTF8.GetBytes(library.ToJsonString());
            byte[] actual = SettingsSerializer.Serialize(model);

            if (!expected.AsSpan().SequenceEqual(actual))
            {
                mismatches.Add("Expected " + Describe(expected) + ", written " + Describe(actual));
                continue;
            }

            // And what was written reads back as itself.
            string? mismatch = CompareReading(actual);
            if (mismatch != null)
            {
                mismatches.Add(mismatch);
            }
        }

        Assert.IsEmpty(mismatches, string.Join(Environment.NewLine, mismatches));
    }

    [TestMethod]
    [DataRow(11)]
    [DataRow(22)]
    [DataRow(33)]
    public void TryReadLanguageTag_AgreesWithTheLanguageHelperOnAnyDocument(int seed)
    {
        const int Rounds = 12000;

        SettingsDocumentGenerator generator = new(new Random(seed));
        List<string> mismatches = [];
        int accepted = 0;

        for (int round = 0; round < Rounds && mismatches.Count < MaximumMismatchesReported; round++)
        {
            byte[] document = generator.NextLanguageDocument();

            bool expectedValid = TryReadLanguageTagWithJsonSerializer(document, out string expected);
            bool valid = SettingsSerializer.TryReadLanguageTag(document, out string actual);

            if (expectedValid)
            {
                accepted++;
            }

            if (valid != expectedValid)
            {
                mismatches.Add((expectedValid ? "Valid for the language helper only: " : "Valid for Awake only: ") + Describe(document));
            }
            else if (valid && expected != actual)
            {
                mismatches.Add("Language '" + expected + "' read as '" + actual + "': " + Describe(document));
            }
        }

        Assert.IsEmpty(mismatches, string.Join(Environment.NewLine, mismatches));
        Assert.IsGreaterThan(Rounds / 4, accepted);
    }

    [TestMethod]
    [DataRow("{\"language\":\"de-DE\"}", "de-DE")]
    [DataRow("{\"language\":\"\"}", "")]
    [DataRow("{\"language\":null}", "")]
    [DataRow("{}", "")]
    [DataRow("null", "")]
    [DataRow(" { \"other\" : [ 1 , 2 ] , \"language\" : \"fr-FR\" } ", "fr-FR")]
    [DataRow("{\"language\":\"de-DE\",\"language\":\"it-IT\"}", "it-IT")]
    public void TryReadLanguageTag_ReadsTheLanguageFile(string document, string expected)
    {
        byte[] content = Encoding.UTF8.GetBytes(document);

        Assert.IsTrue(TryReadLanguageTagWithJsonSerializer(content, out string oracle));
        Assert.AreEqual(expected, oracle, "The language helper reads something else; the test is wrong about it.");

        Assert.IsTrue(SettingsSerializer.TryReadLanguageTag(content, out string actual));
        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("[]")]
    [DataRow("{\"language\":5}")]
    [DataRow("{\"language\":\"de-DE\"} x")]
    public void TryReadLanguageTag_TurnsDownWhatIsNotALanguageFile(string document)
    {
        byte[] content = Encoding.UTF8.GetBytes(document);

        Assert.IsFalse(TryReadLanguageTagWithJsonSerializer(content, out _), "The language helper reads this document; the test is wrong about it.");
        Assert.IsFalse(SettingsSerializer.TryReadLanguageTag(content, out _));
    }

    // Reads a settings file the way the settings library does (SettingsUtils.GetFile): the text
    // of the file, without null characters around it, deserialized with the type information of
    // the library. Returns null when that fails or yields nothing Awake could work with, which
    // had Awake report that the file could not be read.
    private static AwakeSettings? ReadWithSettingsLibrary(byte[] content)
    {
        try
        {
            AwakeSettings? settings = (AwakeSettings?)JsonSerializer.Deserialize(ReadAllText(content).Trim('\0'), SettingsTypeInfo);

            return settings?.Properties == null ? null : settings;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Reads a language file the way ManagedCommon.LanguageHelper does.
    private static bool TryReadLanguageTagWithJsonSerializer(byte[] content, out string languageTag)
    {
        try
        {
            languageTag = JsonSerializer.Deserialize<LanguageFile>(ReadAllText(content))?.LanguageTag ?? string.Empty;
            return true;
        }
        catch (Exception)
        {
            languageTag = string.Empty;
            return false;
        }
    }

    // What File.ReadAllText makes of the content of a file.
    private static string ReadAllText(byte[] content)
    {
        using StreamReader reader = new(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    // Returns what differs between the two ways of reading a document, or null when nothing does.
    private static string? CompareReading(byte[] document)
    {
        AwakeSettings? expected = ReadWithSettingsLibrary(document);
        bool read = SettingsSerializer.TryDeserialize(document, out AwakeSettingsModel? actual);

        if (expected == null)
        {
            return read ? "Read by Awake only: " + Describe(document) : null;
        }

        if (!read)
        {
            return "Read by the settings library only: " + Describe(document);
        }

        string? difference = FindDifference(expected, actual!);

        return difference == null ? null : difference + ": " + Describe(document);
    }

    // Holds what Awake reads of a document against what the settings library reads of it.
    private static void AssertReadAlike(string document)
    {
        byte[] content = Encoding.UTF8.GetBytes(document);

        AwakeSettings? expected = ReadWithSettingsLibrary(content);

        Assert.IsNotNull(expected, "The settings library does not read this document; the test is wrong about it.");
        Assert.IsTrue(SettingsSerializer.TryDeserialize(content, out AwakeSettingsModel? read));

        AssertSameSettings(expected, read);
    }

    private static void AssertSameSettings(AwakeSettings expected, AwakeSettingsModel? actual)
    {
        Assert.IsNotNull(actual);
        Assert.IsNull(FindDifference(expected, actual));
    }

    private static string? FindDifference(AwakeSettings expected, AwakeSettingsModel actual)
    {
        AwakeProperties properties = expected.Properties;

        if (properties.KeepDisplayOn != actual.KeepDisplayOn)
        {
            return "keepDisplayOn differs";
        }

        if (properties.AllowDisplayOffWhileLocked != actual.AllowDisplayOffWhileLocked)
        {
            return "allowDisplayOffWhileLocked differs";
        }

        if ((int)properties.Mode != actual.Mode)
        {
            return "mode " + (int)properties.Mode + " read as " + actual.Mode;
        }

        if (properties.IntervalHours != actual.IntervalHours)
        {
            return "intervalHours " + properties.IntervalHours + " read as " + actual.IntervalHours;
        }

        if (properties.IntervalMinutes != actual.IntervalMinutes)
        {
            return "intervalMinutes " + properties.IntervalMinutes + " read as " + actual.IntervalMinutes;
        }

        if (expected.Name != actual.Name)
        {
            return "name '" + expected.Name + "' read as '" + actual.Name + "'";
        }

        if (expected.Version != actual.Version)
        {
            return "version '" + expected.Version + "' read as '" + actual.Version + "'";
        }

        // A file that does not say when the keep-awake expires stands for now, in both: the
        // moment each of them was asked.
        DateTimeOffset expectedExpiration = properties.ExpirationDateTime;
        DateTimeOffset actualExpiration = actual.ExpirationDateTime;
        DateTimeOffset now = DateTimeOffset.Now;
        bool bothNow = (now - expectedExpiration).Duration() < TimeSpan.FromMinutes(1) && (now - actualExpiration).Duration() < TimeSpan.FromMinutes(1);

        if (!bothNow && (expectedExpiration.Ticks != actualExpiration.Ticks || expectedExpiration.Offset != actualExpiration.Offset))
        {
            return "expirationDateTime " + expectedExpiration.ToString("o", CultureInfo.InvariantCulture) + " read as " + actualExpiration.ToString("o", CultureInfo.InvariantCulture);
        }

        KeyValuePair<string, uint>[] trayTimes = properties.CustomTrayTimes.ToArray();

        if (trayTimes.Length != actual.TrayTimeCount)
        {
            return trayTimes.Length + " custom tray times read as " + actual.TrayTimeCount;
        }

        for (int i = 0; i < trayTimes.Length; i++)
        {
            if (trayTimes[i].Key != actual.TrayTimeNames[i] || trayTimes[i].Value != actual.TrayTimeSeconds[i])
            {
                return "custom tray time " + i + " differs";
            }
        }

        return null;
    }

    // Sets every property of the object to a value other than the one it has.
    private static void GiveEveryPropertyAnotherValue(object target)
    {
        foreach (PropertyInfo property in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            switch (property.GetValue(target))
            {
                case bool flag:
                    property.SetValue(target, !flag);
                    break;

                case uint number:
                    property.SetValue(target, number + 41);
                    break;

                case AwakeMode:
                    property.SetValue(target, AwakeMode.EXPIRABLE);
                    break;

                case DateTimeOffset:
                    property.SetValue(target, new DateTimeOffset(2031, 2, 3, 4, 5, 6, 789, TimeSpan.FromHours(-8)));
                    break;

                case string text:
                    property.SetValue(target, text + " (changed)");
                    break;

                case Dictionary<string, uint> trayTimes:
                    trayTimes["Lunch"] = 2700;
                    trayTimes["Movie night"] = 10800;
                    break;

                case AwakeProperties:
                    // Seen to by the caller.
                    break;

                default:
                    Assert.Fail(
                        target.GetType().Name + "." + property.Name + " is of a type this test does not know. Awake reads and writes the settings " +
                        "file with code of its own: teach SettingsSerializer and AwakeSettingsModel the property, then this test its type.");
                    break;
            }
        }
    }

    // The bytes of a document in a form that can be read in a test report.
    private static string Describe(byte[] document)
    {
        StringBuilder text = new();

        foreach (byte value in document)
        {
            if (value >= 0x20 && value < 0x7F && value != (byte)'\\')
            {
                text.Append((char)value);
            }
            else
            {
                text.Append("\\x").Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return text.ToString();
    }

    // The content of the PowerToys language file, as ManagedCommon.LanguageHelper declares it.
    private sealed class LanguageFile
    {
        [JsonPropertyName("language")]
        public string? LanguageTag { get; set; }
    }
}
