#include "pch.h"
#include "TestHelpers.h"

#include <interop/pipe_caller_auth.h>
#include <wil/resource.h>

#include <string>
#include <thread>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace UnitTestsCommonUtils
{
    namespace
    {
        std::wstring CurrentExePath()
        {
            wchar_t buf[MAX_PATH * 2] = {};
            GetModuleFileNameW(nullptr, buf, ARRAYSIZE(buf));
            return buf;
        }

        std::wstring DirOf(const std::wstring& p)
        {
            const auto pos = p.find_last_of(L"\\/");
            return pos == std::wstring::npos ? p : p.substr(0, pos);
        }

        std::wstring BaseOf(const std::wstring& p)
        {
            const auto pos = p.find_last_of(L"\\/");
            return pos == std::wstring::npos ? p : p.substr(pos + 1);
        }

        // Sets up a real connected named-pipe pair inside this process so AuthenticateClient can be
        // exercised end-to-end. The "client" is this test host, so its image path / PID are what the
        // policy is matched against.
        struct ConnectedPipe
        {
            HANDLE server = INVALID_HANDLE_VALUE;
            HANDLE client = INVALID_HANDLE_VALUE;
            ~ConnectedPipe()
            {
                if (server != INVALID_HANDLE_VALUE)
                {
                    CloseHandle(server);
                }
                if (client != INVALID_HANDLE_VALUE)
                {
                    CloseHandle(client);
                }
            }
        };

        std::wstring NextPipeId()
        {
            static LONG counter = 0;
            return L"pt_auth_test_" + std::to_wstring(GetCurrentProcessId()) + L"_" +
                   std::to_wstring(GetTickCount64()) + L"_" +
                   std::to_wstring(InterlockedIncrement(&counter));
        }

        bool MakeConnectedPipe(ConnectedPipe& out)
        {
            const auto name = L"\\\\.\\pipe\\" + NextPipeId();
            HANDLE server = CreateNamedPipeW(name.c_str(),
                                             PIPE_ACCESS_DUPLEX,
                                             PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT,
                                             1,
                                             4096,
                                             4096,
                                             0,
                                             nullptr);
            if (server == INVALID_HANDLE_VALUE)
            {
                return false;
            }

            HANDLE client = INVALID_HANDLE_VALUE;
            std::thread connectThread([&]() {
                client = CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
            });
            const BOOL connected = ConnectNamedPipe(server, nullptr) ? TRUE : (GetLastError() == ERROR_PIPE_CONNECTED);
            connectThread.join();

            if (!connected || client == INVALID_HANDLE_VALUE)
            {
                CloseHandle(server);
                if (client != INVALID_HANDLE_VALUE)
                {
                    CloseHandle(client);
                }
                return false;
            }
            out.server = server;
            out.client = client;
            return true;
        }

        std::wstring UnsignedPeerPath()
        {
            static char moduleAnchor;
            HMODULE module = nullptr;
            Assert::IsTrue(GetModuleHandleExW(
                GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                reinterpret_cast<LPCWSTR>(&moduleAnchor), &module));
            wchar_t path[MAX_PATH * 2]{};
            const auto length = GetModuleFileNameW(module, path, ARRAYSIZE(path));
            Assert::IsTrue(length > 0 && length < ARRAYSIZE(path));
            return DirOf(path) + L"\\PipeCallerAuthTestPeer.exe";
        }
    }

    TEST_CLASS(PipeCallerAuthTests)
    {
    public:
        // A disabled policy is a pass-through (preserves the managed start(nullptr) server and tests).
        TEST_METHOD(DisabledPolicy_Accepts)
        {
            interop_auth::CallerPolicy policy;
            interop_auth::VerificationCache cache;
            const auto res = interop_auth::AuthenticateClient(nullptr, policy, cache);
            Assert::IsTrue(res.accepted);
        }

        TEST_METHOD (ServerIdentity_MatchingPeer_Accepts)
        {
            ConnectedPipe cp;
            Assert::IsTrue(MakeConnectedPipe(cp));
            const auto exe = CurrentExePath();
            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedDirectory = DirOf(exe);
            policy.allowedBasenames = { BaseOf(exe) };
            policy.expectedClientPid = GetCurrentProcessId();
            policy.requireMicrosoftSignature = false;
            interop_auth::VerificationCache cache;
            const auto result = interop_auth::AuthenticateServer(cp.client, policy, cache);
            Assert::IsTrue(result.accepted);
            Assert::AreEqual(GetCurrentProcessId(), result.pid);
        }

        TEST_METHOD (ServerIdentity_UnexpectedPeer_Rejects)
        {
            ConnectedPipe cp;
            Assert::IsTrue(MakeConnectedPipe(cp));
            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedDirectory = DirOf(CurrentExePath());
            policy.allowedBasenames = { L"not-the-server.exe" };
            policy.requireMicrosoftSignature = false;
            interop_auth::VerificationCache cache;
            const auto result = interop_auth::AuthenticateServer(cp.client, policy, cache);
            Assert::IsFalse(result.accepted);
            Assert::AreEqual(L"bad-basename", result.reasonCode);
        }

        TEST_METHOD(GetModuleVersion_KnownBinary_NonZero)
        {
            wchar_t sys[MAX_PATH] = {};
            GetSystemDirectoryW(sys, ARRAYSIZE(sys));
            const std::wstring kernel = std::wstring(sys) + L"\\kernel32.dll";
            Assert::IsTrue(interop_auth::GetModuleVersion(kernel) != 0ULL);
        }

        TEST_METHOD(GetModuleVersion_BogusPath_Zero)
        {
            Assert::AreEqual(0ULL, interop_auth::GetModuleVersion(L"Z:\\does\\not\\exist.exe"));
        }

        // Legitimate caller (this test host, matched by its own dir + basename) is accepted.
        TEST_METHOD(EnabledPolicy_MatchingCaller_Accepts)
        {
            ConnectedPipe cp;
            Assert::IsTrue(MakeConnectedPipe(cp), L"failed to set up connected pipe");

            const std::wstring exe = CurrentExePath();
            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedDirectory = DirOf(exe);
            policy.allowedBasenames = { BaseOf(exe) };
            policy.expectedVersion = 0; // skip version match
            policy.requireMicrosoftSignature = false;

            interop_auth::VerificationCache cache;
            const auto res = interop_auth::AuthenticateClient(cp.server, policy, cache);
            Assert::IsTrue(res.accepted, L"legitimate self caller should be accepted");
            Assert::AreEqual(GetCurrentProcessId(), res.pid);
        }

        TEST_METHOD(EnabledPolicy_UnsignedCaller_RequiresExplicitSignatureOptOut)
        {
            const auto id = NextPipeId();
            const auto pipeName = L"\\\\.\\pipe\\" + id;
            const auto stopName = L"Local\\" + id;
            wil::unique_hfile pipe{ CreateNamedPipeW(pipeName.c_str(), PIPE_ACCESS_DUPLEX,
                                                    PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_NOWAIT | PIPE_REJECT_REMOTE_CLIENTS,
                                                    1, 4096, 4096, 0, nullptr) };
            Assert::IsTrue(static_cast<bool>(pipe), L"Could not create the authentication test pipe");
            wil::unique_handle stop{ CreateEventW(nullptr, TRUE, FALSE, stopName.c_str()) };
            Assert::IsNotNull(stop.get());

            const auto exe = UnsignedPeerPath();
            auto command = L"\"" + exe + L"\" " + pipeName + L" " + stopName;
            STARTUPINFOW startup{ sizeof(startup) };
            PROCESS_INFORMATION info{};
            Assert::IsTrue(CreateProcessW(exe.c_str(), command.data(), nullptr, nullptr, FALSE,
                                          CREATE_NO_WINDOW, nullptr, nullptr, &startup, &info),
                           L"Could not launch PipeCallerAuthTestPeer.exe beside the test DLL");
            wil::unique_handle process{ info.hProcess };
            wil::unique_handle thread{ info.hThread };
            auto stopPeer = wil::scope_exit([&] {
                SetEvent(stop.get());
                if (WaitForSingleObject(process.get(), 2'000) != WAIT_OBJECT_0)
                {
                    TerminateProcess(process.get(), ERROR_PROCESS_ABORTED);
                    WaitForSingleObject(process.get(), 2'000);
                }
            });

            // In PIPE_NOWAIT mode success can just mean the pipe is ready for a client.
            Assert::IsTrue(TestHelpers::WaitFor([&] {
                return !ConnectNamedPipe(pipe.get(), nullptr) && GetLastError() == ERROR_PIPE_CONNECTED;
            }), L"The unsigned helper did not connect");

            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedClientPid = info.dwProcessId;
            policy.expectedDirectory = DirOf(exe);
            policy.allowedBasenames = { BaseOf(exe) };
            policy.expectedVersion = interop_auth::GetModuleVersion(exe);
            Assert::IsTrue(policy.expectedVersion != 0, L"The unsigned helper must have a file version");

            policy.requireMicrosoftSignature = true;
            interop_auth::VerificationCache requiredCache;
            const auto rejected = interop_auth::AuthenticateClient(pipe.get(), policy, requiredCache);
            Assert::IsFalse(rejected.accepted, L"Signature enforcement must reject the unsigned helper");
            Assert::AreEqual(L"not-microsoft-signed", rejected.reasonCode);

            policy.requireMicrosoftSignature = false;
            interop_auth::VerificationCache optOutCache;
            const auto accepted = interop_auth::AuthenticateClient(pipe.get(), policy, optOutCache);
            Assert::IsTrue(accepted.accepted, L"The same helper must pass with an explicit signature opt-out");
            Assert::AreEqual(info.dwProcessId, accepted.pid);
        }

        // Reproduces the PoC path: a caller whose image is not on the allow-list is rejected with no
        // dispatch, and the required rejection log callback fires.
        TEST_METHOD(EnabledPolicy_WrongBasename_Rejects)
        {
            ConnectedPipe cp;
            Assert::IsTrue(MakeConnectedPipe(cp), L"failed to set up connected pipe");

            const std::wstring exe = CurrentExePath();
            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedDirectory = DirOf(exe);
            policy.allowedBasenames = { L"definitely_not_the_test_host.exe" };
            policy.requireMicrosoftSignature = false;

            bool logged = false;
            policy.logReject = [&](const interop_auth::AuthResult&) { logged = true; };

            interop_auth::VerificationCache cache;
            const auto res = interop_auth::AuthenticateClient(cp.server, policy, cache);
            Assert::IsFalse(res.accepted, L"caller with non-allowlisted basename must be rejected");
            Assert::AreEqual(L"bad-basename", res.reasonCode);
            Assert::IsTrue(logged, L"rejection must invoke the log callback");
        }

        // A caller image outside the expected directory is rejected.
        TEST_METHOD(EnabledPolicy_WrongDirectory_Rejects)
        {
            ConnectedPipe cp;
            Assert::IsTrue(MakeConnectedPipe(cp), L"failed to set up connected pipe");

            const std::wstring exe = CurrentExePath();
            interop_auth::CallerPolicy policy;
            policy.enabled = true;
            policy.expectedDirectory = L"C:\\Windows\\System32"; // not where the test host lives
            policy.allowedBasenames = { BaseOf(exe) };
            policy.requireMicrosoftSignature = false;

            interop_auth::VerificationCache cache;
            const auto res = interop_auth::AuthenticateClient(cp.server, policy, cache);
            Assert::IsFalse(res.accepted);
            Assert::AreEqual(L"bad-directory", res.reasonCode);
        }

        // Each pipe server owns its own cache, so the same client process is evaluated independently
        // per policy — an accept verdict in one server's cache never bleeds into another server that
        // has a different (stricter) policy.
        TEST_METHOD(SeparateCaches_AreIndependent)
        {
            const std::wstring exe = CurrentExePath();

            interop_auth::CallerPolicy acceptPolicy;
            acceptPolicy.enabled = true;
            acceptPolicy.expectedDirectory = DirOf(exe);
            acceptPolicy.allowedBasenames = { BaseOf(exe) };
            acceptPolicy.requireMicrosoftSignature = false;

            interop_auth::CallerPolicy rejectPolicy = acceptPolicy;
            rejectPolicy.allowedBasenames = { L"not_the_test_host.exe" };

            interop_auth::VerificationCache cacheA; // e.g. the Settings server's cache
            interop_auth::VerificationCache cacheB; // e.g. the Quick Access server's cache

            ConnectedPipe cp1;
            Assert::IsTrue(MakeConnectedPipe(cp1), L"failed to set up connected pipe 1");
            const auto rA = interop_auth::AuthenticateClient(cp1.server, acceptPolicy, cacheA);
            Assert::IsTrue(rA.accepted, L"self caller accepted under the permissive policy");

            // Same client process (same pid + creation time), different server/cache/policy.
            ConnectedPipe cp2;
            Assert::IsTrue(MakeConnectedPipe(cp2), L"failed to set up connected pipe 2");
            const auto rB = interop_auth::AuthenticateClient(cp2.server, rejectPolicy, cacheB);
            Assert::IsFalse(rB.accepted, L"a separate server cache must not inherit the other's accept verdict");
            Assert::AreEqual(L"bad-basename", rB.reasonCode);
        }
    };
}
