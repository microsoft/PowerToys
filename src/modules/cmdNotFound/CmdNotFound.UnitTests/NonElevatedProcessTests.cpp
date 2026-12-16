// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <common/utils/elevation.h>
#include <CppUnitTest.h>

using Microsoft::VisualStudio::CppUnitTestFramework::Assert;

std::shared_ptr<spdlog::logger> Logger::logger = spdlog::default_logger();

namespace
{
    struct Context
    {
        bool differentUser = false;
        bool elevated = false;
        bool unknown = false;
        DWORD session = 1;
        DWORD integrity = SECURITY_MANDATORY_MEDIUM_RID;
    };

    struct LaunchState
    {
        Context caller, parent, child;
        const Context* inspectingContext = nullptr;
        bool shellAvailable = true;
        bool resumeSucceeds = true;
        bool exitQuerySucceeds = true;
        bool resumed = false;
        bool waited = false;
        bool terminated = false;
        bool cleanupWaited = false;
        int launches = 0;
        DWORD terminatedExitCode = 0;
        DWORD launchError = ERROR_SUCCESS;
        DWORD waitResult = WAIT_OBJECT_0;
        DWORD exitCode = 37;
        HANDLE childProcess = nullptr;
        HANDLE childThread = nullptr;
        BYTE sameSid[SECURITY_MAX_SID_SIZE]{};
        BYTE otherSid[SECURITY_MAX_SID_SIZE]{};
        BYTE integritySid[SECURITY_MAX_SID_SIZE]{};
        std::wstring executable = L"C:\\Custom PowerShell\\pwsh.exe";
        std::wstring launchedExecutable, arguments, workingDirectory;
    } state;

    BOOL WINAPI OpenToken(HANDLE process, DWORD, PHANDLE token)
    {
        *token = CreateEventW(nullptr, TRUE, TRUE, nullptr);
        state.inspectingContext = process == GetCurrentProcess() ? &state.caller :
                                  process == state.childProcess  ? &state.child :
                                                                   &state.parent;
        return *token != nullptr;
    }

    BOOL WINAPI TokenInformation(HANDLE, TOKEN_INFORMATION_CLASS information, LPVOID value, DWORD, PDWORD required)
    {
        const auto& context = *state.inspectingContext;
        if (context.unknown)
        {
            SetLastError(ERROR_INVALID_HANDLE);
            return FALSE;
        }
        *required = static_cast<DWORD>(information == TokenUser           ? sizeof(TOKEN_USER) :
                                       information == TokenIntegrityLevel ? sizeof(TOKEN_MANDATORY_LABEL) :
                                                                            sizeof(DWORD));
        if (!value)
        {
            SetLastError(ERROR_INSUFFICIENT_BUFFER);
            return FALSE;
        }
        switch (information)
        {
        case TokenElevation:
            static_cast<TOKEN_ELEVATION*>(value)->TokenIsElevated = context.elevated;
            return TRUE;
        case TokenSessionId:
            *static_cast<DWORD*>(value) = context.session;
            return TRUE;
        case TokenUser:
            static_cast<TOKEN_USER*>(value)->User.Sid = context.differentUser ? state.otherSid : state.sameSid;
            return TRUE;
        case TokenIntegrityLevel:
            *GetSidSubAuthority(state.integritySid, 0) = context.integrity;
            static_cast<TOKEN_MANDATORY_LABEL*>(value)->Label.Sid = state.integritySid;
            return TRUE;
        default:
            Assert::Fail(L"Unexpected token query");
        }
    }

    bool Launch(const std::wstring& file, const std::wstring& arguments, wil::unique_process_information& process, const wchar_t* directory, bool showWindow, bool suspended, const std::function<bool(HANDLE)>& validateParent)
    {
        ++state.launches;
        state.childProcess = nullptr;
        state.childThread = nullptr;
        state.resumed = state.waited = state.terminated = state.cleanupWaited = false;
        state.terminatedExitCode = 0;
        Assert::IsFalse(showWindow);
        Assert::IsTrue(suspended);
        state.launchedExecutable = file;
        state.arguments = arguments;
        state.workingDirectory = directory ? directory : L"";
        if (!state.shellAvailable || state.launchError)
        {
            SetLastError(state.launchError);
            return false;
        }
        wil::unique_handle parent(CreateEventW(nullptr, TRUE, TRUE, nullptr));
        if (!validateParent(parent.get()))
        {
            SetLastError(ERROR_ACCESS_DENIED);
            return false;
        }
        process.hProcess = CreateEventW(nullptr, TRUE, TRUE, nullptr);
        process.hThread = CreateEventW(nullptr, TRUE, TRUE, nullptr);
        state.childProcess = process.hProcess;
        state.childThread = process.hThread;
        return true;
    }

