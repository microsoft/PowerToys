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
    };
}
