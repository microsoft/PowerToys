// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#include "pch.h"

#include <ShlObj.h>
#include <evntrace.h>
#include <algorithm>
#include <atomic>
#include <iomanip>
#include <sstream>
#include <strsafe.h>
#include <wil/stl.h>
#include <wil/win32_helpers.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    struct etw_test_state
    {
        std::atomic_uint32_t clsid_calls = 0;
        std::atomic_uint32_t known_folder_calls = 0;
        std::atomic_uint32_t start_trace_calls = 0;
        std::atomic_uint32_t enable_trace_calls = 0;
        std::atomic_uint32_t control_trace_calls = 0;
        std::atomic_bool diagnostics_enabled = false;
        std::atomic_bool view_diagnostics_enabled = false;
        std::filesystem::path fake_local_app_data;
        GUID last_enabled_guid{};
    };

    etw_test_state* g_etw_state = nullptr;

    HRESULT WINAPI test_clsid_from_string(_In_ LPCOLESTR lpsz, _Out_ LPCLSID pclsid)
    {
        if (g_etw_state)
        {
            g_etw_state->clsid_calls.fetch_add(1);
        }
        return ::CLSIDFromString(lpsz, pclsid);
    }

    HRESULT WINAPI test_sh_get_known_folder_path(
        _In_ REFKNOWNFOLDERID rfid,
        _In_ DWORD dwFlags,
        _In_opt_ HANDLE hToken,
        _Outptr_ PWSTR* ppszPath)
    {
        if (g_etw_state)
        {
            g_etw_state->known_folder_calls.fetch_add(1);
            if (!g_etw_state->fake_local_app_data.empty())
            {
                const auto& path_str = g_etw_state->fake_local_app_data.native();
                const size_t bytes = (path_str.size() + 1) * sizeof(wchar_t);
                auto* buf = static_cast<PWSTR>(CoTaskMemAlloc(bytes));
                if (!buf)
                {
                    return E_OUTOFMEMORY;
                }
                memcpy(buf, path_str.c_str(), bytes);
                *ppszPath = buf;
                return S_OK;
            }
        }
        return ::SHGetKnownFolderPath(rfid, dwFlags, hToken, ppszPath);
    }

    LSTATUS APIENTRY test_reg_open_key_ex_w(
        _In_ HKEY hKey,
        _In_opt_ LPCWSTR lpSubKey,
        _In_opt_ DWORD ulOptions,
        _In_ REGSAM samDesired,
        _Out_ PHKEY phkResult)
    {
        if (g_etw_state && lpSubKey && wcscmp(lpSubKey, L"Software\\Classes\\PowerToys") == 0)
        {
            *phkResult = reinterpret_cast<HKEY>(static_cast<ULONG_PTR>(0x1234));
            return ERROR_SUCCESS;
        }
        return ::RegOpenKeyExW(hKey, lpSubKey, ulOptions, samDesired, phkResult);
    }

    LSTATUS APIENTRY test_reg_close_key(_In_ HKEY hKey)
    {
        if (hKey == reinterpret_cast<HKEY>(static_cast<ULONG_PTR>(0x1234)))
        {
            return ERROR_SUCCESS;
        }
        return ::RegCloseKey(hKey);
    }

    LSTATUS APIENTRY test_reg_get_value_w(
        _In_ HKEY hkey,
        _In_opt_ LPCWSTR lpSubKey,
        _In_opt_ LPCWSTR lpValue,
        _In_ DWORD dwFlags,
        _Out_opt_ LPDWORD pdwType,
        _Out_writes_bytes_to_opt_(*pcbData, *pcbData) PVOID pvData,
        _Inout_opt_ LPDWORD pcbData)
    {
        if (g_etw_state && lpSubKey && wcscmp(lpSubKey, L"Software\\Classes\\PowerToys") == 0 && lpValue && pvData && pcbData && *pcbData >= sizeof(DWORD))
        {
            DWORD val = 0;
            if (wcscmp(lpValue, L"AllowDataDiagnostics") == 0)
            {
                val = g_etw_state->diagnostics_enabled.load() ? 1 : 0;
            }
            else if (wcscmp(lpValue, L"DataDiagnosticsViewEnabled") == 0)
            {
                val = g_etw_state->view_diagnostics_enabled.load() ? 1 : 0;
            }
            *static_cast<DWORD*>(pvData) = val;
            *pcbData = sizeof(DWORD);
            if (pdwType)
            {
                *pdwType = REG_DWORD;
            }
            return ERROR_SUCCESS;
        }
        return ::RegGetValueW(hkey, lpSubKey, lpValue, dwFlags, pdwType, pvData, pcbData);
    }

    ULONG WINAPI test_start_trace_w(
        _Out_ PTRACEHANDLE TraceHandle,
        _In_ LPCWSTR,
        _Inout_ PEVENT_TRACE_PROPERTIES)
    {
        if (g_etw_state)
        {
            g_etw_state->start_trace_calls.fetch_add(1);
        }
        *TraceHandle = static_cast<TRACEHANDLE>(0x5678);
        return ERROR_SUCCESS;
    }

    ULONG WINAPI test_enable_trace_ex2(
        _In_ TRACEHANDLE,
        _In_ LPCGUID ProviderId,
        _In_ ULONG,
        _In_ UCHAR,
        _In_ ULONGLONG,
        _In_ ULONGLONG,
        _In_ ULONG,
        _In_opt_ PENABLE_TRACE_PARAMETERS)
    {
        if (g_etw_state)
        {
            g_etw_state->enable_trace_calls.fetch_add(1);
            if (ProviderId)
            {
                g_etw_state->last_enabled_guid = *ProviderId;
            }
        }
        return ERROR_SUCCESS;
    }

    ULONG WINAPI test_control_trace_w(
        _In_ TRACEHANDLE,
        _In_opt_ LPCWSTR,
        _Inout_ PEVENT_TRACE_PROPERTIES,
        _In_ ULONG)
    {
        if (g_etw_state)
        {
            g_etw_state->control_trace_calls.fetch_add(1);
        }
        return ERROR_SUCCESS;
    }
}

