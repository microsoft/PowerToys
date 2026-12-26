// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "CppUnitTest.h"

#include "../centralized_hotkeys.h"
#include "../centralized_kb_hook.h"
#include "../powertoy_module.h"
#include "../sparse_package_reconcile.h"

#include <common/utils/package.h>
#include <wil/resource.h>
using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    int factoryCalls = 0;

    class TestModule : public PowertoyModuleIface
    {
    public:
        const wchar_t* get_name() override { return L"DeferredTestModule"; }
        const wchar_t* get_key() override { return L"DeferredTestModule"; }
        bool get_config(wchar_t* buffer, int* size) override
        {
            constexpr wchar_t config[] = L"{\"properties\":{}}";
            if (!buffer || *size < ARRAYSIZE(config))
            {
                *size = ARRAYSIZE(config);
                return false;
            }
            wcscpy_s(buffer, *size, config);
            return true;
        }
        void set_config(const wchar_t*) override {}
        void enable() override { enabled = true; }
        void disable() override { enabled = false; }
        bool is_enabled() override { return enabled; }
        void destroy() override { delete this; }

    private:
        bool enabled = false;
    };
}

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    ++factoryCalls;
    return new TestModule();
}

// Link the real loader without installing keyboard hooks or registering OS hotkeys.
namespace CentralizedKeyboardHook
{
    void SetHotkeyAction(const std::wstring&, const Hotkey&, std::function<bool()>&&) noexcept {}
    void AddPressedKeyAction(const std::wstring&, DWORD, UINT, std::function<bool()>&&) noexcept {}
    void ClearPressedKeyActions(const std::wstring&) noexcept {}
    void ClearModuleHotkeys(const std::wstring&) noexcept {}
}

namespace CentralizedHotkeys
{
    bool AddHotkeyAction(Shortcut, Action)
    {
        return false;
    }
    void UnregisterHotkeysForModule(std::wstring) {}
}

// Link-time seam: Runner defines the real catalog in main.cpp; tests supply an isolated catalog.
namespace
{
    std::wstring testModulePath;
    std::vector<ModuleRegistration> testCatalog;
}

std::span<const ModuleRegistration> known_modules()
{
    return testCatalog;
}

namespace RunnerUnitTests
{
    TEST_CLASS (ModuleLoadingTests)
    {
    public:
        TEST_METHOD_INITIALIZE(RegisterTestModule)
        {
            winrt::init_apartment(winrt::apartment_type::single_threaded);
            factoryCalls = 0;
            HMODULE handle = nullptr;
            Assert::IsTrue(GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                              reinterpret_cast<LPCWSTR>(&powertoy_create),
                                              &handle) != 0);
            wchar_t path[MAX_PATH]{};
            const auto length = GetModuleFileNameW(handle, path, ARRAYSIZE(path));
            Assert::IsTrue(length > 0 && length < ARRAYSIZE(path));
            testModulePath = path;
            testCatalog = { { L"DeferredTestModule", testModulePath, DefaultEnabled::No } };
            set_module_loading_allowed(true);
        }

        TEST_METHOD_CLEANUP(UnloadTestModule)
        {
            set_module_loading_allowed(false);
            modules().clear();
            winrt::uninit_apartment();
        }

