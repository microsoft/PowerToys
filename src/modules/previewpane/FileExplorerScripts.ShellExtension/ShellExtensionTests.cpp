// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <string>
#include <fstream>
#include <functional>
#include <iostream>
#include <memory>
#include <optional>
#include <string_view>
#include <thread>

namespace
{
    std::wstring localAppDataOverride;
    unsigned catalogueLookups = 0;
    unsigned attributeLookups = 0;
    std::optional<DWORD> consumerPolicy, modulePolicy, globalPolicy;
    std::function<void()> releaseOnRetry;

    void TestSleep(DWORD milliseconds)
    {
        if (releaseOnRetry)
        {
            releaseOnRetry();
        }
        else
        {
            Sleep(milliseconds);
        }
    }

    LSTATUS TestRegGetValue(HKEY hive, LPCWSTR key, LPCWSTR name, DWORD flags, LPDWORD, PVOID data, LPDWORD size)
    {
        if (hive != HKEY_LOCAL_MACHINE || flags != (RRF_SUBKEY_WOW6464KEY | RRF_RT_REG_DWORD))
        {
            return ERROR_FILE_NOT_FOUND;
        }
        std::optional<DWORD> policy;
        if (std::wstring_view(key) == L"Software\\Policies\\PowerToys\\PowerScripts\\Consumers" && std::wstring_view(name) == L"file-explorer")
        {
            policy = consumerPolicy;
        }
        else if (std::wstring_view(key) == L"Software\\Policies\\PowerToys")
        {
            policy = std::wstring_view(name) == L"ConfigureGlobalUtilityEnabledState" ? globalPolicy :
                     std::wstring_view(name) == L"ConfigureEnabledUtilityPowerScripts" ? modulePolicy : std::nullopt;
        }
        if (!policy)
        {
            return ERROR_FILE_NOT_FOUND;
        }
        *static_cast<DWORD*>(data) = *policy;
        *size = sizeof(DWORD);
        return ERROR_SUCCESS;
    }

    DWORD TestFileAttributes(LPCWSTR path)
    {
        ++attributeLookups;
        return GetFileAttributesW(path);
    }

    HRESULT TestKnownFolderPath(REFKNOWNFOLDERID folder, DWORD flags, HANDLE token, PWSTR* path)
    {
        if (!localAppDataOverride.empty() && folder == FOLDERID_LocalAppData)
        {
            ++catalogueLookups;
            return SHStrDupW(localAppDataOverride.c_str(), path);
        }
        return SHGetKnownFolderPath(folder, flags, token, path);
    }
}

#define SHGetKnownFolderPath TestKnownFolderPath
#define GetFileAttributesW TestFileAttributes
#define RegGetValueW TestRegGetValue
#define Sleep TestSleep
#include "ShellExtension.cpp"
#undef Sleep
#undef RegGetValueW
#undef GetFileAttributesW
#undef SHGetKnownFolderPath
#include "../powerpreview/ExplorerIntegration.h"

