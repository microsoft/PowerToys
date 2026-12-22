// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "MaintenanceContract.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.Lifecycle\StorageInitialization.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.Lifecycle\ProfileCleanup.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.Lifecycle\ArtifactCleanup.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.Setup\SourceCleanup.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.Common\UpdatePayloadCleanup.h"
#include "..\..\..\src\common\ProtectedStorage\ProtectedStorage.MsiAction\PayloadCleanup.h"
#include <commctrl.h>
#include <IBootstrapperApplication.h>
#include <BAFunctions.h>
#include <IBAFunctions.h>
#include <BalBaseBAFunctionsProc.h>
#include "..\..\PowerToysSetupVNext\SilentFilesInUseBA\SilentFilesInUseBAFunctions.h"
#include <functional>
#include <cstddef>
#include <iterator>
#include <random>

std::optional<int> RunProfileCleanupLiveTests(int argc, wchar_t** argv);
unsigned RunArtifactCleanupTests();
std::optional<int> RunArtifactCleanupLiveTests(int argc, wchar_t** argv);

namespace
{
    using namespace PowerToysProtectedStorage;
    using namespace PowerToysProtectedStorage::Maintenance;
    unsigned checks = 0;
    void Expect(bool condition, const char* message)
    {
        ++checks;
        if (!condition) throw std::runtime_error(message);
    }
    void Reject(const std::function<void()>& operation)
    {
        ++checks;
        try { operation(); }
        catch (const failure&) { return; }
        throw std::runtime_error("unsafe input accepted");
    }

