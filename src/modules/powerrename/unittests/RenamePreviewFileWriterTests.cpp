// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenamePreviewFileWriter.h"

#include <string>
#include <string_view>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::PreviewExport;

namespace PowerRenamePreviewFileWriterTests
{
    TEST_CLASS(DestinationValidationTests)
    {
    public:
        TEST_METHOD(EmptyDestinationCannotBeWritten)
        {
            Assert::IsTrue(WriteToSelectedPath(L"", "test") == WriteResult::InvalidDestination);
        }

        TEST_METHOD(NulEmbeddedDestinationCannotBeWritten)
        {
            std::wstring path = L"C:\\Temp\\data.csv";
            path.insert(path.begin() + 3, wchar_t{ 0 });
            Assert::IsTrue(WriteToSelectedPath(path, "data") == WriteResult::InvalidDestination);
        }

        TEST_METHOD(LargeContentIsRejectedBeforeFileIo)
        {
            std::string contents(16u * 1024u * 1024u + 1u, 'x');
            Assert::IsTrue(WriteToSelectedPath(L"C:\\Temp\\data.csv", contents) == WriteResult::TooLarge);
        }

        TEST_METHOD(OversizeContentFailsEvenForBadDestination)
        {
            std::string contents(16u * 1024u * 1024u + 1u, 'x');
            Assert::IsTrue(WriteToSelectedPath(L"", contents) == WriteResult::InvalidDestination);
        }

#ifndef _WIN32
        TEST_METHOD(PortableHarnessNeverWritesToLinuxFilesystem)
        {
            Assert::IsTrue(WriteToSelectedPath(L"/tmp/PowerRename-preview.csv", "data") ==
                           WriteResult::CannotCreateTemporaryFile);
        }
#endif
        TEST_METHOD(DriveRootIsRetainedForTemporaryExport)
        {
            Assert::IsTrue(ParentDirectory(L"C:\\preview.csv") == L"C:\\");
            Assert::IsTrue(ParentDirectory(L"d:\\results.json") == L"d:\\");
        }

        TEST_METHOD(NormalNestedWindowsDirectory)
        {
            Assert::IsTrue(ParentDirectory(L"C:\\work\\reports\\preview.csv") == L"C:\\work\\reports");
        }

        TEST_METHOD(UNCShareDirectory)
        {
            Assert::IsTrue(ParentDirectory(L"\\\\server\\share\\preview.csv") == L"\\\\server\\share");
        }

        TEST_METHOD(ExtendedLengthDriveRoot)
        {
            Assert::IsTrue(ParentDirectory(L"\\\\?\\C:\\preview.csv") == L"\\\\?\\C:\\");
        }

        TEST_METHOD(DeviceNamespaceDriveRoot)
        {
            Assert::IsTrue(ParentDirectory(L"\\\\.\\C:\\preview.csv") == L"\\\\.\\C:\\");
        }

        TEST_METHOD(PortableUnixParentDirectory)
        {
            Assert::IsTrue(ParentDirectory(L"/tmp/powerrename-preview.csv") == L"/tmp");
        }

        TEST_METHOD(BareRelativeFilenameHasNoParentDirectory)
        {
            Assert::IsTrue(ParentDirectory(L"preview.csv").empty());
        }

        TEST_METHOD(TrailingSeparatorIsNotAFilePath)
        {
            Assert::IsTrue(ParentDirectory(L"C:\\work\\").empty());
        }

        TEST_METHOD(EmbeddedNulInExportPathIsRejected)
        {
            std::wstring invalid = L"C:\\work\\preview.csv";
            invalid.insert(invalid.begin() + 4, wchar_t{ 0 });
            Assert::IsTrue(ParentDirectory(invalid).empty());
        }
    };
}
