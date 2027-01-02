#include "pch.h"
#include "newplus_icon_utilities.h"
#include "TestSupport.h"
#include <shobjidl.h>
#include <shlguid.h>
#include <CppUnitTest.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace newplus::icon_utilities;
using namespace newplus_unit_tests;

namespace NewPlusUnitTests
{
    namespace
    {
        class ScopedHkcuTree
        {
        public:
            explicit ScopedHkcuTree(std::wstring subkey)
                : subkey_(std::move(subkey))
            {
            }

            ~ScopedHkcuTree()
            {
                if (!subkey_.empty())
                {
                    RegDeleteTreeW(HKEY_CURRENT_USER, subkey_.c_str());
                }
            }

            ScopedHkcuTree(const ScopedHkcuTree&) = delete;
            ScopedHkcuTree& operator=(const ScopedHkcuTree&) = delete;

            bool SetDefaultValue(const std::wstring& relative_subkey, const std::wstring& value) const
            {
                const std::wstring full_key = relative_subkey.empty() ? subkey_ : (subkey_ + L"\\" + relative_subkey);
                HKEY hkey = nullptr;
                if (RegCreateKeyExW(HKEY_CURRENT_USER, full_key.c_str(), 0, nullptr, REG_OPTION_NON_VOLATILE, KEY_SET_VALUE, nullptr, &hkey, nullptr) != ERROR_SUCCESS)
                {
                    return false;
                }
                const DWORD cb = static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t));
                const LONG status = RegSetValueExW(hkey, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()), cb);
                RegCloseKey(hkey);
                return status == ERROR_SUCCESS;
            }

        private:
            std::wstring subkey_;
        };

        bool CreateShortcutWithIcon(const std::filesystem::path& lnk_path, const wchar_t* target_path, const wchar_t* icon_path, int icon_index)
        {
            Microsoft::WRL::ComPtr<IShellLinkW> link;
            if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link))))
            {
                return false;
            }
            if (FAILED(link->SetPath(target_path)))
            {
                return false;
            }
            if (FAILED(link->SetIconLocation(icon_path, icon_index)))
            {
                return false;
            }
            Microsoft::WRL::ComPtr<IPersistFile> pf;
            if (FAILED(link.As(&pf)))
            {
                return false;
            }
            return SUCCEEDED(pf->Save(lnk_path.c_str(), TRUE));
        }
    }

    TEST_CLASS(IconUtilitiesTests)
    {
    public:
        TEST_METHOD(ExtensionCacheReturnsIdenticalIconCaseInsensitivelyWithoutDiskAccess)
        {
            ScopedComInit com;
            ScopedTempDir temp(L"newplus_icon_ext");
            clear_icon_cache();

            const auto txt_lower = temp.path() / L"first.txt";
            const auto txt_upper = temp.path() / L"SECOND.TXT";
            const auto txt_missing = temp.path() / L"does_not_exist_on_disk.txt";
            WriteTextFile(txt_lower, "hello");
            WriteTextFile(txt_upper, "world");

            const std::wstring icon1 = get_explorer_icon(txt_lower, false);
            const std::wstring icon2 = get_explorer_icon(txt_upper, false);
            const std::wstring icon3 = get_explorer_icon(txt_missing, false);

            Assert::IsFalse(icon1.empty());
            Assert::AreEqual(icon1, icon2);
            Assert::AreEqual(icon1, icon3);
        }

        TEST_METHOD(PerFileIconExtensionsAreIsolatedByFullPath)
        {
            ScopedComInit com;
            ScopedTempDir temp(L"newplus_icon_lnk");
            clear_icon_cache();

            const auto lnk_a = temp.path() / L"ShortcutA.lnk";
            const auto lnk_b = temp.path() / L"ShortcutB.lnk";
            Assert::IsTrue(CreateShortcutWithIcon(lnk_a, L"C:\\Windows\\notepad.exe", L"C:\\Windows\\System32\\shell32.dll", 13));
            Assert::IsTrue(CreateShortcutWithIcon(lnk_b, L"C:\\Windows\\notepad.exe", L"C:\\Windows\\System32\\shell32.dll", 43));

            const std::wstring icon_a = get_explorer_icon(lnk_a, false);
            const std::wstring icon_b = get_explorer_icon(lnk_b, false);

            Assert::IsFalse(icon_a.empty());
            Assert::IsFalse(icon_b.empty());
            Assert::AreNotEqual(icon_a, icon_b);
            Assert::IsTrue(icon_a.find(L",13") != std::wstring::npos);
            Assert::IsTrue(icon_b.find(L",43") != std::wstring::npos);
        }

        TEST_METHOD(StandardFoldersShareCachedIconAndDesktopIniRefreshesOnChange)
        {
            ScopedComInit com;
            ScopedTempDir temp(L"newplus_icon_dir");
            clear_icon_cache();

            const auto normal_a = temp.path() / L"NormalA";
            const auto normal_b = temp.path() / L"NormalB";
            const auto custom_dir = temp.path() / L"CustomFolder";
            std::filesystem::create_directory(normal_a);
            std::filesystem::create_directory(normal_b);
            std::filesystem::create_directory(custom_dir);

            const std::wstring std_icon_a = get_explorer_icon(normal_a, true);
            const std::wstring std_icon_b = get_explorer_icon(normal_b, true);
            Assert::IsFalse(std_icon_a.empty());
            Assert::AreEqual(std_icon_a, std_icon_b);

            // Configure a custom folder icon using the Shell API (as Explorer Properties -> Customize does)
            const auto desktop_ini = custom_dir / L"desktop.ini";
            SHFOLDERCUSTOMSETTINGS fcs{};
            fcs.dwSize = sizeof(fcs);
            fcs.dwMask = FCSM_ICONFILE;
            wchar_t icon_file[] = L"C:\\Windows\\System32\\shell32.dll";
            fcs.pszIconFile = icon_file;
            fcs.iIconIndex = 13;
            Assert::IsTrue(SUCCEEDED(SHGetSetFolderCustomSettings(&fcs, custom_dir.c_str(), FCS_FORCEWRITE)));
            ShiftFileTime(desktop_ini, -20'000'000LL);

            const std::wstring custom_icon_1 = get_explorer_icon(custom_dir, true);
            Assert::IsFalse(custom_icon_1.empty());
            Assert::AreNotEqual(std_icon_a, custom_icon_1);
            Assert::IsTrue(custom_icon_1.find(L",13") != std::wstring::npos);

            // Unchanged desktop.ini (mtime past racy window) returns cached custom icon
            Assert::AreEqual(custom_icon_1, get_explorer_icon(custom_dir, true));

            // Update desktop.ini to a different icon -> cache invalidates immediately
            fcs.iIconIndex = 43;
            Assert::IsTrue(SUCCEEDED(SHGetSetFolderCustomSettings(&fcs, custom_dir.c_str(), FCS_FORCEWRITE)));

            const std::wstring custom_icon_2 = get_explorer_icon(custom_dir, true);
            Assert::AreNotEqual(custom_icon_1, custom_icon_2);
            Assert::IsTrue(custom_icon_2.find(L",43") != std::wstring::npos);

            // Remove desktop.ini -> reverts immediately to standard folder icon
            SetFileAttributesW(desktop_ini.c_str(), FILE_ATTRIBUTE_NORMAL);
            std::filesystem::remove(desktop_ini);
            Assert::AreEqual(std_icon_a, get_explorer_icon(custom_dir, true));
        }

        TEST_METHOD(RacyDesktopIniMtimeDoesNotPoisonCacheAndInvalidatesStaleEntry)
        {
            ScopedComInit com;
            ScopedTempDir temp(L"newplus_icon_racy");
            clear_icon_cache();

            const auto custom_dir = temp.path() / L"CustomFolder";
            const auto desktop_ini = custom_dir / L"desktop.ini";
            std::filesystem::create_directory(custom_dir);

            SHFOLDERCUSTOMSETTINGS fcs{};
            fcs.dwSize = sizeof(fcs);
            fcs.dwMask = FCSM_ICONFILE;
            wchar_t icon_file[] = L"C:\\Windows\\System32\\shell32.dll";
            fcs.pszIconFile = icon_file;
            fcs.iIconIndex = 13;
            Assert::IsTrue(SUCCEEDED(SHGetSetFolderCustomSettings(&fcs, custom_dir.c_str(), FCS_FORCEWRITE)));

            // Pin desktop.ini mtime to "now" so the lookup runs inside the 50 ms racy-mtime window.
            FILETIME racy_mtime{};
            GetSystemTimeAsFileTime(&racy_mtime);
            SetFileLastWriteTime(desktop_ini, racy_mtime);

            const std::wstring icon_first = get_explorer_icon(custom_dir, true);
            Assert::IsTrue(icon_first.find(L",13") != std::wstring::npos);

            // Update desktop.ini to a new icon and restore the exact same mtime to simulate a same-tick NTFS edit.
            fcs.iIconIndex = 43;
            Assert::IsTrue(SUCCEEDED(SHGetSetFolderCustomSettings(&fcs, custom_dir.c_str(), FCS_FORCEWRITE)));
            SetFileLastWriteTime(desktop_ini, racy_mtime);

            // Wait past the 50 ms racy-mtime window; a poisoned cache would return the stale ",13" icon.
            Sleep(75);

            const std::wstring icon_after_window = get_explorer_icon(custom_dir, true);
            Assert::IsTrue(icon_after_window.find(L",43") != std::wstring::npos);

            // Verify a racy lookup also erases a previously cached entry for the same folder.
            ShiftFileTime(desktop_ini, -20'000'000LL);
            const FILETIME old_mtime = GetFileLastWriteTime(desktop_ini);
            Assert::IsTrue(get_explorer_icon(custom_dir, true).find(L",43") != std::wstring::npos);

            fcs.iIconIndex = 13;
            Assert::IsTrue(SUCCEEDED(SHGetSetFolderCustomSettings(&fcs, custom_dir.c_str(), FCS_FORCEWRITE)));
            GetSystemTimeAsFileTime(&racy_mtime);
            SetFileLastWriteTime(desktop_ini, racy_mtime);
            Assert::IsTrue(get_explorer_icon(custom_dir, true).find(L",13") != std::wstring::npos);

            // Even if mtime matches old_mtime again, the stale ",43" cache entry must have been erased.
            SetFileLastWriteTime(desktop_ini, old_mtime);
            Assert::IsTrue(get_explorer_icon(custom_dir, true).find(L",13") != std::wstring::npos);
        }

        TEST_METHOD(PerFileDefaultIconSpecDetection)
        {
            Assert::IsTrue(is_per_file_default_icon_spec(L"%1"));
            Assert::IsTrue(is_per_file_default_icon_spec(L"\"%1\""));
            Assert::IsTrue(is_per_file_default_icon_spec(L"%1,0"));
            Assert::IsTrue(is_per_file_default_icon_spec(L"\"%1\",0"));
            Assert::IsTrue(is_per_file_default_icon_spec(L"%1,-1"));
            Assert::IsTrue(is_per_file_default_icon_spec(L"\"%1\",-1"));
            Assert::IsTrue(is_per_file_default_icon_spec(L"  %1  "));
            Assert::IsTrue(is_per_file_default_icon_spec(L" \"%1\" , 0 "));
            Assert::IsTrue(is_per_file_default_icon_spec(L"\"%1,0\""));

            Assert::IsFalse(is_per_file_default_icon_spec(L""));
            Assert::IsFalse(is_per_file_default_icon_spec(L"   "));
            Assert::IsFalse(is_per_file_default_icon_spec(L"shell32.dll,-1"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"C:\\app\\icon%1.ico"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"C:\\app\\icon%1.ico,0"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"\"C:\\Program Files\\App\\icon.ico\",0"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"%10"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"%1\\icon.ico"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"\"%1\"\\icon.ico"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"\"%1"));
            Assert::IsFalse(is_per_file_default_icon_spec(L"@{Microsoft.WindowsNotepad?ms-resource://txtfile.png}"));
        }

        TEST_METHOD(PercentOneDefaultIconFallsThroughToPerFilePathAndIsNeverCached)
        {
            ScopedComInit com;
            ScopedTempDir temp(L"newplus_icon_pct1");
            clear_icon_cache();

            const std::wstring suffix = std::to_wstring(GetCurrentProcessId());

            // 1. Extension outside per_file_extensions with DefaultIcon="%1" and ShellEx\IconHandler=CLSID_ShellLink:
            //    must bypass extension cache and resolve distinct per-file icons via SHGetFileInfoW(path).
            const std::wstring ih_ext = L".ptnewplusih" + suffix;
            const std::wstring ih_progid = L"PTNewPlusUnitTest.IconHandler." + suffix;
            ScopedHkcuTree ih_ext_key(L"Software\\Classes\\" + ih_ext);
            ScopedHkcuTree ih_progid_key(L"Software\\Classes\\" + ih_progid);
            Assert::IsTrue(ih_ext_key.SetDefaultValue(L"", ih_progid));
            Assert::IsTrue(ih_progid_key.SetDefaultValue(L"DefaultIcon", L"%1"));
            Assert::IsTrue(ih_progid_key.SetDefaultValue(L"ShellEx\\IconHandler", L"{00021401-0000-0000-C000-000000000046}"));

            const auto lnk_a = temp.path() / L"src_a.lnk";
            const auto lnk_b = temp.path() / L"src_b.lnk";
            Assert::IsTrue(CreateShortcutWithIcon(lnk_a, L"C:\\Windows\\notepad.exe", L"C:\\Windows\\System32\\shell32.dll", 13));
            Assert::IsTrue(CreateShortcutWithIcon(lnk_b, L"C:\\Windows\\notepad.exe", L"C:\\Windows\\System32\\shell32.dll", 43));

            const auto ih_file_a = temp.path() / (L"item_a" + ih_ext);
            const auto ih_file_b = temp.path() / (L"item_b" + ih_ext);
            std::filesystem::copy_file(lnk_a, ih_file_a);
            std::filesystem::copy_file(lnk_b, ih_file_b);

            const std::wstring ih_icon_a = get_explorer_icon(ih_file_a, false);
            const std::wstring ih_icon_b = get_explorer_icon(ih_file_b, false);
            Assert::IsFalse(is_per_file_default_icon_spec(ih_icon_a));
            Assert::IsFalse(is_per_file_default_icon_spec(ih_icon_b));
            Assert::AreNotEqual(ih_icon_a, ih_icon_b);
            Assert::IsTrue(ih_icon_a.find(L",13") != std::wstring::npos);
            Assert::IsTrue(ih_icon_b.find(L",43") != std::wstring::npos);

            // 2. Extension outside per_file_extensions with DefaultIcon="\"%1\",0" and no IconHandler:
            //    must never return or cache literal "%1".
            const std::wstring plain_ext = L".ptnewpluspct1" + suffix;
            const std::wstring plain_progid = L"PTNewPlusUnitTest.PctOne." + suffix;
            ScopedHkcuTree plain_ext_key(L"Software\\Classes\\" + plain_ext);
            ScopedHkcuTree plain_progid_key(L"Software\\Classes\\" + plain_progid);
            Assert::IsTrue(plain_ext_key.SetDefaultValue(L"", plain_progid));
            Assert::IsTrue(plain_progid_key.SetDefaultValue(L"DefaultIcon", L"\"%1\",0"));

            const auto plain_file = temp.path() / (L"plain" + plain_ext);
            WriteTextFile(plain_file, "test");
            const std::wstring plain_icon_1 = get_explorer_icon(plain_file, false);
            const std::wstring plain_icon_2 = get_explorer_icon(plain_file, false);
            Assert::IsFalse(is_per_file_default_icon_spec(plain_icon_1));
            Assert::IsFalse(is_per_file_default_icon_spec(plain_icon_2));
            Assert::AreEqual(std::wstring(), plain_icon_1);
            Assert::AreEqual(std::wstring(), plain_icon_2);

            // 3. Built-in per-file extension (.exe has DefaultIcon="%1"): fallback must not return/cache "%1".
            const auto dummy_exe = temp.path() / L"dummy.exe";
            WriteTextFile(dummy_exe, "not a pe");
            const std::wstring exe_icon = get_explorer_icon(dummy_exe, false);
            Assert::IsFalse(is_per_file_default_icon_spec(exe_icon));
        }
    };
}