namespace
{
    class CatalogueFixture
    {
    public:
        CatalogueFixture()
        {
            GUID id{};
            winrt::check_hresult(CoCreateGuid(&id));
            wchar_t name[40]{};
            StringFromGUID2(id, name, ARRAYSIZE(name));
            root = std::filesystem::temp_directory_path() / (L"PowerToysExplorer-" + std::wstring(name));
            std::filesystem::create_directory(root);
            localAppDataOverride = root.wstring();
            std::filesystem::create_directories(DataDirectory());
            const auto updated = std::chrono::duration_cast<std::chrono::seconds>(std::chrono::system_clock::now().time_since_epoch()).count();
            std::ofstream cache(DataDirectory() / L"catalogue.json", std::ios::binary);
            cache.exceptions(std::ios::badbit | std::ios::failbit);
            cache << "{\"enabled\":true,\"updated\":" << updated << R"(,"scripts":[
                {"id":"files","name":"Files - fixture","kind":"files","min":1,"max":1024,"defaults":true},
                {"id":"image","name":"Image - fixture","kind":"image","min":1,"max":1,"defaults":true,"mimeTypes":["image/png"]},
                {"id":"audio","name":"Audio - fixture","kind":"audio","min":1,"max":1,"defaults":true,"mimeTypes":["audio/wav"]}
            ]})";
        }

        ~CatalogueFixture()
        {
            localAppDataOverride.clear();
            std::filesystem::remove_all(root);
        }

        std::filesystem::path root;
    };

    void VerifyIntegrationLifetime(const std::filesystem::path& root)
    {
        const auto general = root / L"settings.json";
        const auto module = root / L"PowerScripts";
        const auto config = module / L"config.json";
        std::ofstream(general) << R"({"enabled":{"PowerScripts":true}})";

        wil::unique_event stop{ wil::EventOptions::ManualReset };
        wil::unique_event enabled{ wil::EventOptions::None }, disabled{ wil::EventOptions::None };
        std::exception_ptr failure;
        std::thread watcher([&] {
            try
            {
                winrt::init_apartment();
                auto apartment = wil::scope_exit([] { winrt::uninit_apartment(); });
                explorer_scripts::WatchIntegration(root, stop.get(), [&](bool active) {
                    (active ? enabled : disabled).SetEvent();
                });
            }
            catch (...)
            {
                failure = std::current_exception();
            }
        });
        auto finish = wil::scope_exit([&] {
            stop.SetEvent();
            watcher.join();
        });
        const auto await = [](const auto& event) {
            if (WaitForSingleObject(event.get(), 5000) != WAIT_OBJECT_0)
            {
                throw std::runtime_error("Missed Explorer integration state transition.");
            }
        };
        await(disabled);
        std::filesystem::create_directory(module);
        std::ofstream(config) << R"({"consumers":{"file-explorer":true}})";
        await(enabled);
        disabled.ResetEvent();
        wil::unique_hfile lockedGeneral{ CreateFileW(general.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr) };
        winrt::check_bool(static_cast<bool>(lockedGeneral));
        if (explorer_scripts::RefreshIntegration(root, [](bool) { throw std::runtime_error("An unreadable setting must neither start nor stop the worker."); }))
        {
            throw std::runtime_error("An unreadable setting must schedule a retry.");
        }
        std::ofstream(config.wstring() + L".tmp") << R"({"consumers":{"file-explorer":false}})";
        winrt::check_bool(ReplaceFileW(config.c_str(), (config.wstring() + L".tmp").c_str(), nullptr, 0, nullptr, nullptr));
        await(disabled);
        lockedGeneral.reset();
        enabled.ResetEvent();
        std::ofstream(config) << R"({"consumers":{"file-explorer":true}})";
        await(enabled);
        disabled.ResetEvent();
        wil::unique_hfile lockedConfig{ CreateFileW(config.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr) };
        winrt::check_bool(static_cast<bool>(lockedConfig));
        std::ofstream(general) << R"({"enabled":{"PowerScripts":false}})";
        await(disabled);
        stop.SetEvent();
        watcher.join();
        finish.release();
        lockedConfig.reset();
        if (failure)
        {
            std::rethrow_exception(failure);
        }
        modulePolicy = 1;
        consumerPolicy = 1;
        if (explorer_scripts::ReadEnabled(root) != true)
        {
            throw std::runtime_error("Enabled policy must override disabled module preference.");
        }
        consumerPolicy = 0;
        if (explorer_scripts::ReadEnabled(root) != false)
        {
            throw std::runtime_error("Disabled Explorer policy must override opt-in.");
        }
        consumerPolicy = 1;
        std::ofstream(general) << R"({"enabled":{"File Explorer":false,"File Explorer Preview":true}})";
        if (explorer_scripts::ReadEnabled(root) != false)
        {
            throw std::runtime_error("A forced consumer policy must not override its disabled parent.");
        }
        modulePolicy.reset();
        consumerPolicy.reset();
        std::wcout << L"PASS live Explorer opt-in, opt-out, module disable and policy precedence\n";
    }

    void VerifyCacheSharing()
    {
        const auto path = DataDirectory() / L"catalogue.json";
        const auto replacement = DataDirectory() / L"replacement.json";
        std::filesystem::copy_file(path, replacement);
        const auto reader = OpenCatalogue(path);
        if (!reader)
        {
            winrt::throw_last_error();
        }
        winrt::check_bool(ReplaceFileW(path.c_str(), replacement.c_str(), nullptr, 0, nullptr, nullptr));
        if (!ReadCatalogue().GetNamedBoolean(L"enabled", false))
        {
            throw std::runtime_error("Catalogue replacement must remain readable while a native snapshot is open.");
        }
        std::wcout << L"PASS atomic catalogue replacement with a live native reader\n";
    }

    void VerifySelectionContract(const std::filesystem::path& root)
    {
        const auto real = root / L"real";
        const auto nested = real / L"nested";
        std::filesystem::create_directories(nested);
        const auto file = nested / L"sample.txt";
        std::ofstream(file) << "fixture";
        if (!IsSupportedFile(file.wstring()) || IsSupportedFile(nested.wstring()))
        {
            throw std::runtime_error("Selection must accept local regular files, not folders.");
        }
        for (const auto name : { L"", L".", L"..", L"name.", L"name ", L"CON.txt", L"con .txt", L"COM0", L"lpt\x00b9.txt", L"name:stream", L"bad?name", L"\x2003", L"\x0085\x00a0" })
        {
            if (IsSafePathComponent(name))
            {
                throw std::runtime_error("Native filename eligibility differs from the managed contract.");
            }
        }
        for (const auto name : { L".config", L"file.txt", L"COM10.txt", L"some value" })
        {
            if (!IsSafePathComponent(name))
            {
                throw std::runtime_error("Safe filename must remain eligible.");
            }
        }
        for (const auto& path : { (nested / L".." / L"nested" / L"sample.txt").wstring(), file.wstring() + L":stream", L"\\\\?\\" + file.wstring() })
        {
            if (IsSupportedFile(path))
            {
                throw std::runtime_error("Traversal, stream and device paths must not be eligible.");
            }
        }

        const auto link = root / L"linked";
        winrt::check_bool(CreateSymbolicLinkW(link.c_str(), real.c_str(), SYMBOLIC_LINK_FLAG_DIRECTORY | SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE));
        if (IsSupportedFile((link / L"nested" / L"sample.txt").wstring()))
        {
            throw std::runtime_error("Selection must reject reparse points anywhere in its ancestry.");
        }
        const auto fileLink = root / L"linked.txt";
        winrt::check_bool(CreateSymbolicLinkW(fileLink.c_str(), file.c_str(), SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE));
        if (IsSupportedFile(fileLink.wstring()))
        {
            throw std::runtime_error("Selection must reject file reparse points.");
        }

        const auto longest = nested / std::wstring(259 - nested.wstring().size() - 1, L'a');
        std::ofstream boundary(longest);
        boundary.exceptions(std::ios::badbit | std::ios::failbit);
        boundary << "boundary";
        boundary.close();
        if (!IsSupportedFile(longest.wstring()))
        {
            throw std::runtime_error("The supported 259-character boundary must remain eligible.");
        }
        const auto tooLong = longest.wstring() + L"b";
        const auto extended = L"\\\\?\\" + tooLong;
        const auto raw = CreateFileW(extended.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (raw == INVALID_HANDLE_VALUE)
        {
            winrt::throw_last_error();
        }
        CloseHandle(raw);
        const auto rejected = !IsSupportedFile(tooLong);
        winrt::check_bool(DeleteFileW(extended.c_str()));
        if (!rejected)
        {
            throw std::runtime_error("Selection must reject paths beyond the managed 259-character limit.");
        }
        std::wcout << L"PASS native selection grammar, files/folders, reparse ancestors and 259/260 boundaries\n";
    }

    ComPtr<IExplorerCommand> CreateCommand(IClassFactory* factory)
    {
        ComPtr<IExplorerCommand> command;
        winrt::check_hresult(factory->CreateInstance(nullptr, IID_PPV_ARGS(&command)));
        return command;
    }

    void VerifyCatalogueContention(IClassFactory* factory, const wchar_t* path)
    {
        ComPtr<IShellItem> item;
        winrt::check_hresult(SHCreateItemFromParsingName(path, nullptr, IID_PPV_ARGS(&item)));
        ComPtr<IShellItemArray> selection;
        winrt::check_hresult(SHCreateShellItemArrayFromShellItem(item.Get(), IID_PPV_ARGS(&selection)));
        const auto cache = DataDirectory() / L"catalogue.json";
        const auto raw = CreateFileW(cache.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (raw == INVALID_HANDLE_VALUE)
        {
            winrt::throw_last_error();
        }
        winrt::handle locked{ raw };
        const auto command = CreateCommand(factory);
        EXPCMDSTATE state{};
        if (command->GetState(selection.Get(), FALSE, &state) != E_PENDING)
        {
            throw std::runtime_error("A busy catalogue must defer fast state instead of hiding the menu.");
        }
        const auto started = std::chrono::steady_clock::now();
        winrt::check_hresult(command->GetState(selection.Get(), TRUE, &state));
        if (state != ECS_HIDDEN || std::chrono::steady_clock::now() - started > std::chrono::milliseconds(250))
        {
            throw std::runtime_error("An unreleased catalogue lock must fail closed with a bounded slow callback.");
        }
        // Release after the reader actually encounters contention, not on a racing timer.
        releaseOnRetry = [&] { locked.close(); };
        const auto recovered = command->GetState(selection.Get(), TRUE, &state);
        releaseOnRetry = {};
        winrt::check_hresult(recovered);
        if (state != ECS_ENABLED)
        {
            throw std::runtime_error("Slow state must recover when the catalogue publication lock is released.");
        }
        std::wcout << L"PASS busy catalogue defers fast state, bounds slow callbacks and recovers after release\n";
    }

    std::vector<std::wstring> Titles(IExplorerCommand* command)
    {
        ComPtr<IEnumExplorerCommand> enumerator;
        winrt::check_hresult(command->EnumSubCommands(&enumerator));
        std::vector<std::wstring> titles;
        ComPtr<IExplorerCommand> child;
        while (enumerator->Next(1, &child, nullptr) == S_OK)
        {
            PWSTR title = nullptr;
            winrt::check_hresult(child->GetTitle(nullptr, &title));
            titles.emplace_back(title);
            CoTaskMemFree(title);
            child.Reset();
        }
        return titles;
    }

    void VerifyFastState(IClassFactory* factory, const std::filesystem::path& root)
    {
        const auto path = root / L"plain.txt";
        std::ofstream(path) << "fixture";
        ComPtr<IShellItem> item;
        winrt::check_hresult(SHCreateItemFromParsingName(path.c_str(), nullptr, IID_PPV_ARGS(&item)));
        ComPtr<IShellItemArray> selection;
        winrt::check_hresult(SHCreateShellItemArrayFromShellItem(item.Get(), IID_PPV_ARGS(&selection)));
        const auto command = CreateCommand(factory);
        EXPCMDSTATE state{};
        const auto fast = [&](IShellItemArray* selected, HRESULT expected) {
            const auto beforeCatalogue = catalogueLookups;
            const auto beforeAttributes = attributeLookups;
            if (command->GetState(selected, FALSE, &state) != expected || state != ECS_HIDDEN ||
                catalogueLookups != beforeCatalogue || attributeLookups != beforeAttributes)
            {
                throw std::runtime_error("Fast state must hide or defer without opening the catalogue or inspecting selected files.");
            }
        };
        fast(nullptr, S_OK);
        fast(selection.Get(), E_PENDING);
        const std::vector<std::wstring> expected{ L"Files - fixture" };
        if (Titles(command.Get()) != expected)
        {
            throw std::runtime_error("Enumeration after deferred state must use the supplied selection.");
        }
        consumerPolicy = 0;
        fast(selection.Get(), S_OK);
        if (!Titles(command.Get()).empty())
        {
            throw std::runtime_error("A disabled consumer must not expose cached commands.");
        }
        consumerPolicy.reset();
        globalPolicy = 0;
        fast(selection.Get(), S_OK);
        modulePolicy = 1;
        fast(selection.Get(), E_PENDING);
        globalPolicy.reset();
        modulePolicy.reset();
        winrt::check_hresult(command->GetState(selection.Get(), TRUE, &state));
        if (state != ECS_ENABLED || Titles(command.Get()) != expected)
        {
            throw std::runtime_error("Slow visibility and file-only commands must recover after policy removal.");
        }
        const auto catalogue = DataDirectory() / L"catalogue.json";
        const auto saved = DataDirectory() / L"enabled.json";
        std::filesystem::rename(catalogue, saved);
        const auto updated = std::chrono::duration_cast<std::chrono::seconds>(std::chrono::system_clock::now().time_since_epoch()).count();
        std::ofstream(catalogue) << R"({"enabled":false,"updated":)" << updated << "}";
        fast(selection.Get(), E_PENDING);
        winrt::check_hresult(command->GetState(selection.Get(), TRUE, &state));
        if (state != ECS_HIDDEN || !Titles(command.Get()).empty())
        {
            throw std::runtime_error("Slow state and enumeration must honor a newly disabled catalogue.");
        }
        std::filesystem::remove(catalogue);
        std::filesystem::rename(saved, catalogue);
        std::wcout << L"PASS fast state avoids filesystem reads and honors disabled policy\n";
    }

    void Verify(IClassFactory* factory, IExplorerCommand* classic, const wchar_t* path, const wchar_t* mediaPrefix)
    {
        ComPtr<IShellItem> item;
        winrt::check_hresult(SHCreateItemFromParsingName(path, nullptr, IID_PPV_ARGS(&item)));
        ComPtr<IShellItemArray> selection;
        winrt::check_hresult(SHCreateShellItemArrayFromShellItem(item.Get(), IID_PPV_ARGS(&selection)));
        const auto modern = CreateCommand(factory);
        EXPCMDSTATE state{};
        const auto fast = modern->GetState(selection.Get(), FALSE, &state);
        if (fast != S_OK && fast != E_PENDING)
        {
            winrt::check_hresult(fast);
        }
        if (mediaPrefix && fast != E_PENDING)
        {
            throw std::runtime_error("Unverified media must defer classification on the fast state path.");
        }
        winrt::check_hresult(modern->GetState(selection.Get(), TRUE, &state));
        const auto expected = Titles(modern.Get());
        if (mediaPrefix && std::none_of(expected.begin(), expected.end(), [&](const auto& title) { return title.starts_with(mediaPrefix); }))
        {
            throw std::runtime_error("The catalogue must include applicable image/audio demo scripts.");
        }
        if (!mediaPrefix && std::any_of(expected.begin(), expected.end(), [](const auto& title) { return title.starts_with(L"Image -") || title.starts_with(L"Audio -"); }))
        {
            throw std::runtime_error("An invalid/non-media selection exposes media scripts.");
        }

        ComPtr<IObjectWithSelection> stored;
        winrt::check_hresult(classic->QueryInterface(IID_PPV_ARGS(&stored)));
        if (classic->GetState(selection.Get(), FALSE, &state) != E_PENDING || Titles(classic) != expected)
        {
            throw std::runtime_error("A deferred replacement selection must supersede commands from the previous menu.");
        }
        winrt::check_hresult(stored->SetSelection(selection.Get()));
        if (Titles(classic) != expected)
        {
            throw std::runtime_error("Classic enumeration without GetState differs from the modern menu.");
        }
        winrt::check_hresult(classic->GetState(nullptr, TRUE, &state));
        winrt::check_hresult(stored->SetSelection(selection.Get()));
        if (Titles(classic) != expected)
        {
            throw std::runtime_error("Reapplying the selection drops applicable media scripts.");
        }
        std::wcout << L"PASS classic/modern parity: " << path << L" (" << expected.size() << L" commands)\n";

        std::vector<double> fastTimes;
        std::vector<double> verifiedTimes;
        std::vector<double> classicTimes;
        for (int i = 0; i < 110; ++i)
        {
            const auto command = CreateCommand(factory);
            const auto start = std::chrono::steady_clock::now();
            const auto result = command->GetState(selection.Get(), FALSE, &state);
            const auto fastEnd = std::chrono::steady_clock::now();
            if (result != S_OK && result != E_PENDING)
            {
                winrt::check_hresult(result);
            }
            winrt::check_hresult(command->GetState(selection.Get(), TRUE, &state));
            const auto verifiedEnd = std::chrono::steady_clock::now();
            winrt::check_hresult(stored->SetSelection(selection.Get()));
            const auto classicStart = std::chrono::steady_clock::now();
            if (Titles(classic) != expected)
            {
                throw std::runtime_error("Repeated enumeration changed menu contents.");
            }
            const auto end = std::chrono::steady_clock::now();
            if (i >= 10)
            {
                fastTimes.push_back(std::chrono::duration<double, std::milli>(fastEnd - start).count());
                verifiedTimes.push_back(std::chrono::duration<double, std::milli>(verifiedEnd - fastEnd).count());
                classicTimes.push_back(std::chrono::duration<double, std::milli>(end - classicStart).count());
            }
        }
        std::sort(fastTimes.begin(), fastTimes.end());
        std::sort(verifiedTimes.begin(), verifiedTimes.end());
        std::sort(classicTimes.begin(), classicTimes.end());
        std::wcout << L"P95 menu latency: fast=" << fastTimes[95] << L"ms; verified=" << verifiedTimes[95]
                   << L"ms; classic=" << classicTimes[95] << L"ms\n";
        if (fastTimes[95] >= 10 || verifiedTimes[95] >= 20 || classicTimes[95] >= 20)
        {
            throw std::runtime_error("Menu latency exceeded 10ms fast / 20ms verified or classic thresholds.");
        }
    }
}

int wmain(int argc, wchar_t** argv)
{
    if (argc < 4)
    {
        std::cerr << "Usage: ShellExtensionTests.exe <--isolated | shell DLL> <valid PNG> <valid WAV> [invalid/non-media paths...]\n";
        return 2;
    }
    try
    {
        winrt::init_apartment(winrt::apartment_type::single_threaded);
        const auto isolated = std::wstring_view(argv[1]) == L"--isolated";
        std::unique_ptr<CatalogueFixture> fixture;
        if (isolated)
        {
            fixture = std::make_unique<CatalogueFixture>();
            VerifyIntegrationLifetime(fixture->root);
            VerifyCacheSharing();
            VerifySelectionContract(fixture->root);
        }
        const std::unique_ptr<std::remove_pointer_t<HMODULE>, decltype(&FreeLibrary)> extension{ isolated ? nullptr : LoadLibraryW(argv[1]), FreeLibrary };
        if (!isolated && !extension)
        {
            winrt::throw_last_error();
        }
        const auto getClass = isolated ? DllGetClassObject : reinterpret_cast<HRESULT(__stdcall*)(REFCLSID, REFIID, void**)>(GetProcAddress(extension.get(), "DllGetClassObject"));
        if (!getClass)
        {
            winrt::throw_last_error();
        }
        ComPtr<IClassFactory> factory;
        winrt::check_hresult(getClass(__uuidof(ScriptCommand), IID_PPV_ARGS(&factory)));
        if (isolated)
        {
            VerifyFastState(factory.Get(), fixture->root);
            VerifyCatalogueContention(factory.Get(), argv[2]);
        }
        const auto classic = CreateCommand(factory.Get());
        Verify(factory.Get(), classic.Get(), argv[2], L"Image -");
        Verify(factory.Get(), classic.Get(), argv[3], L"Audio -");
        for (int i = 4; i < argc; ++i)
        {
            Verify(factory.Get(), classic.Get(), argv[i], nullptr);
        }
        const auto parse = [](const wchar_t* path) {
            PIDLIST_ABSOLUTE raw = nullptr;
            winrt::check_hresult(SHParseDisplayName(path, nullptr, &raw, 0, nullptr));
            return std::unique_ptr<std::remove_pointer_t<PIDLIST_ABSOLUTE>, decltype(&CoTaskMemFree)>{ raw, CoTaskMemFree };
        };
        const auto image = parse(argv[2]);
        const auto audio = parse(argv[3]);
        PCIDLIST_ABSOLUTE items[]{ image.get(), audio.get() };
        ComPtr<IShellItemArray> multiple;
        winrt::check_hresult(SHCreateShellItemArrayFromIDLists(2, items, &multiple));
        const auto modern = CreateCommand(factory.Get());
        EXPCMDSTATE state{};
        winrt::check_hresult(modern->GetState(multiple.Get(), TRUE, &state));
        const auto expected = Titles(modern.Get());
        ComPtr<IObjectWithSelection> stored;
        winrt::check_hresult(classic.As(&stored));
        winrt::check_hresult(stored->SetSelection(multiple.Get()));
        if (Titles(classic.Get()) != expected ||
            std::any_of(expected.begin(), expected.end(), [](const auto& title) { return title.starts_with(L"Image -") || title.starts_with(L"Audio -"); }))
        {
            throw std::runtime_error("Multiple selections must preserve file-only matching in both menus.");
        }
        std::wcout << L"PASS multiple selections preserve file-only matching\n";
        winrt::check_hresult(stored->SetSelection(nullptr));
        winrt::check_hresult(classic->GetState(nullptr, TRUE, &state));
        if (state != ECS_HIDDEN || !Titles(classic.Get()).empty())
        {
            throw std::runtime_error("Clearing the selection must hide the menu and remove all commands.");
        }
        std::wcout << L"PASS clearing selection removes all commands\n";
        return 0;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << '\n';
        return 1;
    }
    catch (const winrt::hresult_error& error)
    {
        std::cerr << "HRESULT 0x" << std::hex << error.code().value << ": " << winrt::to_string(error.message()) << '\n';
        return 1;
    }
}
