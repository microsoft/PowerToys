#include "pch.h"
#include "template_folder.h"
#include "template_item.h"
#include "TestSupport.h"
#include <CppUnitTest.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace newplus;
using namespace newplus_unit_tests;

namespace NewPlusUnitTests
{
    TEST_CLASS(TemplateFolderTests)
    {
    public:
        TEST_METHOD(SinglePassScanSortsDirsBeforeFilesAndExcludesHiddenAndSystemFiles)
        {
            ScopedTempDir temp(L"newplus_tf_scan");
            template_folder::clear_cache();

            // Create dirs (including a READONLY custom-icon folder and SYSTEM folder) and files
            const auto dir_b = temp.path() / L"B_Folder";
            const auto dir_a = temp.path() / L"A_Folder";
            const auto dir_custom = temp.path() / L"C_CustomFolder";
            std::filesystem::create_directory(dir_b);
            std::filesystem::create_directory(dir_a);
            std::filesystem::create_directory(dir_custom);
            SetFileAttributesW(dir_custom.c_str(), FILE_ATTRIBUTE_READONLY);

            const auto file_z = temp.path() / L"Z_Note.txt";
            const auto file_a = temp.path() / L"A_Doc.md";
            const auto file_hidden = temp.path() / L"Hidden.txt";
            const auto file_system = temp.path() / L"desktop.ini";
            WriteTextFile(file_z, "z");
            WriteTextFile(file_a, "a");
            WriteTextFile(file_hidden, "h");
            WriteTextFile(file_system, "s");
            SetFileAttributesW(file_hidden.c_str(), FILE_ATTRIBUTE_HIDDEN);
            SetFileAttributesW(file_system.c_str(), FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM);

            template_folder folder(temp.path());
            folder.rescan_template_folder();

            Assert::AreEqual(static_cast<size_t>(5), folder.list_of_templates.size());
            Assert::AreEqual(std::wstring(L"A_Folder"), folder.get_template_item(0)->path.filename().wstring());
            Assert::IsTrue(folder.get_template_item(0)->is_dir);
            Assert::AreEqual(std::wstring(L"B_Folder"), folder.get_template_item(1)->path.filename().wstring());
            Assert::IsTrue(folder.get_template_item(1)->is_dir);
            Assert::AreEqual(std::wstring(L"C_CustomFolder"), folder.get_template_item(2)->path.filename().wstring());
            Assert::IsTrue(folder.get_template_item(2)->is_dir);
            Assert::AreEqual(std::wstring(L"A_Doc.md"), folder.get_template_item(3)->path.filename().wstring());
            Assert::IsFalse(folder.get_template_item(3)->is_dir);
            Assert::AreEqual(std::wstring(L"Z_Note.txt"), folder.get_template_item(4)->path.filename().wstring());
            Assert::IsFalse(folder.get_template_item(4)->is_dir);
        }

        TEST_METHOD(CacheReusesItemsWhenUnchangedAndRescansOnAddRenameDelete)
        {
            ScopedTempDir temp(L"newplus_tf_cache");
            template_folder::clear_cache();

            const auto file_a = temp.path() / L"01. Alpha.txt";
            WriteTextFile(file_a, "alpha");

            // Move mtime into the past (past the 50 ms racy-mtime window) so the cache is eligible for reuse
            ShiftFileTime(temp.path(), -20'000'000LL);

            template_folder first(temp.path());
            first.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), first.list_of_templates.size());
            const auto* first_ptr = first.get_template_item(0).get();

