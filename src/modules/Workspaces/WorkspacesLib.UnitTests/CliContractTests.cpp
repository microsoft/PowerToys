// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
#include "pch.h"
#include <WorkspacesLib/CliCommands.h>
#include <WorkspacesLib/LauncherContract.h>
#include <WorkspacesLib/LaunchingStatus.h>
#include <WorkspacesLib/PlacementCalculation.h>
#include <filesystem>
#include <fstream>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace WorkspacesLibUnitTests
{
    TEST_CLASS (CliContractTests)
    {
        static WorkspacesData::WorkspacesProject Project()
        {
            WorkspacesData::WorkspacesProject project{};
            project.id = L"{6CF910A2-D2E0-436D-A50E-41432A88452A}";
            project.name = L"Development";
            WorkspacesData::WorkspacesProject::Application app{};
            app.id = L"{49330ECB-5917-4DF3-B70A-1F2D7FE4899B}";
            app.name = L"Notepad";
            app.path = L"C:\\private\\notepad.exe";
            app.title = L"private title";
            app.commandLineArgs = L"private arguments";
            project.apps = { app, app };
            return project;
        }

        static json::JsonObject FinalResult(const WorkspacesData::WorkspacesProject& project, const std::vector<LaunchingState>& states)
        {
            json::JsonObject message;
            message.SetNamedValue(L"kind", json::value(L"arranger-result"));
            message.SetNamedValue(L"protocolVersion", json::value(1));
            message.SetNamedValue(L"operationId", json::value(L"operation"));
            json::JsonArray applications;
            for (size_t i = 0; i < states.size(); ++i)
                applications.Append(WorkspacesData::AppLaunchInfoJSON::ToJson({ project.apps[i], nullptr, states[i] }));
            message.SetNamedValue(L"applications", applications);
            return message;
        }

    public:
        TEST_METHOD (SharedSessionResultRoundTripsWithoutChangingTheWireEnvelope)
        {
            auto project = Project();
            project.apps.resize(1);
            project.monitors.push_back({ .number = 1, .dpi = 96 });
            project.apps[0].monitor = 1;
            project.apps[0].position = { 10, 20, 640, 400 };
            WorkspacesSession::Result original;
            original.operationId = L"operation";
            original.project = project;
            original.applications.emplace(project.apps[0], WorkspacesData::LaunchingAppState{ project.apps[0], nullptr, LaunchingState::Launched });
            original.persistence = WorkspaceStore::UpdateResult::Updated;
            original.loggingAvailable = false;
            const auto message = WorkspacesSession::SerializeResult(original);
            const auto before = std::wstring(message.Stringify());
            const auto decoded = WorkspacesSession::DeserializeResult(message, L"operation");
            Assert::AreEqual(before, std::wstring(message.Stringify()));
            Assert::AreEqual(project.id, decoded.project.id);
            Assert::IsTrue(decoded.applications.at(project.apps[0]).state == LaunchingState::Launched);
            Assert::IsTrue(decoded.persistence == WorkspaceStore::UpdateResult::Updated);
            Assert::IsFalse(decoded.loggingAvailable);
            Assert::IsFalse(message.HasKey(L"command"));
            Assert::ExpectException<WorkspacesSession::Error>([&] { WorkspacesSession::DeserializeResult(message, L"another-operation"); });
        }

        TEST_METHOD (SharedSessionErrorsRemainIndependentOfCliFormatting)
        {
            const auto message = WorkspacesSession::SerializeError({ 12, L"canceled", "Controlled cancellation." }, L"operation");
            Assert::AreEqual(std::wstring(L"session-error"), std::wstring(message.GetNamedString(L"kind")));
            Assert::IsFalse(message.HasKey(L"schemaVersion"));
            try
            {
                WorkspacesSession::DeserializeResult(message, L"operation");
                Assert::Fail(L"The private session error must propagate.");
            }
            catch (const WorkspacesSession::Error& error)
            {
                Assert::AreEqual(12, error.exitCode);
                Assert::AreEqual(std::wstring(L"canceled"), error.code);
                Assert::AreEqual(std::wstring(L"launch"), std::wstring(WorkspacesCli::Failure(L"launch", error).GetNamedString(L"command")));
            }
        }

        TEST_METHOD (RecaptureRequiresAConfirmedLaunchOrPlacement)
        {
            WorkspacesSession::Result result;
            const auto app = Project().apps.front();
            auto& outcome = result.applications[app];
            for (const auto state : { LaunchingState::Waiting, LaunchingState::Failed, LaunchingState::Skipped, LaunchingState::Canceled })
            {
                outcome.state = state;
                Assert::IsFalse(result.CanRecapture());
            }
            for (const auto state : { LaunchingState::Launched, LaunchingState::LaunchedAndMoved })
            {
                outcome.state = state;
                Assert::IsTrue(result.CanRecapture());
            }

            outcome.state = LaunchingState::Failed;
            result.launchedAnyApplication = true;
            Assert::IsTrue(result.CanRecapture());
        }

        TEST_METHOD (WorkerPreservesConfirmedLaunchWhenArrangementFails)
        {
            WorkspacesSession::Result result;
            result.operationId = L"operation";
            result.project = Project();
            result.project.apps.resize(1);
            result.project.monitors.push_back({ .number = 1, .dpi = 96 });
            auto& app = result.project.apps.front();
            app.monitor = 1;
            app.position = { 10, 20, 640, 400 };
            result.applications.emplace(app, WorkspacesData::LaunchingAppState{ app, nullptr, LaunchingState::Failed });
            result.launchedAnyApplication = true;

            const auto wire = WorkspacesSession::SerializeResult(result);
            const auto decoded = WorkspacesSession::DeserializeResult(wire, result.operationId);
            Assert::IsTrue(decoded.CanRecapture());
            Assert::IsTrue(decoded.applications.at(app).state == LaunchingState::Failed);

            // Older session hosts supplied only the terminal window state.
            wire.Remove(L"launchedAnyApplication");
            Assert::IsFalse(WorkspacesSession::DeserializeResult(wire, result.operationId).CanRecapture());
        }

        TEST_METHOD (FailedMoveWindowReferenceIsLimitedToResultMessages)
        {
            auto project = Project();
            project.apps.resize(1);
            auto arranger = FinalResult(project, { LaunchingState::Failed });
            auto item = arranger.GetNamedArray(L"applications").GetObjectAt(0);
            item.SetNamedValue(L"existingWindow", json::value(123));
            item.SetNamedValue(L"existingWindowProcessId", json::value(456));

            LaunchingStatus expected(project);
            const auto applications = WorkspacesCli::ParseArrangerResult(arranger, expected.Get(), L"operation");
            const auto& outcome = applications.at(project.apps.front());
            Assert::IsTrue(outcome.state == LaunchingState::Failed);
            Assert::AreEqual(123UL, HandleToULong(outcome.window));
            Assert::AreEqual(456UL, outcome.existingWindowProcessId);

            const auto progress = WorkspacesData::AppLaunchInfoJSON::ToJson(outcome);
            Assert::IsFalse(progress.HasKey(L"existingWindow"));
            Assert::IsFalse(progress.HasKey(L"existingWindowProcessId"));
        }

        TEST_METHOD (RejectsIncompleteOrInvalidExistingWindowReferences)
        {
            const auto project = Project();
            const auto wire = WorkspacesData::AppLaunchInfoJSON::ToJson({ project.apps.front(), nullptr, LaunchingState::Failed });
            Assert::IsTrue(WorkspacesData::AppLaunchInfoJSON::FromJson(wire).has_value());
            wire.SetNamedValue(L"existingWindow", json::value(123));
            Assert::IsFalse(WorkspacesData::AppLaunchInfoJSON::FromJson(wire).has_value());
            for (double invalid : { 0., -1., 1.5, 4294967296. })
            {
                wire.SetNamedValue(L"existingWindowProcessId", json::value(invalid));
                Assert::IsFalse(WorkspacesData::AppLaunchInfoJSON::FromJson(wire).has_value());
            }
            wire.SetNamedValue(L"existingWindowProcessId", json::value(123));
            wire.SetNamedValue(L"state", json::value(static_cast<int>(LaunchingState::Skipped)));
            Assert::IsFalse(WorkspacesData::AppLaunchInfoJSON::FromJson(wire).has_value());
        }

        TEST_METHOD (CliAdapterPreservesSessionPersistenceAndProgress)
        {
            auto project = Project();
            project.apps.resize(1);
            WorkspacesSession::Result session;
            session.project = project;
            session.operationId = L"operation";
            session.applications.emplace(project.apps[0], WorkspacesData::LaunchingAppState{ project.apps[0], nullptr, LaunchingState::LaunchedAndMoved });
            session.persistence = WorkspaceStore::UpdateResult::Failed;
            int exitCode{};
            auto output = WorkspacesCli::SessionResult(session, exitCode);
            Assert::AreEqual(0, exitCode);
            Assert::AreEqual(std::wstring(L"completed"), std::wstring(output.GetNamedString(L"state")));
            Assert::AreEqual(std::wstring(L"metadataSaveFailed"), std::wstring(output.GetNamedArray(L"warnings").GetObjectAt(0).GetNamedString(L"code")));
            session.persistence = WorkspaceStore::UpdateResult::Unverified;
            output = WorkspacesCli::SessionResult(session, exitCode);
            Assert::AreEqual(11, exitCode);
            Assert::AreEqual(std::wstring(L"persistenceUnverified"), std::wstring(output.GetNamedObject(L"error").GetNamedString(L"code")));
            Assert::AreEqual(std::wstring(L"arranged"), std::wstring(output.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0).GetNamedString(L"state")));
        }

        TEST_METHOD (FinalArrangerResultRejectsWaiting)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus status(project);
            try
            {
                WorkspacesCli::ParseArrangerResult(FinalResult(project, { LaunchingState::Waiting }), status.Get(), L"operation");
                Assert::Fail(L"Waiting cannot be accepted as a final application outcome.");
            }
            catch (const WorkspacesCli::Error& error)
            {
                Assert::AreEqual(9, error.exitCode);
                Assert::AreEqual(std::wstring(L"outcomeUnknown"), error.code);
                const auto response = WorkspacesCli::Failure(L"launch", error);
                Assert::IsFalse(response.HasKey(L"result"));
                Assert::AreEqual(9.0, response.GetNamedObject(L"error").GetNamedNumber(L"exitCode"));
            }
        }

        TEST_METHOD (FinalArrangerResultRetainsLaunchedAndExistingOutcomes)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus status(project);
            for (const auto state : { LaunchingState::Launched, LaunchingState::LaunchedAndMoved, LaunchingState::Failed,
                                      LaunchingState::Canceled, LaunchingState::Skipped })
            {
                const auto result = WorkspacesCli::ParseArrangerResult(FinalResult(project, { state }), status.Get(), L"operation");
                Assert::AreEqual(size_t{ 1 }, result.size());
                Assert::IsTrue(result.at(project.apps[0]).state == state);
            }
        }

        TEST_METHOD (FinalArrangerResultRejectsWaitingAnywhereWithoutChangingExpectedState)
        {
            auto project = Project();
            project.apps[1].id = L"{682A3A9E-D18D-4DC6-B2AF-E6ABD92F42A9}";
            LaunchingStatus status(project);
            const auto expected = status.Get();
            for (const bool waitingFirst : { false, true })
            {
                const auto message = FinalResult(project, waitingFirst ?
                    std::vector{ LaunchingState::Waiting, LaunchingState::LaunchedAndMoved } :
                    std::vector{ LaunchingState::LaunchedAndMoved, LaunchingState::Waiting });
                Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
                Assert::IsTrue(expected.at(project.apps[0]).state == LaunchingState::Waiting);
                Assert::IsTrue(expected.at(project.apps[1]).state == LaunchingState::Waiting);
            }
        }

        TEST_METHOD (FinalArrangerResultRejectsMissingDuplicateAndUnknownApplications)
        {
            auto project = Project();
            project.apps[1].id = L"{682A3A9E-D18D-4DC6-B2AF-E6ABD92F42A9}";
            LaunchingStatus status(project);
            const auto expected = status.Get();
            auto message = FinalResult(project, { LaunchingState::Launched });
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
            message = FinalResult(project, { LaunchingState::Launched, LaunchingState::LaunchedAndMoved });
            auto applications = message.GetNamedArray(L"applications");
            applications.SetAt(1, applications.GetAt(0));
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
            message = FinalResult(project, { LaunchingState::Launched, LaunchingState::LaunchedAndMoved });
            message.GetNamedArray(L"applications").GetObjectAt(0).GetNamedObject(L"application").SetNamedValue(L"id", json::value(L"unknown-app"));
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
        }

        TEST_METHOD (FinalArrangerResultRejectsInvalidProtocolAndStates)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus status(project);
            const auto expected = status.Get();
            for (const auto key : { L"kind", L"operationId" })
            {
                auto message = FinalResult(project, { LaunchingState::Launched });
                message.SetNamedValue(key, json::value(L"wrong"));
                Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
            }
            auto message = FinalResult(project, { LaunchingState::Launched });
            message.SetNamedValue(L"protocolVersion", json::value(2));
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
            for (const auto state : { static_cast<LaunchingState>(-1), static_cast<LaunchingState>(6) })
            {
                message = FinalResult(project, { state });
                Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ParseArrangerResult(message, expected, L"operation"); });
            }
        }

        TEST_METHOD (FinalArrangerResultRejectsFractionalAndOutOfRangeNumbers)
        {
            auto project = Project();
            project.apps[1].id = L"{682A3A9E-D18D-4DC6-B2AF-E6ABD92F42A9}";
            LaunchingStatus status(project);
            const auto expected = status.Get();
            for (const double state : { 1.5, 2.9, 5.5, -0.5, 1e100 })
            {
                auto message = FinalResult(project, { LaunchingState::LaunchedAndMoved, LaunchingState::Launched });
                message.GetNamedArray(L"applications").GetObjectAt(1).SetNamedValue(L"state", json::value(state));
                try
                {
                    WorkspacesCli::ParseArrangerResult(message, expected, L"operation");
                    Assert::Fail(L"A fractional or out-of-range number cannot be a final application state.");
                }
                catch (const WorkspacesCli::Error& error)
                {
                    Assert::AreEqual(9, error.exitCode);
                    Assert::AreEqual(std::wstring(L"outcomeUnknown"), error.code);
                }
                Assert::IsTrue(expected.at(project.apps[0]).state == LaunchingState::Waiting);
                Assert::IsTrue(expected.at(project.apps[1]).state == LaunchingState::Waiting);
            }
        }

        TEST_METHOD (LaunchResultRejectsPendingOrMissingOutcomes)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus status(project);
            int exitCode = 0;
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::LaunchResult(project, status.Get(), L"operation", exitCode); });
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::LaunchResult(project, {}, L"operation", exitCode); });
        }

        TEST_METHOD (SkippedAndUnavailableAreNotUacDenial)
        {
            WorkspacesData::WorkspacesProject project{};
            WorkspacesData::WorkspacesProject::Application app{};
            app.id = L"test-app";
            project.apps.push_back(app);
            WorkspacesData::LaunchingAppStateMap states;
            states.emplace(app, WorkspacesData::LaunchingAppState{ app, nullptr, LaunchingState::Skipped });
            int exitCode{};
            auto result = WorkspacesCli::LaunchResult(project, states, L"test", exitCode, { { app.id, ERROR_CANCELLED } }, { { app.id, LaunchDecision::Skipped } });
            auto item = result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0);
            Assert::AreEqual(std::wstring(L"skipped"), std::wstring(item.GetNamedString(L"state")));
            Assert::AreEqual(std::wstring(L"skipped"), std::wstring(item.GetNamedString(L"code")));
            Assert::IsFalse(item.HasKey(L"nativeError"));
            Assert::AreEqual(10, exitCode);
            states.at(app).state = LaunchingState::Failed;
            result = WorkspacesCli::LaunchResult(project, states, L"test", exitCode, { { app.id, ERROR_NOT_READY } }, { { app.id, LaunchDecision::UiUnavailable } });
            item = result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0);
            Assert::AreEqual(std::wstring(L"confirmationRequired"), std::wstring(item.GetNamedString(L"code")));
            states.at(app).state = LaunchingState::Canceled;
            result = WorkspacesCli::LaunchResult(project, states, L"test", exitCode, { { app.id, ERROR_CANCELLED } }, { { app.id, LaunchDecision::Approved } });
            item = result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0);
            Assert::AreEqual(std::wstring(L"consentDenied"), std::wstring(item.GetNamedString(L"code")));
        }

        TEST_METHOD (PreliminaryLaunchValidationAllowsOnlyMissingIds)
        {
            auto project = Project();
            project.apps.resize(1);
            project.monitors.push_back({ .number = 1, .dpi = 96 });
            project.apps[0].monitor = 1;
            project.apps[0].position = { 10, 20, 640, 400 };
            project.apps[0].id.clear();
            WorkspacesCli::ValidateLaunch(project, true);
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ValidateLaunch(project); });
            project.apps[0].id = L"malformed";
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ValidateLaunch(project, true); });
            project.apps[0].id.clear();
            project.apps[0].position.width = 0;
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ValidateLaunch(project, true); });
        }

        TEST_METHOD (ValidateLaunchAllowsZeroDimensionsForMaximizedAndMinimizedApplications)
        {
            auto project = Project();
            project.apps.resize(1);
            project.monitors.push_back({ .number = 1, .dpi = 96 });
            project.apps[0].monitor = 1;
            project.apps[0].position = { 0, 0, 0, 0 };

            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ValidateLaunch(project); });

            project.apps[0].isMaximized = true;
            project.apps[0].isMinimized = false;
            WorkspacesCli::ValidateLaunch(project);

            project.apps[0].isMaximized = false;
            project.apps[0].isMinimized = true;
            WorkspacesCli::ValidateLaunch(project);

            project.apps[0].isMaximized = true;
            project.apps[0].isMinimized = false;
            project.apps[0].monitor = 99;
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ValidateLaunch(project); });
        }

        TEST_METHOD (LauncherContract_ParseArgumentsSupportsLegacyOrderingAndStrictDraftSyntax)
        {
            const std::wstring id = L"{6CF910A2-D2E0-436D-A50E-41432A88452A}";
            const std::wstring token = L"{49330ECB-5917-4DF3-B70A-1F2D7FE4899B}";

            const auto standard = WorkspacesLauncherContract::ParseArguments({ id, L"1" });
            Assert::IsTrue(standard.has_value());
            Assert::AreEqual(id, standard->request.id);
            Assert::IsTrue(standard->request.invokePoint == InvokePoint::Shortcut);
            Assert::IsFalse(standard->draftToken.has_value());

            const auto legacyReordered = WorkspacesLauncherContract::ParseArguments({ L"restarted", L"2", id });
            Assert::IsTrue(legacyReordered.has_value());
            Assert::AreEqual(id, legacyReordered->request.id);
            Assert::IsTrue(legacyReordered->request.invokePoint == InvokePoint::LaunchAndEdit);

            const auto withDraft = WorkspacesLauncherContract::ParseArguments({ id, L"2", L"--editor-draft=" + token });
            Assert::IsTrue(withDraft.has_value());
            Assert::AreEqual(id, withDraft->request.id);
            Assert::IsTrue(withDraft->request.invokePoint == InvokePoint::LaunchAndEdit);
            Assert::AreEqual(token, *withDraft->draftToken);

            Assert::IsFalse(WorkspacesLauncherContract::ParseArguments({ id, L"0", L"--editor-draft=" + token }).has_value());
            Assert::IsFalse(WorkspacesLauncherContract::ParseArguments({ L"--editor-draft=" + token, id, L"2" }).has_value());
            Assert::IsFalse(WorkspacesLauncherContract::ParseArguments({ L"0" }).has_value());
            Assert::IsFalse(WorkspacesLauncherContract::ParseArguments({ L"not-a-guid", L"0" }).has_value());
        }

        TEST_METHOD (LauncherContract_ReadEditorDraftRejectsMissingWrongIdAndMalformedTokens)
        {
            GUID runId{};
            Assert::IsTrue(SUCCEEDED(CoCreateGuid(&runId)));
            const auto tempDir = std::filesystem::temp_directory_path() / (L"PowerToys-LauncherContractTests-" + GuidToString(runId));
            std::filesystem::create_directories(tempDir);
            struct TempDirGuard
            {
                std::filesystem::path dir;
                ~TempDirGuard()
                {
                    std::error_code ec;
                    std::filesystem::remove_all(dir, ec);
                }
            } cleanup{ tempDir };
            const auto basePath = (tempDir / L"temp-workspaces.json").wstring();
            const std::wstring token = L"{49330ECB-5917-4DF3-B70A-1F2D7FE4899B}";
            const auto draftFile = basePath + L"." + token;

            auto project = Project();
            project.apps.resize(1);
            const auto writeDraft = [&](const WorkspacesData::WorkspacesProject& p) {
                std::wofstream out(draftFile, std::ios::binary | std::ios::trunc);
                out << WorkspacesData::WorkspacesProjectJSON::ToJson(p).Stringify().c_str();
            };

            std::filesystem::remove(draftFile);
            Assert::IsFalse(WorkspacesLauncherContract::ReadEditorDraft(project.id, token, basePath).has_value());

            writeDraft(project);
            const auto matched = WorkspacesLauncherContract::ReadEditorDraft(project.id, token, basePath);
            Assert::IsTrue(matched.has_value());
            Assert::AreEqual(project.id, matched->id);

            Assert::IsFalse(WorkspacesLauncherContract::ReadEditorDraft(L"{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", token, basePath).has_value());
            Assert::IsFalse(WorkspacesLauncherContract::ReadEditorDraft(project.id, L"49330ECB-5917-4DF3-B70A-1F2D7FE4899B", basePath).has_value());
            Assert::IsFalse(WorkspacesLauncherContract::ReadEditorDraft(project.id, L"{not-a-guid}", basePath).has_value());
        }

        TEST_METHOD (LauncherContract_ExitCodeForResultDistinguishesRecaptureFromNormalLaunch)
        {
            WorkspacesSession::Result failedResult{};
            const auto app = Project().apps.front();
            failedResult.applications[app].state = LaunchingState::Failed;

            Assert::AreEqual(1, WorkspacesLauncherContract::ExitCodeForResult(InvokePoint::LaunchAndEdit, failedResult));
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForResult(InvokePoint::EditorButton, failedResult));
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForResult(InvokePoint::Shortcut, failedResult));

            WorkspacesSession::Result partialResult = failedResult;
            partialResult.launchedAnyApplication = true;
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForResult(InvokePoint::LaunchAndEdit, partialResult));
        }

        TEST_METHOD (LauncherContract_ExitCodeForSessionErrorMapsBusyCanceledAndPolicyCodes)
        {
            const WorkspacesSession::Error busy{ 5, L"busy", "Already running" };
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::EditorButton, busy));
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::Shortcut, busy));
            Assert::AreEqual(5, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::LaunchAndEdit, busy));

            const WorkspacesSession::Error canceled{ 12, L"canceled", "Canceled" };
            Assert::AreEqual(0, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::Shortcut, canceled));
            Assert::AreEqual(12, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::LaunchAndEdit, canceled));

            const WorkspacesSession::Error storageError{ 7, L"storageError", "Read failed" };
            Assert::AreEqual(1, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::EditorButton, storageError));
            Assert::AreEqual(1, WorkspacesLauncherContract::ExitCodeForSessionError(InvokePoint::LaunchAndEdit, storageError));
        }

        TEST_METHOD (PlacementCalculation_MissingMonitorFallsBackMinimizedToPrimaryWorkArea)
        {
            auto app = Project().apps.front();
            app.monitor = 2;
            app.isMinimized = false;
            app.isMaximized = true;
            app.position = { 200, 150, 800, 600 };

            const std::vector<WorkspacesData::WorkspacesProject::Monitor> savedMonitors{
                { .number = 1, .dpi = 96 },
                { .number = 2, .dpi = 144 },
            };
            const std::vector<WorkspacesData::WorkspacesProject::Monitor> currentMonitors{
                { .number = 1, .dpi = 96 },
            };
            const HMONITOR primary = reinterpret_cast<HMONITOR>(static_cast<uintptr_t>(0x1001));
            const RECT primaryWorkArea{ 0, 0, 1920, 1040 };

            const auto plan = WorkspacesPlacement::CalculateTargetPlacement(
                app, savedMonitors, currentMonitors, primary, primaryWorkArea, 96);
            Assert::IsTrue(plan.has_value());
            Assert::IsTrue(plan->usedPrimaryFallback);
            Assert::IsTrue(plan->monitor == primary);
            Assert::IsTrue(plan->launchMinimized);
            Assert::IsFalse(plan->launchMaximized);
            Assert::AreEqual(0L, plan->rect.left);
            Assert::AreEqual(0L, plan->rect.top);
            Assert::AreEqual(1920L, plan->rect.right);
            Assert::AreEqual(1040L, plan->rect.bottom);

            app.monitor = 99;
            Assert::IsFalse(WorkspacesPlacement::CalculateTargetPlacement(
                app, savedMonitors, currentMonitors, primary, primaryWorkArea, 96).has_value());
        }

        TEST_METHOD (PlacementCalculation_ConnectedMonitorScalesDpiAndExpandsZeroMaximizedRect)
        {
            auto app = Project().apps.front();
            app.monitor = 1;
            app.position = { 100, 200, 600, 400 };

            const HMONITOR monitor1 = reinterpret_cast<HMONITOR>(static_cast<uintptr_t>(0x2001));
            const std::vector<WorkspacesData::WorkspacesProject::Monitor> savedMonitors{ { .number = 1, .dpi = 144 } };
            const std::vector<WorkspacesData::WorkspacesProject::Monitor> currentMonitors{ { .monitor = monitor1, .number = 1, .dpi = 96 } };
            const RECT workArea{ 0, 0, 1920, 1040 };

            const auto scaled = WorkspacesPlacement::CalculateTargetPlacement(
                app, savedMonitors, currentMonitors, monitor1, workArea, 96, workArea);
            Assert::IsTrue(scaled.has_value());
            Assert::IsFalse(scaled->usedPrimaryFallback);
            Assert::AreEqual(150L, scaled->rect.left);
            Assert::AreEqual(300L, scaled->rect.top);
            Assert::AreEqual(1050L, scaled->rect.right);
            Assert::AreEqual(900L, scaled->rect.bottom);

            app.isMaximized = true;
            app.position = { 0, 0, 0, 0 };
            const auto expanded = WorkspacesPlacement::CalculateTargetPlacement(
                app, savedMonitors, currentMonitors, monitor1, workArea, 96, workArea);
            Assert::IsTrue(expanded.has_value());
            Assert::IsTrue(expanded->launchMaximized);
            Assert::AreEqual(1920L, expanded->rect.right);
            Assert::AreEqual(1040L, expanded->rect.bottom);
        }

        TEST_METHOD (PlacementCalculation_DistanceScorePrefersMatchingStateAndClosestBounds)
        {
            auto app = Project().apps.front();
            app.position = { 100, 100, 400, 300 };
            app.isMinimized = false;

            const RECT exact{ 100, 100, 500, 400 };
            const RECT shifted{ 150, 100, 550, 400 };

            const int exactNormal = WorkspacesPlacement::CalculateDistanceScore(app, exact, false);
            const int shiftedNormal = WorkspacesPlacement::CalculateDistanceScore(app, shifted, false);
            const int exactMinimized = WorkspacesPlacement::CalculateDistanceScore(app, exact, true);

            Assert::AreEqual(WorkspacesPlacement::PlacementDistanceAdditionBothNormal, exactNormal);
            Assert::IsTrue(exactNormal < shiftedNormal);
            Assert::IsTrue(shiftedNormal < exactMinimized);
            Assert::AreEqual(WorkspacesPlacement::PlacementDistanceAdditionNormalAndMinimized, exactMinimized);

            app.isMinimized = true;
            Assert::AreEqual(0, WorkspacesPlacement::CalculateDistanceScore(app, shifted, true));
            Assert::IsTrue(WorkspacesPlacement::CalculateDistanceScore(app, exact, false) >= WorkspacesPlacement::PlacementDistanceAdditionNormalAndMinimized);
        }

        TEST_METHOD (PlacementCalculation_ExistingWindowMatchingRequiresMatchingPwaAppId)
        {
            auto app = Project().apps.front();
            app.name = L"Notepad";
            app.path = L"C:\\Windows\\notepad.exe";
            app.pwaAppId = L"";

            Assert::IsTrue(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Notepad", L"C:\\Other\\app.exe", L""));
            Assert::IsTrue(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Different Name", L"C:\\Windows\\notepad.exe", L""));
            Assert::IsFalse(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Other", L"C:\\Other\\app.exe", L""));
            Assert::IsFalse(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Notepad", L"C:\\Windows\\notepad.exe", L"pwa-123"));

            app.pwaAppId = L"pwa-profile-work";
            Assert::IsTrue(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Notepad", L"C:\\Windows\\notepad.exe", L"pwa-profile-work"));
            Assert::IsFalse(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Notepad", L"C:\\Windows\\notepad.exe", L"pwa-profile-personal"));
            Assert::IsFalse(WorkspacesPlacement::MatchesExistingWindowCandidate(app, L"Notepad", L"C:\\Windows\\notepad.exe", L""));
        }

        TEST_METHOD (ListingLegacyApplicationsDoesNotAssignIds)
        {
            auto project = Project();
            project.apps[0].id.clear();
            const auto before = std::wstring(WorkspacesData::WorkspacesProjectJSON::ToJson(project).Stringify());
            for (const bool details : { false, true })
                WorkspacesCli::ListResult({ project }, details);
            Assert::AreEqual(before, std::wstring(WorkspacesData::WorkspacesProjectJSON::ToJson(project).Stringify()));
            Assert::IsTrue(project.apps[0].id.empty());
        }

        TEST_METHOD (ListResponsesContainOnlyViewAndWorkspaces)
        {
            for (const bool details : { false, true })
            {
                const auto output = WorkspacesCli::ListResult({ Project() }, details);
                Assert::AreEqual(2u, output.Size());
                Assert::AreEqual(std::wstring(details ? L"detail" : L"summary"), std::wstring(output.GetNamedString(L"view")));
                Assert::AreEqual(1u, output.GetNamedArray(L"workspaces").Size());
                Assert::IsFalse(output.HasKey(L"schemaVersion"));
                Assert::IsFalse(output.HasKey(L"command"));
                Assert::IsFalse(output.HasKey(L"state"));
                Assert::IsFalse(output.HasKey(L"result"));
            }
        }

        TEST_METHOD (EmptyListsKeepArrayWithoutSuccessMetadata)
        {
            const auto output = WorkspacesCli::ListResult({}, false);
            Assert::AreEqual(2u, output.Size());
            Assert::AreEqual(std::wstring(L"summary"), std::wstring(output.GetNamedString(L"view")));
            Assert::AreEqual(0u, output.GetNamedArray(L"workspaces").Size());
        }

        TEST_METHOD (ListFailuresKeepStructuredErrorEnvelope)
        {
            const auto output = WorkspacesCli::Failure(L"list", { 3, L"workspaceNotFound", "No workspace matches the selector." });
            Assert::AreEqual(4u, output.Size());
            Assert::AreEqual(1.0, output.GetNamedNumber(L"schemaVersion"));
            Assert::AreEqual(std::wstring(L"list"), std::wstring(output.GetNamedString(L"command")));
            Assert::AreEqual(std::wstring(L"failed"), std::wstring(output.GetNamedString(L"state")));
            Assert::AreEqual(std::wstring(L"workspaceNotFound"), std::wstring(output.GetNamedObject(L"error").GetNamedString(L"code")));
            Assert::AreEqual(3.0, output.GetNamedObject(L"error").GetNamedNumber(L"exitCode"));
            Assert::IsFalse(output.HasKey(L"workspaces"));
        }

        TEST_METHOD (SummaryIsSubsetWithExistingNamesAndDuplicates)
        {
            const auto project = Project();
            const auto summary = WorkspacesCli::ListResult({ project }, false).GetNamedArray(L"workspaces").GetObjectAt(0);
            const auto detail = WorkspacesCli::ListResult({ project }, true).GetNamedArray(L"workspaces").GetObjectAt(0);
            Assert::AreEqual(3u, summary.Size());
            Assert::IsFalse(summary.HasKey(L"apps"));
            Assert::IsFalse(summary.HasKey(L"appCount"));
            Assert::AreEqual(project.id, std::wstring(summary.GetNamedString(L"id")));
            const auto apps = summary.GetNamedArray(L"applications");
            Assert::AreEqual(2u, apps.Size());
            for (uint32_t i = 0; i < apps.Size(); ++i)
            {
                const auto app = apps.GetObjectAt(i);
                Assert::AreEqual(1u, app.Size());
                Assert::IsFalse(app.HasKey(L"name"));
                Assert::AreEqual(std::wstring(detail.GetNamedArray(L"applications").GetObjectAt(i).GetNamedString(L"application")),
                                 std::wstring(app.GetNamedString(L"application")));
            }
        }

        TEST_METHOD (EmptyAndUnicodeApplicationNamesAreNotInvented)
        {
            auto project = Project();
            project.apps[0].name.clear();
            project.apps[1].name = L"\u8bb0\u4e8b\u672c";
            const auto apps = WorkspacesCli::ListResult({ project }, false).GetNamedArray(L"workspaces").GetObjectAt(0).GetNamedArray(L"applications");
            Assert::IsTrue(apps.GetObjectAt(0).GetNamedString(L"application").empty());
            Assert::AreEqual(project.apps[1].name, std::wstring(apps.GetObjectAt(1).GetNamedString(L"application")));
            project.apps.clear();
            Assert::AreEqual(0u, WorkspacesCli::ListResult({ project }, false).GetNamedArray(L"workspaces").GetObjectAt(0).GetNamedArray(L"applications").Size());
        }

        TEST_METHOD (DetailReusesSerializerWithoutChangingPayload)
        {
            const auto project = Project();
            const auto detail = WorkspacesCli::ListResult({ project }, true).GetNamedArray(L"workspaces").GetObjectAt(0);
            Assert::AreEqual(std::wstring(WorkspacesData::WorkspacesProjectJSON::ToJson(project).Stringify()),
                             std::wstring(detail.Stringify()));
        }

        TEST_METHOD (SelectorsUseGuidValuesAndExactCaseInsensitiveNames)
        {
            const auto project = Project();
            auto byId = WorkspacesCli::Parse({ L"list", L"--id", L"6cf910a2-d2e0-436d-a50e-41432a88452a" });
            Assert::AreEqual(size_t{ 1 }, WorkspacesCli::Select({ project }, byId).size());
            auto byName = WorkspacesCli::Parse({ L"launch", L"--name", L"development" });
            Assert::AreEqual(size_t{ 1 }, WorkspacesCli::Select({ project }, byName).size());
            auto another = project;
            another.id = L"{49330ECB-5917-4DF3-B70A-1F2D7FE4899B}";
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::Select({ project, another }, byName); });
            Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::Select({ project, project }, byId); });
        }

        TEST_METHOD (RejectsInvalidOptionsAndTimeoutBoundaries)
        {
            const std::vector<std::vector<std::wstring>> invalid{
                {}, { L"capture" }, { L"list", L"--details" }, { L"list", L"--id" }, { L"launch" }, { L"launch", L"--name", L" " }, { L"list", L"--name", L"x", L"--id", Project().id }, { L"launch", L"--name", L"x", L"--details" }, { L"launch", L"--name", L"x", L"--timeout", L"0" }, { L"launch", L"--name", L"x", L"--timeout", L"601" }, { L"launch", L"--name", L"x", L"--timeout", L"1x" }, { L"list", L"--json", L"--json" }
            };
            for (const auto& args : invalid)
                Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::Parse(args); });
            Assert::AreEqual(1ul, WorkspacesCli::Parse({ L"launch", L"--name", L"x", L"--timeout", L"1" }).timeoutSeconds);
            Assert::AreEqual(600ul, WorkspacesCli::Parse({ L"launch", L"--name", L"x", L"--timeout", L"600" }).timeoutSeconds);
        }

        TEST_METHOD (OutputModeDoesNotMistakeSelectorValueForFlag)
        {
            Assert::IsFalse(WorkspacesCli::WantsJson({ L"list", L"--name", L"--json" }));
            Assert::IsTrue(WorkspacesCli::WantsJson({ L"list", L"--name", L"--json", L"--json" }));
            Assert::AreEqual(std::wstring(L"--help"), WorkspacesCli::Parse({ L"launch", L"--help" }).command);
        }

        TEST_METHOD (TelemetryCommandCategoryNeverContainsUserArguments)
        {
            struct Case
            {
                std::vector<std::wstring> arguments;
                const wchar_t* category;
            };
            const Case cases[] = {
                { {}, L"none" },
                { { L"list", L"--name", L"Private workspace", L"--json" }, L"list" },
                { { L"launch", L"--id", Project().id, L"--timeout", L"42" }, L"launch" },
                { { L"--help" }, L"help" },
                { { L"list", L"--help" }, L"help" },
                { { L"launch", L"--help" }, L"help" },
                { { L"--version" }, L"version" },
                { { L"C:\\private\\document.txt", L"private argument" }, L"unknown" },
                { { std::wstring(L"launch\0private", 14) }, L"unknown" },
            };
            for (const auto& test : cases)
                Assert::AreEqual(std::wstring(test.category), std::wstring(WorkspacesCli::TelemetryCommandName(test.arguments)));
        }

        TEST_METHOD (TelemetryDoesNotInterpretSelectorValuesAsHelpOrCommands)
        {
            Assert::AreEqual(std::wstring(L"list"),
                             std::wstring(WorkspacesCli::TelemetryCommandName({ L"list", L"--name", L"--help" })));
            Assert::AreEqual(std::wstring(L"launch"),
                             std::wstring(WorkspacesCli::TelemetryCommandName({ L"launch", L"--name", L"list" })));
            Assert::AreEqual(std::wstring(L"unknown"),
                             std::wstring(WorkspacesCli::TelemetryCommandName({ L"private-value", L"launch" })));
        }

        TEST_METHOD (UserDisabledAndMalformedSettingsAreErrors)
        {
            Assert::ExpectException<WorkspacesCli::Error>([] { WorkspacesCli::CheckUserSetting(std::nullopt); });
            Assert::ExpectException<WorkspacesCli::Error>([] {
                WorkspacesCli::CheckUserSetting(json::JsonObject::Parse(LR"({"enabled":{"Workspaces":false}})"));
            });
            Assert::ExpectException<WorkspacesCli::Error>([] {
                WorkspacesCli::CheckUserSetting(json::JsonObject::Parse(LR"({"enabled":{"Workspaces":"yes"}})"));
            });
            WorkspacesCli::CheckUserSetting(json::JsonObject::Parse(LR"({"enabled":{"Workspaces":true}})"));
        }

        TEST_METHOD (ReadDistinguishesMissingAndMalformedFilesWithoutCreatingDefaults)
        {
            GUID guid{};
            CoCreateGuid(&guid);
            wchar_t id[40]{};
            StringFromGUID2(guid, id, ARRAYSIZE(id));
            auto file = std::filesystem::temp_directory_path() / (std::wstring(L"WorkspacesCliTest-") + id + L".json");
            Assert::IsFalse(WorkspacesCli::ReadJson(file).has_value());
            Assert::IsFalse(std::filesystem::exists(file));
            {
                std::ofstream stream(file);
                stream << "{invalid}";
            }
            try
            {
                Assert::ExpectException<WorkspacesCli::Error>([&] { WorkspacesCli::ReadJson(file); });
            }
            catch (...)
            {
                std::filesystem::remove(file);
                throw;
            }
            std::filesystem::remove(file);
        }

        TEST_METHOD (LaunchedWithoutArrangementConfirmationIsNotAnArrangementFailure)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus states(project);
            states.Update(project.apps[0], LaunchingState::Launched);
            int exitCode = 0;
            const auto result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode);
            const auto app = result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0);
            Assert::AreEqual(project.apps[0].id, std::wstring(app.GetNamedString(L"id")));
            Assert::AreEqual(std::wstring(L"launched"), std::wstring(app.GetNamedString(L"state")));
            Assert::AreEqual(std::wstring(L"The application launch succeeded, but window arrangement was not confirmed."),
                             std::wstring(app.GetNamedString(L"message")));
            Assert::IsFalse(app.HasKey(L"code"));
            Assert::IsFalse(app.HasKey(L"nativeError"));
            Assert::AreEqual(10, exitCode);
            Assert::AreEqual(std::wstring(L"partial"), std::wstring(result.GetNamedString(L"state")),
                             L"Launch progress without confirmed arrangement is incomplete, not wholly failed.");
        }

        TEST_METHOD (AggregateResultDistinguishesLaunchProgressFromNoProgress)
        {
            struct Case
            {
                LaunchingState first;
                LaunchingState second;
                const wchar_t* expected;
                int exitCode;
            };
            const Case cases[] = {
                { LaunchingState::Skipped, LaunchingState::Launched, L"partial", 10 },
                { LaunchingState::Launched, LaunchingState::Skipped, L"partial", 10 },
                { LaunchingState::Launched, LaunchingState::Launched, L"partial", 10 },
                { LaunchingState::Launched, LaunchingState::Failed, L"partial", 10 },
                { LaunchingState::Launched, LaunchingState::Canceled, L"partial", 10 },
                { LaunchingState::LaunchedAndMoved, LaunchingState::Skipped, L"partial", 10 },
                { LaunchingState::LaunchedAndMoved, LaunchingState::LaunchedAndMoved, L"completed", 0 },
                { LaunchingState::Skipped, LaunchingState::Skipped, L"failed", 10 },
                { LaunchingState::Failed, LaunchingState::Canceled, L"failed", 10 },
                { LaunchingState::Failed, LaunchingState::Failed, L"failed", 10 },
            };
            auto project = Project();
            project.apps[1].id = L"{682A3A9E-D18D-4DC6-B2AF-E6ABD92F42A9}";
            for (const auto& test : cases)
            {
                LaunchingStatus states(project);
                states.Update(project.apps[0], test.first);
                states.Update(project.apps[1], test.second);
                int exitCode = -1;
                const auto result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode);
                Assert::AreEqual(std::wstring(test.expected), std::wstring(result.GetNamedString(L"state")));
                Assert::AreEqual(test.exitCode, exitCode);
                Assert::IsFalse(result.HasKey(L"error"));
                Assert::AreEqual(2u, result.GetNamedObject(L"result").GetNamedArray(L"applications").Size());
            }
        }

        TEST_METHOD (MixedArrangedAndUnconfirmedApplicationsRemainPartial)
        {
            auto project = Project();
            project.apps[1].id = L"{682A3A9E-D18D-4DC6-B2AF-E6ABD92F42A9}";
            LaunchingStatus states(project);
            states.Update(project.apps[0], LaunchingState::Launched);
            states.Update(project.apps[1], LaunchingState::LaunchedAndMoved);
            int exitCode = 0;
            const auto result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode);
            const auto apps = result.GetNamedObject(L"result").GetNamedArray(L"applications");
            Assert::AreEqual(std::wstring(L"launched"), std::wstring(apps.GetObjectAt(0).GetNamedString(L"state")));
            Assert::IsTrue(apps.GetObjectAt(0).HasKey(L"message"));
            Assert::AreEqual(std::wstring(L"arranged"), std::wstring(apps.GetObjectAt(1).GetNamedString(L"state")));
            Assert::IsFalse(apps.GetObjectAt(1).HasKey(L"message"));
            Assert::AreEqual(std::wstring(L"partial"), std::wstring(result.GetNamedString(L"state")));
            Assert::AreEqual(10, exitCode);
        }

        TEST_METHOD (TerminalFailureIsNotSuccessfulArrangement)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus states(project);
            states.Update(project.apps[0], LaunchingState::Failed);
            Assert::IsTrue(states.AllLaunchedAndMoved());
            int exitCode = 0;
            auto result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode);
            Assert::AreEqual(10, exitCode);
            Assert::AreEqual(5u, result.Size());
            Assert::AreEqual(1.0, result.GetNamedNumber(L"schemaVersion"));
            Assert::AreEqual(std::wstring(L"launch"), std::wstring(result.GetNamedString(L"command")));
            Assert::AreEqual(std::wstring(L"failed"), std::wstring(result.GetNamedString(L"state")));
            Assert::AreEqual(std::wstring(L"arrangeFailed"),
                             std::wstring(result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0).GetNamedString(L"state")));
            result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode, { { project.apps[0].id, ERROR_FILE_NOT_FOUND } });
            Assert::AreEqual(std::wstring(L"launchFailed"),
                             std::wstring(result.GetNamedObject(L"result").GetNamedArray(L"applications").GetObjectAt(0).GetNamedString(L"state")));
            states.Update(project.apps[0], LaunchingState::LaunchedAndMoved);
            result = WorkspacesCli::LaunchResult(project, states.Get(), L"operation", exitCode);
            Assert::AreEqual(0, exitCode);
            Assert::AreEqual(std::wstring(L"completed"), std::wstring(result.GetNamedString(L"state")));
            Assert::AreEqual(0u, result.GetNamedArray(L"warnings").Size());
            Assert::AreEqual(std::wstring(L"unchanged"), std::wstring(result.GetNamedObject(L"result").GetNamedString(L"persistenceStatus")));
        }

        TEST_METHOD (StatusSnapshotDoesNotAliasLiveState)
        {
            auto project = Project();
            project.apps.resize(1);
            LaunchingStatus states(project);
            const auto snapshot = states.Get();
            states.Update(project.apps[0], LaunchingState::Failed);
            Assert::IsTrue(snapshot.begin()->second.state == LaunchingState::Waiting);
            Assert::IsTrue(states.Get().begin()->second.state == LaunchingState::Failed);
        }

        TEST_METHOD (BoundedMalformedArgumentCorpusIsRejectedWithoutSideEffects)
        {
            const std::wstring alphabet = L"{}-0123456789abcdefXYZ \t\u8bb0";
            for (size_t length = 0; length < 256; ++length)
            {
                std::wstring value;
                for (size_t i = 0; i < length; ++i)
                    value += alphabet[(i * 17 + length) % alphabet.size()];
                bool rejected = false;
                try
                {
                    WorkspacesCli::Parse({ L"launch", L"--id", value, L"--timeout", L"1" });
                }
                catch (const WorkspacesCli::Error& error)
                {
                    Assert::AreEqual(2, error.exitCode);
                    rejected = true;
                }
                Assert::IsTrue(rejected);
            }
        }
    };
}
