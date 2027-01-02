#include "pch.h"
#include "ElevatedShortcutLaunch.h"

#include <common/utils/elevation.h>
#include <common/utils/SignatureVerification.h>
#include <keyboardmanager/KeyboardManagerEngine/resource.h>
#include <format>
#include <sddl.h>

namespace
{
    constexpr std::wstring_view requestPrefix = L"--request-shortcut-elevation ";
    constexpr std::wstring_view receiptPrefix = L"--complete-shortcut-elevation ";
    constexpr std::wstring_view eventPrefix = L"Local\\PowerToys.KeyboardManager.Elevation.";
    constexpr DWORD elevationRequestTimeoutMs = 120000;

    struct LaunchIdentity
    {
        std::wstring userSid;
        DWORD session;
        DWORD integrity;
        bool elevated;
    };

    std::optional<LaunchIdentity> GetLaunchIdentity(HANDLE process)
    {
        wil::unique_handle token;
        alignas(TOKEN_USER) BYTE userData[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE];
        alignas(TOKEN_MANDATORY_LABEL) BYTE integrityData[sizeof(TOKEN_MANDATORY_LABEL) + SECURITY_MAX_SID_SIZE];
        TOKEN_ELEVATION elevation{};
        DWORD session{};
        DWORD bytes{};
        if (!OpenProcessToken(process, TOKEN_QUERY, token.put()) ||
            !GetTokenInformation(token.get(), TokenUser, userData, sizeof(userData), &bytes) ||
            !GetTokenInformation(token.get(), TokenIntegrityLevel, integrityData, sizeof(integrityData), &bytes) ||
            !GetTokenInformation(token.get(), TokenSessionId, &session, sizeof(session), &bytes) ||
            !GetTokenInformation(token.get(), TokenElevation, &elevation, sizeof(elevation), &bytes))
        {
            return std::nullopt;
        }
        const auto user = reinterpret_cast<const TOKEN_USER*>(userData)->User.Sid;
        const auto label = reinterpret_cast<const TOKEN_MANDATORY_LABEL*>(integrityData)->Label.Sid;
        wil::unique_hlocal_string userSid;
        if (!IsValidSid(label) || !*GetSidSubAuthorityCount(label) || !ConvertSidToStringSidW(user, userSid.put()))
        {
            return std::nullopt;
        }
        return LaunchIdentity{ userSid.get(), session, *GetSidSubAuthority(label, *GetSidSubAuthorityCount(label) - 1), elevation.TokenIsElevated != 0 };
    }

    std::wstring LoadText(UINT id)
    {
        PWSTR text = nullptr;
        const auto length = LoadStringW(GetModuleHandleW(nullptr), id, reinterpret_cast<PWSTR>(&text), 0);
        return length > 0 ? std::wstring(text, length) : std::wstring{};
    }

    std::wstring ShowLiterally(std::wstring_view value)
    {
        std::wstring display;
        for (const auto ch : value)
        {
            if (ch < L' ' || (ch >= 0x2028 && ch <= 0x202E) || (ch >= 0x2066 && ch <= 0x2069))
            {
                display += std::format(L"\\u{:04X}", static_cast<unsigned>(ch));
            }
            else
            {
                display += ch;
            }
        }
        return display;
    }
}

namespace ElevatedShortcutLaunch
{
    bool Confirm(const std::wstring& path, const std::wstring& arguments, const std::wstring& directory)
    {
        const auto title = LoadText(IDS_KBM_ELEVATED_CONFIRM_TITLE);
        const auto description = LoadText(IDS_KBM_ELEVATED_CONFIRM_TEXT);
        const auto unverified = LoadText(IDS_KBM_ELEVATED_UNVERIFIED);
        if (title.empty() || description.empty() || unverified.empty())
        {
            Logger::error(L"Keyboard Manager could not load the program launch confirmation.");
            return false;
        }

        // A verified executable's signature does not establish the trust of files passed as arguments.
        const bool verified = arguments.empty() && SignatureVerification::Verify(path).result.IsVerified();
        const auto programText = ShowLiterally(path);
        const auto argumentsText = ShowLiterally(arguments);
        const auto directoryText = ShowLiterally(directory);
        try
        {
            const auto details = std::vformat(description, std::make_wformat_args(programText, argumentsText, directoryText));
            const auto message = verified ? details : unverified + L"\n\n" + details;
            const UINT icon = verified ? MB_ICONINFORMATION : MB_ICONWARNING;
            return MessageBoxW(nullptr, message.c_str(), title.c_str(), MB_YESNO | icon | MB_DEFBUTTON2 | MB_SETFOREGROUND) == IDYES;
        }
        catch (const std::format_error&)
        {
            Logger::error(L"Keyboard Manager could not format the program launch confirmation.");
            return false;
        }
    }

