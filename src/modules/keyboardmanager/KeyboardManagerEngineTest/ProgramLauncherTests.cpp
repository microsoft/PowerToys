#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <keyboardmanager/KeyboardManagerEngineLibrary/KeyboardEventHandlers.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/ElevatedShortcutLaunch.h>
#include <keyboardmanager/common/ShortcutMappingText.h>
#include <filesystem>
#include <initializer_list>
#include <PowerScripts/PowerScripts.Client.Native/HostSession.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (ProgramLauncherTests)
    {
        static bool Approve() { return true; }

        enum class RecordedLaunchPath
        {
            None,
            Elevated,
            NonElevatedExplorer,
            NonElevatedProcess,
            DifferentUser,
        };

        struct RecordedDispatch
        {
            RecordedLaunchPath path = RecordedLaunchPath::None;
            int launchCallCount = 0;
            int showCmd = -1;
            bool hideAfterLaunch = false;
            DWORD hiddenProcessId = 0;
            std::wstring launchFile{};
            std::wstring launchArgs{};
            std::wstring workingDirectory{};
            std::wstring hiddenProgramName{};
        };

        struct DispatchCase
        {
            Shortcut::StartWindowType startWindowType = Shortcut::StartWindowType::Normal;
            RecordedLaunchPath expectedPath = RecordedLaunchPath::None;
            int expectedShowCmd = SW_SHOWNORMAL;
            bool expectedHideAfterLaunch = false;
        };

        static std::wstring GetCurrentExecutablePath()
        {
            std::wstring path(32768, L'\0');
            const DWORD length = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
            Assert::IsTrue(length > 0 && length < path.size());
            path.resize(length);
            return path;
        }

        static HANDLE DuplicateCurrentProcessHandle()
        {
            HANDLE handle = nullptr;
            Assert::IsTrue(DuplicateHandle(
                               GetCurrentProcess(),
                               GetCurrentProcess(),
                               GetCurrentProcess(),
                               &handle,
                               PROCESS_QUERY_LIMITED_INFORMATION,
                               FALSE,
                               0) != FALSE);
            Assert::IsNotNull(handle);
            return handle;
        }

        static ElevatedShortcutApproval::Approval CreateApprovedMapping(ElevatedShortcutApproval::Mappings& mappings)
        {
            auto approval = mappings.ReuseOrCreateApproval(L"global", LR"({"program":"DispatchTest"})", ElevatedShortcutApproval::Mappings{});
            ElevatedShortcutApproval::Attempt attempt(approval);
            Assert::IsTrue(attempt.TryAuthorizeDispatch(Approve, Approve));
            attempt.RememberSuccessfulLaunch();
            return approval;
        }

        static RecordedDispatch DispatchShortcut(Shortcut::ElevationLevel elevationLevel,
                                                 Shortcut::StartWindowType startWindowType,
                                                 const std::wstring& executablePath,
                                                 const std::wstring& arguments)
        {
            ElevatedShortcutApproval::Mappings mappings;
            Shortcut shortcut;
            shortcut.runProgramFilePath = executablePath;
            shortcut.runProgramArgs = arguments;
            shortcut.alreadyRunningAction = Shortcut::ProgramAlreadyRunningAction::StartAnother;
            shortcut.elevationLevel = elevationLevel;
            shortcut.startWindowType = startWindowType;
            if (elevationLevel == Shortcut::ElevationLevel::Elevated)
            {
                shortcut.elevatedProgramApproval = CreateApprovedMapping(mappings);
            }

            RecordedDispatch recorded;
            KeyboardEventHandlers::ProgramLauncher::LaunchOperations operations;
            operations.runElevated = [&](const std::wstring& file, const std::wstring& params, const wchar_t* workingDir, int showCmd, DWORD* nativeError) {
                ++recorded.launchCallCount;
                recorded.path = RecordedLaunchPath::Elevated;
                recorded.launchFile = file;
                recorded.launchArgs = params;
                recorded.workingDirectory = workingDir ? workingDir : L"";
                recorded.showCmd = showCmd;
                if (nativeError)
                {
                    *nativeError = ERROR_SUCCESS;
                }
                return DuplicateCurrentProcessHandle();
            };
            operations.runNonElevatedExplorer = [&](const std::wstring& file, const std::wstring& params, const std::wstring& workingDir, int showCmd) {
                ++recorded.launchCallCount;
                recorded.path = RecordedLaunchPath::NonElevatedExplorer;
                recorded.launchFile = file;
                recorded.launchArgs = params;
                recorded.workingDirectory = workingDir;
                recorded.showCmd = showCmd;
                return true;
            };
            operations.runNonElevatedProcess = [&](const std::wstring& file, const std::wstring& params, DWORD* returnPid, const wchar_t* workingDir, int showCmd) {
                ++recorded.launchCallCount;
                recorded.path = RecordedLaunchPath::NonElevatedProcess;
                recorded.launchFile = file;
                recorded.launchArgs = params;
                recorded.workingDirectory = workingDir ? workingDir : L"";
                recorded.showCmd = showCmd;
                if (returnPid)
                {
                    *returnPid = GetCurrentProcessId();
                }
                return true;
            };
            operations.runAsDifferentUser = [&](const std::wstring& file, const std::wstring& params, const wchar_t* workingDir, int showCmd) {
                ++recorded.launchCallCount;
                recorded.path = RecordedLaunchPath::DifferentUser;
                recorded.launchFile = file;
                recorded.launchArgs = params;
                recorded.workingDirectory = workingDir ? workingDir : L"";
                recorded.showCmd = showCmd;
                return DuplicateCurrentProcessHandle();
            };
            operations.hideProgram = [&](DWORD pid, const std::wstring& programName) {
                recorded.hideAfterLaunch = true;
                recorded.hiddenProcessId = pid;
                recorded.hiddenProgramName = programName;
            };

            KeyboardEventHandlers::CreateOrShowProcessForShortcut(shortcut, operations);
            return recorded;
        }

        static void AssertDispatchCases(Shortcut::ElevationLevel elevationLevel, const std::initializer_list<DispatchCase> cases)
        {
            const auto executablePath = GetCurrentExecutablePath();
            const auto expectedLaunchPath = KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(executablePath);
            Assert::IsTrue(expectedLaunchPath.has_value());
            const std::filesystem::path resolvedPath{ *expectedLaunchPath };
            const auto expectedWorkingDir = resolvedPath.parent_path().wstring();
            const auto expectedFileName = resolvedPath.filename().wstring();

            for (const auto& testCase : cases)
            {
                const auto recorded = DispatchShortcut(elevationLevel, testCase.startWindowType, executablePath, L"--dispatch-test");
                Assert::AreEqual(1, recorded.launchCallCount);
                Assert::AreEqual(static_cast<int>(testCase.expectedPath), static_cast<int>(recorded.path));
                Assert::AreEqual(expectedLaunchPath->c_str(), recorded.launchFile.c_str());
                Assert::AreEqual(L"--dispatch-test", recorded.launchArgs.c_str());
                Assert::AreEqual(expectedWorkingDir.c_str(), recorded.workingDirectory.c_str());
                Assert::AreEqual(testCase.expectedShowCmd, recorded.showCmd);
                Assert::AreEqual(testCase.expectedHideAfterLaunch, recorded.hideAfterLaunch);
                if (testCase.expectedHideAfterLaunch)
                {
                    Assert::AreEqual(GetCurrentProcessId(), recorded.hiddenProcessId);
                    Assert::AreEqual(expectedFileName.c_str(), recorded.hiddenProgramName.c_str());
                }
                else
                {
                    Assert::AreEqual(static_cast<DWORD>(0), recorded.hiddenProcessId);
                    Assert::IsTrue(recorded.hiddenProgramName.empty());
                }
            }
        }

    public:
        TEST_METHOD (ElevationHelperRecognizesArgumentsWithLeadingWhitespace)
        {
            const auto helper = ElevatedShortcutLaunch::RunElevationHelper(L" \t--request-shortcut-elevation invalid ");
            Assert::IsTrue(helper.has_value());
            Assert::AreEqual(static_cast<int>(ERROR_ACCESS_DENIED), *helper);
            Assert::IsFalse(ElevatedShortcutLaunch::RunElevationHelper(L" 123 ").has_value());
        }

        TEST_METHOD (MappingTextPreservesFormattingAndArrayPositions)
        {
            const auto entries = ShortcutMappingText::ReadEntries(
                LR"({"other":{"global":[{}]},"shortcuts":{"global":[null,{ "command":"\u0041", "x": ["]"] }],"appSpecific":[]}})",
                L"shortcuts", L"global");

            Assert::AreEqual(size_t{ 2 }, entries.size());
            Assert::IsTrue(entries[0].empty());
            Assert::IsTrue(entries[1] == LR"({ "command":"\u0041", "x": ["]"] })");
        }

        TEST_METHOD (AmbiguousMappingArrayCannotSupplyApprovalText)
        {
            const auto entries = ShortcutMappingText::ReadEntries(
                LR"({"shortcuts":{"global":[{}],"\u0067lobal":[{}]}})", L"shortcuts", L"global");

            Assert::IsTrue(entries.empty());
        }

        TEST_METHOD (ApprovalSurvivesOnlyAnExactUnchangedEntry)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            Mappings initial;
            auto unchanged = initial.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", current);
            auto changed = initial.ReuseOrCreateApproval(L"global", LR"({"program":"B"})", current);
            current.ReplaceWith(std::move(initial));
            Attempt allowUnchanged(unchanged);
            Assert::IsTrue(allowUnchanged.TryAuthorizeDispatch(Approve, Approve));
            allowUnchanged.RememberSuccessfulLaunch();
            Attempt pending(changed);

            Mappings next;
            auto kept = next.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", current);
            auto edited = next.ReuseOrCreateApproval(L"global", LR"({ "program":"B"})", current);
            current.ReplaceWith(std::move(next));
            Assert::IsTrue(kept == unchanged);
            Assert::IsTrue(Attempt(kept).CanLaunch());
            Assert::IsFalse(pending.TryAuthorizeDispatch(Approve, Approve));
            pending.RememberSuccessfulLaunch();
            Assert::IsFalse(Attempt(changed).CanLaunch());
            Assert::IsTrue(Attempt(edited).IsFirstUse());

            Mappings restored;
            auto addedAgain = restored.ReuseOrCreateApproval(L"global", LR"({"program":"B"})", current);
            Assert::IsTrue(Attempt(addedAgain).IsFirstUse());
        }

        TEST_METHOD (CanceledApprovalCanBeRetriedButNotDuplicated)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            auto approval = current.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            {
                Attempt first(approval);
                Assert::IsTrue(first.IsFirstUse());
                Assert::IsFalse(Attempt(approval).CanLaunch());
            }
            Assert::IsTrue(Attempt(approval).IsFirstUse());
        }

        TEST_METHOD (LaunchFailureAndRemovalDuringDispatchDoNotRememberApproval)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            auto approval = current.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            {
                Attempt launchFailed(approval);
                Assert::IsTrue(launchFailed.TryAuthorizeDispatch(Approve, Approve));
            }
            Attempt removedDuringLaunch(approval);
            Assert::IsTrue(removedDuringLaunch.TryAuthorizeDispatch(Approve, Approve));
            current.ReplaceWith(Mappings{});
            removedDuringLaunch.RememberSuccessfulLaunch();
            Assert::IsFalse(Attempt(approval).CanLaunch());
        }

        TEST_METHOD (CancelingWindowsElevationClearsRememberedApproval)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            const auto approval = current.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            Attempt first(approval);
            Assert::IsTrue(first.TryAuthorizeDispatch(Approve, Approve));
            first.RememberSuccessfulLaunch();

            Attempt later(approval);
            Assert::IsFalse(later.IsFirstUse());
            Assert::IsTrue(later.TryAuthorizeDispatch(Approve, Approve));
            later.ForgetRememberedApproval();

            Assert::IsTrue(Attempt(approval).IsFirstUse());
        }

        TEST_METHOD (FirstDispatchRequiresBothApprovalsInOrder)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            const auto approval = current.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            std::wstring steps;
            const auto approve = [&] { steps += L'A'; return true; };
            const auto deny = [&] { steps += L'D'; return false; };
            const auto elevate = [&] { steps += L'E'; return true; };
            {
                Attempt attempt(approval);
                Assert::IsFalse(attempt.TryAuthorizeDispatch(deny, elevate));
            }
            Assert::AreEqual(L"D", steps.c_str());
            steps.clear();
            {
                Attempt attempt(approval);
                Assert::IsFalse(attempt.TryAuthorizeDispatch(approve, deny));
            }
            Assert::AreEqual(L"AD", steps.c_str());
            steps.clear();
            {
                Attempt attempt(approval);
                Assert::IsTrue(attempt.TryAuthorizeDispatch(approve, elevate));
                attempt.RememberSuccessfulLaunch();
            }
            Assert::AreEqual(L"AE", steps.c_str());
            steps.clear();

            Assert::IsTrue(Attempt(approval).TryAuthorizeDispatch(deny, deny));
            Assert::IsTrue(steps.empty());
        }

        TEST_METHOD (RemovingTheMappingWhileAwaitingElevationPreventsDispatch)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            const auto approval = current.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            Attempt attempt(approval);
            Assert::IsFalse(attempt.TryAuthorizeDispatch([] { return true; }, [&] {
                current.ReplaceWith(Mappings{});
                return true;
            }));
        }

        TEST_METHOD (PowerScriptsHotkey_PreservesEncodedParameters)
        {
            const auto parsed = PowerScripts::ParseHotkeyInvocation(L"run sample --consumer keyboard-manager --no-consent --set-base64 bmFtZQB2YWx1ZQ==");
            Assert::IsTrue(parsed.has_value());
            Assert::AreEqual(size_t{ 6 }, parsed->size());
            Assert::AreEqual(L"bmFtZQB2YWx1ZQ==", parsed->back().c_str());
            Assert::IsTrue(std::find(parsed->begin(), parsed->end(), L"--no-consent") == parsed->end());
        }

        TEST_METHOD (PowerScriptsHotkey_RequestsConsentForCurrentAndLegacyBindings)
        {
            const auto current = PowerScripts::ParseHotkeyInvocation(L"run sample --consumer keyboard-manager");
            const auto legacy = PowerScripts::ParseHotkeyInvocation(L"run sample --no-consent");
            Assert::IsTrue(current.has_value());
            Assert::IsTrue(legacy.has_value());
            Assert::IsTrue(*current == *legacy);
            Assert::AreEqual(size_t{ 4 }, current->size());
        }

        TEST_METHOD (PowerScriptsHotkey_DoesNotInterceptOtherCommandsOrConsumers)
        {
            Assert::IsFalse(PowerScripts::ParseHotkeyInvocation(L"trust approve sample").has_value());
            Assert::IsFalse(PowerScripts::ParseHotkeyInvocation(L"run sample --consumer command-line --no-consent").has_value());
            Assert::IsFalse(PowerScripts::ParseHotkeyInvocation(L"run sample").has_value());
            Assert::IsFalse(PowerScripts::ParseHotkeyInvocation(L"run sample --consumer keyboard-manager --set-base64 \"value with spaces\"").has_value());
            Assert::IsFalse(PowerScripts::ParseHotkeyInvocation(L"run sample --consumer keyboard-manager --no-consent --root other").has_value());
        }

        TEST_METHOD (PowerScriptsHotkey_LaunchArgumentsAllowFirstUseConsent)
        {
            GUID id{};
            Assert::AreEqual(S_OK, CoCreateGuid(&id));
            wchar_t name[40]{};
            Assert::IsTrue(StringFromGUID2(id, name, ARRAYSIZE(name)) != 0);
            const auto directory = std::filesystem::temp_directory_path() / name;
            Assert::IsTrue(std::filesystem::create_directory(directory));
            const auto cleanup = wil::scope_exit([&]() { RemoveDirectoryW(directory.c_str()); });
            const auto executable = directory / L"PowerScripts.Host.exe";
            wil::unique_hfile file{ CreateFileW(executable.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr) };
            Assert::IsTrue(static_cast<bool>(file));

            for (const auto arguments : { L"run sample --consumer keyboard-manager", L"run sample --consumer keyboard-manager --no-consent", L"run sample --no-consent" })
            {
                Shortcut shortcut;
                shortcut.runProgramFilePath = executable.wstring();
                shortcut.runProgramArgs = arguments;
                shortcut.alreadyRunningAction = Shortcut::ProgramAlreadyRunningAction::StartAnother;
                shortcut.elevationLevel = Shortcut::ElevationLevel::NonElevated;
                shortcut.startWindowType = Shortcut::StartWindowType::Hidden;
                bool launched = false;
                std::wstring actualArguments;
                KeyboardEventHandlers::CreateOrShowProcessForShortcut(
                    shortcut, [&](const std::wstring&, const std::wstring& actual, const std::wstring&) {
                        launched = true;
                        actualArguments = actual;
                    });
                Assert::IsTrue(launched);
                Assert::AreEqual(L"run sample --consumer keyboard-manager", actualArguments.c_str());
            }
        }

        TEST_METHOD (RelativeProgramPath_ShouldUseEngineCurrentDirectory)
        {
            const auto expected = (std::filesystem::current_path() / L"NonexistentProgramLauncherTest.exe").wstring();
            const auto actual = KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(L".\\NonexistentProgramLauncherTest.exe");

            Assert::IsTrue(actual.has_value());
            Assert::AreEqual(expected.c_str(), actual->c_str());
        }

        TEST_METHOD (RelativeStartInPath_ShouldUseEngineCurrentDirectory)
        {
            const auto expected = (std::filesystem::current_path() / L"ProgramLauncherTestWorkingDirectory").wstring();
            const auto actual = KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(L".\\Unused\\..\\ProgramLauncherTestWorkingDirectory");

            Assert::IsTrue(actual.has_value());
            Assert::AreEqual(expected.c_str(), actual->c_str());
        }

        TEST_METHOD (EnvironmentVariable_ShouldExpandBeforeResolvingPath)
        {
            const DWORD capacity = GetEnvironmentVariableW(L"SystemRoot", nullptr, 0);
            Assert::IsTrue(capacity != 0);
            std::wstring systemRoot(capacity, L'\0');
            const DWORD length = GetEnvironmentVariableW(L"SystemRoot", systemRoot.data(), capacity);
            Assert::IsTrue(length != 0 && length < capacity);
            systemRoot.resize(length);

            const auto expected = (std::filesystem::path{ systemRoot } / L"NonexistentProgramLauncherTest.exe").wstring();
            const auto actual = KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(L"%SystemRoot%\\System32\\..\\NonexistentProgramLauncherTest.exe");

            Assert::IsTrue(actual.has_value());
            Assert::AreEqual(expected.c_str(), actual->c_str());
        }

        TEST_METHOD (LongAbsolutePath_ShouldNotBeTruncated)
        {
            std::wstring expected = L"C:\\";
            for (int i = 0; i < 10; ++i)
            {
                expected += L"ProgramLauncherLongPathTestDirectory\\";
            }
            expected += L"Example.exe";
            Assert::IsTrue(expected.size() > MAX_PATH);

            const auto actual = KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(expected);

            Assert::IsTrue(actual.has_value());
            Assert::AreEqual(expected.c_str(), actual->c_str());
        }

        TEST_METHOD (EmptyProgramPath_ShouldNotResolveToCurrentDirectory)
        {
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ExpandAndGetAbsolutePath(L"").has_value());
        }

        TEST_METHOD (NormalWindow_ShouldUseExplorerShell)
        {
            Assert::IsTrue(KeyboardEventHandlers::ProgramLauncher::ShouldUseExplorerShell(Shortcut::StartWindowType::Normal));
        }

        TEST_METHOD (HiddenWindow_ShouldUseCreateProcess)
        {
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ShouldUseExplorerShell(Shortcut::StartWindowType::Hidden));
        }

        TEST_METHOD (MinimizedWindow_ShouldUseExplorerShell)
        {
            Assert::IsTrue(KeyboardEventHandlers::ProgramLauncher::ShouldUseExplorerShell(Shortcut::StartWindowType::Minimized));
        }

        TEST_METHOD (MaximizedWindow_ShouldUseExplorerShell)
        {
            Assert::IsTrue(KeyboardEventHandlers::ProgramLauncher::ShouldUseExplorerShell(Shortcut::StartWindowType::Maximized));
        }

        TEST_METHOD (UnknownWindowType_ShouldFallbackToExplorerShell)
        {
            Assert::IsTrue(KeyboardEventHandlers::ProgramLauncher::ShouldUseExplorerShell(static_cast<Shortcut::StartWindowType>(99)));
        }

        TEST_METHOD (GetShowWindowCommand_ShouldMapAllStartWindowTypes)
        {
            Assert::AreEqual(SW_SHOWNORMAL, KeyboardEventHandlers::ProgramLauncher::GetShowWindowCommand(Shortcut::StartWindowType::Normal));
            Assert::AreEqual(SW_HIDE, KeyboardEventHandlers::ProgramLauncher::GetShowWindowCommand(Shortcut::StartWindowType::Hidden));
            Assert::AreEqual(SW_SHOWMINNOACTIVE, KeyboardEventHandlers::ProgramLauncher::GetShowWindowCommand(Shortcut::StartWindowType::Minimized));
            Assert::AreEqual(SW_SHOWMAXIMIZED, KeyboardEventHandlers::ProgramLauncher::GetShowWindowCommand(Shortcut::StartWindowType::Maximized));
            Assert::AreEqual(SW_SHOWNORMAL, KeyboardEventHandlers::ProgramLauncher::GetShowWindowCommand(static_cast<Shortcut::StartWindowType>(99)));
        }

        TEST_METHOD (ShouldHideWindowAfterLaunch_ShouldOnlyBeTrueForHidden)
        {
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ShouldHideWindowAfterLaunch(Shortcut::StartWindowType::Normal));
            Assert::IsTrue(KeyboardEventHandlers::ProgramLauncher::ShouldHideWindowAfterLaunch(Shortcut::StartWindowType::Hidden));
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ShouldHideWindowAfterLaunch(Shortcut::StartWindowType::Minimized));
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ShouldHideWindowAfterLaunch(Shortcut::StartWindowType::Maximized));
            Assert::IsFalse(KeyboardEventHandlers::ProgramLauncher::ShouldHideWindowAfterLaunch(static_cast<Shortcut::StartWindowType>(99)));
        }

        TEST_METHOD (CreateOrShowProcessForShortcut_NonElevated_ShouldDispatchShowCommandAndShellPath)
        {
            AssertDispatchCases(Shortcut::ElevationLevel::NonElevated, {
                { Shortcut::StartWindowType::Normal, RecordedLaunchPath::NonElevatedExplorer, SW_SHOWNORMAL, false },
                { Shortcut::StartWindowType::Hidden, RecordedLaunchPath::NonElevatedProcess, SW_HIDE, true },
                { Shortcut::StartWindowType::Minimized, RecordedLaunchPath::NonElevatedExplorer, SW_SHOWMINNOACTIVE, false },
                { Shortcut::StartWindowType::Maximized, RecordedLaunchPath::NonElevatedExplorer, SW_SHOWMAXIMIZED, false },
            });
        }

        TEST_METHOD (CreateOrShowProcessForShortcut_Elevated_ShouldDispatchShowCommandAndHideOnlyHidden)
        {
            AssertDispatchCases(Shortcut::ElevationLevel::Elevated, {
                { Shortcut::StartWindowType::Normal, RecordedLaunchPath::Elevated, SW_SHOWNORMAL, false },
                { Shortcut::StartWindowType::Hidden, RecordedLaunchPath::Elevated, SW_HIDE, true },
                { Shortcut::StartWindowType::Minimized, RecordedLaunchPath::Elevated, SW_SHOWMINNOACTIVE, false },
                { Shortcut::StartWindowType::Maximized, RecordedLaunchPath::Elevated, SW_SHOWMAXIMIZED, false },
            });
        }

        TEST_METHOD (CreateOrShowProcessForShortcut_DifferentUser_ShouldDispatchShowCommandAndHideOnlyHidden)
        {
            AssertDispatchCases(Shortcut::ElevationLevel::DifferentUser, {
                { Shortcut::StartWindowType::Normal, RecordedLaunchPath::DifferentUser, SW_SHOWNORMAL, false },
                { Shortcut::StartWindowType::Hidden, RecordedLaunchPath::DifferentUser, SW_HIDE, true },
                { Shortcut::StartWindowType::Minimized, RecordedLaunchPath::DifferentUser, SW_SHOWMINNOACTIVE, false },
                { Shortcut::StartWindowType::Maximized, RecordedLaunchPath::DifferentUser, SW_SHOWMAXIMIZED, false },
            });
        }

        TEST_METHOD (EmptyWorkingDirectory_ShouldUseExecutableDirectory)
        {
            const auto workingDirectory = KeyboardEventHandlers::ProgramLauncher::GetWorkingDirectory(
                L"C:\\Program Files\\Example\\Example.exe",
                L"");

            Assert::AreEqual(L"C:\\Program Files\\Example", workingDirectory.c_str());
        }

        TEST_METHOD (ExecutableExtensionCheck_ShouldBeCaseInsensitive)
        {
            const auto workingDirectory = KeyboardEventHandlers::ProgramLauncher::GetWorkingDirectory(
                L"C:\\Tools\\Example.EXE",
                L"");

            Assert::AreEqual(L"C:\\Tools", workingDirectory.c_str());
        }

        TEST_METHOD (ConfiguredWorkingDirectory_ShouldTakePrecedence)
        {
            const auto workingDirectory = KeyboardEventHandlers::ProgramLauncher::GetWorkingDirectory(
                L"C:\\Program Files\\Example\\Example.exe",
                L"D:\\Application Data");

            Assert::AreEqual(L"D:\\Application Data", workingDirectory.c_str());
        }

        TEST_METHOD (ShellTargetWithoutWorkingDirectory_ShouldRemainEmpty)
        {
            const auto workingDirectory = KeyboardEventHandlers::ProgramLauncher::GetWorkingDirectory(
                L"C:\\Shortcuts\\Example.lnk",
                L"");

            Assert::IsTrue(workingDirectory.empty());
        }
    };
}
