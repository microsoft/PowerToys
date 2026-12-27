#include "pch.h"
#include "Helpers.h"
#include "MetadataPatternExtractor.h"
#include "MockPowerRenameItem.h"
#include "PowerRenameRegEx.h"
#include "Renaming.h"
#include "TestFileHelper.h"
#include "WICMetadataExtractor.h"
#include <array>
#include <chrono>
#include <filesystem>
#include <iomanip>
#include <locale>
#include <sstream>
#include <vector>
#include <wincodecsdk.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib;

namespace
{
    struct ComInitializationScope
    {
        ComInitializationScope() :
            initializationResult(CoInitializeEx(nullptr, COINIT_MULTITHREADED))
        {
            if (initializationResult == RPC_E_CHANGED_MODE)
            {
                initializationResult = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
            }
        }

        ~ComInitializationScope()
        {
            if (SUCCEEDED(initializationResult))
            {
                CoUninitialize();
            }
        }

        ComInitializationScope(const ComInitializationScope&) = delete;
        ComInitializationScope& operator=(const ComInitializationScope&) = delete;

        HRESULT initializationResult;
    };
}

namespace WICMetadataExtractorTests
{
    // Helper function to get the test data directory path
    std::wstring GetTestDataPath()
    {
        // Get the directory where the test DLL is located
        // When running with vstest, we need to get the DLL module handle
        HMODULE hModule = nullptr;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                          reinterpret_cast<LPCWSTR>(&GetTestDataPath),
                          &hModule);
        
        wchar_t modulePath[MAX_PATH];
        GetModuleFileNameW(hModule, modulePath, MAX_PATH);
        std::filesystem::path dllPath(modulePath);
        
        // Navigate to the test data directory
        // The test data is in the output directory alongside the DLL
        std::filesystem::path testDataPath = dllPath.parent_path() / L"testdata";
        
