// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
#pragma once

#include <Windows.h>
#include <common/utils/elevation.h>
#include <string>
#include <vector>
#include <wil/resource.h>
#include <winrt/base.h>

namespace process_security
{
    struct ProcessContext
    {
        std::vector<BYTE> sid;
        DWORD session = 0;
        DWORD integrity = 0;
        bool elevated = false;
    };

    namespace details
    {
        inline std::vector<BYTE> TokenData(HANDLE token, TOKEN_INFORMATION_CLASS information)
        {
            DWORD required = 0;
            GetTokenInformation(token, information, nullptr, 0, &required);
            winrt::check_bool(required != 0);
            std::vector<BYTE> buffer(required);
            winrt::check_bool(GetTokenInformation(token, information, buffer.data(), required, &required));
            return buffer;
        }
    }

    inline ProcessContext GetProcessSecurityContext(HANDLE process)
    {
        wil::unique_handle token;
        winrt::check_bool(OpenProcessToken(process, TOKEN_QUERY, token.put()));
        const auto user = details::TokenData(token.get(), TokenUser);
        const auto sid = reinterpret_cast<const TOKEN_USER*>(user.data())->User.Sid;
        if (!IsValidSid(sid))
            throw winrt::hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_SID));
        ProcessContext context;
        context.sid.resize(GetLengthSid(sid));
        winrt::check_bool(CopySid(static_cast<DWORD>(context.sid.size()), context.sid.data(), sid));
        const auto session = details::TokenData(token.get(), TokenSessionId);
        context.session = *reinterpret_cast<const DWORD*>(session.data());
        const auto elevation = details::TokenData(token.get(), TokenElevation);
        context.elevated = reinterpret_cast<const TOKEN_ELEVATION*>(elevation.data())->TokenIsElevated != 0;
        const auto integrity = details::TokenData(token.get(), TokenIntegrityLevel);
        const auto label = reinterpret_cast<const TOKEN_MANDATORY_LABEL*>(integrity.data())->Label.Sid;
        if (!IsValidSid(label) || !*GetSidSubAuthorityCount(label))
            throw winrt::hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_SID));
        context.integrity = *GetSidSubAuthority(label, *GetSidSubAuthorityCount(label) - 1);
        return context;
    }

    inline bool SameUserSession(const ProcessContext& first, const ProcessContext& second)
    {
        return first.session != 0 && first.session == second.session && first.sid == second.sid;
    }

    inline bool IsMediumProcess(const ProcessContext& context)
    {
        return context.session != 0 && !context.elevated && context.integrity == SECURITY_MANDATORY_MEDIUM_RID;
    }

    // Validate Explorer and the actual suspended child before allowing any child code to run.
    inline wil::unique_process_information StartNonElevated(
        const ProcessContext& caller,
        const std::wstring& executable,
        const std::wstring& arguments,
        const wchar_t* directory = nullptr,
        bool requireMedium = false,
        DWORD cleanupExitCode = ERROR_ACCESS_DENIED)
    {
        const auto accepted = [&](HANDLE process) {
            const auto context = GetProcessSecurityContext(process);
            return SameUserSession(caller, context) && !context.elevated &&
                   (!requireMedium || IsMediumProcess(context));
        };
        wil::unique_process_information process;
        SetLastError(ERROR_SUCCESS);
        if (!run_non_elevated(executable, arguments, process, directory, false, true, accepted))
        {
            const auto error = GetLastError();
            throw winrt::hresult_error(HRESULT_FROM_WIN32(error ? error : ERROR_PROCESS_ABORTED),
                                       L"Cannot create a non-elevated process.");
        }
        auto stopOnFailure = wil::scope_exit([&] {
            TerminateProcess(process.hProcess, cleanupExitCode);
            WaitForSingleObject(process.hProcess, 2000);
        });
        if (!accepted(process.hProcess))
            throw winrt::hresult_error(E_ACCESSDENIED, L"Non-elevated child identity was rejected.");
        if (ResumeThread(process.hThread) == static_cast<DWORD>(-1))
            throw winrt::hresult_error(HRESULT_FROM_WIN32(GetLastError()), L"Cannot resume the non-elevated child.");
        stopOnFailure.release();
        return process;
    }

    inline DWORD RunNonElevatedAndWait(const std::wstring& executable, const std::wstring& arguments)
    {
        auto process = StartNonElevated(GetProcessSecurityContext(GetCurrentProcess()), executable, arguments);
        auto stopOnFailure = wil::scope_exit([&] { TerminateProcess(process.hProcess, ERROR_ACCESS_DENIED); });
        const auto wait = WaitForSingleObject(process.hProcess, INFINITE);
        if (wait != WAIT_OBJECT_0)
        {
            const auto error = wait == WAIT_FAILED ? GetLastError() : ERROR_GEN_FAILURE;
            throw winrt::hresult_error(HRESULT_FROM_WIN32(error), L"Waiting for the non-elevated child failed.");
        }
        stopOnFailure.release();
        DWORD exitCode = 0;
        if (!GetExitCodeProcess(process.hProcess, &exitCode))
            throw winrt::hresult_error(HRESULT_FROM_WIN32(GetLastError()), L"Cannot query the non-elevated child exit code.");
        return exitCode;
    }
}