    bool RequestWindowsElevationIfAlreadyElevated()
    {
        const auto requester = GetLaunchIdentity(GetCurrentProcess());
        if (!requester)
        {
            Logger::error(L"Keyboard Manager could not check its current elevation.");
            return false;
        }
        if (!requester->elevated)
        {
            // The engine's own runas request will ask Windows for elevation.
            return true;
        }

        GUID request{};
        wchar_t id[39]{};
        wil::unique_hlocal_security_descriptor security;
        // The unelevated worker cannot acknowledge the request, even though it shares the caller's SID.
        const auto policy = L"D:P(A;;GA;;;" + requester->userSid + L")(A;;RC;;;OW)S:(ML;;NW;;;HI)";
        if (requester->integrity != SECURITY_MANDATORY_HIGH_RID || !requester->session ||
            FAILED(CoCreateGuid(&request)) || !StringFromGUID2(request, id, ARRAYSIZE(id)) ||
            !ConvertStringSecurityDescriptorToSecurityDescriptorW(policy.c_str(), SDDL_REVISION_1, security.put(), nullptr))
        {
            Logger::error(L"Keyboard Manager could not prepare the Windows elevation request.");
            return false;
        }

        const auto name = std::wstring(eventPrefix) + id;
        SECURITY_ATTRIBUTES attributes{ sizeof(attributes), security.get(), FALSE };
        SetLastError(ERROR_SUCCESS);
        wil::unique_handle completed(CreateEventW(&attributes, FALSE, FALSE, name.c_str()));
        if (!completed || GetLastError() == ERROR_ALREADY_EXISTS)
        {
            Logger::error(L"Keyboard Manager could not create the Windows elevation completion event.");
            return false;
        }

        const auto enginePath = get_module_filename();
        const auto directory = std::filesystem::path(enginePath).parent_path();
        wil::unique_process_information worker;
        if (enginePath.empty() || !run_non_elevated(enginePath, std::wstring(requestPrefix) + id, worker, directory.c_str(), false, true))
        {
            Logger::error(L"Keyboard Manager could not start the Windows elevation request.");
            return false;
        }
        const auto workerIdentity = GetLaunchIdentity(worker.hProcess);
        if (!workerIdentity || workerIdentity->elevated || workerIdentity->integrity != SECURITY_MANDATORY_MEDIUM_RID ||
            workerIdentity->session != requester->session || workerIdentity->userSid != requester->userSid ||
            ResumeThread(worker.hThread) == static_cast<DWORD>(-1))
        {
            TerminateProcess(worker.hProcess, ERROR_ACCESS_DENIED);
            Logger::error(L"Keyboard Manager could not start a non-elevated request process.");
            return false;
        }

        const HANDLE handles[]{ completed.get(), worker.hProcess };
        const auto result = WaitForMultipleObjects(ARRAYSIZE(handles), handles, FALSE, elevationRequestTimeoutMs);
        if (result == WAIT_FAILED || result == WAIT_TIMEOUT)
        {
            Logger::error(L"Keyboard Manager did not receive completion of the Windows elevation request.");
        }
        return result == WAIT_OBJECT_0;
    }

    std::optional<int> RunElevationHelper(std::wstring_view commandLine)
    {
        constexpr std::wstring_view whitespace = L" \t\r\n";
        const auto start = commandLine.find_first_not_of(whitespace);
        if (start == std::wstring_view::npos)
        {
            return std::nullopt;
        }
        commandLine = commandLine.substr(start, commandLine.find_last_not_of(whitespace) - start + 1);
        const bool requesting = commandLine.starts_with(requestPrefix);
        if (!requesting && !commandLine.starts_with(receiptPrefix))
        {
            return std::nullopt;
        }

        const std::wstring id(commandLine.substr(requesting ? requestPrefix.size() : receiptPrefix.size()));
        GUID request{};
        if (id.size() != 38 || FAILED(CLSIDFromString(id.c_str(), &request)))
        {
            return ERROR_ACCESS_DENIED;
        }
        const auto identity = GetLaunchIdentity(GetCurrentProcess());
        if (!identity || identity->elevated == requesting ||
            identity->integrity != (requesting ? SECURITY_MANDATORY_MEDIUM_RID : SECURITY_MANDATORY_HIGH_RID))
        {
            return ERROR_ACCESS_DENIED;
        }

        if (requesting)
        {
            const auto enginePath = get_module_filename();
            const auto directory = std::filesystem::path(enginePath).parent_path();
            wil::unique_handle child(enginePath.empty() ? nullptr :
                                                           run_elevated(enginePath, std::wstring(receiptPrefix) + id, directory.c_str(), false));
            if (!child)
            {
                return ERROR_CANCELLED;
            }
            return WaitForSingleObject(child.get(), INFINITE) == WAIT_OBJECT_0 ? ERROR_SUCCESS : ERROR_GEN_FAILURE;
        }

        const auto name = std::wstring(eventPrefix) + id;
        wil::unique_handle completed(OpenEventW(EVENT_MODIFY_STATE, FALSE, name.c_str()));
        return completed && SetEvent(completed.get()) ? ERROR_SUCCESS : ERROR_ACCESS_DENIED;
    }
}
