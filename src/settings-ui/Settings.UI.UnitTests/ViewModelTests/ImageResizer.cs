// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class ImageResizer
    {
        private Mock<SettingsUtils> _mockGeneralSettingsUtils;

        private Mock<SettingsUtils> _mockImgResizerSettingsUtils;

        [TestInitialize]
        public void SetUpStubSettingUtils()
        {
            _mockGeneralSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
            _mockImgResizerSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
        }

        /// <summary>
        /// Test if the original settings files were modified.
        /// </summary>
        [TestMethod]
        [DataRow("v0.18.2", "settings.json")]
        [DataRow("v0.19.2", "settings.json")]
        [DataRow("v0.20.1", "settings.json")]
        [DataRow("v0.21.1", "settings.json")]
        [DataRow("v0.22.0", "settings.json")]
        public void OriginalFilesModificationTest(string version, string fileName)
        {
            var settingPathMock = new Mock<SettingPath>();

            var fileMock = BackCompatTestProperties.GetModuleIOProvider(version, ImageResizerSettings.ModuleName, fileName);
            var mockSettingsUtils = new SettingsUtils(fileMock.Object, settingPathMock.Object);

            ImageResizerSettings originalSettings = mockSettingsUtils.GetSettingsOrDefault<ImageResizerSettings>(ImageResizerSettings.ModuleName);

            var mockGeneralFileMock = BackCompatTestProperties.GetGeneralSettingsIOProvider(version);
            var mockGeneralSettingsUtils = new SettingsUtils(mockGeneralFileMock.Object, settingPathMock.Object);
            GeneralSettings originalGeneralSettings = mockGeneralSettingsUtils.GetSettingsOrDefault<GeneralSettings>();

            var generalSettingsRepository = new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(mockGeneralSettingsUtils);

            // Initialise View Model with test Config files
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, generalSettingsRepository, sendMockIPCConfigMSG, (string name) => name);

            // Verify that the old settings persisted
            Assert.AreEqual(originalGeneralSettings.Enabled.ImageResizer, viewModel.IsEnabled);
            Assert.AreEqual(ImageResizerViewModel.GetEncoderIndex(originalSettings.Properties.ImageresizerFallbackEncoder.Value), viewModel.Encoder);
            Assert.AreEqual(originalSettings.Properties.ImageresizerFileName.Value, viewModel.FileName);
            Assert.AreEqual(originalSettings.Properties.ImageresizerJpegQualityLevel.Value, viewModel.JPEGQualityLevel);
            Assert.AreEqual(originalSettings.Properties.ImageresizerKeepDateModified.Value, viewModel.KeepDateModified);
            Assert.AreEqual(originalSettings.Properties.ImageresizerPngInterlaceOption.Value, viewModel.PngInterlaceOption);
            Assert.AreEqual(originalSettings.Properties.ImageresizerSizes.Value.Count, viewModel.Sizes.Count);
            Assert.AreEqual(originalSettings.Properties.ImageresizerTiffCompressOption.Value, viewModel.TiffCompressOption);

            // Verify that the stub file was used
            var expectedCallCount = 2;  // once via the view model, and once by the test (GetSettings<T>)
            BackCompatTestProperties.VerifyModuleIOProviderWasRead(fileMock, ImageResizerSettings.ModuleName, expectedCallCount);
            BackCompatTestProperties.VerifyGeneralSettingsIOProviderWasRead(mockGeneralFileMock, expectedCallCount);
        }

        [TestMethod]
        public void IsEnabledShouldEnableModuleWhenSuccessful()
        {
            // Assert
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                Assert.IsTrue(snd.GeneralSettings.Enabled.ImageResizer);
                return 0;
            };

            // arrange
            ImageResizerViewModel viewModel = new ImageResizerViewModel(_mockImgResizerSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.IsEnabled = true;
        }

        [TestMethod]
        public void JPEGQualityLevelShouldSetValueToTenWhenSuccessful()
        {
            // arrange
            var fileSystemMock = new MockFileSystem();
            var mockSettingsUtils = new SettingsUtils(fileSystemMock);
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.JPEGQualityLevel = 10;

            // Assert
            viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            Assert.AreEqual(10, viewModel.JPEGQualityLevel);
        }

        [TestMethod]
        public void PngInterlaceOptionShouldSetValueToTenWhenSuccessful()
        {
            // arrange
            var fileSystemMock = new MockFileSystem();
            var mockSettingsUtils = new SettingsUtils(fileSystemMock);
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.PngInterlaceOption = 10;

            // Assert
            viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            Assert.AreEqual(10, viewModel.PngInterlaceOption);
        }

        [TestMethod]
        public void TiffCompressOptionShouldSetValueToTenWhenSuccessful()
        {
            // arrange
            var fileSystemMock = new MockFileSystem();
            var mockSettingsUtils = new SettingsUtils(fileSystemMock);
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.TiffCompressOption = 10;

            // Assert
            viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            Assert.AreEqual(10, viewModel.TiffCompressOption);
        }

        [TestMethod]
        public void FileNameShouldUpdateValueWhenSuccessful()
        {
            // arrange
            var fileSystemMock = new MockFileSystem();
            var mockSettingsUtils = new SettingsUtils(fileSystemMock);
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            string expectedValue = "%1 (%3)";

            // act
            viewModel.FileName = expectedValue;

            // Assert
            viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            Assert.AreEqual(expectedValue, viewModel.FileName);
        }

        [TestMethod]
        public void KeepDateModifiedShouldUpdateValueWhenSuccessful()
        {
            // arrange
            var settingUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();

            var expectedSettingsString = new ImageResizerSettings() { Properties = new ImageResizerProperties() { ImageresizerKeepDateModified = new BoolProperty() { Value = true } } }.ToJsonString();

            // Using Ordinal since this is used internally
            settingUtils.Setup(x => x.SaveSettings(
                                        It.Is<string>(content => content.Equals(expectedSettingsString, StringComparison.Ordinal)),
                                        It.Is<string>(module => module.Equals(ImageResizerSettings.ModuleName, StringComparison.Ordinal)),
                                        It.IsAny<string>()))
                                     .Verifiable();

            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(settingUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.KeepDateModified = true;

            // Assert
            settingUtils.Verify();
        }

        [TestMethod]
        public void EncoderShouldUpdateValueWhenSuccessful()
        {
            // arrange
            var fileSystemMock = new MockFileSystem();
            var mockSettingsUtils = new SettingsUtils(fileSystemMock);
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.Encoder = 3;

            // Assert
            viewModel = new ImageResizerViewModel(mockSettingsUtils, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            Assert.AreEqual("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3", viewModel.EncoderGuid);
            Assert.AreEqual(3, viewModel.Encoder);
        }

        [TestMethod]
        public void AddImageSizeShouldAddNewImageSizeWhenSuccessful()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            int sizeOfOriginalArray = viewModel.Sizes.Count;

            // act
            viewModel.AddImageSize();

            // Assert
            Assert.AreEqual(sizeOfOriginalArray + 1, viewModel.Sizes.Count);
        }

        [TestMethod]
        public void NewlyAddedImageSizeHasCorrectValues()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.AddImageSize("New size");

            // Assert
            ImageSize newTestSize = viewModel.Sizes.First(x => x.Id == 0);
            Assert.AreEqual("New size 1", newTestSize.Name);
            Assert.AreEqual(ResizeFit.Fit, newTestSize.Fit);
            Assert.AreEqual(1024, newTestSize.Width);
            Assert.AreEqual(640, newTestSize.Height);
            Assert.AreEqual(ResizeUnit.Pixel, newTestSize.Unit);
        }

        [TestMethod]
        public void CreateNewImageSizeModelShouldNotAddToCollection()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            int sizeOfOriginalArray = viewModel.Sizes.Count;

            // act
            ImageSize workingCopy = viewModel.CreateNewImageSizeModel("New size");

            // Assert - the working copy is populated but not committed to the collection
            Assert.IsNotNull(workingCopy);
            Assert.AreEqual("New size 1", workingCopy.Name);
            Assert.AreEqual(sizeOfOriginalArray, viewModel.Sizes.Count);
        }

        [TestMethod]
        public void AddImageSizeWithModelShouldCommitPreparedSize()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            int sizeOfOriginalArray = viewModel.Sizes.Count;
            ImageSize workingCopy = viewModel.CreateNewImageSizeModel("New size");

            // act
            viewModel.AddImageSize(workingCopy);

            // Assert
            Assert.AreEqual(sizeOfOriginalArray + 1, viewModel.Sizes.Count);
            Assert.IsTrue(viewModel.Sizes.Contains(workingCopy));
        }

        [TestMethod]
        public void UpdateImageSizeShouldApplyWorkingCopyValuesToOriginal()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            viewModel.AddImageSize("Original");
            ImageSize original = viewModel.Sizes.First(x => x.Id == 0);

            ImageSize edited = original.Clone();
            edited.Name = "Edited";
            edited.Fit = ResizeFit.Stretch;
            edited.Width = 320;
            edited.Height = 240;
            edited.Unit = ResizeUnit.Percent;

            // act
            viewModel.UpdateImageSize(original, edited);

            // Assert - the edits are applied to the original preset in place
            Assert.AreEqual("Edited", original.Name);
            Assert.AreEqual(ResizeFit.Stretch, original.Fit);
            Assert.AreEqual(320, original.Width);
            Assert.AreEqual(240, original.Height);
            Assert.AreEqual(ResizeUnit.Percent, original.Unit);
            Assert.AreSame(original, viewModel.Sizes.First(x => x.Id == 0));
        }

        [TestMethod]
        public void DeleteImageSizeShouldDeleteImageSizeWhenSuccessful()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);
            viewModel.AddImageSize("New Size");
            int sizeOfOriginalArray = viewModel.Sizes.Count;
            ImageSize deleteCandidate = viewModel.Sizes.First(x => x.Id == 0);

            // act
            viewModel.DeleteImageSize(0);

            // Assert
            Assert.AreEqual(sizeOfOriginalArray - 1, viewModel.Sizes.Count);
            Assert.IsFalse(viewModel.Sizes.Contains(deleteCandidate));
        }

        [TestMethod]
        public void NameOfNewImageSizesIsIncrementedCorrectly()
        {
            // arrange
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ImageResizerSettings>();
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            ImageResizerViewModel viewModel = new ImageResizerViewModel(mockSettingsUtils.Object, SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object), sendMockIPCConfigMSG, (string name) => name);

            // act
            viewModel.AddImageSize("New size"); // Add: "New size 1"
            viewModel.AddImageSize("New size"); // Add: "New size 2"
            viewModel.AddImageSize("New size"); // Add: "New size 3"
            viewModel.DeleteImageSize(1); // Delete: "New size 2"
            viewModel.AddImageSize("New size"); // Add: "New Size 4"

            // Assert
            Assert.AreEqual("New size 1", viewModel.Sizes[0].Name);
            Assert.AreEqual("New size 3", viewModel.Sizes[1].Name);
            Assert.AreEqual("New size 4", viewModel.Sizes[2].Name);
        }

        [TestMethod]
        public void UpdateWidthAndHeightShouldUpdateSizeWhenCorrectValuesAreProvided()
        {
            // arrange
            ImageSize imageSize = new ImageSize()
            {
                Id = 0,
                Name = "Test",
                Fit = ResizeFit.Fit,
                Width = 30,
                Height = 30,
                Unit = ResizeUnit.Pixel,
            };

            double negativeWidth = -2.0;
            double negativeHeight = -2.0;

            // Act
            imageSize.Width = negativeWidth;
            imageSize.Height = negativeHeight;

            // Assert
            Assert.AreEqual(0, imageSize.Width);
            Assert.AreEqual(0, imageSize.Height);

            // Act
            imageSize.Width = 50;
            imageSize.Height = 50;

            // Assert
            Assert.AreEqual(50, imageSize.Width);
            Assert.AreEqual(50, imageSize.Height);
        }

        [TestMethod]
        public void ImageSizeNameShouldNotBeSetToEmptyNullOrWhitespace()
        {
            // arrange
            ImageSize imageSize = new ImageSize()
            {
                Id = 0,
                Name = "Original Name",
                Fit = ResizeFit.Fit,
                Width = 100,
                Height = 100,
                Unit = ResizeUnit.Pixel,
            };

            // Act - try to set name to empty string
            imageSize.Name = string.Empty;

            // Assert - name should remain unchanged
            Assert.AreEqual("Original Name", imageSize.Name);

            // Act - try to set name to null
            imageSize.Name = null;

            // Assert - name should remain unchanged
            Assert.AreEqual("Original Name", imageSize.Name);

            // Act - try to set name to whitespace only
            imageSize.Name = "   ";

            // Assert - name should remain unchanged
            Assert.AreEqual("Original Name", imageSize.Name);

            // Act - set name to valid value
            imageSize.Name = "New Valid Name";

            // Assert - name should be updated
            Assert.AreEqual("New Valid Name", imageSize.Name);
        }

        [TestMethod]
        public void ImageSizeNameShouldNotBeNullAfterConstructionWithEmptyOrMissingName()
        {
            // Arrange & Act - construct with default (empty) name, simulating deserialization of legacy settings
            ImageSize defaultSize = new ImageSize();

            // Assert - name should be non-null empty string, not null (prevents NullReferenceException in callers)
            Assert.IsNotNull(defaultSize.Name);

            // Arrange & Act - construct with explicit empty name
            ImageSize emptyNameSize = new ImageSize(id: 1, name: string.Empty);

            // Assert - name should remain as the initialized default, not null
            Assert.IsNotNull(emptyNameSize.Name);

            // Arrange & Act - construct with explicit null name
            ImageSize nullNameSize = new ImageSize(id: 2, name: null);

            // Assert - name should remain as the initialized default, not null
            Assert.IsNotNull(nullNameSize.Name);

            // Verify that StartsWith can be called without NullReferenceException
            Assert.IsFalse(defaultSize.Name.StartsWith("Custom", StringComparison.InvariantCulture));
            Assert.IsFalse(emptyNameSize.Name.StartsWith("Custom", StringComparison.InvariantCulture));
            Assert.IsFalse(nullNameSize.Name.StartsWith("Custom", StringComparison.InvariantCulture));
        }

        [TestMethod]
        public void SavingSettingsFromViewModelPreservesRemoveMetadataAndAiSize()
        {
            // Arrange
            var fileSystemMock = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystemMock);
            var settingsPath = settingsUtils.GetSettingsFilePath(ImageResizerSettings.ModuleName);
            const string initialJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_selectedSizeIndex": { "value": 1 },
                    "imageresizer_shrinkOnly": { "value": true },
                    "imageresizer_replace": { "value": false },
                    "imageresizer_ignoreOrientation": { "value": true },
                    "imageresizer_removeMetadata": { "value": true },
                    "imageresizer_jpegQualityLevel": { "value": 90 },
                    "imageresizer_pngInterlaceOption": { "value": 0 },
                    "imageresizer_tiffCompressOption": { "value": 0 },
                    "imageresizer_fileName": { "value": "%1 (%2)" },
                    "imageresizer_sizes": {
                      "value": [
                        { "Id": 0, "name": "Small", "fit": 1, "width": 854, "height": 480, "unit": 3 }
                      ]
                    },
                    "imageresizer_keepDateModified": { "value": false },
                    "imageresizer_fallbackEncoder": { "value": "19e4a5aa-5662-4fc5-a0c0-1758028e1057" },
                    "imageresizer_customSize": {
                      "value": { "Id": 4, "name": "custom", "fit": 1, "width": 1024, "height": 640, "unit": 3 }
                    },
                    "imageresizer_aiSize": {
                      "value": {
                        "scale": 4,
                        "name": "AI Super Resolution",
                        "ShowHeight": true,
                        "HasAuto": true,
                        "Id": 0,
                        "fit": 1,
                        "width": 0,
                        "height": 0,
                        "unit": 3
                      }
                    }
                  }
                }
                """;
            fileSystemMock.AddFile(settingsPath, new MockFileData(initialJson));
            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            var viewModel = new ImageResizerViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object),
                sendMockIPCConfigMSG,
                name => name);

            // Act - save unrelated settings and preset changes from Settings UI
            viewModel.PngInterlaceOption = 1;
            viewModel.JPEGQualityLevel = 80;
            viewModel.Encoder = 0;
            viewModel.AddImageSize("New size");

            // Assert - persisted JSON retains imageresizer_removeMetadata and imageresizer_aiSize
            var savedJson = fileSystemMock.File.ReadAllText(settingsPath);
            using (var document = JsonDocument.Parse(savedJson))
            {
                var properties = document.RootElement.GetProperty("properties");
                Assert.IsTrue(properties.GetProperty("imageresizer_removeMetadata").GetProperty("value").GetBoolean());

                var aiSizeValue = properties.GetProperty("imageresizer_aiSize").GetProperty("value");
                Assert.AreEqual(4, aiSizeValue.GetProperty("scale").GetInt32());
                Assert.AreEqual("AI Super Resolution", aiSizeValue.GetProperty("name").GetString());
                Assert.AreEqual(0, aiSizeValue.GetProperty("Id").GetInt32());
                Assert.AreEqual((int)ResizeFit.Fit, aiSizeValue.GetProperty("fit").GetInt32());
                Assert.AreEqual(0d, aiSizeValue.GetProperty("width").GetDouble());
                Assert.AreEqual(0d, aiSizeValue.GetProperty("height").GetDouble());
                Assert.AreEqual((int)ResizeUnit.Pixel, aiSizeValue.GetProperty("unit").GetInt32());
            }

            var reloaded = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.IsTrue(reloaded.Properties.ImageresizerRemoveMetadata.Value);
            Assert.AreEqual(4, reloaded.Properties.ImageresizerAiSize.Value.Scale);
            Assert.AreEqual("AI Super Resolution", reloaded.Properties.ImageresizerAiSize.Value.Name);
            Assert.AreEqual(1, reloaded.Properties.ImageresizerPngInterlaceOption.Value);
            Assert.AreEqual(80, reloaded.Properties.ImageresizerJpegQualityLevel.Value);
            Assert.AreEqual(2, reloaded.Properties.ImageresizerSizes.Value.Count);
        }

        [TestMethod]
        public void DeserializingSettingsWithoutRemoveMetadataAndAiSizeUsesDefaults()
        {
            const string legacyJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_selectedSizeIndex": { "value": 0 },
                    "imageresizer_jpegQualityLevel": { "value": 90 }
                  }
                }
                """;

            var settings = JsonSerializer.Deserialize(legacyJson, SettingsSerializationContext.Default.ImageResizerSettings);

            Assert.IsNotNull(settings);
            Assert.IsNotNull(settings.Properties.ImageresizerRemoveMetadata);
            Assert.IsFalse(settings.Properties.ImageresizerRemoveMetadata.Value);
            Assert.IsNotNull(settings.Properties.ImageresizerAiSize);
            Assert.IsNotNull(settings.Properties.ImageresizerAiSize.Value);
            Assert.AreEqual(2, settings.Properties.ImageresizerAiSize.Value.Scale);
            Assert.AreEqual(ResizeFit.Fit, settings.Properties.ImageresizerAiSize.Value.Fit);
            Assert.AreEqual(ResizeUnit.Pixel, settings.Properties.ImageresizerAiSize.Value.Unit);
        }

        [TestMethod]
        public void SavingUnrelatedSettingPreservesLatestOnDiskDialogOwnedValues()
        {
            // Arrange - Settings page loads with metadata removal enabled and dialog-owned fields populated.
            var fileSystemMock = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystemMock);
            var settingsPath = settingsUtils.GetSettingsFilePath(ImageResizerSettings.ModuleName);
            const string initialJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_selectedSizeIndex": { "value": 1 },
                    "imageresizer_shrinkOnly": { "value": true },
                    "imageresizer_replace": { "value": true },
                    "imageresizer_ignoreOrientation": { "value": false },
                    "imageresizer_removeMetadata": { "value": true },
                    "imageresizer_jpegQualityLevel": { "value": 90 },
                    "imageresizer_pngInterlaceOption": { "value": 0 },
                    "imageresizer_tiffCompressOption": { "value": 0 },
                    "imageresizer_fileName": { "value": "%1 (%2)" },
                    "imageresizer_sizes": {
                      "value": [
                        { "Id": 0, "name": "Small", "fit": 1, "width": 854, "height": 480, "unit": 3 }
                      ]
                    },
                    "imageresizer_keepDateModified": { "value": false },
                    "imageresizer_fallbackEncoder": { "value": "19e4a5aa-5662-4fc5-a0c0-1758028e1057" },
                    "imageresizer_customSize": {
                      "value": { "Id": 4, "name": "custom", "fit": 1, "width": 800, "height": 600, "unit": 3 }
                    },
                    "imageresizer_aiSize": {
                      "value": { "scale": 4, "name": "AI Super Resolution", "Id": 0, "fit": 1, "width": 0, "height": 0, "unit": 3 }
                    }
                  }
                }
                """;
            fileSystemMock.AddFile(settingsPath, new MockFileData(initialJson));
            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            var viewModel = new ImageResizerViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object),
                sendMockIPCConfigMSG,
                name => name);

            // Simulate the user clearing metadata removal and updating other dialog-owned fields in the resize dialog.
            var dialogUpdated = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            dialogUpdated.Properties.ImageresizerRemoveMetadata.Value = false;
            dialogUpdated.Properties.ImageresizerReplace.Value = false;
            dialogUpdated.Properties.ImageresizerShrinkOnly.Value = false;
            dialogUpdated.Properties.ImageresizerIgnoreOrientation.Value = true;
            dialogUpdated.Properties.ImageresizerSelectedSizeIndex.Value = 0;
            dialogUpdated.Properties.ImageresizerCustomSize.Value = new ImageSize(4, "custom", ResizeFit.Stretch, 1280, 720, ResizeUnit.Pixel);
            dialogUpdated.Properties.ImageresizerAiSize.Value.Scale = 2;
            settingsUtils.SaveSettings(dialogUpdated.ToJsonString(), ImageResizerSettings.ModuleName);

            // Act 1 - change an unrelated setting on the already-open Settings page.
            viewModel.PngInterlaceOption = 1;

            // Assert 1 - the latest on-disk dialog-owned values are preserved instead of reverted.
            var afterPropertySave = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(1, afterPropertySave.Properties.ImageresizerPngInterlaceOption.Value);
            Assert.IsFalse(afterPropertySave.Properties.ImageresizerRemoveMetadata.Value);
            Assert.IsFalse(afterPropertySave.Properties.ImageresizerReplace.Value);
            Assert.IsFalse(afterPropertySave.Properties.ImageresizerShrinkOnly.Value);
            Assert.IsTrue(afterPropertySave.Properties.ImageresizerIgnoreOrientation.Value);
            Assert.AreEqual(0, afterPropertySave.Properties.ImageresizerSelectedSizeIndex.Value);
            Assert.AreEqual(1280, afterPropertySave.Properties.ImageresizerCustomSize.Value.Width);
            Assert.AreEqual(720, afterPropertySave.Properties.ImageresizerCustomSize.Value.Height);
            Assert.AreEqual(ResizeFit.Stretch, afterPropertySave.Properties.ImageresizerCustomSize.Value.Fit);
            Assert.AreEqual(2, afterPropertySave.Properties.ImageresizerAiSize.Value.Scale);

            // Simulate another dialog-side update before saving preset changes.
            afterPropertySave.Properties.ImageresizerRemoveMetadata.Value = true;
            afterPropertySave.Properties.ImageresizerAiSize.Value.Scale = 3;
            settingsUtils.SaveSettings(afterPropertySave.ToJsonString(), ImageResizerSettings.ModuleName);

            // Act 2 - save presets via SaveImageSizes on the already-open Settings page.
            viewModel.AddImageSize("Live Preset");

            // Assert 2 - preset save also preserves the latest on-disk dialog-owned values.
            var afterPresetSave = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(2, afterPresetSave.Properties.ImageresizerSizes.Value.Count);
            Assert.IsTrue(afterPresetSave.Properties.ImageresizerRemoveMetadata.Value);
            Assert.AreEqual(3, afterPresetSave.Properties.ImageresizerAiSize.Value.Scale);
        }

        [TestMethod]
        public async Task SaveSettingsWaitsForSharedSettingsFileMutexBeforeReadingAndWriting()
        {
            var fileSystemMock = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystemMock);
            var settingsPath = settingsUtils.GetSettingsFilePath(ImageResizerSettings.ModuleName);
            var initialSettings = new ImageResizerSettings();
            initialSettings.Properties.ImageresizerRemoveMetadata.Value = true;
            initialSettings.Properties.ImageresizerPngInterlaceOption.Value = 0;
            settingsUtils.SaveSettings(initialSettings.ToJsonString(), ImageResizerSettings.ModuleName);

            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            var viewModel = new ImageResizerViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object),
                sendMockIPCConfigMSG,
                name => name);

            using var lockAcquired = new ManualResetEventSlim(false);
            using var releaseLock = new ManualResetEventSlim(false);

            // Simulate the resize dialog holding the shared settings mutex while saving RemoveMetadata=false.
            var dialogTask = Task.Run(() =>
            {
                SettingsFileMutex.ExecuteLocked(settingsPath, () =>
                {
                    lockAcquired.Set();
                    Assert.IsTrue(releaseLock.Wait(TimeSpan.FromSeconds(5)));

                    var dialogSettings = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
                    dialogSettings.Properties.ImageresizerRemoveMetadata.Value = false;
                    settingsUtils.SaveSettings(dialogSettings.ToJsonString(), ImageResizerSettings.ModuleName);
                });
            });

            Assert.IsTrue(lockAcquired.Wait(TimeSpan.FromSeconds(5)));

            var settingsSaveTask = Task.Run(() => viewModel.PngInterlaceOption = 1);

            await Task.Delay(100);
            Assert.IsFalse(settingsSaveTask.IsCompleted, "Settings UI save should wait for the shared SettingsFileMutex.");

            releaseLock.Set();
            await Task.WhenAll(dialogTask, settingsSaveTask);

            var finalSettings = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(1, finalSettings.Properties.ImageresizerPngInterlaceOption.Value);
            Assert.IsFalse(finalSettings.Properties.ImageresizerRemoveMetadata.Value);
        }

        [TestMethod]
        public void DeletingPresetRemapsDialogSavedSelectionIndexByPresetId()
        {
            // Arrange - Settings page loads Small(0), Medium(1), Large(2) with selection at 0.
            var fileSystemMock = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystemMock);
            var settingsPath = settingsUtils.GetSettingsFilePath(ImageResizerSettings.ModuleName);
            const string initialJson = """
                {
                  "name": "Image Resizer",
                  "version": "1",
                  "properties": {
                    "imageresizer_selectedSizeIndex": { "value": 0 },
                    "imageresizer_sizes": {
                      "value": [
                        { "Id": 0, "name": "Small", "fit": 1, "width": 854, "height": 480, "unit": 3 },
                        { "Id": 1, "name": "Medium", "fit": 1, "width": 1366, "height": 768, "unit": 3 },
                        { "Id": 2, "name": "Large", "fit": 1, "width": 1920, "height": 1080, "unit": 3 }
                      ]
                    }
                  }
                }
                """;
            fileSystemMock.AddFile(settingsPath, new MockFileData(initialJson));
            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            var viewModel = new ImageResizerViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object),
                sendMockIPCConfigMSG,
                name => name);

            // Simulate the resize dialog saving Medium (index 1, Id 1) after Settings opened.
            var dialogSaved = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            dialogSaved.Properties.ImageresizerSelectedSizeIndex.Value = 1;
            settingsUtils.SaveSettings(dialogSaved.ToJsonString(), ImageResizerSettings.ModuleName);

            // Act 1 - delete Small (Id 0) in Settings -> Medium (Id 1) shifts from index 1 to index 0.
            viewModel.DeleteImageSize(0);

            var afterDeleteFirst = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(2, afterDeleteFirst.Properties.ImageresizerSizes.Value.Count);
            Assert.AreEqual("Medium", afterDeleteFirst.Properties.ImageresizerSizes.Value[0].Name);
            Assert.AreEqual(0, afterDeleteFirst.Properties.ImageresizerSelectedSizeIndex.Value, "Selection should remap to Medium (index 0), not stay at index 1 (Large).");

            // Act 2 - delete Medium (Id 1) itself -> selection falls back to CustomSize (Sizes.Count == 1).
            viewModel.DeleteImageSize(1);

            var afterDeleteSelected = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(1, afterDeleteSelected.Properties.ImageresizerSizes.Value.Count);
            Assert.AreEqual(1, afterDeleteSelected.Properties.ImageresizerSelectedSizeIndex.Value, "Deleting the selected preset should remap selection to CustomSize.");

            // Act 3 - add a preset while CustomSize is selected -> CustomSize index shifts from 1 to 2.
            viewModel.AddImageSize("Extra");

            var afterAddWithCustomSelected = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.AreEqual(2, afterAddWithCustomSelected.Properties.ImageresizerSizes.Value.Count);
            Assert.AreEqual(2, afterAddWithCustomSelected.Properties.ImageresizerSelectedSizeIndex.Value, "Adding a preset while CustomSize is selected should keep CustomSize selected.");
        }

        [TestMethod]
        public async Task SaveSettingsSkipsWriteWhenSharedSettingsFileMutexTimesOut()
        {
            var fileSystemMock = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystemMock);
            var settingsPath = settingsUtils.GetSettingsFilePath(ImageResizerSettings.ModuleName);
            var initialSettings = new ImageResizerSettings();
            initialSettings.Properties.ImageresizerRemoveMetadata.Value = true;
            initialSettings.Properties.ImageresizerPngInterlaceOption.Value = 0;
            settingsUtils.SaveSettings(initialSettings.ToJsonString(), ImageResizerSettings.ModuleName);

            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            var viewModel = new ImageResizerViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(_mockGeneralSettingsUtils.Object),
                sendMockIPCConfigMSG,
                name => name)
            {
                SettingsLockTimeout = TimeSpan.FromMilliseconds(50),
            };

            using var lockAcquired = new ManualResetEventSlim(false);
            using var releaseLock = new ManualResetEventSlim(false);

            var holder = Task.Run(() =>
            {
                SettingsFileMutex.ExecuteLocked(settingsPath, () =>
                {
                    lockAcquired.Set();
                    Assert.IsTrue(releaseLock.Wait(TimeSpan.FromSeconds(5)));

                    var dialogSettings = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
                    dialogSettings.Properties.ImageresizerRemoveMetadata.Value = false;
                    settingsUtils.SaveSettings(dialogSettings.ToJsonString(), ImageResizerSettings.ModuleName);
                });
            });

            Assert.IsTrue(lockAcquired.Wait(TimeSpan.FromSeconds(5)));
            try
            {
                // Act - attempt to save while the other process holds the lock past the timeout.
                viewModel.PngInterlaceOption = 1;
            }
            finally
            {
                releaseLock.Set();
                await holder;
            }

            // Assert - timed-out Settings save did NOT race unlocked or overwrite dialog's RemoveMetadata=false.
            var diskAfter = settingsUtils.GetSettings<ImageResizerSettings>(ImageResizerSettings.ModuleName);
            Assert.IsFalse(diskAfter.Properties.ImageresizerRemoveMetadata.Value);
            Assert.AreEqual(0, diskAfter.Properties.ImageresizerPngInterlaceOption.Value);
        }
    }
}
