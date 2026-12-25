#pragma warning disable IDE0073
// Copyright (c) Brice Lambson
// The Brice Lambson licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.  Code forked from Brice Lambson's https://github.com/bricelam/ImageResizer/
#pragma warning restore IDE0073

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ImageResizer.Helpers;
using ImageResizer.Models;
using ImageResizer.Test;
using ManagedCommon;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImageResizer.Properties
{
    [TestClass]
    public class SettingsTests
    {
        private static readonly JsonSerializerOptions _serializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
        };

        public SettingsTests()
        {
            // Change settings.json path to a temp file
            Settings.SettingsPath = ".\\test_settings.json";
        }

        [ClassInitialize]
        public static void ClassInitialize(TestContext context)
        {
            ResourceLoaderInstance.GetString = key => key;
        }

        [TestMethod]
        public void AllSizesPropagatesSizesCollectionEvents()
        {
            var settings = new Settings
            {
                CustomSize = new CustomSize(),
            };

            settings.Sizes.Clear();
            var ncc = (INotifyCollectionChanged)settings.AllSizes;

            var result = AssertEx.Raises<NotifyCollectionChangedEventArgs>(
                h => ncc.CollectionChanged += h,
                h => ncc.CollectionChanged -= h,
                () => settings.Sizes.Add(new ResizeSize()));

            Assert.AreEqual(NotifyCollectionChangedAction.Add, result.Arguments.Action);
        }

        [TestMethod]
        public void AllSizesPropagatesSizesPropertyEvents()
        {
            var settings = new Settings
            {
                CustomSize = new CustomSize(),
            };

            settings.Sizes.Clear();

            var result = false;
            ((INotifyPropertyChanged)settings.AllSizes).PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == "Item[]")
                {
                    result = true;
                }
            };

            settings.Sizes.Add(new ResizeSize());

            Assert.IsTrue(result);
        }

        [TestMethod]
        public void AllSizesContainsSizes()
        {
            var settings = new Settings
            {
                CustomSize = new CustomSize(),
            };

            settings.Sizes.Add(new ResizeSize());
            CollectionAssert.Contains(settings.AllSizes.ToList(), settings.Sizes[0]);
        }

        [TestMethod]
        public void AllSizesContainsCustomSize()
        {
            var settings = new Settings
            {
                CustomSize = new CustomSize(),
            };
            settings.Sizes.Clear();

            CollectionAssert.Contains(settings.AllSizes.ToList(), settings.CustomSize);
        }

        [TestMethod]
        public void AllSizesHandlesPropertyEventsForCustomSize()
        {
            var originalCustomSize = new CustomSize();
            var settings = new Settings
            {
                CustomSize = originalCustomSize,
            };

            settings.Sizes.Clear();
            var ncc = (INotifyCollectionChanged)settings.AllSizes;

            var result = AssertEx.Raises<NotifyCollectionChangedEventArgs>(
                h => ncc.CollectionChanged += h,
                h => ncc.CollectionChanged -= h,
                () => settings.CustomSize = new CustomSize());

            // Reset is used instead of Replace to avoid ArgumentOutOfRangeException
            // when notifying changes for virtual items (CustomSize/AiSize) that exist
            // outside the bounds of the underlying _sizes collection.
            Assert.AreEqual(NotifyCollectionChangedAction.Reset, result.Arguments.Action);
        }

        [TestMethod]
        public void FileNameFormatWorks()
        {
            var settings = new Settings { FileName = "{T}%1e%2s%3t%4%5%6%7" };

            var result = settings.FileNameFormat;

            Assert.AreEqual("{{T}}{0}e{1}s{2}t{3}{4}{5}%7", result);
        }

        [TestMethod]
        public void FileNameFormatUpdatesWhenFileNameChangesAfterRead()
        {
            var settings = new Settings { FileName = "%1 (%2)" };
            Assert.AreEqual("{0} ({1})", settings.FileNameFormat);

            settings.FileName = "%1_custom";

            Assert.AreEqual("{0}_custom", settings.FileNameFormat);
        }

        [TestMethod]
        public void SaveDoesNotWriteFileNameFormat()
        {
            var settings = new Settings();

            settings.Save();

            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            StringAssert.Contains(json, "\"imageresizer_fileName\"");
            Assert.IsFalse(json.Contains("FileNameFormat", System.StringComparison.Ordinal), json);
        }

        [TestMethod]
        public void ReloadWithoutSettingsFileHonorsFileNameSetAfterwards()
        {
            // Mirrors the CLI first run: Reload() saves defaults because settings.json is missing,
            // then the --filename option is applied.
            var settings = new Settings();
            Assert.IsFalse(System.IO.File.Exists(Settings.SettingsPath));

            settings.Reload();
            settings.FileName = "%1_custom";

            Assert.IsTrue(System.IO.File.Exists(Settings.SettingsPath));
            Assert.AreEqual("{0}_custom", settings.FileNameFormat);
        }

        [TestMethod]
        public void ReloadIgnoresFileNameFormatFromOlderSettingsFile()
        {
            // Older builds wrote a computed "FileNameFormat" value into settings.json.
            var json = "{\"name\":\"Image Resizer\",\"version\":\"1\",\"properties\":{"
                + "\"FileNameFormat\":\"{0} ({1})\","
                + "\"imageresizer_fileName\":{\"value\":\"%1_old\"}}}";
            System.IO.File.WriteAllText(Settings.SettingsPath, json);
            var settings = new Settings();

            settings.Reload();

            Assert.AreEqual("%1_old", settings.FileName);
            Assert.AreEqual("{0}_old", settings.FileNameFormat);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        public void SelectedSizeReturnsCustomSizeWhenOutOfRange(int index)
        {
            var settings = new Settings
            {
                SelectedSizeIndex = index,
                CustomSize = new CustomSize(),
            };
            settings.Sizes.Clear();

            var result = settings.SelectedSize;

            Assert.AreEqual(settings.CustomSize, result);
        }

        [TestMethod]
        public void SelectedSizeReturnsSizeWhenInRange()
        {
            var settings = new Settings
            {
                SelectedSizeIndex = 0,
            };

            settings.Sizes.Add(new ResizeSize());
            var result = settings.SelectedSize;

            Assert.AreEqual(settings.Sizes[0], result);
        }

        [TestMethod]
        public void IDataErrorInfoErrorReturnsEmpty()
        {
            var settings = new Settings();

            var result = ((IDataErrorInfo)settings).Error;

            Assert.AreEqual(result, string.Empty);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(101)]
        public void IDataErrorInfoItemJpegQualityLevelReturnsErrorWhenOutOfRange(int value)
        {
            var settings = new Settings { JpegQualityLevel = value };

            var result = ((IDataErrorInfo)settings)["JpegQualityLevel"];

            // With test ResourceLoaderInstance, GetString returns the key itself ("ValueMustBeBetween")
            // which becomes the CompositeFormat. Format it the same way the production code does.
            var expectedFormat = CompositeFormat.Parse(ResourceLoaderInstance.GetString("ValueMustBeBetween"));
            Assert.AreEqual(
                string.Format(CultureInfo.InvariantCulture, expectedFormat, 1, 100),
                result);
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(100)]
        public void IDataErrorInfoItemJpegQualityLevelReturnsEmptyWhenInRange(int value)
        {
            var settings = new Settings { JpegQualityLevel = value };

            var result = ((IDataErrorInfo)settings)["JpegQualityLevel"];

            Assert.AreEqual(result, string.Empty);
        }

        [TestMethod]
        public void IDataErrorInfoItemReturnsEmptyWhenNotJpegQualityLevel()
        {
            var settings = new Settings();

            var result = ((IDataErrorInfo)settings)["Unknown"];

            Assert.AreEqual(result, string.Empty);
        }

        [TestMethod]
        public void ReloadCreatesFileWhenFileNotFound()
        {
            // Arrange
            var settings = new Settings();

            // Assert
            Assert.IsFalse(System.IO.File.Exists(Settings.SettingsPath));

            // Act
            settings.Reload();

            // Assert
            Assert.IsTrue(System.IO.File.Exists(Settings.SettingsPath));
        }

        [TestMethod]
        public void SaveCreatesFile()
        {
            // Arrange
            var settings = new Settings();

            // Assert
            Assert.IsFalse(System.IO.File.Exists(Settings.SettingsPath));

            // Act
            settings.Save();

            // Assert
            Assert.IsTrue(System.IO.File.Exists(Settings.SettingsPath));
        }

        [TestMethod]
        public void SaveJsonIsReadableByReload()
        {
            // Arrange
            var settings = new Settings();

            // Assert
            Assert.IsFalse(System.IO.File.Exists(Settings.SettingsPath));

            // Act
            settings.Save();
            settings.Reload();  // If the JSON file created by Save() is not readable this function will throw an error

            // Assert
            Assert.IsTrue(System.IO.File.Exists(Settings.SettingsPath));
        }

        [TestMethod]
        public void ReloadRaisesPropertyChanged()
        {
            // Arrange
            var settings = new Settings();
            settings.SelectedSizeIndex = 2;
            settings.Save();

            // Reset to default so Reload will trigger a real change
            settings.SelectedSizeIndex = 0;

            var shrinkOnlyChanged = false;
            var replaceChanged = false;
            var ignoreOrientationChanged = false;
            var jpegQualityLevelChanged = false;
            var pngInterlaceOptionChanged = false;
            var tiffCompressOptionChanged = false;
            var fileNameChanged = false;
            var keepDateModifiedChanged = false;
            var fallbackEncoderChanged = false;
            var customSizeChanged = false;
            var selectedSizeIndexChanged = false;

            settings.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == "ShrinkOnly")
                {
                    shrinkOnlyChanged = true;
                }
                else if (e.PropertyName == "Replace")
                {
                    replaceChanged = true;
                }
                else if (e.PropertyName == "IgnoreOrientation")
                {
                    ignoreOrientationChanged = true;
                }
                else if (e.PropertyName == "JpegQualityLevel")
                {
                    jpegQualityLevelChanged = true;
                }
                else if (e.PropertyName == "PngInterlaceOption")
                {
                    pngInterlaceOptionChanged = true;
                }
                else if (e.PropertyName == "TiffCompressOption")
                {
                    tiffCompressOptionChanged = true;
                }
                else if (e.PropertyName == "FileName")
                {
                    fileNameChanged = true;
                }
                else if (e.PropertyName == "KeepDateModified")
                {
                    keepDateModifiedChanged = true;
                }
                else if (e.PropertyName == "FallbackEncoder")
                {
                    fallbackEncoderChanged = true;
                }
                else if (e.PropertyName == "CustomSize")
                {
                    customSizeChanged = true;
                }
                else if (e.PropertyName == "SelectedSizeIndex")
                {
                    selectedSizeIndexChanged = true;
                }
            };

            // Act
            settings.Reload();

            // Assert
            Assert.IsTrue(shrinkOnlyChanged);
            Assert.IsTrue(replaceChanged);
            Assert.IsTrue(ignoreOrientationChanged);
            Assert.IsTrue(jpegQualityLevelChanged);
            Assert.IsTrue(pngInterlaceOptionChanged);
            Assert.IsTrue(tiffCompressOptionChanged);
            Assert.IsTrue(fileNameChanged);
            Assert.IsTrue(keepDateModifiedChanged);
            Assert.IsTrue(fallbackEncoderChanged);
            Assert.IsTrue(customSizeChanged);
            Assert.IsTrue(selectedSizeIndexChanged);
        }

        [TestMethod]
        public void SystemTextJsonDeserializesCorrectly()
        {
            // Generated Settings file in 0.72
            var defaultInput =
                "{\r\n  \"properties\": {\r\n    \"imageresizer_selectedSizeIndex\": {\r\n      \"value\": 1\r\n    },\r\n    \"imageresizer_shrinkOnly\": {\r\n      \"value\": true\r\n    },\r\n    \"imageresizer_replace\": {\r\n      \"value\": true\r\n    },\r\n    \"imageresizer_ignoreOrientation\": {\r\n      \"value\": false\r\n    },\r\n    \"imageresizer_jpegQualityLevel\": {\r\n      \"value\": 91\r\n    },\r\n    \"imageresizer_pngInterlaceOption\": {\r\n      \"value\": 1\r\n    },\r\n    \"imageresizer_tiffCompressOption\": {\r\n      \"value\": 1\r\n    },\r\n    \"imageresizer_fileName\": {\r\n      \"value\": \"%1 %1 (%2)\"\r\n    },\r\n    \"imageresizer_sizes\": {\r\n      \"value\": [\r\n        {\r\n          \"Id\": 0,\r\n          \"ExtraBoxOpacity\": 100,\r\n          \"EnableEtraBoxes\": true,\r\n          \"name\": \"Small-NotDefault\",\r\n          \"fit\": 1,\r\n          \"width\": 854,\r\n          \"height\": 480,\r\n          \"unit\": 3\r\n        },\r\n        {\r\n          \"Id\": 3,\r\n          \"ExtraBoxOpacity\": 100,\r\n          \"EnableEtraBoxes\": true,\r\n          \"name\": \"Phone\",\r\n          \"fit\": 1,\r\n          \"width\": 320,\r\n          \"height\": 568,\r\n          \"unit\": 3\r\n        }\r\n      ]\r\n    },\r\n    \"imageresizer_keepDateModified\": {\r\n      \"value\": false\r\n    },\r\n    \"imageresizer_fallbackEncoder\": {\r\n      \"value\": \"19e4a5aa-5662-4fc5-a0c0-1758028e1057\"\r\n    },\r\n    \"imageresizer_customSize\": {\r\n      \"value\": {\r\n        \"Id\": 4,\r\n        \"ExtraBoxOpacity\": 100,\r\n        \"EnableEtraBoxes\": true,\r\n        \"name\": \"custom\",\r\n        \"fit\": 1,\r\n        \"width\": 1024,\r\n        \"height\": 640,\r\n        \"unit\": 3\r\n      }\r\n    }\r\n  },\r\n  \"name\": \"Image Resizer\",\r\n  \"version\": \"1\"\r\n}";

            // Execute readFile/writefile twice and see if serialized string is still correct
            var resultWrapper = JsonSerializer.Deserialize<SettingsWrapper>(defaultInput);
            var serializedInput = JsonSerializer.Serialize(resultWrapper, _serializerOptions);
            var resultWrapper2 = JsonSerializer.Deserialize<SettingsWrapper>(serializedInput);
            var serializedInput2 = JsonSerializer.Serialize(resultWrapper2, _serializerOptions);

            Assert.AreEqual(serializedInput, serializedInput2);
            Assert.AreEqual("Image Resizer", resultWrapper2.Name);
            Assert.AreEqual("1", resultWrapper2.Version);
            Assert.IsNotNull(resultWrapper2.Properties);
            Assert.IsTrue(resultWrapper2.Properties.ShrinkOnly);
            Assert.IsTrue(resultWrapper2.Properties.Replace);
            Assert.AreEqual(91, resultWrapper2.Properties.JpegQualityLevel);
            Assert.AreEqual(1, (int)resultWrapper2.Properties.PngInterlaceOption);
            Assert.AreEqual(1, (int)resultWrapper2.Properties.TiffCompressOption);
            Assert.AreEqual("%1 %1 (%2)", resultWrapper2.Properties.FileName);
            Assert.AreEqual(2, resultWrapper2.Properties.Sizes.Count);
            Assert.IsFalse(resultWrapper2.Properties.KeepDateModified);
            Assert.AreEqual("Small-NotDefault", resultWrapper2.Properties.Sizes[0].Name);
        }

        [TestMethod]
        public void ReloadPreservesSelectionByIdWhenPresetEdited()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Medium", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 1; // Select "Medium"
            settings.Save();

            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            json = json.Replace("\"Medium\"", "\"Medium-Edited\"");
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(1, settings.SelectedSizeIndex, "Selection should be preserved after name edit.");
            Assert.AreEqual("Medium-Edited", settings.SelectedSize.Name, "Selected size name should reflect edited name.");
        }

        [TestMethod]
        public void ReloadFallsBackWhenSelectedPresetIsDeleted()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Medium", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 1; // Select "Medium"
            settings.Save();

            // Remove the "Medium" preset from the saved JSON.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.Sizes.RemoveAt(1);
            wrapper.Properties.SelectedSizeIndex = 0; // Simulate fall back to the first preset.
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(0, settings.SelectedSizeIndex, "Selection should fall back to first preset after deletion.");
        }

        /// <summary>
        /// Verifies the dynamic fallback path (_isFirstLoad == false): when the currently-selected
        /// preset is deleted by an external save while the app is running, a subsequent reload
        /// should fall back to CustomSize rather than using the stale index from the file.
        /// </summary>
        [TestMethod]
        public void ReloadFallsBackToCustomSizeWhenSelectedPresetDeletedDuringSession()
        {
            // Arrange: perform the first load to transition _isFirstLoad → false.
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Medium", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.Save();
            settings.Reload(); // first load: _isFirstLoad true → false

            // Select "Medium" after first load (simulates user interaction).
            settings.SelectedSizeIndex = 1;

            // Simulate an external save that removes the "Medium" preset.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.Sizes.RemoveAt(1);
            System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));

            // Act: second reload (_isFirstLoad == false) – ID-based matching path.
            settings.Reload();

            // Assert: id=1 (Medium) no longer exists → fall back to CustomSize.
            Assert.AreEqual(
                settings.Sizes.Count,
                settings.SelectedSizeIndex,
                "Should fall back to CustomSize when the selected preset is deleted during an active session.");
            Assert.IsInstanceOfType<CustomSize>(
                settings.SelectedSize,
                "SelectedSize should be CustomSize after the selected preset is deleted.");
        }

        [TestMethod]
        public void ReloadPreservesCustomSizeSelection()
        {
            var settings = new Settings();
            settings.SelectedSizeIndex = settings.Sizes.Count;  // Select Custom Size
            settings.Save();

            // Modify a different setting in the saved file.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.ShrinkOnly = false;
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(settings.Sizes.Count, settings.SelectedSizeIndex, "Custom size selection should be preserved after reload.");
            Assert.IsInstanceOfType<CustomSize>(settings.SelectedSize, "Selected size should be of type CustomSize.");
        }

        [TestMethod]
        public void ReloadHandlesInvalidSelectedSizeIndex()
        {
            var settings = new Settings();
            settings.Save();

            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.SelectedSizeIndex = 999; // Invalid index
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(settings.Sizes.Count, settings.SelectedSizeIndex, "Invalid SelectedSizeIndex should fall back to Custom Size.");
        }

        [TestMethod]
        public void ReloadHandlesNegativeSelectedSizeIndex()
        {
            var settings = new Settings();
            settings.Save();

            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.SelectedSizeIndex = -5; // Invalid negative index
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(settings.Sizes.Count, settings.SelectedSizeIndex, "Negative SelectedSizeIndex should fall back to Custom Size.");
        }

        [TestMethod]
        public void IdRecoveryHelperRecoversDuplicateIds()
        {
            var sizes = new List<ResizeSize>
            {
                new(0, "Size1", ResizeFit.Fit, 800, 600, ResizeUnit.Pixel),
                new(0, "Size2", ResizeFit.Fit, 1024, 768, ResizeUnit.Pixel), // Duplicate ID
                new(2, "Size3", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel),
            };

            IdRecoveryHelper.RecoverInvalidIds(sizes);

            Assert.AreEqual(0, sizes[0].Id, "First item should keep its original ID.");
            Assert.AreEqual(1, sizes[1].Id, "Second item should have been assigned a new unique ID.");
            Assert.AreEqual(2, sizes[2].Id, "Third item should keep its original ID.");
        }

        [TestMethod]
        public void IdRecoveryHelperPreservesOrder()
        {
            var sizes = new List<ResizeSize>
            {
                new(5, "Size1", ResizeFit.Fit, 800, 600, ResizeUnit.Pixel),
                new(2, "Size2", ResizeFit.Fit, 1024, 768, ResizeUnit.Pixel),
                new(4, "Size3", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel),
            };

            IdRecoveryHelper.RecoverInvalidIds(sizes);

            Assert.AreEqual("Size1", sizes[0].Name, "Items should retain the same order.");
            Assert.AreEqual("Size2", sizes[1].Name, "Items should retain the same order.");
            Assert.AreEqual("Size3", sizes[2].Name, "Items should retain the same order.");
        }

        [TestMethod]
        public void IdRecoveryHelperHandlesMultipleDuplicates()
        {
            var sizes = new List<ResizeSize>
            {
                new(1, "Size1", ResizeFit.Fit, 800, 600, ResizeUnit.Pixel),
                new(1, "Size2", ResizeFit.Fit, 1024, 768, ResizeUnit.Pixel), // Duplicate ID
                new(1, "Size3", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel), // Duplicate ID
            };

            IdRecoveryHelper.RecoverInvalidIds(sizes);

            Assert.AreEqual(1, sizes[0].Id, "First item should keep its original ID.");
            Assert.AreEqual(0, sizes[1].Id, "Second item should have been assigned a new unique ID.");
            Assert.AreEqual(2, sizes[2].Id, "Third item should have been assigned a new unique ID.");
        }

        [TestMethod]
        public void IdRecoveryHelperFillsGaps()
        {
            var sizes = new List<ResizeSize>
            {
                new(0, "Size1", ResizeFit.Fit, 800, 600, ResizeUnit.Pixel),
                new(4, "Size2", ResizeFit.Fit, 1024, 768, ResizeUnit.Pixel),
                new(4, "Size3", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel), // Duplicate ID
            };

            IdRecoveryHelper.RecoverInvalidIds(sizes);

            Assert.AreEqual(0, sizes[0].Id, "First item should keep its original ID.");
            Assert.AreEqual(4, sizes[1].Id, "Second item should keep its original ID.");
            Assert.AreEqual(1, sizes[2].Id, "Third item should have been assigned the first available ID.");
        }

        [TestMethod]
        public void SelectedSizeIndexSetterDoesNotNotifyWhenValueUnchanged()
        {
            var settings = new Settings();
            settings.SelectedSizeIndex = 0;

            bool isNotified = false;
            settings.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == nameof(settings.SelectedSizeIndex))
                {
                    isNotified = true;
                }
            };

            settings.SelectedSizeIndex = 0; // Setting to the same value

            Assert.IsFalse(isNotified, "PropertyChanged should not be raised when setting the same value.");
        }

        [TestMethod]
        public void SelectedSizeIndexSetterNotifiesWhenValueChanged()
        {
            var settings = new Settings();
            settings.SelectedSizeIndex = 0;

            bool isNotified = false;
            settings.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == nameof(settings.SelectedSizeIndex))
                {
                    isNotified = true;
                }
            };

            settings.SelectedSizeIndex = 1; // Setting to a different value

            Assert.IsTrue(isNotified, "PropertyChanged should be raised when setting a different value.");
        }

        [TestMethod]
        public void SelectedSizeReturnsCorrectItemAfterReload()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Medium", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 1;
            settings.Save();

            settings.Reload();

            Assert.AreEqual("Medium", settings.SelectedSize.Name, "SelectedSize should return the correct item after reload.");
            Assert.AreEqual(1, (settings.SelectedSize as IHasId)?.Id, "SelectedSize should have the correct ID after reload.");
        }

        [TestMethod]
        public void ReloadUpdatesCustomSizeInstance()
        {
            var settings = new Settings();
            var originalCustomSize = settings.CustomSize;
            settings.CustomSize.Width = 500;
            settings.Save();

            // Modify the saved file to change CustomSize width.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.CustomSize.Width = 999;
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreNotSame(originalCustomSize, settings.CustomSize, "CustomSize instance should be updated after reload.");
            Assert.AreEqual(999, settings.CustomSize.Width, "CustomSize width should reflect the reloaded value.");
        }

        [TestMethod]
        public void ReloadRecoversDuplicateIdsBeforeMatching()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Size1", ResizeFit.Fit, 800, 600, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 0;
            settings.Save();

            // Manually create the file with duplicate IDs.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.Sizes.Add(new ResizeSize(0, "Size2", ResizeFit.Fit, 1024, 768, ResizeUnit.Pixel)); // Duplicate ID
            json = JsonSerializer.Serialize(wrapper, _serializerOptions);
            System.IO.File.WriteAllText(Settings.SettingsPath, json);

            settings.Reload();

            Assert.AreEqual(2, settings.Sizes.Count, "There should be two sizes after reload.");
            Assert.AreEqual(0, settings.Sizes[0].Id, "First size should keep its original ID.");
            Assert.AreEqual(1, settings.Sizes[1].Id, "Second size should have been assigned a new unique ID.");
            Assert.AreEqual(0, settings.SelectedSizeIndex, "SelectedSizeIndex should still refer to the first size.");
        }

        [TestMethod]
        public void AllSizesImplementsReadOnlyIList()
        {
            Assert.AreEqual(AiAvailabilityState.NotSupported, App.AiAvailabilityState);

            var settings = new Settings
            {
                CustomSize = new CustomSize(),
            };
            settings.Sizes.Clear();
            var small = new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel);
            var large = new ResizeSize(1, "Large", ResizeFit.Fit, 1920, 1080, ResizeUnit.Pixel);
            settings.Sizes.Add(small);
            settings.Sizes.Add(large);

            var list = settings.AllSizes as IList;
            Assert.IsNotNull(list, "AllSizes must implement IList so WinUI 3 projects INotifyCollectionChanged to IObservableVector.");
            Assert.IsTrue(list.IsReadOnly);
            Assert.IsFalse(list.IsFixedSize);
            Assert.IsFalse(list.IsSynchronized);
            Assert.IsNotNull(list.SyncRoot);
            Assert.AreEqual(3, list.Count);
            Assert.AreSame(small, list[0]);
            Assert.AreSame(large, list[1]);
            Assert.AreSame(settings.CustomSize, list[2]);

            Assert.AreEqual(0, list.IndexOf(small));
            Assert.AreEqual(1, list.IndexOf(large));
            Assert.AreEqual(2, list.IndexOf(settings.CustomSize));
            Assert.AreEqual(-1, list.IndexOf(new ResizeSize()));
            Assert.AreEqual(-1, list.IndexOf("not a size"));
            Assert.AreEqual(-1, list.IndexOf(null));
            Assert.IsTrue(list.Contains(small));
            Assert.IsTrue(list.Contains(settings.CustomSize));
            Assert.IsFalse(list.Contains(new ResizeSize()));
            Assert.IsFalse(list.Contains("not a size"));

            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = list[-1]);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = list[list.Count]);

            var destination = new object[4];
            list.CopyTo(destination, 1);
            Assert.IsNull(destination[0]);
            Assert.AreSame(small, destination[1]);
            Assert.AreSame(large, destination[2]);
            Assert.AreSame(settings.CustomSize, destination[3]);

            Assert.ThrowsExactly<ArgumentNullException>(() => list.CopyTo(null, 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.CopyTo(new object[3], -1));
            Assert.ThrowsExactly<ArgumentException>(() => list.CopyTo(new object[2], 0));
            Assert.ThrowsExactly<ArgumentException>(() => list.CopyTo(Array.CreateInstance(typeof(object), 3, 1), 0));

            Assert.ThrowsExactly<NotSupportedException>(() => list.Add(new ResizeSize()));
            Assert.ThrowsExactly<NotSupportedException>(() => list.Clear());
            Assert.ThrowsExactly<NotSupportedException>(() => list.Insert(0, new ResizeSize()));
            Assert.ThrowsExactly<NotSupportedException>(() => list.Remove(small));
            Assert.ThrowsExactly<NotSupportedException>(() => list.RemoveAt(0));
            Assert.ThrowsExactly<NotSupportedException>(() => list[0] = new ResizeSize());
        }

        [TestMethod]
        public void AllSizesIListReflectsHotReloadPresetChangesWithValidNotifications()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Medium", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.Save();
            settings.Reload();
            settings.SelectedSizeIndex = 1;

            var list = (IList)settings.AllSizes;
            var ncc = (INotifyCollectionChanged)settings.AllSizes;
            var actions = new List<NotifyCollectionChangedAction>();
            ncc.CollectionChanged += (_, e) =>
            {
                actions.Add(e.Action);
                if (e.Action == NotifyCollectionChangedAction.Add)
                {
                    Assert.IsTrue(e.NewStartingIndex >= 0 && e.NewStartingIndex < list.Count);
                    Assert.AreSame(e.NewItems[0], list[e.NewStartingIndex]);
                }
                else if (e.Action == NotifyCollectionChangedAction.Remove)
                {
                    Assert.IsTrue(e.OldStartingIndex >= 0 && e.OldStartingIndex <= list.Count);
                }
                else if (e.Action == NotifyCollectionChangedAction.Replace)
                {
                    Assert.IsTrue(e.NewStartingIndex >= 0 && e.NewStartingIndex < list.Count);
                    Assert.AreSame(e.NewItems[0], list[e.NewStartingIndex]);
                }
            };

            // Simulate Settings UI removing "Small", renaming "Medium", and adding "Ultra".
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.Sizes.RemoveAt(0);
            wrapper.Properties.Sizes[0].Name = "Medium-Renamed";
            wrapper.Properties.Sizes.Add(new ResizeSize(2, "Ultra", ResizeFit.Fit, 3840, 2160, ResizeUnit.Pixel));
            System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));

            settings.Reload();

            CollectionAssert.Contains(actions, NotifyCollectionChangedAction.Reset);
            CollectionAssert.Contains(actions, NotifyCollectionChangedAction.Add);
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual("Medium-Renamed", ((ResizeSize)list[0]).Name);
            Assert.AreEqual("Ultra", ((ResizeSize)list[1]).Name);
            Assert.AreSame(settings.CustomSize, list[2]);
            Assert.AreEqual(0, settings.SelectedSizeIndex);
            Assert.AreEqual("Medium-Renamed", settings.SelectedSize.Name);
        }

        [TestMethod]
        public void ReloadPreservesUnsavedDialogOptionsWhenSettingsChangeExternally()
        {
            var settings = new Settings
            {
                RemoveMetadata = true,
                ShrinkOnly = false,
                Replace = false,
                IgnoreOrientation = true,
                PngInterlaceOption = PngInterlaceOption.Default,
                JpegQualityLevel = 90,
            };
            settings.Save();
            settings.Reload(); // Initial load transitions _isFirstLoad -> false.

            // Simulate the user editing options in the open resize dialog without clicking Resize yet.
            settings.RemoveMetadata = false;
            settings.Replace = true;
            settings.CustomSize.Width = 777;
            settings.AiSize.Scale = 4;

            // Simulate PowerToys Settings saving an unrelated change (disk still has RemoveMetadata=true).
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.PngInterlaceOption = PngInterlaceOption.On;
            wrapper.Properties.JpegQualityLevel = 75;
            wrapper.Properties.ShrinkOnly = true; // Unedited in dialog -> should reload from disk.
            System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));

            settings.Reload();

            Assert.AreEqual(PngInterlaceOption.On, settings.PngInterlaceOption);
            Assert.AreEqual(75, settings.JpegQualityLevel);
            Assert.IsTrue(settings.ShrinkOnly, "Unedited dialog options should still accept external disk updates.");
            Assert.IsFalse(settings.RemoveMetadata, "Unsaved RemoveMetadata edit in the open dialog must survive reload.");
            Assert.IsTrue(settings.Replace, "Unsaved Replace edit in the open dialog must survive reload.");
            Assert.AreEqual(777, settings.CustomSize.Width, "Unsaved CustomSize edit in the open dialog must survive reload.");
            Assert.AreEqual(4, settings.AiSize.Scale, "Unsaved AiSize edit in the open dialog must survive reload.");

            // Saving clears dirty flags so later external changes reload normally.
            settings.Save();
            var savedJson = System.IO.File.ReadAllText(Settings.SettingsPath);
            var savedWrapper = JsonSerializer.Deserialize<SettingsWrapper>(savedJson);
            savedWrapper.Properties.RemoveMetadata = true;
            System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(savedWrapper, _serializerOptions));

            settings.Reload();
            Assert.IsTrue(settings.RemoveMetadata);
        }

        [TestMethod]
        public void SaveUpdatesOnlyDialogOwnedFieldsAndPreservesLatestSettingsOwnedFields()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Small", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.Sizes.Add(new ResizeSize(1, "Keep Me", ResizeFit.Fit, 1280, 720, ResizeUnit.Pixel));
            settings.RemoveMetadata = true;
            settings.PngInterlaceOption = PngInterlaceOption.Default;
            settings.JpegQualityLevel = 90;
            settings.Save();
            settings.Reload();

            settings.SelectedSizeIndex = 1; // Select "Keep Me" (Id 1).
            settings.RemoveMetadata = false;

            // Simulate PowerToys Settings saving unrelated changes right before the dialog saves.
            var json = System.IO.File.ReadAllText(Settings.SettingsPath);
            var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
            wrapper.Properties.PngInterlaceOption = PngInterlaceOption.On;
            wrapper.Properties.JpegQualityLevel = 72;
            wrapper.Properties.FileName = "%1_custom";
            wrapper.Properties.Sizes.RemoveAt(0); // Shifts "Keep Me" (Id 1) to index 0.
            System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));

            settings.Save();

            var mergedJson = System.IO.File.ReadAllText(Settings.SettingsPath);
            var merged = JsonSerializer.Deserialize<SettingsWrapper>(mergedJson).Properties;
            Assert.IsFalse(merged.RemoveMetadata, "Dialog's RemoveMetadata choice should be persisted.");
            Assert.AreEqual(0, merged.SelectedSizeIndex, "SelectedSizeIndex should track 'Keep Me' at its updated disk index.");
            Assert.AreEqual(PngInterlaceOption.On, merged.PngInterlaceOption, "Settings-owned PngInterlaceOption must be preserved.");
            Assert.AreEqual(72, merged.JpegQualityLevel, "Settings-owned JpegQualityLevel must be preserved.");
            Assert.AreEqual("%1_custom", merged.FileName, "Settings-owned FileName must be preserved.");
            Assert.AreEqual(1, merged.Sizes.Count, "Settings-owned Sizes must be preserved.");
            Assert.AreEqual("Keep Me", merged.Sizes[0].Name);
        }

        [TestMethod]
        public async Task SaveWaitsForSharedSettingsFileMutexAndMergesWithoutLostUpdates()
        {
            var settings = new Settings
            {
                RemoveMetadata = true,
                PngInterlaceOption = PngInterlaceOption.Default,
            };
            settings.Save();
            settings.Reload();
            settings.RemoveMetadata = false;

            using var lockAcquired = new ManualResetEventSlim(false);
            using var releaseLock = new ManualResetEventSlim(false);

            var settingsUiTask = Task.Run(() =>
            {
                SettingsFileMutex.ExecuteLocked(Settings.SettingsPath, () =>
                {
                    lockAcquired.Set();
                    Assert.IsTrue(releaseLock.Wait(TimeSpan.FromSeconds(5)));

                    var json = System.IO.File.ReadAllText(Settings.SettingsPath);
                    var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
                    wrapper.Properties.PngInterlaceOption = PngInterlaceOption.On;
                    System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));
                });
            });

            Assert.IsTrue(lockAcquired.Wait(TimeSpan.FromSeconds(5)));

            var dialogSaveTask = Task.Run(() => settings.Save());

            // Give dialogSaveTask a moment to block on the shared mutex.
            await Task.Delay(100);
            Assert.IsFalse(dialogSaveTask.IsCompleted, "Settings.Save should wait for the shared SettingsFileMutex.");

            releaseLock.Set();
            await Task.WhenAll(settingsUiTask, dialogSaveTask);

            var finalJson = System.IO.File.ReadAllText(Settings.SettingsPath);
            var finalProps = JsonSerializer.Deserialize<SettingsWrapper>(finalJson).Properties;
            Assert.AreEqual(PngInterlaceOption.On, finalProps.PngInterlaceOption);
            Assert.IsFalse(finalProps.RemoveMetadata);
        }

        [TestMethod]
        public void SaveFallsBackToCurrentDialogSettingsWhenDiskPresetListIsNull()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Valid Preset", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 0;
            settings.Save();
            settings.Reload();

            settings.RemoveMetadata = true;

            // Simulate a corrupt/incomplete settings.json with null preset list on disk.
            const string nullSizesJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_sizes": { "value": null },
                    "imageresizer_removeMetadata": { "value": false }
                  }
                }
                """;
            System.IO.File.WriteAllText(Settings.SettingsPath, nullSizesJson);

            // Save must not throw NullReferenceException before resizing starts.
            settings.Save();

            var savedJson = System.IO.File.ReadAllText(Settings.SettingsPath);
            var saved = JsonSerializer.Deserialize<SettingsWrapper>(savedJson).Properties;
            Assert.IsNotNull(saved.Sizes);
            Assert.AreEqual(1, saved.Sizes.Count);
            Assert.AreEqual("Valid Preset", saved.Sizes[0].Name);
            Assert.IsTrue(saved.RemoveMetadata);
        }

        [TestMethod]
        public void ReloadKeepsExistingPresetListWhenDiskPresetListIsNull()
        {
            var settings = new Settings();
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize(0, "Existing Preset", ResizeFit.Fit, 640, 480, ResizeUnit.Pixel));
            settings.SelectedSizeIndex = 0;
            settings.Save();
            settings.Reload();

            const string nullSizesJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_sizes": { "value": null },
                    "imageresizer_pngInterlaceOption": { "value": 1 }
                  }
                }
                """;
            System.IO.File.WriteAllText(Settings.SettingsPath, nullSizesJson);

            settings.Reload();

            Assert.AreEqual(PngInterlaceOption.On, settings.PngInterlaceOption);
            Assert.AreEqual(1, settings.Sizes.Count);
            Assert.AreEqual("Existing Preset", settings.Sizes[0].Name);
            Assert.AreEqual(0, settings.SelectedSizeIndex);
        }

        [TestMethod]
        public async Task SaveDoesNotOverwriteDiskWhenSharedSettingsFileMutexTimesOut()
        {
            var settings = new Settings
            {
                RemoveMetadata = true,
                PngInterlaceOption = PngInterlaceOption.Default,
            };
            settings.Save();
            settings.Reload();
            settings.RemoveMetadata = false;

            using var lockAcquired = new ManualResetEventSlim(false);
            using var releaseLock = new ManualResetEventSlim(false);

            var holder = Task.Run(() =>
            {
                SettingsFileMutex.ExecuteLocked(Settings.SettingsPath, () =>
                {
                    lockAcquired.Set();
                    Assert.IsTrue(releaseLock.Wait(TimeSpan.FromSeconds(5)));

                    var json = System.IO.File.ReadAllText(Settings.SettingsPath);
                    var wrapper = JsonSerializer.Deserialize<SettingsWrapper>(json);
                    wrapper.Properties.PngInterlaceOption = PngInterlaceOption.On;
                    System.IO.File.WriteAllText(Settings.SettingsPath, JsonSerializer.Serialize(wrapper, _serializerOptions));
                });
            });

            Assert.IsTrue(lockAcquired.Wait(TimeSpan.FromSeconds(5)));
            var originalTimeout = Settings.SettingsLockTimeout;
            try
            {
                Settings.SettingsLockTimeout = TimeSpan.FromMilliseconds(50);

                // Timed-out Save must skip writing rather than racing unlocked against holder.
                settings.Save();
            }
            finally
            {
                Settings.SettingsLockTimeout = originalTimeout;
                releaseLock.Set();
                await holder;
            }

            // Disk keeps holder's write untouched, and dialog's unsaved RemoveMetadata edit remains dirty across reload.
            var diskProps = JsonSerializer.Deserialize<SettingsWrapper>(System.IO.File.ReadAllText(Settings.SettingsPath)).Properties;
            Assert.AreEqual(PngInterlaceOption.On, diskProps.PngInterlaceOption);
            Assert.IsTrue(diskProps.RemoveMetadata);

            settings.Reload();
            Assert.AreEqual(PngInterlaceOption.On, settings.PngInterlaceOption);
            Assert.IsFalse(settings.RemoveMetadata, "Unsaved RemoveMetadata edit should remain preserved after a skipped save.");
        }

        [TestCleanup]
        public void TestCleanUp()
        {
            if (System.IO.File.Exists(Settings.SettingsPath))
            {
                System.IO.File.Delete(Settings.SettingsPath);
            }
        }
    }
}