        TEST_METHOD (CatalogDoesNotCreateDisabledModule)
        {
            Assert::IsFalse(find_known_module(L"DeferredTestModule")->is_enabled(json::JsonObject{}));
            Assert::IsTrue(modules().empty());
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (OnDemandLoadIsCachedWithoutEnabling)
        {
            auto* first = load_known_module(L"DeferredTestModule");
            Assert::IsNotNull(first);
            Assert::IsFalse((*first)->is_enabled());
            const auto config = first->json_config();
            Assert::IsTrue(config.has_value());
            Assert::IsTrue(config->HasKey(L"properties"));
            Assert::IsTrue(first == load_known_module(L"DeferredTestModule"));
            Assert::IsTrue(first == find_loaded_module(L"DeferredTestModule"));
            Assert::AreEqual(1, factoryCalls);
        }

        TEST_METHOD (DisablingDoesNotUnloadOrRecreateModule)
        {
            auto* module = load_known_module(L"DeferredTestModule");
            Assert::IsNotNull(module);
            (*module)->enable();
            Assert::IsTrue((*module)->is_enabled());
            (*module)->disable();
            Assert::IsFalse((*module)->is_enabled());
            Assert::IsTrue(module == load_known_module(L"DeferredTestModule"));
            Assert::AreEqual(1, factoryCalls);
        }

        TEST_METHOD (UnknownModuleAndPreInitializationDoNotLoad)
        {
            Assert::IsNull(load_known_module(L"UnknownModule"));
            set_module_loading_allowed(false);
            Assert::IsNull(load_known_module(L"DeferredTestModule"));
            bool enabled = true;
            Assert::IsNull(get_module_for_enabled_state(L"DeferredTestModule", enabled));
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (DisablingDeferredModuleDoesNotLoadIt)
        {
            bool enabled = false;
            Assert::IsNull(get_module_for_enabled_state(L"DeferredTestModule", enabled));
            Assert::IsFalse(enabled);
            Assert::IsTrue(modules().empty());
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (EnablingDeferredModuleLoadsItOnce)
        {
            bool enabled = true;
            auto* first = get_module_for_enabled_state(L"DeferredTestModule", enabled);
            Assert::IsNotNull(first);
            Assert::IsTrue(enabled);
            Assert::IsTrue(first == get_module_for_enabled_state(L"DeferredTestModule", enabled));
            Assert::AreEqual(1, factoryCalls);
        }

        TEST_METHOD (ScriptedLoadFailureReturnsWithoutInteractiveDialog)
        {
            testCatalog[0].dllPath = L"PowerToys.Nonexistent.CliTest.dll";
            bool enabled = true;
            Assert::IsNull(get_module_for_enabled_state(L"DeferredTestModule", enabled, false));
            Assert::IsTrue(modules().empty());
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (PreferenceAliasLoadsAndDisablesOneRuntimeModule)
        {
            testCatalog[0].key = L"File Explorer";
            bool enabled = false;
            Assert::IsNull(get_module_for_enabled_state(L"File Explorer Preview", enabled));
            Assert::AreEqual(0, factoryCalls);
            enabled = true;
            auto* module = get_module_for_enabled_state(L"File Explorer Preview", enabled);
            Assert::IsNotNull(module);
            (*module)->enable();
            Assert::IsTrue(module == get_module_for_enabled_state(L"File Explorer", enabled));
            enabled = false;
            Assert::IsTrue(module == get_module_for_enabled_state(L"File Explorer Preview", enabled));
            (*module)->disable();
            Assert::IsFalse((*module)->is_enabled());
            Assert::AreEqual(1, factoryCalls);
            Assert::IsTrue(modules().contains(L"File Explorer"));
            Assert::IsFalse(modules().contains(L"File Explorer Preview"));
        }

        TEST_METHOD (PreferenceAliasControlsStartupInsteadOfLegacyRuntimeKey)
        {
            testCatalog[0].key = L"File Explorer";
            const auto settings = json::JsonObject::Parse(L"{\"enabled\":{\"File Explorer Preview\":true,\"File Explorer\":false}}");
            Assert::IsTrue(testCatalog[0].is_enabled(settings));
        }

        TEST_METHOD (PreferenceAliasSavesOneKeyAndPreservesOtherModules)
        {
            testCatalog[0].key = L"File Explorer";
            auto enabled = json::JsonObject::Parse(L"{\"File Explorer\":true,\"File Explorer Preview\":false,\"OtherModule\":true}");
            Assert::IsTrue(testCatalog[0].update_saved_state(enabled, true));
            Assert::IsTrue(enabled.GetNamedBoolean(L"File Explorer Preview"));
            Assert::IsFalse(enabled.HasKey(L"File Explorer"));
            Assert::IsTrue(enabled.GetNamedBoolean(L"OtherModule"));
            Assert::IsFalse(testCatalog[0].update_saved_state(enabled, true));
            Assert::IsTrue(testCatalog[0].update_saved_state(enabled, false));
            auto settings = json::JsonObject{};
            settings.SetNamedValue(L"enabled", enabled);
            Assert::IsFalse(testCatalog[0].is_enabled(settings), L"A saved disable must survive the next Runner startup.");
        }

        TEST_METHOD (PolicyForcedDisabledDoesNotLoadOnEnableRequest)
        {
            testCatalog[0].gpoPolicy = [] { return powertoys_gpo::gpo_rule_configured_disabled; };
            bool enabled = true;
            Assert::IsNull(get_module_for_enabled_state(L"DeferredTestModule", enabled));
            Assert::IsFalse(enabled);
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (PolicyForcedEnabledLoadsOnDisableRequest)
        {
            testCatalog[0].gpoPolicy = [] { return powertoys_gpo::gpo_rule_configured_enabled; };
            bool enabled = false;
            Assert::IsNotNull(get_module_for_enabled_state(L"DeferredTestModule", enabled));
            Assert::IsTrue(enabled);
            Assert::AreEqual(1, factoryCalls);
        }

        TEST_METHOD (RequiredPreviewHandlerPolicyOverridesAggregateDisableAtStartupAndRuntime)
        {
            const auto root = L"Software\\PowerToysCliPolicyTests-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64());
            wil::unique_hkey user;
            wil::unique_hkey machine;
            Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegCreateKeyExW(HKEY_CURRENT_USER, (root + L"\\User").c_str(), 0, nullptr, 0, KEY_ALL_ACCESS, nullptr, user.put(), nullptr));
            auto cleanup = wil::scope_exit([&] {
                RegOverridePredefKey(HKEY_LOCAL_MACHINE, nullptr);
                RegOverridePredefKey(HKEY_CURRENT_USER, nullptr);
                user.reset();
                machine.reset();
                RegDeleteTreeW(HKEY_CURRENT_USER, root.c_str());
            });
            Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegCreateKeyExW(HKEY_CURRENT_USER, (root + L"\\Machine").c_str(), 0, nullptr, 0, KEY_ALL_ACCESS, nullptr, machine.put(), nullptr));
            Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegOverridePredefKey(HKEY_CURRENT_USER, user.get()));
            Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegOverridePredefKey(HKEY_LOCAL_MACHINE, machine.get()));
            wil::unique_hkey policies;
            Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegCreateKeyExW(HKEY_CURRENT_USER, powertoys_gpo::POLICIES_PATH.c_str(), 0, nullptr, 0, KEY_ALL_ACCESS, nullptr, policies.put(), nullptr));
            testCatalog[0].key = L"File Explorer";
            const auto disabled = json::JsonObject::Parse(L"{\"enabled\":{\"File Explorer Preview\":false}}");
            Assert::IsFalse(testCatalog[0].is_enabled(disabled));
            for (const auto& policy : { powertoys_gpo::POLICY_CONFIGURE_ENABLED_SVG_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_MARKDOWN_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_MONACO_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_PDF_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_GCODE_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_BGCODE_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_SVG_THUMBNAILS,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_PDF_THUMBNAILS,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_GCODE_THUMBNAILS,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_BGCODE_THUMBNAILS,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_STL_THUMBNAILS,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_QOI_PREVIEW,
                                        powertoys_gpo::POLICY_CONFIGURE_ENABLED_QOI_THUMBNAILS })
            {
                const DWORD enabled = 1;
                Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegSetValueExW(policies.get(), policy.c_str(), 0, REG_DWORD, reinterpret_cast<const BYTE*>(&enabled), sizeof(enabled)));
                Assert::IsTrue(testCatalog[0].has_required_preview_handler());
                Assert::IsTrue(testCatalog[0].is_enabled(disabled), L"Required handlers must still be loaded with a saved aggregate disable.");
                bool target = false;
                Assert::IsNotNull(get_module_for_enabled_state(L"File Explorer Preview", target));
                Assert::IsTrue(target);
                const DWORD disabledValue = 0;
                Assert::AreEqual(static_cast<LSTATUS>(ERROR_SUCCESS), RegSetValueExW(policies.get(), policy.c_str(), 0, REG_DWORD, reinterpret_cast<const BYTE*>(&disabledValue), sizeof(disabledValue)));
                Assert::IsFalse(testCatalog[0].has_required_preview_handler());
            }
            Assert::IsFalse(testCatalog[0].apply_policy(false));
        }

        TEST_METHOD (StartupPlanCollectsDisabledContextMenuPackageWithoutLoadingDll)
        {
            testCatalog[0].key = L"NewPlus";

            const auto disabledPlan = plan_startup_modules(known_modules(), json::JsonObject{});
            Assert::IsTrue(disabledPlan.enabledModules.empty());
            Assert::AreEqual(static_cast<size_t>(1), disabledPlan.disabledWin11ContextMenuPackages.size());
            Assert::AreEqual(std::wstring{ L"NewPlusContextMenu" }, disabledPlan.disabledWin11ContextMenuPackages[0]);
            Assert::IsTrue(modules().empty());
            Assert::AreEqual(0, factoryCalls);

            const auto enabledPlan = plan_startup_modules(known_modules(), json::JsonObject::Parse(L"{\"enabled\":{\"NewPlus\":true}}"));
            Assert::AreEqual(static_cast<size_t>(1), enabledPlan.enabledModules.size());
            Assert::IsTrue(enabledPlan.disabledWin11ContextMenuPackages.empty());
            Assert::IsTrue(modules().empty());
            Assert::AreEqual(0, factoryCalls);
        }

        TEST_METHOD (SnapshotIncludesAllKnownModulesWithoutLoadingModules)
        {
            testCatalog[0].defaultEnabled = DefaultEnabled::Yes;
            testCatalog.push_back({ L"DisabledModule", L"unused.dll", DefaultEnabled::No });
            testCatalog.push_back({ L"UnloadedModule", L"unused.dll", DefaultEnabled::Yes });
            const auto plan = plan_startup_modules(
                known_modules(), json::JsonObject::Parse(L"{\"enabled\":{\"UnknownSavedKey\":true}}"));

            const auto snapshot = json::JsonObject::Parse(get_module_state_snapshot(plan).Stringify());

            Assert::AreEqual(3U, snapshot.Size());
            Assert::IsTrue(snapshot.GetNamedBoolean(L"DeferredTestModule"));
            Assert::IsFalse(snapshot.GetNamedBoolean(L"DisabledModule"));
            Assert::IsTrue(snapshot.GetNamedBoolean(L"UnloadedModule"));
            Assert::IsFalse(snapshot.HasKey(L"UnknownSavedKey"));
            Assert::AreEqual(0, factoryCalls);
            Assert::IsTrue(modules().empty());
        }

        TEST_METHOD (SnapshotUsesPlannedEnabledStateRegardlessOfRuntimeModuleState)
        {
            const auto plan = plan_startup_modules(
                known_modules(), json::JsonObject::Parse(L"{\"enabled\":{\"DeferredTestModule\":true}}"));
            auto* module = load_known_module(L"DeferredTestModule");
            Assert::IsNotNull(module);

            // Loaded module whose enable() has not succeeded (is_enabled() == false) still reports planned enabled state.
            Assert::IsFalse((*module)->is_enabled());
            Assert::IsTrue(get_module_state_snapshot(plan).GetNamedBoolean(L"DeferredTestModule"));
            (*module)->enable();
            Assert::IsTrue(get_module_state_snapshot(plan).GetNamedBoolean(L"DeferredTestModule"));
            (*module)->disable();
            Assert::IsTrue(get_module_state_snapshot(plan).GetNamedBoolean(L"DeferredTestModule"));
            Assert::AreEqual(1, factoryCalls);
        }

        TEST_METHOD (SnapshotPreservesResolvedSavedAndPolicyStates)
        {
            testCatalog[0].defaultEnabled = DefaultEnabled::Yes;
            const auto savedOff = json::JsonObject::Parse(L"{\"enabled\":{\"DeferredTestModule\":false}}");
            Assert::IsFalse(get_module_state_snapshot(plan_startup_modules(known_modules(), savedOff)).GetNamedBoolean(L"DeferredTestModule"));

            testCatalog[0].gpoPolicy = [] { return powertoys_gpo::gpo_rule_configured_disabled; };
            const auto savedOn = json::JsonObject::Parse(L"{\"enabled\":{\"DeferredTestModule\":true}}");
            Assert::IsFalse(get_module_state_snapshot(plan_startup_modules(known_modules(), savedOn)).GetNamedBoolean(L"DeferredTestModule"));

            testCatalog[0].gpoPolicy = [] { return powertoys_gpo::gpo_rule_configured_enabled; };
            const auto forcedOnPlan = plan_startup_modules(known_modules(), savedOff);
            Assert::IsTrue(get_module_state_snapshot(forcedOnPlan).GetNamedBoolean(L"DeferredTestModule"));
            Assert::AreEqual(0, factoryCalls);
            Assert::IsTrue(modules().empty());
        }
    };
    TEST_CLASS (ModuleRegistrationTests)
    {
    public:
        TEST_METHOD_INITIALIZE(InitializeApartment)
        {
            winrt::init_apartment(winrt::apartment_type::single_threaded);
        }

        TEST_METHOD_CLEANUP(UninitializeApartment)
        {
            winrt::uninit_apartment();
        }

        TEST_METHOD (MissingPreferencesUseNativeDefaults)
        {
            const ModuleRegistration migrated{ L"Migrated", L"unused.dll", DefaultEnabled::No, nullptr, {}, {}, [] { return true; } };
            Assert::IsTrue(migrated.is_enabled(json::JsonObject{}));
            Assert::IsFalse(migrated.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Migrated\":false}}")));

            const ModuleRegistration enabled{ L"Module", L"unused.dll", DefaultEnabled::Yes };
            const ModuleRegistration disabled{ L"Module", L"unused.dll", DefaultEnabled::No };
            for (const auto* settings : { L"{}", L"{\"enabled\":{}}", L"{\"enabled\":{\"Other\":true}}" })
            {
                const auto json = json::JsonObject::Parse(settings);
                Assert::IsTrue(enabled.is_enabled(json));
                Assert::IsFalse(disabled.is_enabled(json));
            }
        }

        TEST_METHOD (SavedPreferencesOverrideDefaults)
        {
            const ModuleRegistration enabled{ L"Module", L"unused.dll", DefaultEnabled::Yes };
            const ModuleRegistration disabled{ L"Module", L"unused.dll", DefaultEnabled::No };
            Assert::IsFalse(enabled.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Module\":false}}")));
            Assert::IsTrue(disabled.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Module\":true}}")));
        }

        TEST_METHOD (PolicyOverridesSavedAndDefaultStates)
        {
            const ModuleRegistration forcedOn{ L"Module", L"unused.dll", DefaultEnabled::No, [] { return powertoys_gpo::gpo_rule_configured_enabled; } };
            const ModuleRegistration forcedOff{ L"Module", L"unused.dll", DefaultEnabled::Yes, [] { return powertoys_gpo::gpo_rule_configured_disabled; } };
            Assert::IsTrue(forcedOn.is_enabled(json::JsonObject{}));
            Assert::IsTrue(forcedOn.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Module\":false}}")));
            Assert::IsFalse(forcedOff.is_enabled(json::JsonObject{}));
            Assert::IsFalse(forcedOff.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Module\":true}}")));
        }

        TEST_METHOD (UnavailableInvalidAndUnconfiguredPolicyUsePreferences)
        {
            for (auto policy : { UnavailablePolicy, InvalidPolicy, UnconfiguredPolicy })
            {
                const ModuleRegistration registration{ L"Module", L"unused.dll", DefaultEnabled::No, policy };
                Assert::IsFalse(registration.is_enabled(json::JsonObject{}));
                Assert::IsTrue(registration.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Module\":true}}")));
            }
        }

        TEST_METHOD (MalformedPreferencesDoNotDisableOtherModules)
        {
            for (const auto* settings : { L"{\"enabled\":null}", L"{\"enabled\":false}", L"{\"enabled\":{\"Module\":\"false\"}}" })
            {
                const ModuleRegistration enabled{ L"Module", L"unused.dll", DefaultEnabled::Yes };
                const ModuleRegistration disabled{ L"Module", L"unused.dll", DefaultEnabled::No };
                const auto json = json::JsonObject::Parse(settings);
                Assert::IsTrue(enabled.is_enabled(json));
                Assert::IsFalse(disabled.is_enabled(json));
            }
            const ModuleRegistration registration{ L"Module", L"unused.dll", DefaultEnabled::Yes };
            Assert::IsFalse(registration.is_enabled(json::JsonObject::Parse(L"{\"enabled\":{\"Other\":null,\"Module\":false}}")));
        }

        TEST_METHOD (UnloadedModuleWithoutSavedStateIsReportedDisabled)
        {
            // Settings can drop native keys it does not know (e.g. "File Explorer"); a default-on
            // module that was not loaded must not be reported, and then saved, as enabled.
            const ModuleRegistration defaultOn{ L"Module", L"unused.dll", DefaultEnabled::Yes };
            Assert::IsFalse(defaultOn.unloaded_state(std::nullopt));
            Assert::IsFalse(defaultOn.unloaded_state(false));
        }

        TEST_METHOD (UnloadedModuleKeepsSavedEnabledUnlessPolicyDisablesIt)
        {
            const ModuleRegistration notConfigured{ L"Module", L"unused.dll", DefaultEnabled::No };
            const ModuleRegistration forcedOff{ L"Module", L"unused.dll", DefaultEnabled::No, [] { return powertoys_gpo::gpo_rule_configured_disabled; } };
            Assert::IsTrue(notConfigured.unloaded_state(true));
            Assert::IsFalse(forcedOff.unloaded_state(true));
        }

        TEST_METHOD (StartupPlanCollectsOnlyDisabledContextMenuPackages)
        {
            const ModuleRegistration catalog[] = {
                { L"PowerRename", L"unused.dll", DefaultEnabled::Yes },
                { L"File Locksmith", L"unused.dll", DefaultEnabled::Yes },
                { L"Image Resizer", L"unused.dll", DefaultEnabled::Yes, [] { return powertoys_gpo::gpo_rule_configured_disabled; } },
                { L"NewPlus", L"unused.dll", DefaultEnabled::No },
                { L"DisabledOther", L"unused.dll", DefaultEnabled::No },
            };

            const auto settings = json::JsonObject::Parse(
                L"{\"enabled\":{\"PowerRename\":true,\"File Locksmith\":false,\"Image Resizer\":true}}");
            const auto plan = plan_startup_modules(catalog, settings);

            Assert::AreEqual(static_cast<size_t>(1), plan.enabledModules.size());
            Assert::IsTrue(plan.enabledModules[0]->key == L"PowerRename");

            Assert::AreEqual(static_cast<size_t>(3), plan.disabledWin11ContextMenuPackages.size());
            Assert::AreEqual(std::wstring{ L"FileLocksmithContextMenu" }, plan.disabledWin11ContextMenuPackages[0]);
            Assert::AreEqual(std::wstring{ L"ImageResizerContextMenu" }, plan.disabledWin11ContextMenuPackages[1]);
            Assert::AreEqual(std::wstring{ L"NewPlusContextMenu" }, plan.disabledWin11ContextMenuPackages[2]);

            const auto allDisabled = plan_startup_modules(
                catalog,
                json::JsonObject::Parse(L"{\"enabled\":{\"PowerRename\":false,\"File Locksmith\":false,\"Image Resizer\":false,\"NewPlus\":false}}"));
            Assert::IsTrue(allDisabled.enabledModules.empty());
            Assert::AreEqual(static_cast<size_t>(4), allDisabled.disabledWin11ContextMenuPackages.size());
            Assert::AreEqual(std::wstring{ L"PowerRenameContextMenu" }, allDisabled.disabledWin11ContextMenuPackages[0]);
            Assert::AreEqual(std::wstring{ L"FileLocksmithContextMenu" }, allDisabled.disabledWin11ContextMenuPackages[1]);
            Assert::AreEqual(std::wstring{ L"ImageResizerContextMenu" }, allDisabled.disabledWin11ContextMenuPackages[2]);
            Assert::AreEqual(std::wstring{ L"NewPlusContextMenu" }, allDisabled.disabledWin11ContextMenuPackages[3]);
        }

        TEST_METHOD (StartupPlanMarksDisabledRegistryPreviewForShellVerbCleanup)
        {
            const ModuleRegistration catalog[] = {
                { L"RegistryPreview", L"unused.dll", DefaultEnabled::No },
            };

            const auto defaultPlan = plan_startup_modules(catalog, json::JsonObject{});
            Assert::IsTrue(defaultPlan.enabledModules.empty());
            Assert::IsTrue(defaultPlan.unapplyDisabledRegistryPreviewShellVerb);

            const auto enabledPlan = plan_startup_modules(
                catalog,
                json::JsonObject::Parse(L"{\"enabled\":{\"RegistryPreview\":true}}"));
            Assert::AreEqual(static_cast<size_t>(1), enabledPlan.enabledModules.size());
            Assert::IsFalse(enabledPlan.unapplyDisabledRegistryPreviewShellVerb);

            const ModuleRegistration gpoDisabledCatalog[] = {
                { L"RegistryPreview", L"unused.dll", DefaultEnabled::No, [] { return powertoys_gpo::gpo_rule_configured_disabled; } },
            };
            const auto gpoDisabledPlan = plan_startup_modules(
                gpoDisabledCatalog,
                json::JsonObject::Parse(L"{\"enabled\":{\"RegistryPreview\":true}}"));
            Assert::IsTrue(gpoDisabledPlan.enabledModules.empty());
            Assert::IsTrue(gpoDisabledPlan.unapplyDisabledRegistryPreviewShellVerb);
        }

    private:
        static powertoys_gpo::gpo_rule_configured_t UnavailablePolicy()
        {
            return powertoys_gpo::gpo_rule_configured_unavailable;
        }
        static powertoys_gpo::gpo_rule_configured_t InvalidPolicy()
        {
            return powertoys_gpo::gpo_rule_configured_wrong_value;
        }
        static powertoys_gpo::gpo_rule_configured_t UnconfiguredPolicy()
        {
            return powertoys_gpo::gpo_rule_configured_not_configured;
        }
    };

    TEST_CLASS (SparsePackageReconcileTests)
    {
    public:
        TEST_METHOD_CLEANUP(StopWorker)
        {
            set_sparse_package_reconcile_allowed(false);
        }

        TEST_METHOD (ActionFollowsEffectiveStateAcrossPolicyAndRegistration)
        {
            using enum SparsePackageState;
            using enum SparsePackageAction;
            using Policy = powertoys_gpo::gpo_rule_configured_t (*)();
            const Policy notConfigured = [] { return powertoys_gpo::gpo_rule_configured_not_configured; };
            const Policy forcedOn = [] { return powertoys_gpo::gpo_rule_configured_enabled; };
            const Policy forcedOff = [] { return powertoys_gpo::gpo_rule_configured_disabled; };

            struct Case
            {
                bool preferred;
                Policy policy;
                SparsePackageState state;
                SparsePackageAction expected;
            };
            const Case cases[] = {
                { true, notConfigured, Absent, Register },
                { true, notConfigured, Current, None },
                { true, notConfigured, OtherVersion, Register },
                { false, notConfigured, Absent, None },
                { false, notConfigured, Current, Remove },
                { false, notConfigured, OtherVersion, Remove },
                { true, forcedOn, Absent, Register },
                { true, forcedOn, Current, None },
                { true, forcedOn, OtherVersion, Register },
                { false, forcedOn, Absent, Register },
                { false, forcedOn, Current, None },
                { false, forcedOn, OtherVersion, Register },
                { true, forcedOff, Absent, None },
                { true, forcedOff, Current, Remove },
                { true, forcedOff, OtherVersion, Remove },
                { false, forcedOff, Absent, None },
                { false, forcedOff, Current, Remove },
                { false, forcedOff, OtherVersion, Remove },
            };

            for (const auto& testCase : cases)
            {
                const ModuleRegistration registration{ L"Module", L"unused.dll", DefaultEnabled::No, testCase.policy, L"Microsoft.PowerToys.Module", L"SparsePackages\\Module.msix" };
                const auto actual = decide_sparse_package_action(registration.apply_policy(testCase.preferred), testCase.state);
                Assert::IsTrue(actual == testCase.expected);
            }
        }

        TEST_METHOD (OnlyModulesDeclaringNameAndMsixHaveSparsePackage)
        {
            Assert::IsFalse((ModuleRegistration{ L"Module", L"unused.dll", DefaultEnabled::No }).has_sparse_package());
            Assert::IsFalse((ModuleRegistration{ L"Module", L"unused.dll", DefaultEnabled::No, nullptr, L"Microsoft.PowerToys.Module" }).has_sparse_package());
            Assert::IsTrue((ModuleRegistration{ L"Module", L"unused.dll", DefaultEnabled::No, nullptr, L"Microsoft.PowerToys.Module", L"SparsePackages\\Module.msix" }).has_sparse_package());
        }

        TEST_METHOD (RequestsAreDroppedUntilProcessBecomesRunner)
        {
            // Removal of a package that isn't registered is a no-op, so an open gate has no side effects here.
            const ModuleRegistration registration{ L"Module", L"unused.dll", DefaultEnabled::No, nullptr, L"Microsoft.PowerToys.RunnerUnitTestNoSuchPackage", L"SparsePackages\\Module.msix" };
            auto closeGate = wil::scope_exit([] { set_sparse_package_reconcile_allowed(false); });

            Assert::IsFalse(request_sparse_package_reconcile(registration, false));

            set_sparse_package_reconcile_allowed(true);
            Assert::IsFalse(request_sparse_package_reconcile(ModuleRegistration{ L"Module", L"unused.dll", DefaultEnabled::No }, false));
            Assert::IsTrue((package::IsWin11OrGreater() != FALSE) == request_sparse_package_reconcile(registration, false));

            set_sparse_package_reconcile_allowed(false);
            Assert::IsFalse(request_sparse_package_reconcile(registration, false));
        }

        TEST_METHOD (ClosingGateJoinsWorkerAndAllowsRestart)
        {
            const ModuleRegistration registration{ L"Module", L"unused.dll", DefaultEnabled::No, nullptr, L"Microsoft.PowerToys.RunnerUnitTestNoSuchPackage", L"SparsePackages\\Module.msix" };
            const bool supported = package::IsWin11OrGreater() != FALSE;
            for (int attempt = 0; attempt < 3; ++attempt)
            {
                set_sparse_package_reconcile_allowed(true);
                Assert::IsTrue(supported == request_sparse_package_reconcile(registration, false));
                Assert::IsTrue(supported == sparse_package_reconcile_worker_joinable());

                set_sparse_package_reconcile_allowed(false);
                Assert::IsFalse(sparse_package_reconcile_worker_joinable());
                Assert::IsFalse(request_sparse_package_reconcile(registration, false));
                set_sparse_package_reconcile_allowed(false);
            }
        }
    };
}
