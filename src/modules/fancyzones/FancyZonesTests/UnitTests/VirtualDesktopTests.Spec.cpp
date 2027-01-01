#include "pch.h"

#include <atomic>
#include <chrono>
#include <cstring>
#include <filesystem>
#include <string>
#include <thread>
#include <vector>

#include <FancyZonesLib/FancyZonesData/AppliedLayouts.h>
#include <FancyZonesLib/FancyZonesData/AppZoneHistory.h>
#include <FancyZonesLib/FancyZonesData/CustomLayouts.h>
#include <FancyZonesLib/FancyZonesData/DefaultLayouts.h>
#include <FancyZonesLib/VirtualDesktop.h>
#include <FancyZonesLib/WorkArea.h>
#include <FancyZonesLib/WorkAreaConfiguration.h>
#include <FancyZonesLib/util.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace FancyZonesUnitTests
{
    namespace
    {
        std::wstring CreateUniqueTestRegistryRoot()
        {
            GUID guid{};
            Assert::IsTrue(SUCCEEDED(CoCreateGuid(&guid)));
            auto guidStr = FancyZonesUtils::GuidToString(guid);
            Assert::IsTrue(guidStr.has_value());
            return L"Software\\Microsoft\\PowerToys\\FancyZonesUnitTests\\VirtualDesktopTests\\" + guidStr.value();
        }

        void SetBinaryValue(HKEY key, const wchar_t* valueName, const void* data, DWORD size)
        {
            const auto rc = RegSetValueExW(key, valueName, 0, REG_BINARY, static_cast<const BYTE*>(data), size);
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(rc));
        }

        void SetGuidValue(HKEY key, const wchar_t* valueName, const GUID& guid)
        {
            SetBinaryValue(key, valueName, &guid, sizeof(guid));
        }

        void SetStringValue(HKEY key, const wchar_t* valueName, const std::wstring& value)
        {
            const DWORD size = static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t));
            const auto rc = RegSetValueExW(key, valueName, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()), size);
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(rc));
        }

        wil::unique_hkey CreateKey(const std::wstring& path)
        {
            wil::unique_hkey key;
            const auto rc = RegCreateKeyExW(HKEY_CURRENT_USER, path.c_str(), 0, nullptr, 0, KEY_ALL_ACCESS, nullptr, &key, nullptr);
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(rc));
            return key;
        }
    }

    TEST_CLASS (VirtualDesktopRegistryReadUnitTests)
    {
        std::wstring m_rootPath;
        wil::unique_hkey m_key;

        TEST_METHOD_INITIALIZE(Init)
        {
            m_rootPath = CreateUniqueTestRegistryRoot();
            m_key = CreateKey(m_rootPath);
        }

        TEST_METHOD_CLEANUP(CleanUp)
        {
            m_key.reset();
            if (!m_rootPath.empty())
            {
                RegDeleteTreeW(HKEY_CURRENT_USER, m_rootPath.c_str());
            }
        }

        TEST_METHOD (ReadCurrentDesktopIdFromKey_ValidGuid)
        {
            const GUID expected = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            SetGuidValue(m_key.get(), L"CurrentVirtualDesktop", expected);

            LSTATUS status = ERROR_GEN_FAILURE;
            const auto actual = VirtualDesktop::ReadCurrentDesktopIdFromKey(m_key.get(), &status);
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(status));
            Assert::IsTrue(actual.has_value());
            Assert::IsTrue(expected == actual.value());
        }

        TEST_METHOD (ReadCurrentDesktopIdFromKey_MissingValue)
        {
            LSTATUS status = ERROR_SUCCESS;
            const auto actual = VirtualDesktop::ReadCurrentDesktopIdFromKey(m_key.get(), &status);
            Assert::AreEqual(static_cast<LONG>(ERROR_FILE_NOT_FOUND), static_cast<LONG>(status));
            Assert::IsFalse(actual.has_value());
        }

        TEST_METHOD (ReadCurrentDesktopIdFromKey_WrongSize)
        {
            const BYTE shortData[8]{};
            SetBinaryValue(m_key.get(), L"CurrentVirtualDesktop", shortData, sizeof(shortData));
            Assert::IsFalse(VirtualDesktop::ReadCurrentDesktopIdFromKey(m_key.get()).has_value());

            const BYTE longData[32]{};
            SetBinaryValue(m_key.get(), L"CurrentVirtualDesktop", longData, sizeof(longData));
            LSTATUS status = ERROR_SUCCESS;
            Assert::IsFalse(VirtualDesktop::ReadCurrentDesktopIdFromKey(m_key.get(), &status).has_value());
            Assert::AreEqual(static_cast<LONG>(ERROR_MORE_DATA), static_cast<LONG>(status));
        }

        TEST_METHOD (ReadCurrentDesktopIdFromKey_WrongType)
        {
            SetStringValue(m_key.get(), L"CurrentVirtualDesktop", L"{79758560-3D73-4A45-A29F-381F01C75A22}");

            LSTATUS status = ERROR_SUCCESS;
            const auto actual = VirtualDesktop::ReadCurrentDesktopIdFromKey(m_key.get(), &status);
            Assert::AreEqual(static_cast<LONG>(ERROR_UNSUPPORTED_TYPE), static_cast<LONG>(status));
            Assert::IsFalse(actual.has_value());
        }

        TEST_METHOD (ReadCurrentDesktopIdFromKey_NullKey)
        {
            LSTATUS status = ERROR_SUCCESS;
            const auto actual = VirtualDesktop::ReadCurrentDesktopIdFromKey(nullptr, &status);
            Assert::AreEqual(static_cast<LONG>(ERROR_INVALID_HANDLE), static_cast<LONG>(status));
            Assert::IsFalse(actual.has_value());
        }

        TEST_METHOD (GetVirtualDesktopIdsFromRegistry_MultipleGuidsAndTrailingBytes)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            const GUID guidB = FancyZonesUtils::GuidFromString(L"{2D50528B-63BC-4EA8-ACCC-A586475AFF4A}").value();

            std::vector<BYTE> raw(sizeof(GUID) * 2 + 5, 0xAB);
            std::memcpy(raw.data(), &guidA, sizeof(GUID));
            std::memcpy(raw.data() + sizeof(GUID), &guidB, sizeof(GUID));
            SetBinaryValue(m_key.get(), L"VirtualDesktopIDs", raw.data(), static_cast<DWORD>(raw.size()));

            const auto ids = VirtualDesktop::GetVirtualDesktopIdsFromRegistry(m_key.get());
            Assert::IsTrue(ids.has_value());
            Assert::AreEqual(static_cast<size_t>(2), ids->size());
            Assert::IsTrue(guidA == ids->at(0));
            Assert::IsTrue(guidB == ids->at(1));
        }

        TEST_METHOD (GetVirtualDesktopIdsFromRegistry_WrongTypeReturnsEmpty)
        {
            SetStringValue(m_key.get(), L"VirtualDesktopIDs", L"invalid");
            Assert::IsFalse(VirtualDesktop::GetVirtualDesktopIdsFromRegistry(m_key.get()).has_value());
        }
    };

    TEST_CLASS (VirtualDesktopWatcherUnitTests)
    {
        std::wstring m_rootPath;
        std::wstring m_parentPath;
        std::wstring m_vdPath;

        TEST_METHOD_INITIALIZE(Init)
        {
            m_rootPath = CreateUniqueTestRegistryRoot();
            m_parentPath = m_rootPath + L"\\Explorer";
            m_vdPath = m_parentPath + L"\\VirtualDesktops";
        }

        TEST_METHOD_CLEANUP(CleanUp)
        {
            if (!m_rootPath.empty())
            {
                RegDeleteTreeW(HKEY_CURRENT_USER, m_rootPath.c_str());
            }
        }

        TEST_METHOD (Watcher_NotifiesOnlyWhenDesktopGuidChanges)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            const GUID guidB = FancyZonesUtils::GuidFromString(L"{2D50528B-63BC-4EA8-ACCC-A586475AFF4A}").value();
            const GUID guidC = FancyZonesUtils::GuidFromString(L"{729E20EC-0280-4716-92BD-AA609C7562FF}").value();

            auto vdKey = CreateKey(m_vdPath);
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);

            wil::unique_event notified(CreateEventW(nullptr, FALSE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(notified));
            std::atomic<int> callCount{ 0 };

            VirtualDesktopWatcher watcher;
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", [&]() {
                ++callCount;
                notified.SetEvent();
            });

            // Rewriting the same GUID, unrelated values, or malformed data must not fire.
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);
            SetStringValue(vdKey.get(), L"UnrelatedValue", L"ignored");
            const BYTE malformed[4]{ 1, 2, 3, 4 };
            SetBinaryValue(vdKey.get(), L"CurrentVirtualDesktop", malformed, sizeof(malformed));
            Assert::AreEqual(static_cast<DWORD>(WAIT_TIMEOUT), WaitForSingleObject(notified.get(), 150));
            Assert::AreEqual(0, callCount.load());

            // Switching to guidB fires once.
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidB);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(1, callCount.load());

            // Rewriting guidB does not fire again.
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidB);
            Assert::AreEqual(static_cast<DWORD>(WAIT_TIMEOUT), WaitForSingleObject(notified.get(), 150));
            Assert::AreEqual(1, callCount.load());

            // Switching to guidC fires a second time.
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidC);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(2, callCount.load());

            watcher.Stop();
        }

        TEST_METHOD (Watcher_NotifiesWhenInitialValueAbsent)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            auto vdKey = CreateKey(m_vdPath);

            wil::unique_event notified(CreateEventW(nullptr, FALSE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(notified));
            std::atomic<int> callCount{ 0 };

            VirtualDesktopWatcher watcher;
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", [&]() {
                ++callCount;
                notified.SetEvent();
            });

            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(1, callCount.load());

            watcher.Stop();
        }

        TEST_METHOD (Watcher_NotifiesWhenCurrentValueDeleted)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            auto vdKey = CreateKey(m_vdPath);
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);

            wil::unique_event notified(CreateEventW(nullptr, FALSE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(notified));
            std::atomic<int> callCount{ 0 };

            VirtualDesktopWatcher watcher;
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", [&]() {
                ++callCount;
                notified.SetEvent();
            });

            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(RegDeleteValueW(vdKey.get(), L"CurrentVirtualDesktop")));
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(1, callCount.load());

            // Writing guidA again after deletion must notify again.
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(2, callCount.load());

            watcher.Stop();
        }

        TEST_METHOD (Watcher_StartsBeforeVirtualDesktopsKeyExists)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            const GUID guidB = FancyZonesUtils::GuidFromString(L"{2D50528B-63BC-4EA8-ACCC-A586475AFF4A}").value();

            // Create only the parent Explorer key so VirtualDesktops does not exist at Start().
            auto parentKey = CreateKey(m_parentPath);

            wil::unique_event notified(CreateEventW(nullptr, FALSE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(notified));
            std::atomic<int> callCount{ 0 };

            VirtualDesktopWatcher watcher;
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", [&]() {
                ++callCount;
                notified.SetEvent();
            });

            auto vdKey = CreateKey(m_vdPath);
            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(1, callCount.load());

            SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidB);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(notified.get(), 2000));
            Assert::AreEqual(2, callCount.load());

            watcher.Stop();
        }

        TEST_METHOD (Watcher_RecoversAfterKeyDeletedAndRecreated)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            const GUID guidB = FancyZonesUtils::GuidFromString(L"{2D50528B-63BC-4EA8-ACCC-A586475AFF4A}").value();

            {
                auto vdKey = CreateKey(m_vdPath);
                SetGuidValue(vdKey.get(), L"CurrentVirtualDesktop", guidA);
            }

            wil::unique_event sawGuidB(CreateEventW(nullptr, TRUE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(sawGuidB));

            VirtualDesktopWatcher watcher;
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", [&]() {
                wil::unique_hkey checkKey;
                if (RegOpenKeyExW(HKEY_CURRENT_USER, m_vdPath.c_str(), 0, KEY_QUERY_VALUE, &checkKey) == ERROR_SUCCESS)
                {
                    const auto current = VirtualDesktop::ReadCurrentDesktopIdFromKey(checkKey.get());
                    if (current.has_value() && current.value() == guidB)
                    {
                        sawGuidB.SetEvent();
                    }
                }
            });

            // Delete the watched key; wait for the watcher to close its handle so the key can be recreated.
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(RegDeleteKeyW(HKEY_CURRENT_USER, m_vdPath.c_str())));

            wil::unique_hkey recreatedKey;
            LSTATUS createResult = ERROR_KEY_DELETED;
            const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(2);
            while (createResult == ERROR_KEY_DELETED && std::chrono::steady_clock::now() < deadline)
            {
                createResult = RegCreateKeyExW(HKEY_CURRENT_USER, m_vdPath.c_str(), 0, nullptr, 0, KEY_ALL_ACCESS, nullptr, &recreatedKey, nullptr);
                if (createResult == ERROR_KEY_DELETED)
                {
                    std::this_thread::sleep_for(std::chrono::milliseconds(10));
                }
            }
            Assert::AreEqual(static_cast<LONG>(ERROR_SUCCESS), static_cast<LONG>(createResult));

            SetGuidValue(recreatedKey.get(), L"CurrentVirtualDesktop", guidB);
            Assert::AreEqual(static_cast<DWORD>(WAIT_OBJECT_0), WaitForSingleObject(sawGuidB.get(), 2000));

            watcher.Stop();
        }

        TEST_METHOD (Watcher_StopIsIdempotentAndSafeWhenNotStarted)
        {
            VirtualDesktopWatcher watcher;
            watcher.Stop();

            auto parentKey = CreateKey(m_parentPath);
            watcher.Start(HKEY_CURRENT_USER, m_parentPath, L"VirtualDesktops", []() {});
            watcher.Stop();
            watcher.Stop();
        }
    };

    TEST_CLASS (WorkAreaConfigurationVirtualDesktopUnitTests)
    {
        TEST_METHOD_INITIALIZE(Init) noexcept
        {
            AppZoneHistory::instance().LoadData();
            AppliedLayouts::instance().LoadData();
            CustomLayouts::instance().LoadData();
            DefaultLayouts::instance().LoadData();
        }

        TEST_METHOD_CLEANUP(CleanUp) noexcept
        {
            std::filesystem::remove(AppliedLayouts::AppliedLayoutsFileName());
            std::filesystem::remove(AppZoneHistory::AppZoneHistoryFileName());
            std::filesystem::remove(CustomLayouts::CustomLayoutsFileName());
            std::filesystem::remove(DefaultLayouts::DefaultLayoutsFileName());
        }

        TEST_METHOD (IsOnVirtualDesktop_EmptyReturnsFalse)
        {
            WorkAreaConfiguration config;
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            Assert::IsFalse(config.IsOnVirtualDesktop(guidA));
            Assert::IsFalse(config.IsOnVirtualDesktop(GUID_NULL));
        }

        TEST_METHOD (IsOnVirtualDesktop_MatchesOnlyWhenAllWorkAreasMatch)
        {
            const GUID guidA = FancyZonesUtils::GuidFromString(L"{79758560-3D73-4A45-A29F-381F01C75A22}").value();
            const GUID guidB = FancyZonesUtils::GuidFromString(L"{2D50528B-63BC-4EA8-ACCC-A586475AFF4A}").value();

            FancyZonesDataTypes::WorkAreaId id1{};
            id1.monitorId.deviceId = { .id = L"MON1", .instanceId = L"INST1", .number = 1 };
            id1.virtualDesktopId = guidA;

            FancyZonesDataTypes::WorkAreaId id2{};
            id2.monitorId.deviceId = { .id = L"MON2", .instanceId = L"INST2", .number = 2 };
            id2.virtualDesktopId = guidA;

            FancyZonesDataTypes::WorkAreaId emptyParent{};
            FancyZonesUtils::Rect rect{ RECT{ 0, 0, 1920, 1080 } };

            WorkAreaConfiguration config;
            auto wa1 = WorkArea::Create({}, id1, emptyParent, rect);
            auto wa2 = WorkArea::Create({}, id2, emptyParent, rect);
            Assert::IsNotNull(wa1.get());
            Assert::IsNotNull(wa2.get());

            const auto monitor1 = reinterpret_cast<HMONITOR>(static_cast<uintptr_t>(1));
            const auto monitor2 = reinterpret_cast<HMONITOR>(static_cast<uintptr_t>(2));
            config.AddWorkArea(monitor1, std::move(wa1));
            config.AddWorkArea(monitor2, std::move(wa2));

            Assert::IsTrue(config.IsOnVirtualDesktop(guidA));
            Assert::IsFalse(config.IsOnVirtualDesktop(guidB));

            // Add a work area on a different virtual desktop -> must return false for both.
            FancyZonesDataTypes::WorkAreaId id3{};
            id3.monitorId.deviceId = { .id = L"MON3", .instanceId = L"INST3", .number = 3 };
            id3.virtualDesktopId = guidB;
            auto wa3 = WorkArea::Create({}, id3, emptyParent, rect);
            Assert::IsNotNull(wa3.get());

            const auto monitor3 = reinterpret_cast<HMONITOR>(static_cast<uintptr_t>(3));
            config.AddWorkArea(monitor3, std::move(wa3));

            Assert::IsFalse(config.IsOnVirtualDesktop(guidA));
            Assert::IsFalse(config.IsOnVirtualDesktop(guidB));
        }
    };
}