#define CLSIDFromString test_clsid_from_string
#define SHGetKnownFolderPath test_sh_get_known_folder_path
#define RegOpenKeyExW test_reg_open_key_ex_w
#define RegCloseKey test_reg_close_key
#define RegGetValueW test_reg_get_value_w
#ifdef StartTrace
#undef StartTrace
#endif
#ifdef ControlTrace
#undef ControlTrace
#endif
#define StartTrace test_start_trace_w
#define EnableTraceEx2 test_enable_trace_ex2
#define ControlTrace test_control_trace_w
#include <EtwTrace/EtwTrace.cpp>
#undef ControlTrace
#undef EnableTraceEx2
#undef StartTrace
#define StartTrace StartTraceW
#define ControlTrace ControlTraceW
#undef RegGetValueW
#undef RegCloseKey
#undef RegOpenKeyExW
#undef SHGetKnownFolderPath
#undef CLSIDFromString

namespace UnitTestsCommonUtils
{
    TEST_CLASS(EtwTraceTests)
    {
    public:
        TEST_METHOD(ConstructorsAndDestructorDoNotTouchComOrShell)
        {
            etw_test_state state;
            g_etw_state = &state;

            {
                Shared::Trace::ETWTrace default_trace;
                Shared::Trace::ETWTrace named_trace(L"ContextMenuUnitTest");
                default_trace.Flush();
                named_trace.UpdateState(false);
            }

            g_etw_state = nullptr;

            Assert::AreEqual(0u, state.clsid_calls.load(), L"ETWTrace constructor/destructor must not call CLSIDFromString.");
            Assert::AreEqual(0u, state.known_folder_calls.load(), L"ETWTrace constructor/destructor must not call SHGetKnownFolderPath.");
            Assert::AreEqual(0u, state.start_trace_calls.load());
        }

        TEST_METHOD(UpdateStateTrueWhenDiagnosticsDisabledSkipsInitialization)
        {
            etw_test_state state;
            state.diagnostics_enabled = false;
            state.view_diagnostics_enabled = false;
            g_etw_state = &state;

            {
                Shared::Trace::ETWTrace trace(L"ContextMenuUnitTest");
                trace.UpdateState(true);
                trace.Flush();
                trace.UpdateState(false);
            }

            g_etw_state = nullptr;

            Assert::AreEqual(0u, state.clsid_calls.load());
            Assert::AreEqual(0u, state.known_folder_calls.load());
            Assert::AreEqual(0u, state.start_trace_calls.load());
        }

        TEST_METHOD(UpdateStateTrueWhenDiagnosticsEnabledInitializesLazilyOnce)
        {
            const auto temp_root = std::filesystem::temp_directory_path() /
                                   (L"PowerToys_EtwTraceTest_" + std::to_wstring(GetCurrentProcessId()));
            std::error_code ec;
            std::filesystem::remove_all(temp_root, ec);

            etw_test_state state;
            state.diagnostics_enabled = true;
            state.view_diagnostics_enabled = true;
            state.fake_local_app_data = temp_root;
            g_etw_state = &state;

            {
                Shared::Trace::ETWTrace trace(L"ContextMenuUnitTest");
                Assert::AreEqual(0u, state.clsid_calls.load());
                Assert::AreEqual(0u, state.known_folder_calls.load());

                trace.UpdateState(true);
                Assert::AreEqual(1u, state.clsid_calls.load());
                Assert::AreEqual(1u, state.known_folder_calls.load());
                Assert::AreEqual(1u, state.start_trace_calls.load());
                Assert::IsTrue(std::filesystem::is_directory(temp_root / L"Microsoft" / L"PowerToys" / L"etw"));

                GUID expected_guid{};
                Assert::IsTrue(SUCCEEDED(::CLSIDFromString(Shared::Trace::ETWTrace::PowerToysProviderGUID, &expected_guid)));
                Assert::IsTrue(IsEqualGUID(expected_guid, state.last_enabled_guid) != FALSE);

                trace.UpdateState(false);
                // Re-starting should reuse cached GUID and ETW folder path.
                trace.UpdateState(true);
                Assert::AreEqual(1u, state.clsid_calls.load());
                Assert::AreEqual(1u, state.known_folder_calls.load());
                Assert::AreEqual(2u, state.start_trace_calls.load());
                trace.UpdateState(false);
            }

            g_etw_state = nullptr;
            std::filesystem::remove_all(temp_root, ec);
        }
    };
}