        return testDataPath.wstring();
    }

    // Generate an original one-pixel image so sequence tests need no new binary fixtures.
    void WriteJpegWithCreators(const std::wstring& filePath, const std::vector<std::wstring>& creators)
    {
        CComPtr<IWICImagingFactory> factory;
        Assert::IsTrue(SUCCEEDED(factory.CoCreateInstance(CLSID_WICImagingFactory)));

        CComPtr<IWICStream> stream;
        Assert::IsTrue(SUCCEEDED(factory->CreateStream(&stream)));
        Assert::IsTrue(SUCCEEDED(stream->InitializeFromFilename(filePath.c_str(), GENERIC_WRITE)));

        CComPtr<IWICBitmapEncoder> encoder;
        Assert::IsTrue(SUCCEEDED(factory->CreateEncoder(GUID_ContainerFormatJpeg, nullptr, &encoder)));
        Assert::IsTrue(SUCCEEDED(encoder->Initialize(stream, WICBitmapEncoderNoCache)));

        CComPtr<IWICBitmapFrameEncode> frame;
        Assert::IsTrue(SUCCEEDED(encoder->CreateNewFrame(&frame, nullptr)));
        Assert::IsTrue(SUCCEEDED(frame->Initialize(nullptr)));
        Assert::IsTrue(SUCCEEDED(frame->SetSize(1, 1)));
        WICPixelFormatGUID pixelFormat = GUID_WICPixelFormat24bppBGR;
        Assert::IsTrue(SUCCEEDED(frame->SetPixelFormat(&pixelFormat)));
        Assert::IsTrue(IsEqualGUID(GUID_WICPixelFormat24bppBGR, pixelFormat));

        CComPtr<IWICMetadataQueryWriter> sequenceWriter;
        Assert::IsTrue(SUCCEEDED(factory->CreateQueryWriter(GUID_MetadataFormatXMPSeq, nullptr, &sequenceWriter)));
        for (size_t i = 0; i < creators.size(); ++i)
        {
            auto creatorText = creators[i];
            PROPVARIANT creator{};
            creator.vt = VT_LPWSTR;
            creator.pwszVal = creatorText.data();
            const std::wstring path = L"/{ulong=" + std::to_wstring(i) + L"}";
            Assert::IsTrue(SUCCEEDED(sequenceWriter->SetMetadataByName(path.c_str(), &creator)));
        }

        CComPtr<IWICMetadataQueryWriter> xmpWriter;
        Assert::IsTrue(SUCCEEDED(factory->CreateQueryWriter(GUID_MetadataFormatXMP, nullptr, &xmpWriter)));
        PROPVARIANT sequence{};
        sequence.vt = VT_UNKNOWN;
        sequence.punkVal = sequenceWriter;
        Assert::IsTrue(SUCCEEDED(xmpWriter->SetMetadataByName(L"/dc:creator", &sequence)));

        CComPtr<IWICMetadataQueryWriter> frameWriter;
        Assert::IsTrue(SUCCEEDED(frame->GetMetadataQueryWriter(&frameWriter)));
        PROPVARIANT xmp{};
        xmp.vt = VT_UNKNOWN;
        xmp.punkVal = xmpWriter;
        Assert::IsTrue(SUCCEEDED(frameWriter->SetMetadataByName(L"/", &xmp)));

        BYTE pixel[3]{};
        Assert::IsTrue(SUCCEEDED(frame->WritePixels(1, sizeof(pixel), sizeof(pixel), pixel)));
        Assert::IsTrue(SUCCEEDED(frame->Commit()));
        Assert::IsTrue(SUCCEEDED(encoder->Commit()));
    }

    TEST_CLASS (FactoryLifetimeTests)
    {
    public:
        TEST_METHOD (FactoryHasNoPersistentOwner)
        {
            WICMetadataExtractor extractor;
            auto factory = extractor.GetWICFactory();
            Assert::IsTrue(factory != nullptr, L"WIC factory creation should succeed");

            // Release's test-only reference count exposes a hidden static owner.
            const auto remainingReferences = factory.Detach()->Release();
            Assert::AreEqual(0UL, remainingReferences, L"The WIC factory must not survive its operation scope");
        }
    };

    TEST_CLASS(ExtractEXIFMetadataTests)
    {
    public:
        TEST_METHOD(ExtractEXIF_InvalidFile_ReturnsFalse)
        {
            // Test that EXIF extraction fails for nonexistent file
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\nonexistent.jpg";
            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            Assert::IsFalse(result, L"EXIF extraction should fail for nonexistent file");
        }

        TEST_METHOD(ExtractEXIF_ExifTest_AllFields)
        {
            const ComInitializationScope comInitialization;
            Assert::IsTrue(SUCCEEDED(comInitialization.initializationResult), L"EXIF metadata controls require successful COM initialization");

            // Test exif_test.jpg which contains comprehensive EXIF data
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\exif_test.jpg";
            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            Assert::IsTrue(result, L"EXIF extraction should succeed");
            
            // Verify all the fields that are in exif_test.jpg
            Assert::IsTrue(metadata.cameraMake.has_value(), L"Camera make should be present");
            Assert::AreEqual(L"samsung", metadata.cameraMake.value().c_str(), L"Camera make should be samsung");
            
            Assert::IsTrue(metadata.cameraModel.has_value(), L"Camera model should be present");
            Assert::AreEqual(L"SM-G930P", metadata.cameraModel.value().c_str(), L"Camera model should be SM-G930P");
            
            Assert::IsTrue(metadata.lensModel.has_value(), L"Lens model should be present");
            Assert::AreEqual(L"Samsung Galaxy S7 Rear Camera", metadata.lensModel.value().c_str(), L"Lens model should match");
            
            Assert::IsTrue(metadata.iso.has_value(), L"ISO should be present");
            Assert::AreEqual(40, static_cast<int>(metadata.iso.value()), L"ISO should be 40");
            
            Assert::IsTrue(metadata.aperture.has_value(), L"Aperture should be present");
            Assert::AreEqual(1.7, metadata.aperture.value(), 0.01, L"Aperture should be f/1.7");
            
            Assert::IsTrue(metadata.shutterSpeed.has_value(), L"Shutter speed should be present");
            Assert::AreEqual(0.000625, metadata.shutterSpeed.value(), 0.000001, L"Shutter speed should be 0.000625s");
            
            Assert::IsTrue(metadata.focalLength.has_value(), L"Focal length should be present");
            Assert::AreEqual(4.2, metadata.focalLength.value(), 0.1, L"Focal length should be 4.2mm");
            
            Assert::IsTrue(metadata.flash.has_value(), L"Flash should be present");
            Assert::AreEqual(0u, static_cast<unsigned int>(metadata.flash.value()), L"Flash should be 0x0");
            
            Assert::IsTrue(metadata.exposureBias.has_value(), L"Exposure bias should be present");
            Assert::AreEqual(0.0, metadata.exposureBias.value(), 0.01, L"Exposure bias should be 0 EV");
            
            Assert::IsTrue(metadata.author.has_value(), L"Author should be present");
            Assert::AreEqual(L"Carl Seibert (Exif)", metadata.author.value().c_str(), L"Author should match");
            
            Assert::IsTrue(metadata.copyright.has_value(), L"Copyright should be present");
            Assert::IsTrue(metadata.copyright.value().find(L"Carl Seibert") != std::wstring::npos, L"Copyright should contain Carl Seibert");
        }

        TEST_METHOD(ExtractEXIF_ExifTest_GPSCoordinates)
        {
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            Assert::IsTrue(extractor.ExtractEXIFMetadata(GetTestDataPath() + L"\\exif_test.jpg", metadata));
            Assert::IsTrue(metadata.latitude.has_value(), L"GPS latitude should be present");
            Assert::IsTrue(metadata.longitude.has_value(), L"GPS longitude should be present");
            Assert::AreEqual(26.5825166667, metadata.latitude.value(), 0.0000001);
            Assert::AreEqual(-80.2002333333, metadata.longitude.value(), 0.0000001);
            Assert::AreEqual(L"samsung", metadata.cameraMake.value().c_str());
            Assert::AreEqual(L"SM-G930P", metadata.cameraModel.value().c_str());
        }

        TEST_METHOD(ExtractEXIFPatterns_GPSAndCameraTokens)
        {
            const ComInitializationScope comInitialization;
            Assert::IsTrue(SUCCEEDED(comInitialization.initializationResult), L"EXIF metadata controls require successful COM initialization");

            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\exif_test.jpg", MetadataType::EXIF);

            wchar_t fileName[MAX_PATH]{};
            Assert::IsTrue(SUCCEEDED(GetMetadataFileName(fileName, MAX_PATH, L"$LATITUDE-$LONGITUDE.jpg", patterns)));
            Assert::AreEqual(L"26°34.95'N-80°12.01'W.jpg", fileName);
            Assert::IsTrue(SUCCEEDED(GetMetadataFileName(fileName, MAX_PATH, L"$CAMERA_MAKE_$CAMERA_MODEL.jpg", patterns)));
            Assert::AreEqual(L"samsung_SM-G930P.jpg", fileName);
        }

        TEST_METHOD (ExtractEXIFPatterns_FormatsAndSanitizesApertureAndShutter)
        {
            const ComInitializationScope comInitialization;
            Assert::IsTrue(SUCCEEDED(comInitialization.initializationResult), L"EXIF exposure patterns require successful COM initialization");

            const std::wstring testFile = GetTestDataPath() + L"\\exif_test.jpg";
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(testFile, MetadataType::EXIF);

            const auto aperture = patterns.find(L"APERTURE");
            const auto shutter = patterns.find(L"SHUTTER");
            Assert::IsTrue(aperture != patterns.end(), L"Acquired EXIF must contain APERTURE");
            Assert::IsTrue(shutter != patterns.end(), L"Acquired EXIF must contain SHUTTER");
            Assert::AreEqual(L"f_1.7", aperture->second.c_str());
            Assert::AreEqual(L"1_1600s", shutter->second.c_str());
        }

        TEST_METHOD(ExtractEXIF_ExifTest2_WidthHeight)
        {
            // Test exif_test_2.jpg which only contains width and height
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\exif_test_2.jpg";
            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            Assert::IsTrue(result, L"EXIF extraction should succeed");
            
            // exif_test_2.jpg only has width and height
            Assert::IsTrue(metadata.width.has_value(), L"Width should be present");
            Assert::AreEqual(1080u, static_cast<unsigned int>(metadata.width.value()), L"Width should be 1080px");
            
            Assert::IsTrue(metadata.height.has_value(), L"Height should be present");
            Assert::AreEqual(810u, static_cast<unsigned int>(metadata.height.value()), L"Height should be 810px");
            
            // Other fields should not be present
            Assert::IsFalse(metadata.cameraMake.has_value(), L"Camera make should not be present in exif_test_2.jpg");
            Assert::IsFalse(metadata.cameraModel.has_value(), L"Camera model should not be present in exif_test_2.jpg");
            Assert::IsFalse(metadata.iso.has_value(), L"ISO should not be present in exif_test_2.jpg");
        }

        TEST_METHOD(ExtractEXIF_ClearCache)
        {
            // Test cache clearing works
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\exif_test.jpg";
            
            bool result1 = extractor.ExtractEXIFMetadata(testFile, metadata);
            Assert::IsTrue(result1);
            
            extractor.ClearCache();
            
            EXIFMetadata metadata2;
            bool result2 = extractor.ExtractEXIFMetadata(testFile, metadata2);
            Assert::IsTrue(result2);
            
            // Both calls should succeed
            Assert::AreEqual(metadata.cameraMake.value().c_str(), metadata2.cameraMake.value().c_str());
        }
    };

    TEST_CLASS(ExtractXMPMetadataTests)
    {
    public:
        TEST_METHOD (DoRenameClearsAcquiredMetadataBeforeNextLiteralReplace)
        {
            const ComInitializationScope comInitialization;
            Assert::IsTrue(SUCCEEDED(comInitialization.initializationResult), L"Caller metadata reset requires successful COM initialization");

            const std::wstring testFile = GetTestDataPath() + L"\\xmp_test.jpg";
            for (const bool useBoost : std::array<bool, 2>{ false, true })
            {
                const PCWSTR context = useBoost ? L"caller-metadata-reset/config-true" : L"caller-metadata-reset/config-false";
                CComPtr<IPowerRenameRegEx> engine;
                Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(useBoost, &engine), context);
                Assert::AreEqual(S_OK, engine->PutFlags(MetadataSourceXMP), context);
                Assert::AreEqual(S_OK, engine->PutSearchTerm(L"xmp_test.jpg"), context);
                Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$RIGHTS.jpg"), context);
                DWORD flags = 0;
                Assert::AreEqual(S_OK, engine->GetFlags(&flags), context);
                Assert::AreEqual(static_cast<DWORD>(MetadataSourceXMP), flags, context);
                MetadataType metadataType = MetadataType::EXIF;
                Assert::AreEqual(S_OK, engine->GetMetadataType(&metadataType), context);
                Assert::AreEqual(static_cast<int>(MetadataType::XMP), static_cast<int>(metadataType), context);

                CComPtr<IPowerRenameItem> item;
                const SYSTEMTIME zeroTime{};
                Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(testFile.c_str(), L"xmp_test.jpg", 0, false, zeroTime, &item), context);
                CComHeapPtr<wchar_t> initialName;
                Assert::AreEqual(S_OK, item->GetNewName(&initialName), context);
                Assert::IsNull(static_cast<PCWSTR>(initialName), context);

                unsigned long callerIndex = 0;
                CComHeapPtr<wchar_t> postCallerName;
                unsigned long postCallerIndex = 0;
                const bool planned = DoRename(engine, callerIndex, item);
                const HRESULT postCallerResult = engine->Replace(L"xmp_test.jpg", &postCallerName, postCallerIndex);

                Assert::IsTrue(planned, context);
                Assert::AreEqual(1UL, callerIndex, context);
                CComHeapPtr<wchar_t> callerName;
                Assert::AreEqual(S_OK, item->GetNewName(&callerName), context);
                Assert::IsNotNull(static_cast<PCWSTR>(callerName), context);
                Assert::AreEqual(L"metadatamatters.blog.jpg", static_cast<PCWSTR>(callerName), context);
                PowerRenameItemRenameStatus status = PowerRenameItemRenameStatus::Init;
                Assert::AreEqual(S_OK, item->GetStatus(&status), context);
                Assert::AreEqual(static_cast<int>(PowerRenameItemRenameStatus::ShouldRename), static_cast<int>(status), context);
                bool eligible = false;
                Assert::AreEqual(S_OK, item->ShouldRenameItem(MetadataSourceXMP, &eligible), context);
                Assert::IsTrue(eligible, context);
                Assert::AreEqual(S_OK, postCallerResult, context);
                Assert::IsNotNull(static_cast<PCWSTR>(postCallerName), context);
                Assert::AreEqual(L"$RIGHTS.jpg", static_cast<PCWSTR>(postCallerName), context);
                Assert::AreEqual(1UL, postCallerIndex, context);
            }
        }

        TEST_METHOD(ExtractXMP_InvalidFile_ReturnsFalse)
        {
            // Test that XMP extraction fails for nonexistent file
            WICMetadataExtractor extractor;
            XMPMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\nonexistent.jpg";
            bool result = extractor.ExtractXMPMetadata(testFile, metadata);

            Assert::IsFalse(result, L"XMP extraction should fail for nonexistent file");
        }

        TEST_METHOD(ExtractXMP_XmpTest_AllFields)
        {
            // Test xmp_test.jpg which contains comprehensive XMP data
            WICMetadataExtractor extractor;
            XMPMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\xmp_test.jpg";
            bool result = extractor.ExtractXMPMetadata(testFile, metadata);

            Assert::IsTrue(result, L"XMP extraction should succeed");
            
            // Verify all the fields that are in xmp_test.jpg
            Assert::IsTrue(metadata.title.has_value(), L"Title should be present");
            Assert::AreEqual(L"object name here", metadata.title.value().c_str(), L"Title should match");

            Assert::IsTrue(metadata.creator.has_value(), L"Creator sequence should be present");
            Assert::AreEqual(L"Carl Seibert (XMP)", metadata.creator.value().c_str(), L"Creator should match");
            
            Assert::IsTrue(metadata.description.has_value(), L"Description should be present");
            Assert::IsTrue(metadata.description.value().find(L"This is a metadata test file") != std::wstring::npos, 
                L"Description should contain expected text");
            
            Assert::IsTrue(metadata.rights.has_value(), L"Rights should be present");
            Assert::AreEqual(L"metadatamatters.blog", metadata.rights.value().c_str(), L"Rights should match");
            
            Assert::IsTrue(metadata.creatorTool.has_value(), L"Creator tool should be present");
            Assert::IsTrue(metadata.creatorTool.value().find(L"Adobe Photoshop Lightroom") != std::wstring::npos,
                L"Creator tool should contain Lightroom");
            
            Assert::IsTrue(metadata.documentID.has_value(), L"Document ID should be present");
            Assert::IsTrue(metadata.documentID.value().find(L"xmp.did:") != std::wstring::npos, 
                L"Document ID should start with xmp.did:");
            
            Assert::IsTrue(metadata.instanceID.has_value(), L"Instance ID should be present");
            Assert::IsTrue(metadata.instanceID.value().find(L"xmp.iid:") != std::wstring::npos,
                L"Instance ID should start with xmp.iid:");
            
            Assert::IsTrue(metadata.subject.has_value(), L"Subject keywords should be present");
            Assert::IsTrue(metadata.subject.value().size() > 0, L"Should have at least one keyword");
        }

        TEST_METHOD(ExtractXMP_XmpTest2_BasicFields)
        {
            // Test xmp_test_2.jpg which only contains basic XMP fields
            WICMetadataExtractor extractor;
            XMPMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\xmp_test_2.jpg";
            bool result = extractor.ExtractXMPMetadata(testFile, metadata);

            Assert::IsTrue(result, L"XMP extraction should succeed");
            
            // xmp_test_2.jpg only has CreatorTool, DocumentID, and InstanceID
            Assert::IsTrue(metadata.creatorTool.has_value(), L"Creator tool should be present");
            Assert::IsTrue(metadata.creatorTool.value().find(L"Adobe Photoshop CS6") != std::wstring::npos,
                L"Creator tool should be Photoshop CS6");
            
            Assert::IsTrue(metadata.documentID.has_value(), L"Document ID should be present");
            Assert::IsTrue(metadata.documentID.value().find(L"xmp.did:") != std::wstring::npos, 
                L"Document ID should start with xmp.did:");
            
            Assert::IsTrue(metadata.instanceID.has_value(), L"Instance ID should be present");
            Assert::IsTrue(metadata.instanceID.value().find(L"xmp.iid:") != std::wstring::npos,
                L"Instance ID should start with xmp.iid:");
            
            // Other fields should not be present
            Assert::IsFalse(metadata.title.has_value(), L"Title should not be present in xmp_test_2.jpg");
            Assert::IsFalse(metadata.description.has_value(), L"Description should not be present in xmp_test_2.jpg");
            Assert::IsFalse(metadata.rights.has_value(), L"Rights should not be present in xmp_test_2.jpg");
            Assert::IsFalse(metadata.creator.has_value(), L"Creator should not be present in xmp_test_2.jpg");
        }

        TEST_METHOD(ExtractXMPPatterns_CreatorAliasesAndTitle)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test.jpg", MetadataType::XMP);

            const auto author = patterns.find(MetadataPatterns::AUTHOR);
            const auto creator = patterns.find(MetadataPatterns::CREATOR);
            const auto title = patterns.find(MetadataPatterns::TITLE);
            Assert::IsTrue(author != patterns.end(), L"AUTHOR should be extracted from the creator sequence");
            Assert::IsTrue(creator != patterns.end(), L"CREATOR should be extracted from the creator sequence");
            Assert::IsTrue(title != patterns.end(), L"The same image should retain its XMP title");
            Assert::AreEqual(L"Carl Seibert (XMP)", author->second.c_str());
            Assert::AreEqual(author->second.c_str(), creator->second.c_str());
            Assert::AreEqual(L"object name here", title->second.c_str());

            wchar_t fileName[MAX_PATH]{};
            Assert::IsTrue(SUCCEEDED(GetMetadataFileName(fileName, MAX_PATH, L"$AUTHOR-$CREATOR", patterns)));
            Assert::AreEqual(L"Carl Seibert (XMP)-Carl Seibert (XMP)", fileName);
            Assert::IsTrue(SUCCEEDED(GetMetadataFileName(fileName, MAX_PATH, L"$TITLE", patterns)));
            Assert::AreEqual(L"object name here", fileName);
        }

        TEST_METHOD(ExtractXMPPatterns_MissingCreatorDoesNotCreateAliases)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test_2.jpg", MetadataType::XMP);

            Assert::IsTrue(patterns.find(MetadataPatterns::AUTHOR) == patterns.end());
            Assert::IsTrue(patterns.find(MetadataPatterns::CREATOR) == patterns.end());
        }

        TEST_METHOD (ExtractXMPPatterns_RightsCreatesBothAliases)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test.jpg", MetadataType::XMP);

            const auto rights = patterns.find(MetadataPatterns::RIGHTS);
            const auto copyright = patterns.find(MetadataPatterns::COPYRIGHT);
            Assert::IsTrue(rights != patterns.end(), L"RIGHTS should be extracted from acquired XMP rights");
            Assert::IsTrue(copyright != patterns.end(), L"COPYRIGHT should alias acquired XMP rights");
            Assert::AreEqual(L"metadatamatters.blog", rights->second.c_str());
            Assert::AreEqual(L"metadatamatters.blog", copyright->second.c_str());
        }

        TEST_METHOD (ExtractXMPPatterns_MissingRightsOmitsBothAliases)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test_2.jpg", MetadataType::XMP);

            Assert::IsFalse(patterns.empty(), L"The fixture without rights should retain its other acquired XMP fields");
            Assert::IsTrue(patterns.find(MetadataPatterns::RIGHTS) == patterns.end());
            Assert::IsTrue(patterns.find(MetadataPatterns::COPYRIGHT) == patterns.end());
        }

        TEST_METHOD (ExtractXMPPatterns_JoinsAndSanitizesOrderedSubjects)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test.jpg", MetadataType::XMP);

            const auto subject = patterns.find(MetadataPatterns::SUBJECT);
            Assert::IsTrue(subject != patterns.end(), L"SUBJECT should be extracted from the ordered XMP subject entries");
            Assert::AreEqual(
                L"keywords go here; keywords_ test image metadata; Users; carl; Documents; Websites; aa; carlsite; "
                L"content; blog; sample; templates; metadata; all; fields; w; ps; hist.jpg",
                subject->second.c_str());
        }

        TEST_METHOD (ExtractXMPPatterns_MissingSubjectOmitsPattern)
        {
            MetadataPatternExtractor extractor;
            const auto patterns = extractor.ExtractPatterns(GetTestDataPath() + L"\\xmp_test_2.jpg", MetadataType::XMP);

            Assert::IsFalse(patterns.empty(), L"The fixture without subjects should retain its other acquired XMP fields");
            Assert::IsTrue(patterns.find(MetadataPatterns::SUBJECT) == patterns.end(), L"Absent subjects must not create SUBJECT");
        }

        TEST_METHOD (ExtractXMPPatterns_OffsetCreateDatesUseCurrentLocalFields)
        {
            using namespace std::chrono;
            const auto effectiveBias = [](DWORD state, const DYNAMIC_TIME_ZONE_INFORMATION& zone) {
                Assert::IsTrue(state == TIME_ZONE_ID_UNKNOWN || state == TIME_ZONE_ID_STANDARD || state == TIME_ZONE_ID_DAYLIGHT,
                               L"Environment prerequisite: current native timezone state must be valid");
                return minutes{ static_cast<long long>(zone.Bias) +
                                (state == TIME_ZONE_ID_STANDARD ? static_cast<long long>(zone.StandardBias) :
                                 state == TIME_ZONE_ID_DAYLIGHT ? static_cast<long long>(zone.DaylightBias) :
                                                                  0LL) };
            };
            const auto sameTransition = [](const SYSTEMTIME& left, const SYSTEMTIME& right) {
                return left.wYear == right.wYear && left.wMonth == right.wMonth &&
                       left.wDayOfWeek == right.wDayOfWeek && left.wDay == right.wDay &&
                       left.wHour == right.wHour && left.wMinute == right.wMinute &&
                       left.wSecond == right.wSecond && left.wMilliseconds == right.wMilliseconds;
            };
            const auto acquire = [](const wchar_t* fixture) {
                MetadataPatternExtractor extractor;
                return extractor.ExtractPatterns(GetTestDataPath() + fixture, MetadataType::XMP);
            };

            DYNAMIC_TIME_ZONE_INFORMATION before{};
            const DWORD beforeState = GetDynamicTimeZoneInformation(&before);
            const auto bias = effectiveBias(beforeState, before);
            const std::array<MetadataPatternMap, 2> actual{
                acquire(L"\\xmp_test.jpg"),
                acquire(L"\\xmp_test_2.jpg")
            };
            DYNAMIC_TIME_ZONE_INFORMATION after{};
            const DWORD afterState = GetDynamicTimeZoneInformation(&after);
            const auto afterBias = effectiveBias(afterState, after);
            Assert::IsTrue(
                beforeState == afterState && bias == afterBias &&
                    before.Bias == after.Bias && before.StandardBias == after.StandardBias &&
                    before.DaylightBias == after.DaylightBias &&
                    before.DynamicDaylightTimeDisabled == after.DynamicDaylightTimeDisabled &&
                    std::wstring(before.TimeZoneKeyName) == after.TimeZoneKeyName &&
                    std::wstring(before.StandardName) == after.StandardName &&
                    std::wstring(before.DaylightName) == after.DaylightName &&
                    sameTransition(before.StandardDate, after.StandardDate) &&
                    sameTransition(before.DaylightDate, after.DaylightDate),
                L"Environment prerequisite: timezone identity, state and bias must remain stable across both acquisitions");

            // Independent UTC literals from the fixtures' authored offsets; use CURRENT bias, not historical DST.
            const std::array<sys_seconds, 2> utc{
                sys_days{ year{ 2017 } / May / 29 } + hours{ 21 } + minutes{ 19 } + seconds{ 21 },
                sys_days{ year{ 2017 } / December / 20 } + hours{ 2 } + minutes{ 27 } + seconds{ 28 }
            };
            const std::array<const wchar_t*, 7> keys{
                L"CREATE_DATE_YYYY", L"CREATE_DATE_YY", L"CREATE_DATE_MM", L"CREATE_DATE_DD", L"CREATE_DATE_HH", L"CREATE_DATE_mm", L"CREATE_DATE_SS"
            };
            for (size_t row = 0; row < actual.size(); ++row)
            {
                const auto local = utc[row] - bias;
                const auto day = floor<days>(local);
                const year_month_day date{ day };
                const hh_mm_ss time{ local - day };
                const std::array<int, 7> fields{
                    static_cast<int>(date.year()), static_cast<int>(date.year()) % 100, static_cast<int>(static_cast<unsigned int>(date.month())), static_cast<int>(static_cast<unsigned int>(date.day())), static_cast<int>(time.hours().count()), static_cast<int>(time.minutes().count()), static_cast<int>(time.seconds().count())
                };
                for (const auto key : keys)
                {
                    Assert::IsTrue(actual[row].find(key) != actual[row].end(), key);
                }
                for (size_t component = 0; component < keys.size(); ++component)
                {
                    std::wostringstream expected;
                    expected.imbue(std::locale::classic());
                    expected << std::setfill(L'0') << std::setw(component == 0 ? 4 : 2) << fields[component];
                    Assert::AreEqual(expected.str().c_str(), actual[row].at(keys[component]).c_str(), keys[component]);
                }
            }
        }

        TEST_METHOD(ExtractXMP_CreatorSequence_PreservesOrderAndUnicode)
        {
            CTestFileHelper testFiles;
            const std::wstring testFile = testFiles.GetFullPath(L"creators.jpg").wstring();
            WriteJpegWithCreators(testFile, { L"\u5F20\u4E09", L" \t ", L" Alice " });

            WICMetadataExtractor extractor;
            XMPMetadata metadata;
            Assert::IsTrue(extractor.ExtractXMPMetadata(testFile, metadata));
            Assert::IsTrue(metadata.creator.has_value());
            Assert::AreEqual(L"\u5F20\u4E09; Alice", metadata.creator.value().c_str());

            MetadataPatternExtractor patternExtractor;
            const auto patterns = patternExtractor.ExtractPatterns(testFile, MetadataType::XMP);
            const auto author = patterns.find(MetadataPatterns::AUTHOR);
            const auto creator = patterns.find(MetadataPatterns::CREATOR);
            Assert::IsTrue(author != patterns.end());
            Assert::IsTrue(creator != patterns.end());
            Assert::AreEqual(L"\u5F20\u4E09; Alice", author->second.c_str());
            Assert::AreEqual(author->second.c_str(), creator->second.c_str());
        }

        TEST_METHOD(ExtractXMP_ClearCache)
        {
            // Test cache clearing works
            WICMetadataExtractor extractor;
            XMPMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\xmp_test.jpg";

            bool result1 = extractor.ExtractXMPMetadata(testFile, metadata);
            Assert::IsTrue(result1);

            extractor.ClearCache();

            XMPMetadata metadata2;
            bool result2 = extractor.ExtractXMPMetadata(testFile, metadata2);
            Assert::IsTrue(result2);

            // Both calls should succeed
            Assert::AreEqual(metadata.title.value().c_str(), metadata2.title.value().c_str());
        }
    };

    TEST_CLASS(ExtractHEIFMetadataTests)
    {
    public:
        TEST_METHOD(ExtractHEIF_EXIF_CameraInfo)
        {
            // Test HEIF EXIF extraction - camera information
            // This test requires HEIF Image Extensions to be installed from Microsoft Store
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            // Check if file exists first
            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            // If HEIF extension is not installed, extraction may fail
            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify camera information from iPhone
            Assert::IsTrue(metadata.cameraMake.has_value(), L"Camera make should be present");
            Assert::AreEqual(L"Apple", metadata.cameraMake.value().c_str(), L"Camera make should be Apple");

            Assert::IsTrue(metadata.cameraModel.has_value(), L"Camera model should be present");
            // Model should contain "iPhone"
            Assert::IsTrue(metadata.cameraModel.value().find(L"iPhone") != std::wstring::npos,
                L"Camera model should contain iPhone");
        }

        TEST_METHOD(ExtractHEIF_EXIF_DateTaken)
        {
            // Test HEIF EXIF extraction - date taken
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify date taken is present
            Assert::IsTrue(metadata.dateTaken.has_value(), L"Date taken should be present");

            // Verify the date is a reasonable year (2020-2030 range)
            SYSTEMTIME dt = metadata.dateTaken.value();
            Assert::IsTrue(dt.wYear >= 2020 && dt.wYear <= 2030, L"Date taken year should be reasonable");
        }

        TEST_METHOD(ExtractHEIF_EXIF_ShootingParameters)
        {
            // Test HEIF EXIF extraction - shooting parameters
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify shooting parameters are present
            Assert::IsTrue(metadata.iso.has_value(), L"ISO should be present");
            Assert::IsTrue(metadata.iso.value() > 0, L"ISO should be positive");

            Assert::IsTrue(metadata.aperture.has_value(), L"Aperture should be present");
            Assert::IsTrue(metadata.aperture.value() > 0, L"Aperture should be positive");

            Assert::IsTrue(metadata.shutterSpeed.has_value(), L"Shutter speed should be present");
            Assert::IsTrue(metadata.shutterSpeed.value() > 0, L"Shutter speed should be positive");

            Assert::IsTrue(metadata.focalLength.has_value(), L"Focal length should be present");
            Assert::IsTrue(metadata.focalLength.value() > 0, L"Focal length should be positive");
        }

        TEST_METHOD(ExtractHEIF_EXIF_GPS)
        {
            // Test HEIF EXIF extraction - GPS coordinates
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify GPS coordinates are present (if the test file has GPS data)
            if (metadata.latitude.has_value() && metadata.longitude.has_value())
            {
                // Latitude should be between -90 and 90
                Assert::IsTrue(metadata.latitude.value() >= -90.0 && metadata.latitude.value() <= 90.0,
                    L"Latitude should be valid");

                // Longitude should be between -180 and 180
                Assert::IsTrue(metadata.longitude.value() >= -180.0 && metadata.longitude.value() <= 180.0,
                    L"Longitude should be valid");
            }
            else
            {
                Logger::WriteMessage(L"GPS data not present in test file");
            }
        }

        TEST_METHOD(ExtractHEIF_EXIF_ImageDimensions)
        {
            // Test HEIF EXIF extraction - image dimensions
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify image dimensions are present
            Assert::IsTrue(metadata.width.has_value(), L"Width should be present");
            Assert::IsTrue(metadata.width.value() > 0, L"Width should be positive");

            Assert::IsTrue(metadata.height.has_value(), L"Height should be present");
            Assert::IsTrue(metadata.height.value() > 0, L"Height should be positive");
        }

        TEST_METHOD(ExtractHEIF_EXIF_LensModel)
        {
            // Test HEIF EXIF extraction - lens model
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\heif_test.heic";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"HEIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"HEIF extraction failed - HEIF Image Extensions may not be installed");
                return;
            }

            Assert::IsTrue(result, L"HEIF EXIF extraction should succeed");

            // Verify lens model is present (iPhone photos typically have this)
            if (metadata.lensModel.has_value())
            {
                Assert::IsFalse(metadata.lensModel.value().empty(), L"Lens model should not be empty");
            }
            else
            {
                Logger::WriteMessage(L"Lens model not present in test file");
            }
        }
    };

    TEST_CLASS(ExtractAVIFMetadataTests)
    {
    public:
        TEST_METHOD(ExtractAVIF_EXIF_CameraInfo)
        {
            // Test AVIF EXIF extraction - camera information
            // This test requires AV1 Video Extension to be installed from Microsoft Store
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\avif_test.avif";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"AVIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"AVIF extraction failed - AV1 Video Extension may not be installed");
                return;
            }

            Assert::IsTrue(result, L"AVIF EXIF extraction should succeed");

            // Verify camera information
            if (metadata.cameraMake.has_value())
            {
                Assert::IsFalse(metadata.cameraMake.value().empty(), L"Camera make should not be empty");
            }

            if (metadata.cameraModel.has_value())
            {
                Assert::IsFalse(metadata.cameraModel.value().empty(), L"Camera model should not be empty");
            }
        }

        TEST_METHOD(ExtractAVIF_EXIF_DateTaken)
        {
            // Test AVIF EXIF extraction - date taken
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\avif_test.avif";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"AVIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"AVIF extraction failed - AV1 Video Extension may not be installed");
                return;
            }

            Assert::IsTrue(result, L"AVIF EXIF extraction should succeed");

            // Verify date taken is present
            if (metadata.dateTaken.has_value())
            {
                SYSTEMTIME dt = metadata.dateTaken.value();
                Assert::IsTrue(dt.wYear >= 2000 && dt.wYear <= 2100, L"Date taken year should be reasonable");
            }
            else
            {
                Logger::WriteMessage(L"Date taken not present in AVIF test file");
            }
        }

        TEST_METHOD(ExtractAVIF_EXIF_ImageDimensions)
        {
            // Test AVIF EXIF extraction - image dimensions
            WICMetadataExtractor extractor;
            EXIFMetadata metadata;

            std::wstring testFile = GetTestDataPath() + L"\\avif_test.avif";

            if (!std::filesystem::exists(testFile))
            {
                Logger::WriteMessage(L"AVIF test file not found, skipping test");
                return;
            }

            bool result = extractor.ExtractEXIFMetadata(testFile, metadata);

            if (!result)
            {
                Logger::WriteMessage(L"AVIF extraction failed - AV1 Video Extension may not be installed");
                return;
            }

            Assert::IsTrue(result, L"AVIF EXIF extraction should succeed");

            // Verify image dimensions are present
            if (metadata.width.has_value())
            {
                Assert::IsTrue(metadata.width.value() > 0, L"Width should be positive");
            }

            if (metadata.height.has_value())
            {
                Assert::IsTrue(metadata.height.value() > 0, L"Height should be positive");
            }
        }
    };
}
