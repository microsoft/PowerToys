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

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (ProgramLauncherTests)
    {
        static bool Approve() { return true; }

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

        // A profile switch or reload loads its tables on the side, with approvals of its own, and they
        // take over the approvals in use right before the swap (MappingConfiguration::
        // ReuseElevatedShortcutApprovalsOf). The result must match a load into the tables in use.
        TEST_METHOD (SideLoadedSetTakesOverTheApprovalsInUse)
        {
            using namespace ElevatedShortcutApproval;
            Mappings current;
            Mappings initial;
            const auto inUseA = initial.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", current);
            const auto inUseB = initial.ReuseOrCreateApproval(L"global", LR"({"program":"B"})", current);
            current.ReplaceWith(std::move(initial));
            Attempt approveA(inUseA);
            Assert::IsTrue(approveA.TryAuthorizeDispatch(Approve, Approve));
            approveA.RememberSuccessfulLaunch();

            // Loaded on the side: A unchanged, B gone, C new.
            Mappings loaded;
            Approval loadedA = loaded.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", Mappings{});
            Approval loadedC = loaded.ReuseOrCreateApproval(L"global", LR"({"program":"C"})", Mappings{});
            const auto freshA = loadedA;
            const auto freshC = loadedC;
            std::vector<std::pair<Approval, Approval>> replaced;
            loaded.ReuseApprovalsOf(current, [&](const Approval& from, const Approval& to) noexcept {
                replaced.emplace_back(from, to);
                if (loadedA == from)
                {
                    loadedA = to;
                }
            });
            current.Swap(loaded);

            Assert::AreEqual(size_t{ 1 }, replaced.size());
            Assert::IsTrue(replaced[0].first == freshA && replaced[0].second == inUseA);
            Assert::IsTrue(loadedA == inUseA);
            Assert::IsFalse(Attempt(inUseA).IsFirstUse());
            Assert::IsTrue(Attempt(inUseA).CanLaunch());
            Assert::IsFalse(Attempt(inUseB).CanLaunch());
            Assert::IsTrue(Attempt(freshC).IsFirstUse());

            // The next load into the tables in use sees the same approvals.
            Mappings next;
            Assert::IsTrue(next.ReuseOrCreateApproval(L"global", LR"({"program":"A"})", current) == inUseA);
            Assert::IsTrue(next.ReuseOrCreateApproval(L"global", LR"({"program":"C"})", current) == freshC);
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
