// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "CppUnitTest.h"
#include "../general_settings_writer.h"
#include "../settings_cli_request.h"
#include <filesystem>
#include <sddl.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RunnerUnitTests
{
    TEST_CLASS (SettingsCliTests)
    {
    public:
        TEST_METHOD_INITIALIZE (CreateDirectory)
        {
            winrt::init_apartment(winrt::apartment_type::single_threaded);
            m_directory = std::filesystem::current_path() / L"artifacts" / (L"cli-write-tests-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64()));
            std::filesystem::create_directories(m_directory);
            m_path = (m_directory / L"设置.json").wstring();
        }

        TEST_METHOD_CLEANUP (RemoveDirectory)
        {
            std::filesystem::remove_all(m_directory);
            winrt::uninit_apartment();
        }

        TEST_METHOD (AtomicSavePreservesUnicodeContentsAndDestinationSecurity)
        {
            WriteOriginal();
            const auto before = ReadSecurity();
            const std::string updated = R"({"enabled":{"FancyZones":false},"theme":"暗"})";

            general_settings::save_to_file_atomic(m_path, updated);

            Assert::AreEqual(updated, ReadContents());
            Assert::AreEqual(before, ReadSecurity());
            AssertNoTemporaryFiles();
        }

        TEST_METHOD (AtomicSavePreservesProtectedDestinationSecurity)
        {
            WriteOriginal();
            wil::unique_hlocal_security_descriptor security;
            Assert::IsTrue(ConvertStringSecurityDescriptorToSecurityDescriptorW(L"D:P(A;;FA;;;OW)", SDDL_REVISION_1, security.put(), nullptr) != FALSE, L"Parse protected security descriptor");
            PACL dacl = nullptr;
            BOOL present = FALSE;
            BOOL defaulted = FALSE;
            Assert::IsTrue(GetSecurityDescriptorDacl(security.get(), &present, &dacl, &defaulted) != FALSE);
            Assert::AreEqual(static_cast<DWORD>(ERROR_SUCCESS), SetNamedSecurityInfoW(m_path.data(), SE_FILE_OBJECT, DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION, nullptr, nullptr, dacl, nullptr));
            const auto before = ReadSecurity();

            general_settings::save_to_file_atomic(m_path, "{}");

            Assert::AreEqual(std::string("{}"), ReadContents());
            Assert::AreEqual(before, ReadSecurity());
            AssertNoTemporaryFiles();
        }

        TEST_METHOD (AtomicSaveCreatesMissingFileWithoutBom)
        {
            const std::string contents = R"({"enabled":{"FancyZones":true}})";
            general_settings::save_to_file_atomic(m_path, contents);
            Assert::AreEqual(contents, ReadContents());
            AssertNoTemporaryFiles();
        }

        TEST_METHOD (AtomicSaveRetriesUnassignableOwnerWithoutDroppingAclOrLabel)
        {
            WriteOriginal();
            const auto before = ReadSecurity();
            const auto create = [](LPCWSTR name, DWORD access, DWORD sharing, LPSECURITY_ATTRIBUTES attributes, DWORD disposition, DWORD flags, HANDLE templateFile) -> HANDLE {
                PSID owner = nullptr;
                BOOL defaulted = FALSE;
                Assert::IsTrue(GetSecurityDescriptorOwner(attributes->lpSecurityDescriptor, &owner, &defaulted) != FALSE);
                if (owner)
                {
                    SetLastError(ERROR_INVALID_OWNER);
                    return INVALID_HANDLE_VALUE;
                }
                PSID group = nullptr;
                Assert::IsTrue(GetSecurityDescriptorGroup(attributes->lpSecurityDescriptor, &group, &defaulted) != FALSE);
                Assert::IsNull(group);
                return CreateFileW(name, access, sharing, attributes, disposition, flags, templateFile);
            };
            general_settings::save_to_file_atomic(m_path, "{}", WriteFile, create);
            Assert::AreEqual(std::string("{}"), ReadContents());
            Assert::AreEqual(before, ReadSecurity(), L"Fallback must retain the destination DACL and integrity label.");
            AssertNoTemporaryFiles();
        }

        TEST_METHOD (PartialWriteLeavesOriginalBytesAndCleansTemporaryFile)
        {
            WriteOriginal();
            const auto original = ReadContents();
            const auto partial_write = [](HANDLE file, LPCVOID contents, DWORD, LPDWORD written, LPOVERLAPPED operation) -> BOOL {
                return WriteFile(file, contents, 3, written, operation);
            };

            Assert::ExpectException<wil::ResultException>([&] {
                general_settings::save_to_file_atomic(m_path, R"({"enabled":{"FancyZones":false}})", partial_write);
            });

            Assert::AreEqual(original, ReadContents());
            AssertNoTemporaryFiles();
        }

        TEST_METHOD (ReplacementFailureLeavesOriginalBytesAndCleansTemporaryFile)
        {
            WriteOriginal();
            const auto original = ReadContents();
            {
                wil::unique_hfile lock{ CreateFileW(m_path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr) };
                Assert::IsTrue(lock.is_valid());
                Assert::ExpectException<wil::ResultException>([&] {
                    general_settings::save_to_file_atomic(m_path, R"({"enabled":{"FancyZones":false}})");
                });
                Assert::AreEqual(original, ReadContents());
                AssertNoTemporaryFiles();
            }
            general_settings::save_to_file_atomic(m_path, "{}");
            Assert::AreEqual(std::string("{}"), ReadContents());
        }

        TEST_METHOD (UiFailureCannotChangeAppliedAcknowledgementOrDelayCompletion)
        {
            settings_cli::Request request;
            bool applied = false;
            bool completed_before_notification = false;
            settings_cli::complete_request(request, [&] { applied = true; }, [&] {
                completed_before_notification = WaitForSingleObject(request.completed.get(), 0) == WAIT_OBJECT_0;
                throw std::runtime_error("Injected UI notification failure");
            });

            Assert::IsTrue(applied);
            Assert::IsTrue(completed_before_notification);
            Assert::AreEqual(std::wstring(L"applied"), request.response);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(request.completed.get(), 0));
        }

        TEST_METHOD (PersistenceErrorDoesNotNotifyOrAcknowledgeSuccess)
        {
            settings_cli::Request request;
            bool notified = false;
            settings_cli::complete_request(request, [] { throw std::runtime_error("Injected save failure"); }, [&] { notified = true; });
            Assert::AreEqual(std::wstring(L"error: Injected save failure"), request.response);
            Assert::IsFalse(notified);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(request.completed.get(), 0));
        }

        TEST_METHOD (AbandonedPipeConnectionDoesNotStopListener)
        {
            const auto name = L"\\\\.\\pipe\\PowerToysSettingsCliTest_" + std::to_wstring(GetCurrentProcessId()) + L"_" + std::to_wstring(GetTickCount64());
            wil::unique_hfile pipe{ CreateNamedPipeW(name.c_str(), PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_REJECT_REMOTE_CLIENTS, 1, 4096, 4096, 0, nullptr) };
            wil::unique_event stop{ CreateEventW(nullptr, TRUE, FALSE, nullptr) };
            wil::unique_event ready{ CreateEventW(nullptr, TRUE, FALSE, nullptr) };
            Assert::IsTrue(pipe.is_valid() && stop.is_valid() && ready.is_valid(), L"Create isolated pipe and events.");

            wil::unique_hfile abandoned{ CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr) };
            Assert::IsTrue(abandoned.is_valid(), L"Connect the client that will abandon the pipe.");
            abandoned.reset();

            for (int attempt = 0; attempt < 3; ++attempt)
            {
                OVERLAPPED operation{};
                operation.hEvent = ready.get();
                ResetEvent(ready.get());
                const BOOL connected = settings_cli::connect_pipe(pipe.get(), operation, stop.get());
                const DWORD error = connected ? ERROR_SUCCESS : GetLastError();
                auto cancel = wil::scope_exit([&] {
                    if (error == ERROR_IO_PENDING)
                    {
                        CancelIoEx(pipe.get(), &operation);
                        DWORD transferred = 0;
                        GetOverlappedResult(pipe.get(), &operation, &transferred, TRUE);
                    }
                });
                Assert::IsFalse(connected != FALSE, L"Accept should wait for a replacement client.");
                Assert::AreEqual(static_cast<DWORD>(ERROR_IO_PENDING), error, L"An abandoned client must leave the listener accepting connections.");

                wil::unique_hfile client{ CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr) };
                Assert::IsTrue(client.is_valid(), L"A replacement client can connect.");
                Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(ready.get(), 5000));
                DWORD transferred = 0;
                const BOOL accepted = GetOverlappedResult(pipe.get(), &operation, &transferred, FALSE);
                Assert::IsTrue(accepted != FALSE, (L"Complete the replacement accept, error " + std::to_wstring(GetLastError())).c_str());
                client.reset();
                Assert::IsTrue(DisconnectNamedPipe(pipe.get()) != FALSE, L"Release the replacement client.");
            }

            SetEvent(stop.get());
            OVERLAPPED operation{};
            operation.hEvent = ready.get();
            const BOOL connected = settings_cli::connect_pipe(pipe.get(), operation, stop.get());
            const DWORD error = connected ? ERROR_SUCCESS : GetLastError();
            if (error == ERROR_IO_PENDING)
            {
                CancelIoEx(pipe.get(), &operation);
                DWORD transferred = 0;
                GetOverlappedResult(pipe.get(), &operation, &transferred, TRUE);
            }
            Assert::IsFalse(connected != FALSE, L"A stopped listener cannot accept a connection.");
            Assert::AreEqual(static_cast<DWORD>(ERROR_OPERATION_ABORTED), error, L"Shutdown must not start another accept.");
        }

    private:
        std::filesystem::path m_directory;
        std::wstring m_path;

        void WriteOriginal()
        {
            std::ofstream file{ m_path, std::ios::binary };
            file << R"({"enabled":{"FancyZones":true},"theme":"system","other":42})";
        }

        std::string ReadContents()
        {
            std::ifstream file{ m_path, std::ios::binary };
            return { std::istreambuf_iterator<char>{ file }, std::istreambuf_iterator<char>{} };
        }

        std::wstring ReadSecurity()
        {
            constexpr auto information = OWNER_SECURITY_INFORMATION | GROUP_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION | LABEL_SECURITY_INFORMATION;
            DWORD size = 0;
            GetFileSecurityW(m_path.c_str(), information, nullptr, 0, &size);
            std::vector<BYTE> security(size);
            Assert::IsTrue(GetFileSecurityW(m_path.c_str(), information, security.data(), size, &size) != FALSE, L"Read destination security");
            // Creation can reset inheritance-history flags without changing ACL protection or ACEs.
            Assert::IsTrue(SetSecurityDescriptorControl(security.data(), SE_DACL_AUTO_INHERITED | SE_SACL_AUTO_INHERITED, 0) != FALSE);
            // Compare security, not self-relative offsets or padding.
            wil::unique_hlocal_string description;
            Assert::IsTrue(ConvertSecurityDescriptorToStringSecurityDescriptorW(security.data(), SDDL_REVISION_1, information, description.put(), nullptr) != FALSE, L"Format destination security");
            return description.get();
        }

        void AssertNoTemporaryFiles()
        {
            size_t count = 0;
            for (const auto& entry : std::filesystem::directory_iterator(m_directory))
            {
                Assert::IsTrue(entry.path().wstring() == m_path);
                ++count;
            }
            Assert::AreEqual(static_cast<size_t>(1), count);
        }
    };
}