            // Unchanged folder: second scan must hit the cache and return the exact same shared_ptr instance
            template_folder second(temp.path());
            second.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), second.list_of_templates.size());
            Assert::IsTrue(first_ptr == second.get_template_item(0).get());

            // Add a file -> mtime updates (and is within racy window), triggering immediate rescan
            const auto file_b = temp.path() / L"02. Beta.txt";
            WriteTextFile(file_b, "beta");

            template_folder third(temp.path());
            third.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(2), third.list_of_templates.size());
            Assert::IsTrue(first_ptr != third.get_template_item(0).get());

            // Rename file_b -> 02. Gamma.txt immediately (even within the same NTFS clock tick)
            const auto file_g = temp.path() / L"02. Gamma.txt";
            std::filesystem::rename(file_b, file_g);

            template_folder fourth(temp.path());
            fourth.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(2), fourth.list_of_templates.size());
            Assert::AreEqual(std::wstring(L"02. Gamma.txt"), fourth.get_template_item(1)->path.filename().wstring());

            // Delete file_a immediately (even within the same NTFS clock tick)
            std::filesystem::remove(file_a);

            template_folder fifth(temp.path());
            fifth.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), fifth.list_of_templates.size());
            Assert::AreEqual(std::wstring(L"02. Gamma.txt"), fifth.get_template_item(0)->path.filename().wstring());
        }

        TEST_METHOD(RacyMtimeScanDoesNotPoisonCacheAndInvalidatesStaleEntry)
        {
            ScopedTempDir temp(L"newplus_tf_racy");
            template_folder::clear_cache();

            const auto file_a = temp.path() / L"01. Alpha.txt";
            WriteTextFile(file_a, "alpha");

            // Pin mtime to "now" so the scan runs inside the 50 ms racy-mtime window.
            FILETIME racy_mtime{};
            GetSystemTimeAsFileTime(&racy_mtime);
            SetFileLastWriteTime(temp.path(), racy_mtime);

            template_folder racy_scan(temp.path());
            racy_scan.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), racy_scan.list_of_templates.size());

            // Add another file and restore the exact same mtime to simulate a same-tick NTFS edit.
            const auto file_b = temp.path() / L"02. Beta.txt";
            WriteTextFile(file_b, "beta");
            SetFileLastWriteTime(temp.path(), racy_mtime);

            // Wait past the 50 ms racy-mtime guard; mtime is unchanged, so a poisoned cache would return 1 item.
            Sleep(75);

            template_folder after_window(temp.path());
            after_window.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(2), after_window.list_of_templates.size());
            Assert::AreEqual(std::wstring(L"02. Beta.txt"), after_window.get_template_item(1)->path.filename().wstring());

            // Now that mtime is outside the racy window, the cache should be populated and reused.
            const auto* cached_ptr = after_window.get_template_item(0).get();
            template_folder cached_hit(temp.path());
            cached_hit.rescan_template_folder();
            Assert::IsTrue(cached_ptr == cached_hit.get_template_item(0).get());

            // Verify a racy scan also invalidates any previously cached entry for the same folder.
            ShiftFileTime(temp.path(), -20'000'000LL);
            const FILETIME old_mtime = GetFileLastWriteTime(temp.path());
            template_folder populated(temp.path());
            populated.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(2), populated.list_of_templates.size());

            std::filesystem::remove(file_b);
            GetSystemTimeAsFileTime(&racy_mtime);
            SetFileLastWriteTime(temp.path(), racy_mtime);
            template_folder racy_invalidation(temp.path());
            racy_invalidation.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), racy_invalidation.list_of_templates.size());

            // Even if the folder mtime matches old_mtime again, the stale 2-item cache entry must be gone.
            SetFileLastWriteTime(temp.path(), old_mtime);
            template_folder post_invalidation(temp.path());
            post_invalidation.rescan_template_folder();
            Assert::AreEqual(static_cast<size_t>(1), post_invalidation.list_of_templates.size());
            Assert::AreEqual(std::wstring(L"01. Alpha.txt"), post_invalidation.get_template_item(0)->path.filename().wstring());
        }

        TEST_METHOD(MissingFolderCreationIsConditional)
        {
            ScopedTempDir temp(L"newplus_tf_missing");
            template_folder::clear_cache();

            const auto missing = temp.path() / L"DoesNotExistYet";
            template_folder folder(missing);

            folder.rescan_template_folder(false);
            Assert::IsFalse(std::filesystem::exists(missing));
            Assert::AreEqual(static_cast<size_t>(0), folder.list_of_templates.size());

            folder.rescan_template_folder(true);
            Assert::IsTrue(std::filesystem::is_directory(missing));
            Assert::AreEqual(static_cast<size_t>(0), folder.list_of_templates.size());
        }

        TEST_METHOD(MenuTitleRespectsCachedIsDirAndDisplayFlags)
        {
            ScopedTempDir temp(L"newplus_tf_title");
            const auto folder_with_dot = temp.path() / L"01. v1.0 Folder";
            const auto file_with_digits = temp.path() / L"02. Report.txt";
            const auto numeric_file = temp.path() / L"001231.txt";
            const auto numeric_folder = temp.path() / L"001231";
            std::filesystem::create_directory(folder_with_dot);
            std::filesystem::create_directory(numeric_folder);
            WriteTextFile(file_with_digits, "r");
            WriteTextFile(numeric_file, "n");

            template_item dir_item(folder_with_dot, FILE_ATTRIBUTE_DIRECTORY);
            template_item file_item(file_with_digits, FILE_ATTRIBUTE_NORMAL);
            template_item num_file_item(numeric_file, FILE_ATTRIBUTE_NORMAL);
            template_item num_dir_item(numeric_folder, FILE_ATTRIBUTE_DIRECTORY);

            // Folder name keeps ".0 Folder" even when show_extension is false
            Assert::AreEqual(std::wstring(L"v1.0 Folder"), dir_item.get_menu_title(false, false, false));
            Assert::AreEqual(std::wstring(L"01. v1.0 Folder"), dir_item.get_menu_title(false, true, false));

            // File hides extension when show_extension is false
            Assert::AreEqual(std::wstring(L"Report"), file_item.get_menu_title(false, false, false));
            Assert::AreEqual(std::wstring(L"Report.txt"), file_item.get_menu_title(true, false, false));
            Assert::AreEqual(std::wstring(L"02. Report.txt"), file_item.get_menu_title(true, true, false));

            // Digit-only names are preserved
            Assert::AreEqual(std::wstring(L"001231"), num_file_item.get_menu_title(false, false, false));
            Assert::AreEqual(std::wstring(L"001231"), num_dir_item.get_menu_title(false, false, false));
        }
    };
}