    DWORD WINAPI Resume(HANDLE thread)
    {
        Assert::IsTrue(thread == state.childThread);
        if (!state.resumeSucceeds)
        {
            SetLastError(ERROR_INVALID_HANDLE);
            return static_cast<DWORD>(-1);
        }
        state.resumed = true;
        return 1;
    }

    BOOL WINAPI Terminate(HANDLE process, UINT exitCode)
    {
        Assert::IsTrue(process == state.childProcess);
        state.terminated = true;
        state.terminatedExitCode = exitCode;
        return TRUE;
    }

    DWORD WINAPI Wait(HANDLE process, DWORD timeout)
    {
        if (timeout == 2000)
        {
            Assert::IsTrue(process == state.childProcess && state.terminated);
            state.cleanupWaited = true;
            return WAIT_OBJECT_0;
        }

        Assert::IsTrue(process == state.childProcess && state.resumed);
        Assert::AreEqual<DWORD>(INFINITE, timeout);
        state.waited = true;
        SetLastError(ERROR_INVALID_HANDLE);
        return state.waitResult;
    }

    BOOL WINAPI ExitCode(HANDLE process, LPDWORD code)
    {
        Assert::IsTrue(process == state.childProcess && state.waited);
        *code = state.exitCode;
        SetLastError(ERROR_ACCESS_DENIED);
        return state.exitQuerySucceeds;
    }
}

#define OpenProcessToken OpenToken
#define GetTokenInformation TokenInformation
#define run_non_elevated Launch
#define ResumeThread Resume
#define TerminateProcess Terminate
#define GetExitCodeProcess ExitCode
#define WaitForSingleObject Wait
#include <common/utils/non_elevated_process.h>
#undef OpenProcessToken
#undef GetTokenInformation
#undef run_non_elevated
#undef ResumeThread
#undef TerminateProcess
#undef GetExitCodeProcess
#undef WaitForSingleObject

namespace
{
    DWORD Run(const std::wstring& arguments = L"")
    {
        try
        {
            return process_security::RunNonElevatedAndWait(state.executable, arguments);
        }
        catch (const winrt::hresult_error& error)
        {
            return HRESULT_CODE(error.code().value);
        }
    }
}