    class LoggingBootstrapperEngine : public IBootstrapperEngine
    {
    public:
        std::vector<std::wstring> messages;
        LONGLONG perUser = 1;
        LONGLONG action = BOOTSTRAPPER_ACTION_UNKNOWN;
        HRESULT variableResult = S_OK;
        unsigned actionReads = 0;

        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** value) override
        {
            if (!value) return E_POINTER;
            *value = nullptr;
            if (!IsEqualIID(id, __uuidof(IUnknown)) && !IsEqualIID(id, __uuidof(IBootstrapperEngine)))
                return E_NOINTERFACE;
            *value = static_cast<IBootstrapperEngine*>(this);
            AddRef();
            return S_OK;
        }
        ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&references); }
        ULONG STDMETHODCALLTYPE Release() override { return InterlockedDecrement(&references); }
        HRESULT STDMETHODCALLTYPE Log(BOOTSTRAPPER_LOG_LEVEL, LPCWSTR message) override
        {
            messages.emplace_back(message);
            return S_OK;
        }
        HRESULT STDMETHODCALLTYPE GetPackageCount(DWORD*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE GetVariableNumeric(LPCWSTR name, LONGLONG* value) override
        {
            if (std::wstring_view(name) == L"WixBundleAction")
            {
                ++actionReads;
                if (FAILED(variableResult)) return variableResult;
                *value = action;
                return S_OK;
            }
            if (std::wstring_view(name) == L"ProtectedStoragePerUserBundle")
            {
                if (FAILED(variableResult)) return variableResult;
                *value = perUser;
                return S_OK;
            }
            return E_NOTIMPL;
        }
        HRESULT STDMETHODCALLTYPE GetVariableString(LPCWSTR, LPWSTR, SIZE_T*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE GetVariableVersion(LPCWSTR, LPWSTR, SIZE_T*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE FormatString(LPCWSTR, LPWSTR, SIZE_T*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE EscapeString(LPCWSTR, LPWSTR, SIZE_T*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE EvaluateCondition(LPCWSTR, BOOL*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SendEmbeddedError(DWORD, LPCWSTR, DWORD, int*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SendEmbeddedProgress(DWORD, DWORD, int*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetUpdate(LPCWSTR, LPCWSTR, DWORD64, BOOTSTRAPPER_UPDATE_HASH_TYPE, LPCWSTR, LPCWSTR) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetLocalSource(LPCWSTR, LPCWSTR, LPCWSTR) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetDownloadSource(LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetVariableNumeric(LPCWSTR, LONGLONG) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetVariableString(LPCWSTR, LPCWSTR, BOOL) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetVariableVersion(LPCWSTR, LPCWSTR) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE CloseSplashScreen() override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE Detect(HWND) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE Plan(BOOTSTRAPPER_ACTION) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE Elevate(HWND) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE Apply(HWND) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE Quit(DWORD) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE LaunchApprovedExe(HWND, LPCWSTR, LPCWSTR, DWORD) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE SetUpdateSource(LPCWSTR, LPCWSTR) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE CompareVersions(LPCWSTR, LPCWSTR, int*) override { return E_NOTIMPL; }
        HRESULT STDMETHODCALLTYPE GetRelatedBundleVariable(LPCWSTR, LPCWSTR, LPWSTR, SIZE_T*) override { return E_NOTIMPL; }

    private:
        LONG references = 1;
    };

    void BootstrapperPlanTests()
    {
        using Plan = std::pair<BOOTSTRAPPER_ACTION, HRESULT>;
        const auto run = [&](LONGLONG perUser, BOOTSTRAPPER_RELATION_TYPE relation, const std::vector<Plan>& plans,
                             HRESULT execution, unsigned expected, HRESULT variables = S_OK) {
            LoggingBootstrapperEngine engine;
            engine.perUser = perUser;
            engine.variableResult = variables;
            BalInitialize(&engine);
            struct cleanup { ~cleanup() { BalUninitialize(); } } reset;
            unsigned removals = 0;
            // Only the side-effecting remover is substituted; callbacks and SDK dispatch are production code.
            CSilentFilesInUseBAFunctions callbacks(nullptr, [&] { ++removals; });
            BOOTSTRAPPER_COMMAND command{};
            command.relationType = relation;
            Expect(SUCCEEDED(callbacks.OnCreate(&engine, &command)), "initialize plan callback fixture");
            auto* context = static_cast<IBAFunctions*>(&callbacks);
            for (const auto& [action, result] : plans)
            {
                const auto reads = engine.actionReads;
                BA_ONPLANBEGIN_ARGS begin{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION, 1 };
                BA_ONPLANBEGIN_RESULTS beginResult{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION, FALSE };
                Expect(SUCCEEDED(BalBaseBAFunctionsProc(BA_FUNCTIONS_MESSAGE_ONPLANBEGIN, &begin, &beginResult, context)),
                    "dispatch PlanBegin");
                Expect(engine.actionReads == reads, "PlanBegin read a stale action before WiX published the new plan");
                engine.action = action;
                BA_ONPLANCOMPLETE_ARGS complete{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION, result };
                BA_ONPLANCOMPLETE_RESULTS completeResult{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION };
                Expect(SUCCEEDED(BalBaseBAFunctionsProc(BA_FUNCTIONS_MESSAGE_ONPLANCOMPLETE, &complete, &completeResult, context)),
                    "dispatch PlanComplete");
            }
            BA_ONEXECUTECOMPLETE_ARGS complete{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION, execution };
            BA_ONEXECUTECOMPLETE_RESULTS result{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION };
            Expect(SUCCEEDED(BalBaseBAFunctionsProc(BA_FUNCTIONS_MESSAGE_ONEXECUTECOMPLETE, &complete, &result, context)),
                "dispatch planned ExecuteComplete");
            Expect(removals == expected, "owner cleanup count does not match the completed plan and execution");
            Expect(SUCCEEDED(BalBaseBAFunctionsProc(BA_FUNCTIONS_MESSAGE_ONEXECUTECOMPLETE, &complete, &result, context)),
                "dispatch duplicate ExecuteComplete");
            Expect(removals == expected, "owner cleanup must not run twice");
        };
        run(1, BOOTSTRAPPER_RELATION_NONE, { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK } }, S_OK, 1);
        run(0, BOOTSTRAPPER_RELATION_NONE, { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK } }, S_OK, 0);
        run(1, BOOTSTRAPPER_RELATION_UPGRADE, { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK } }, S_OK, 0);
        for (const auto action : { BOOTSTRAPPER_ACTION_INSTALL, BOOTSTRAPPER_ACTION_MODIFY, BOOTSTRAPPER_ACTION_REPAIR })
            run(1, BOOTSTRAPPER_RELATION_NONE, { { action, S_OK } }, S_OK, 0);
        run(1, BOOTSTRAPPER_RELATION_NONE, { { BOOTSTRAPPER_ACTION_UNINSTALL, E_ABORT } }, S_OK, 0);
        run(1, BOOTSTRAPPER_RELATION_NONE, { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK } }, E_FAIL, 0);
        run(1, BOOTSTRAPPER_RELATION_NONE, { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK } }, S_OK, 0, E_FAIL);
        run(1, BOOTSTRAPPER_RELATION_NONE,
            { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK }, { BOOTSTRAPPER_ACTION_INSTALL, S_OK } }, S_OK, 0);
        run(1, BOOTSTRAPPER_RELATION_NONE,
            { { BOOTSTRAPPER_ACTION_UNINSTALL, S_OK }, { BOOTSTRAPPER_ACTION_UNINSTALL, E_ABORT } }, S_OK, 0);
    }

    void BootstrapperCallbackTests()
    {
        LoggingBootstrapperEngine engine;
        const auto path = std::filesystem::path(product::module_path()).parent_path() / L"SilentFilesInUseBAFunction.dll";
        struct library
        {
            HMODULE value;
            ~library() { if (value) FreeLibrary(value); }
        } module{ LoadLibraryExW(path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32) };
        check(module.value != nullptr, "load actual bootstrapper functions DLL");
        const auto create = reinterpret_cast<PFN_BA_FUNCTIONS_CREATE>(GetProcAddress(module.value, "BAFunctionsCreate"));
        const auto destroy = reinterpret_cast<PFN_BA_FUNCTIONS_DESTROY>(GetProcAddress(module.value, "BAFunctionsDestroy"));
        Expect(create && destroy, "bootstrapper exports");
        BA_FUNCTIONS_CREATE_RESULTS callbacks{};
        callbacks.cbSize = sizeof(callbacks);
        struct cleanup
        {
            BA_FUNCTIONS_CREATE_RESULTS& callbacks;
            PFN_BA_FUNCTIONS_DESTROY destroy;
            ~cleanup()
            {
                if (callbacks.pvBAFunctionsProcContext)
                    static_cast<IBAFunctions*>(callbacks.pvBAFunctionsProcContext)->Release();
                BA_FUNCTIONS_DESTROY_ARGS args{};
                args.cbSize = sizeof(args);
                BA_FUNCTIONS_DESTROY_RESULTS results{};
                results.cbSize = sizeof(results);
                destroy(&args, &results);
            }
        } release{ callbacks, destroy };
        BOOTSTRAPPER_COMMAND command{};
        command.relationType = BOOTSTRAPPER_RELATION_NONE;
        BA_FUNCTIONS_CREATE_ARGS createArgs{};
        createArgs.cbSize = sizeof(createArgs);
        createArgs.pEngine = &engine;
        createArgs.pCommand = &command;
        Expect(SUCCEEDED(create(&createArgs, &callbacks)), "create actual bootstrapper functions");
        Expect(callbacks.pfnBAFunctionsProc && callbacks.pvBAFunctionsProcContext, "WiX dispatch entry point");

        // Never dispatch PlanBegin: exercise the real callback without arming installed-owner removal.
        for (const HRESULT status : { S_OK, E_FAIL })
        {
            engine.messages.clear();
            BA_ONEXECUTECOMPLETE_ARGS args{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION, status };
            BA_ONEXECUTECOMPLETE_RESULTS results{ WIX_5_BOOTSTRAPPER_APPLICATION_API_VERSION };
            Expect(SUCCEEDED(callbacks.pfnBAFunctionsProc(BA_FUNCTIONS_MESSAGE_ONEXECUTECOMPLETE, &args, &results,
                callbacks.pvBAFunctionsProcContext)), "WiX ExecuteComplete dispatch result");
            std::wostringstream expected;
            expected << L"hrStatus=0x" << std::hex << static_cast<unsigned long>(status);
            Expect(std::count_if(engine.messages.begin(), engine.messages.end(), [&](const auto& message) {
                return message.find(L"Running execute complete BA function.") != std::wstring::npos &&
                    message.find(expected.str()) != std::wstring::npos;
            }) == 1, "WiX ExecuteComplete was not dispatched to the product callback");
        }
    }

    void ParserTests()
    {
        Expect(Parse({ L"remove" }).removal == RemovalMode::KeepData, "production default must retain data");
        Expect(Parse({ L"remove", L"--purge-data", L"--json" }).removal == RemovalMode::PurgeData, "explicit purge");
        Expect(Parse({ L"repair", L"--authorize-repair" }).authorizeRepair, "explicit repair authorization");
        Expect(Parse({ L"sync", L"--json" }).verb == L"sync", "background sync verb");
        Reject([] { (void)Parse({ L"sync", L"--authorize-repair" }); });
        Reject([] { (void)Parse({ L"sync", L"--purge-data" }); });
        Expect(Parse({ L"retry", L"0123456789abcdef0123456789abcdef" }).operation.size() == 32, "opaque retry ID");
        for (const auto& args : std::vector<std::vector<std::wstring>>{
            {}, {L"--owner", L"S-1-5-18"}, {L"install"}, {L"ensure", L"--purge-data"},
            {L"remove", L"--purge-data", L"--keep-data"}, {L"retry"}, {L"retry", L"..\\other"},
            {L"inspect", L"--json", L"--json"}, {L"upgrade", L"--authorize-repair"}, {L"machine-remove"},
            {L"ensure", L"--msi", L"arbitrary.msi"}, {L"remove", L"--keep-data", L"--keep-data"}})
            Reject([&] { (void)Parse(args); });
        Expect(ReleaseNumber(L"255.255.65535") == 0xffffffff, "maximum MSI version");
        for (const auto* version : { L"256.0.0", L"0.256.0", L"0.0.65536", L"1.2.3.4", L"-1.2.3", L"1.2.3 trailing",
             L"+1.2.3", L"01.2.3", L" 1.2.3" })
            Reject([&] { (void)ReleaseNumber(version); });

        // Pre-UAC retained-store minimum-release floor checks.
        const auto floorDir = std::filesystem::current_path() / (L"RetainedFloorTests-" + setup::unique_id());
        std::filesystem::create_directory(floorDir);
        struct RemoveFloorDir { std::filesystem::path dir; ~RemoveFloorDir() { std::error_code e; std::filesystem::remove_all(dir, e); } } removeFloorDir{ floorDir };
        std::wstring required;
        RequireNotBelowRetainedFloor(floorDir, L"0.101.6019", required);
        Expect(required.empty(), "absent floor leaves required version empty");
        product::write_new_text(floorDir / L"minimum-reinstall-release", L"0.101.6020");
        RequireNotBelowRetainedFloor(floorDir, L"0.101.6020", required);
        RequireNotBelowRetainedFloor(floorDir, L"0.101.6021", required);
        Expect(required.empty(), "matching or newer release passes retained floor");
        bool rejectedDowngrade = false;
        try
        {
            RequireNotBelowRetainedFloor(floorDir, L"0.101.6019", required);
        }
        catch (const failure& err)
        {
            rejectedDowngrade = err.code == ERROR_PRODUCT_VERSION;
        }
        Expect(rejectedDowngrade && required == L"0.101.6020", "older release fails pre-UAC with ERROR_PRODUCT_VERSION and required version");
        std::filesystem::remove(floorDir / L"minimum-reinstall-release");
        product::write_new_text(floorDir / L"minimum-reinstall-release", L"not-a-version");
        Reject([&] { std::wstring bad; RequireNotBelowRetainedFloor(floorDir, L"0.101.6021", bad); });
    }

    void OwnerTests()
    {
        const OwnerBinding request{ 42, 123456, L"0123456789abcdef0123456789abcdef", L"S-1-5-21-1-2-3-1001", L"remove" };
        ValidateOwnerBinding(request, request);
        for (int field = 0; field < 5; ++field)
        {
            auto changed = request;
            if (field == 0) ++changed.pid;
            if (field == 1) ++changed.birth;
            if (field == 2) changed.nonce[0] = L'f';
            if (field == 3) changed.owner = L"S-1-5-21-1-2-3-1002";
            if (field == 4) changed.verb = L"purge";
            Reject([&] { ValidateOwnerBinding(request, changed); });
        }
        for (const auto* sid : { L"S-1-5-18", L"S-1-5-80-1-2-3-4-5", L"S-1-5-32-544", L"..\\SID", L"S-1-5-21-01-2-3-1001" })
            Reject([&] { (void)canonical_owner(sid); });
        Expect(canonical_owner(L"S-1-12-1-1-2-3-4") == L"S-1-12-1-1-2-3-4", "Entra owner");
        const auto ready = setup::event_name(request.pid, request.birth, request.nonce, L"remove-ready");
        Expect(ready != setup::event_name(request.pid, request.birth + 1, request.nonce, L"remove-ready"), "birth-bound rendezvous");
        Expect(ready != setup::event_name(request.pid, request.birth, request.nonce, L"purge-ready"), "verb-bound rendezvous");
    }

    void StateTests()
    {
        auto keep = PlanRemoval(RemovalMode::KeepData);
        Expect(keep.removeService && keep.removeCode && !keep.removeData && keep.preserveInventory, "keep removal plan");
        auto purge = PlanRemoval(RemovalMode::PurgeData);
        Expect(purge.removeData && purge.preserveInventory && purge.suppressLegacyImport, "purge suppression tombstone");
        const std::wstring id = L"0123456789abcdef0123456789abcdef";
        ValidateRemovalReceipt(id, RemovalMode::KeepData, id, L"keep");
        Reject([&] { ValidateRemovalReceipt(id, RemovalMode::PurgeData, id, L"keep"); });
        Reject([&] { ValidateRemovalReceipt(id, RemovalMode::KeepData, L"ffffffffffffffffffffffffffffffff", L"keep"); });
        Expect(KnownTerminalPhase("committed") && KnownTerminalPhase("rolled_back") && KnownTerminalPhase("unchanged"), "known terminal decisions");
        for (const auto* phase : { "absent", "prepared", "preparing", "recovery_required", "", "unknown" })
            Expect(!KnownTerminalPhase(phase), "unknown decision must not become success");
        Expect(MayRetryMsi(1618) && !MayRetryMsi(1603) && !MayRetryMsi(WAIT_TIMEOUT), "known busy is retryable; unknown commit is not");
        Expect(std::wstring(RetryClass(3010)) == L"RetryAfterRestart", "3010 preserved");
        Expect(std::wstring(RetryClass(1603)) == L"InspectUnknownOutcome", "MSI failed commit reconciliation");
        Expect(TryTerminalCleanup("committed", [] {}), "committed cleanup succeeds");
        Expect(!TryTerminalCleanup("committed", [] { throw std::runtime_error("sharing violation"); }),
            "cleanup failure cannot roll back a known commit");
        bool cleanupRan = false;
        Reject([&] { (void)TryTerminalCleanup("recovery_required", [&] { cleanupRan = true; }); });
        Expect(!cleanupRan, "unknown commit preserves recovery materials");
        Expect(ResultJson(id, L"Removed", 3010, true, true).find(L"\"dataRetained\":true") != std::wstring::npos, "structured retained result");
        const auto diagnosticsOnly = ResultJson(id, L"Ready", 0, false, false, {}, {}, true);
        Expect(diagnosticsOnly.find(L"\"diagnosticsRetained\":true") != std::wstring::npos &&
            diagnosticsOnly.find(L"\"cleanupPending\":false") != std::wstring::npos,
            "retained authorization evidence is not a cleanup failure");
        Reject([] { (void)JsonEscape(L"bad\nstate"); });
        Expect(PlanSync(0, false, false, 0, 20, false) == SyncPlan::Absent, "sync absent is a no-op");
        Expect(PlanSync(1, true, false, 20, 20, true) == SyncPlan::VerifyCurrent, "same release only inspects");
        Expect(PlanSync(1, true, false, 19, 20, false) == SyncPlan::Upgrade, "older release uses MSI");
        Reject([] { (void)PlanSync(0, true, false, 0, 20, false); });
        Reject([] { (void)PlanSync(1, false, false, 20, 20, true); });
        Reject([] { (void)PlanSync(0, false, true, 0, 20, false); });
        Reject([] { (void)PlanSync(1, true, true, 20, 20, true); });
        Reject([] { (void)PlanSync(2, true, false, 20, 20, true); });
        Reject([] { (void)PlanSync(1, true, false, 21, 20, false); });
        Reject([] { (void)PlanSync(1, true, false, 20, 20, false); });
        RequireMachineKeepData({ L"machine-remove", L"--keep-data" });
        Reject([] { RequireMachineKeepData({ L"machine-remove", L"--purge-data" }); });
        Reject([] { RequireMachineKeepData({ L"machine-remove", L"--keep-data", L"--owner", L"S-1-5-18" }); });
        Reject([] { RequireMachineKeepData({ L"machine-remove" }); });
        MachineOwnerResult residual;
        residual.owner = L"S-1-5-21-1-2-3-1001";
        residual.serviceStopped = true;
        residual.serviceRemoved = true;
        residual.codeRemoved = true;
        Expect(!residual.Complete(), "offline registration is a residual even after runtime removal");
        Expect(residual.Json().find(L"owner-context-msi-reconciliation") != std::wstring::npos, "offline registration is visible");
        Expect(residual.Json().find(L"running-or-unverified-instance") == std::wstring::npos, "stopped service is not reported running");
        residual.msiRegistrationRemoved = true;
        residual.profileRemoved = true;
        Expect(residual.Complete(), "all observed runtime resources removed");
        residual.nativeErrors.push_back(ERROR_ACCESS_DENIED);
        Expect(!residual.Complete(), "native inspection errors prevent full-clean claims");
        using NativeValue = PowerToys::ProtectedStorage::Value;
        NativeValue::Object healthy{
            { "protocolMajor", uint64_t{ 1 } }, { "protocolMinor", uint64_t{ 0 } },
            { "version", "1.2.3.0" }, { "healthy", true }, { "workerReady", true },
            { "dataRecoveryRequired", false }, { "hasUnresolvedTransaction", false },
            { "maintenance", false }, { "phase", "committed" } };
        RequireHealthyControlStatus(NativeValue(healthy), "1.2.3.0");
        Expect(true, "authoritative healthy current instance accepted");
        for (const auto* flag : { "healthy", "workerReady", "dataRecoveryRequired", "hasUnresolvedTransaction", "maintenance" })
        {
            auto unhealthy = healthy;
            unhealthy.at(flag) = !unhealthy.at(flag).Boolean();
            Reject([&] { RequireHealthyControlStatus(NativeValue(unhealthy), "1.2.3.0"); });
        }
        auto unknown = healthy;
        unknown.at("phase") = "prepared";
        Reject([&] { RequireHealthyControlStatus(NativeValue(unknown), "1.2.3.0"); });
        unknown.erase("healthy");
        Reject([&] { RequireHealthyControlStatus(NativeValue(unknown), "1.2.3.0"); });
        Reject([&] { RequireHealthyControlStatus(NativeValue(healthy), "1.2.4.0"); });
    }

    void FileTests()
    {
        const auto root = std::filesystem::current_path() / (L"InstallerTest-" + setup::unique_id());
        std::filesystem::create_directory(root);
        struct cleanup { std::filesystem::path path; ~cleanup() { std::error_code error; std::filesystem::remove_all(path, error); } } remove{ root };
        product::write_new(root / L"record", { 'i', 'n', 'i', 't' });
        Reject([&] { product::write_new(root / L"record", {}); });
        {
            handle file(CreateFileW((root / L"record").c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
            Expect(ReadLocked(file.value) == std::vector<BYTE>({ 'i', 'n', 'i', 't' }), "immutable retained record");
            Reject([&] { (void)ReadLocked(file.value, 2); });
        }
        check(CreateHardLinkW((root / L"alias").c_str(), (root / L"record").c_str(), nullptr) != FALSE, "test hardlink");
        handle linked(CreateFileW((root / L"record").c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
        Reject([&] { (void)ReadLocked(linked.value); });
        Reject([&] { VerifySignedFile(root / L"record"); });
        handle ownImage(CreateFileW(product::module_path().c_str(), GENERIC_READ | GENERIC_EXECUTE, FILE_SHARE_READ,
            nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
        check(ownImage.value != INVALID_HANDLE_VALUE, "open actual test process image");
        VerifyMappedImage(GetCurrentProcess(), ownImage.value);
        Expect(true, "actual process image mapping accepted");
        const auto copiedImage = root / L"identical-copy.exe";
        check(CopyFileW(product::module_path().c_str(), copiedImage.c_str(), TRUE) != FALSE, "copy image identity fixture");
        handle copy(CreateFileW(copiedImage.c_str(), GENERIC_READ | GENERIC_EXECUTE, FILE_SHARE_READ,
            nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
        check(copy.value != INVALID_HANDLE_VALUE, "open identical image copy");
        Reject([&] { VerifyMappedImage(GetCurrentProcess(), copy.value); });
    }

    void LoaderPolicyTests()
    {
        initialize_process_security();
        const auto base = reinterpret_cast<const BYTE*>(GetModuleHandleW(nullptr));
        const auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
        const auto headers = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
        const auto& directory = headers->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_LOAD_CONFIG];
        Expect(directory.VirtualAddress != 0 &&
            directory.Size >= offsetof(IMAGE_LOAD_CONFIG_DIRECTORY, DependentLoadFlags) + sizeof(WORD),
            "helper loader policy exists before entry point");
        const auto configuration = reinterpret_cast<const IMAGE_LOAD_CONFIG_DIRECTORY*>(base + directory.VirtualAddress);
        Expect(configuration->DependentLoadFlags == LOAD_LIBRARY_SEARCH_SYSTEM32, "helper static dependencies are System32-only");
    }

    void PayloadCleanupTests()
    {
        ULONGLONG now = 0;
        unsigned attempts = 0;
        RetryPayloadCleanup([&] {
            if (++attempts < 3) throw failure("retained proof handle", ERROR_SHARING_VIOLATION);
        }, [&] { return now; }, [&](DWORD delay) { now += delay; }, 1000);
        Expect(attempts == 3 && now == 100, "sharing violations get bounded retry");
        now = 0;
        attempts = 0;
        const bool cleaned = TryTerminalCleanup("committed", [&] {
            RetryPayloadCleanup([&] {
                ++attempts;
                throw failure("busy ACL/filter", ERROR_ACCESS_DENIED);
            }, [&] { return now; }, [&](DWORD delay) { now += delay; }, 100);
        });
        Expect(!cleaned && now == 100 && attempts == 3, "exhausted cleanup is pending, not rollback");
        now = 0;
        Reject([&] {
            RetryPayloadCleanup([] { throw failure("unsafe reparse point", ERROR_INVALID_DATA); },
                [&] { return now; }, [&](DWORD delay) { now += delay; }, 1000);
        });
        Expect(now == 0, "unsafe cleanup paths are not retried");

        const auto parent = std::filesystem::current_path() / (L"PayloadCleanupTest-" + setup::unique_id());
        const auto stage = parent / L"Stage";
        std::filesystem::create_directories(stage);
        struct cleanup
        {
            std::filesystem::path path;
            ~cleanup() { std::error_code error; std::filesystem::remove_all(path, error); }
        } remove{ parent };
        for (const auto* leaf : { L"Bootstrap.exe", L"Runtime.exe", L"manifest.txt", L"manifest.p7s",
                                 L"ClientCatalog.json", L"ClientCatalog.p7s" })
            product::write_new(stage / leaf, { 'f', 'i', 'x', 't', 'u', 'r', 'e' });
        handle proof(CreateFileW(stage.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE,
            nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr));
        check(proof.value != INVALID_HANDLE_VALUE, "hold cleanup proof fixture");
        handle payloadProof(CreateFileW((stage / L"Bootstrap.exe").c_str(), GENERIC_READ, FILE_SHARE_READ,
            nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
        check(payloadProof.value != INVALID_HANDLE_VALUE, "hold signed payload proof fixture");
        Reject([&] { CleanupPayloadStage(stage, 0); });
        Expect(std::filesystem::exists(stage / L"Bootstrap.exe"), "payload proof pin prevents cleanup before release");
        CloseHandle(payloadProof.value);
        payloadProof.value = nullptr;
        CloseHandle(proof.value);
        proof.value = nullptr;
        CleanupPayloadStage(stage);
        Expect(!std::filesystem::exists(stage), "cleanup succeeds after proof handle release");
        CleanupPayloadStage(stage);
        Expect(!std::filesystem::exists(stage), "completed cleanup is idempotent");
    }

    void ProfileCleanupTests()
    {
        namespace profile = PowerToysProtectedStorage::ProfileCleanup;
        const std::wstring owner = L"S-1-5-21-1-2-3-1001";
        const auto service = product::service_name(owner);
        const std::wstring operation(32, L'A'), newer(32, L'B');
        profile::ValidateLeaf(service, service);
        profile::ValidateLeaf(service + L".000", service);
        for (const auto& leaf : { L"..", L"..\\owner", L"Administrator", L"OtherService", L"" })
            Reject([&] { profile::ValidateLeaf(leaf, service); });
        Reject([&] { profile::ValidateLeaf(service + L".000\\..", service); });
        Reject([&] { (void)profile::Inspect(owner, service); });
        Reject([&] { (void)profile::Inspect(L"S-1-5-18", service); });
        Reject([&] { (void)profile::Inspect(L"S-1-5-19", service); });
        const profile::Profile original{ L"S-1-5-80-1-2-3-4-5", service, 17, 42 };
        auto recreated = original;
        ++recreated.file;
        Expect(!profile::SameProfile(original, recreated), "same SID must not authorize a recreated profile directory");
        recreated = original;
        ++recreated.volume;
        Expect(!profile::SameProfile(original, recreated), "different volume refuses profile cleanup");
        recreated = original;
        recreated.leaf += L".000";
        Expect(!profile::SameProfile(original, recreated), "changed registered profile path refuses cleanup");
        Expect(profile::OwnsRequest(operation, operation, false, false, false), "current removed instance authorizes cleanup");
        Expect(!profile::OwnsRequest(operation, newer, false, false, false), "superseded cleanup operation cannot delete a profile");
        Expect(!profile::OwnsRequest(operation, operation, true, false, false), "active instance blocks cleanup");
        Expect(!profile::OwnsRequest(operation, operation, false, true, false), "pending installation blocks cleanup");
        Expect(!profile::OwnsRequest(operation, operation, false, false, true), "existing service blocks cleanup");
        ULONGLONG now = 0;
        unsigned attempts = 0;
        const auto freed = profile::Retry([&] { return ++attempts < 3 ? ERROR_SHARING_VIOLATION : ERROR_SUCCESS; },
            [&] { return now; }, [&](DWORD delay) { now += delay; }, 1000);
        Expect(freed == ERROR_SUCCESS && attempts == 3 && now == 500, "profile cleanup retries a released sharing violation");
        now = 0;
        attempts = 0;
        const auto busy = profile::Retry([&] { ++attempts; return ERROR_BUSY; },
            [&] { return now; }, [&](DWORD delay) { now += delay; }, 500);
        Expect(busy == ERROR_BUSY && now == 500 && attempts == 3, "loaded-profile retries have a bounded deadline");
        now = 0;
        const auto denied = profile::Retry([] { return ERROR_ACCESS_DENIED; },
            [&] { return now; }, [&](DWORD delay) { now += delay; }, 500);
        Expect(denied == ERROR_ACCESS_DENIED && !now, "access denial retains its real code without busy-looping");
        Reject([&] { (void)profile::TaskCommand(L"C:\\unsafe%PATH%\\stage", owner, operation); });
        Reject([&] { (void)profile::TaskCommand(L"C:\\unsafe&command\\stage", owner, operation); });
        Reject([&] { (void)profile::TaskCommand(L"C:\\safe\\stage", owner + L" & whoami", operation); });
        Reject([&] { (void)profile::TaskCommand(L"C:\\safe\\stage", owner, operation + L"&"); });
    }

    void ParserFuzzTests()
    {
        std::mt19937 random(0x50545053);
        for (unsigned sample = 0; sample < 2000; ++sample)
        {
            std::wstring value;
            for (unsigned count = random() % 96; count; --count)
                value.push_back(static_cast<wchar_t>(random() % 128));
            try { (void)Parse({ L"retry", value }); }
            catch (const failure&) { ++checks; }
            try { (void)canonical_owner(value); }
            catch (const failure&) { ++checks; }
            try { ProfileCleanup::ValidateLeaf(value, L"PowerToysProtectedStorage_S-1-5-21-1-2-3-1001"); }
            catch (const failure&) { ++checks; }
        }
    }

    void StorageIndexTests()
    {
        namespace provisioning = PowerToysProtectedStorage::Provisioning;
        namespace native = PowerToys::ProtectedStorage;
        using provisioning::IndexPlan;
        Expect(provisioning::PlanIndex(false, false, false, false) == IndexPlan::SeedNewDirectory, "brand-new store seeds once");
        Expect(provisioning::PlanIndex(true, true, true, false) == IndexPlan::PreserveExisting, "retained store preserves index");
        Expect(provisioning::PlanIndex(false, false, true, true) == IndexPlan::SeedNewDirectory, "explicit purge permits a new empty store");
        Reject([] { (void)provisioning::PlanIndex(false, true, true, false); });
        Reject([] { (void)provisioning::PlanIndex(false, true, true, true); });
        Reject([] { (void)provisioning::PlanIndex(false, false, true, false); });
        const auto initial = provisioning::InitialIndex("00112233-4455-6677-8899-AABBCCDDEEFF");
        provisioning::ValidateIndex(initial);
        const auto initialValue = native::Value::Parse(initial);
        Expect(initialValue.At("epoch").Text() == "00112233-4455-6677-8899-aabbccddeeff", "seed epoch is canonical");
        Expect(initialValue.At("targets").At("workspaces.repository").At("sequence").Text() == "0", "fresh sequence");
        Expect(initialValue.At("targets").At("workspaces.repository").At("receipts").Items().empty(), "fresh receipts");
        Reject([] { provisioning::ValidateIndex("{}"); });
        Reject([] { provisioning::ValidateIndex("{bad"); });

        const auto root = std::filesystem::current_path() / (L"StorageIndexTest-" + setup::unique_id());
        std::filesystem::create_directory(root);
        struct cleanup
        {
            std::filesystem::path path;
            ~cleanup() { std::error_code error; std::filesystem::remove_all(path, error); }
        } remove{ root };
        const std::wstring owner = L"S-1-5-21-1-2-3-1001";
        product::write_new_text(root / L"purged", L"format=1\nowner=" + owner + L"\nmode=purge\n");
        Expect(!provisioning::HasPurgeRecreationTicket(root, owner), "historical purge marker does not authorize a new epoch");
        Reject([&] { (void)provisioning::PlanIndex(false, false, true, provisioning::HasPurgeRecreationTicket(root, owner)); });
        const auto ticket = ToUtf8(L"format=1\nowner=" + owner + L"\nmode=purge\n");
        product::write_new(root / L"purge-recreation.ticket", std::vector<BYTE>(ticket.begin(), ticket.end()),
            L"O:" + actor_sid() + L"D:P(A;;FA;;;SY)(A;;FA;;;WD)");
        Reject([&] { (void)provisioning::HasPurgeRecreationTicket(root, owner); });
        std::filesystem::remove(root / L"purge-recreation.ticket");
        const auto read = [&] {
            std::ifstream file(root / L"storage.index", std::ios::binary);
            return std::string(std::istreambuf_iterator<char>(file), {});
        };
        const auto write = [&](const std::string& text) {
            std::ofstream file(root / L"storage.index", std::ios::binary | std::ios::trunc);
            file << text;
            if (!file) throw std::runtime_error("write index fixture");
        };
        provisioning::EnsureIndex(root, IndexPlan::SeedNewDirectory);
        const auto seeded = read();
        provisioning::EnsureIndex(root, IndexPlan::PreserveExisting);
        Expect(read() == seeded, "ordinary reattachment preserves initial index byte-for-byte");
        Reject([&] { provisioning::EnsureIndex(root, IndexPlan::SeedNewDirectory); });
        Expect(read() == seeded, "seed cannot replace an existing index");

        auto initialized = native::Value::Parse(seeded);
        auto& targets = std::get<native::Value::Object>(std::get<native::Value::Object>(initialized.data).at("targets").data);
        auto& repository = std::get<native::Value::Object>(targets.at("workspaces.repository").data);
        const std::string operation = "11112233-4455-6677-8899-aabbccddeeff";
        repository["sequence"] = "1";
        repository["generation"] = "22222233-4455-6677-8899-aabbccddeeff";
        repository["initializationOperationId"] = operation;
        repository["receipts"] = native::Value::Array{ native::Value::Object{
            { "operationId", operation }, { "digest", std::string(64, 'a') }, { "sequence", "1" } } };
        repository["migrationSource"] = native::Value::Object{ { "opaqueSourceIdentity", "retained" } };
        const auto initializedText = initialized.Stringify();
        write(initializedText);
        provisioning::EnsureIndex(root, IndexPlan::PreserveExisting);
        Expect(read() == initializedText, "epoch, initialization, revision, and migration receipt survive reattachment");
        write("{corrupt");
        Reject([&] { provisioning::EnsureIndex(root, IndexPlan::PreserveExisting); });
        Expect(read() == "{corrupt", "corrupt index is not silently reset");
        std::filesystem::remove(root / L"storage.index");
        Reject([&] { provisioning::EnsureIndex(root, IndexPlan::PreserveExisting); });
        Expect(!std::filesystem::exists(root / L"storage.index"), "missing retained index is never recreated");
    }
}

int wmain(int argc, wchar_t** argv)
{
    try
    {
        if (const auto live = RunProfileCleanupLiveTests(argc, argv)) return *live;
        if (const auto live = RunArtifactCleanupLiveTests(argc, argv)) return *live;
        if (argc != 1) throw failure("unsupported installer test arguments", ERROR_BAD_ARGUMENTS);
        BootstrapperPlanTests();
        BootstrapperCallbackTests();
        ParserTests();
        OwnerTests();
        StateTests();
        FileTests();
        LoaderPolicyTests();
        PayloadCleanupTests();
        ProfileCleanupTests();
        checks += RunArtifactCleanupTests();
        ParserFuzzTests();
        StorageIndexTests();
        std::cout << "PASS " << checks << " installer contract checks; no services, profiles, accounts or MSI registrations changed.\n";
        return 0;
    }
    catch (const std::exception& error)
    {
        std::cerr << "FAIL after " << checks << " checks: " << error.what() << "\n";
        if (const auto* native = dynamic_cast<const failure*>(&error)) std::cerr << "nativeError=" << native->code << "\n";
        return 1;
    }
}