namespace CmdNotFoundUnitTests
{
    TEST_CLASS (NonElevatedProcessTests)
    {
    public:
        TEST_METHOD_INITIALIZE(Initialize)
            {
                state = {};
                DWORD size = SECURITY_MAX_SID_SIZE;
                Assert::IsTrue(CreateWellKnownSid(WinWorldSid, nullptr, state.sameSid, &size) != FALSE);
                size = SECURITY_MAX_SID_SIZE;
                Assert::IsTrue(CreateWellKnownSid(WinLocalSid, nullptr, state.otherSid, &size) != FALSE);
                size = SECURITY_MAX_SID_SIZE;
                Assert::IsTrue(CreateWellKnownSid(WinMediumLabelSid, nullptr, state.integritySid, &size) != FALSE);
            }

            TEST_METHOD (SharedHelperPreservesArgumentsAndExactScriptExit)
            {
                for (const bool elevated : { false, true })
                {
                    state.caller.elevated = elevated;
                    state.exitCode = elevated ? 123 : 0;
                    const std::wstring arguments = L"-NoProfile -File \"script with spaces.ps1\"";
                    Assert::AreEqual(state.exitCode, Run(arguments));
                    Assert::AreEqual(state.executable, state.launchedExecutable);
                    Assert::AreEqual(arguments, state.arguments);
                    Assert::IsTrue(state.workingDirectory.empty());
                    Assert::IsFalse(state.terminated);
                }
            }

            TEST_METHOD (RejectsDifferentUserElevatedAndDifferentSessionContexts)
            {
                const Context rejected[] = { { true }, { false, true }, { false, false, false, 2 }, { false, false, false, 0 } };
                for (const auto& context : rejected)
                {
                    state.parent = context;
                    Assert::AreEqual<DWORD>(ERROR_ACCESS_DENIED, Run());
                    Assert::IsFalse(state.resumed);
                    state.parent = {};
                    state.child = context;
                    Assert::AreEqual<DWORD>(ERROR_ACCESS_DENIED, Run());
                    Assert::IsTrue(state.terminated);
                    Assert::AreEqual<DWORD>(ERROR_ACCESS_DENIED, state.terminatedExitCode);
                    Assert::IsFalse(state.resumed);
                    state.child = {};
                    state.terminated = false;
                }
                state.caller.unknown = true;
                Assert::AreEqual<DWORD>(ERROR_INVALID_HANDLE, Run());
            }

            TEST_METHOD (MissingShellOrLaunchFailureDoesNotFallBack)
            {
                state.shellAvailable = false;
                Assert::AreEqual<DWORD>(ERROR_PROCESS_ABORTED, Run());
                Assert::AreEqual(1, state.launches);
                state.shellAvailable = true;
                state.launchError = ERROR_PRIVILEGE_NOT_HELD;
                Assert::AreEqual<DWORD>(ERROR_PRIVILEGE_NOT_HELD, Run());
                Assert::AreEqual(2, state.launches);
                Assert::IsFalse(state.resumed);
            }

            TEST_METHOD (UnknownParentAndChildTokensFailClosed)
            {
                state.parent.unknown = true;
                Assert::AreEqual<DWORD>(ERROR_INVALID_HANDLE, Run());
                Assert::IsFalse(state.resumed);
                state.parent = {};
                state.child.unknown = true;
                Assert::AreEqual<DWORD>(ERROR_INVALID_HANDLE, Run());
                Assert::IsTrue(state.terminated);
                Assert::IsFalse(state.resumed);
            }

            TEST_METHOD (ResumeWaitAndExitQueryErrorsAreNotScriptSuccess)
            {
                state.resumeSucceeds = false;
                Assert::AreEqual<DWORD>(ERROR_INVALID_HANDLE, Run());
                Assert::IsTrue(state.terminated);
                Assert::IsFalse(state.waited);
                state.resumeSucceeds = true;
                state.waitResult = WAIT_FAILED;
                Assert::AreEqual<DWORD>(ERROR_INVALID_HANDLE, Run());
                Assert::IsTrue(state.terminated);
                state.waitResult = WAIT_TIMEOUT;
                Assert::AreEqual<DWORD>(ERROR_GEN_FAILURE, Run());
                Assert::IsTrue(state.terminated);
                state.waitResult = WAIT_OBJECT_0;
                state.exitQuerySucceeds = false;
                Assert::AreEqual<DWORD>(ERROR_ACCESS_DENIED, Run());
                Assert::IsFalse(state.terminated);
            }

            TEST_METHOD (MediumWorkerRequiresMediumParentAndChild)
            {
                const auto caller = process_security::GetProcessSecurityContext(GetCurrentProcess());
                for (const DWORD integrity : { SECURITY_MANDATORY_LOW_RID, SECURITY_MANDATORY_HIGH_RID })
                {
                    state.parent.integrity = integrity;
                    Assert::ExpectException<winrt::hresult_error>([&] {
                        process_security::StartNonElevated(caller, state.executable, L"", nullptr, true);
                    });
                    Assert::IsFalse(state.resumed);
                    state.parent = {};
                    state.child.integrity = integrity;
                    Assert::ExpectException<winrt::hresult_error>([&] {
                        process_security::StartNonElevated(caller, state.executable, L"", nullptr, true);
                    });
                    Assert::IsTrue(state.terminated);
                    Assert::IsFalse(state.resumed);
                    state.parent.integrity = integrity;
                    Assert::AreEqual<DWORD>(37, Run());
                    state.parent = {};
                    state.child = {};
                }
                auto process = process_security::StartNonElevated(caller, state.executable, L"", nullptr, true);
                Assert::IsNotNull(process.hProcess);
                Assert::IsTrue(state.resumed);
                Assert::IsFalse(state.terminated);
            }

            TEST_METHOD (MediumWorkerPreservesWorkingDirectoryAndFailedStartupCleanup)
            {
                const auto caller = process_security::GetProcessSecurityContext(GetCurrentProcess());
                const std::wstring directory = L"C:\\Workspaces Fixture";
                const std::wstring arguments = L"--session-connect operation 123";
                state.child.elevated = true;
                Assert::ExpectException<winrt::hresult_error>([&] {
                    process_security::StartNonElevated(caller, state.executable, arguments, directory.c_str(), true, 7);
                });
                Assert::AreEqual<DWORD>(7, state.terminatedExitCode);
                Assert::IsTrue(state.cleanupWaited);
                Assert::IsFalse(state.resumed);
                Assert::AreEqual(directory, state.workingDirectory);

                state.child = {};
                state.resumeSucceeds = false;
                Assert::ExpectException<winrt::hresult_error>([&] {
                    process_security::StartNonElevated(caller, state.executable, arguments, directory.c_str(), true, 7);
                });
                Assert::AreEqual<DWORD>(7, state.terminatedExitCode);
                Assert::IsTrue(state.cleanupWaited);
                Assert::IsFalse(state.resumed);

                state.resumeSucceeds = true;
                auto process = process_security::StartNonElevated(caller, state.executable, arguments, directory.c_str(), true, 7);
                Assert::IsTrue(state.resumed);
                Assert::IsFalse(state.waited);
                Assert::IsFalse(state.terminated);
                Assert::IsFalse(state.cleanupWaited);
                Assert::AreEqual(directory, state.workingDirectory);
                Assert::AreEqual(arguments, state.arguments);
            }
    };
}
