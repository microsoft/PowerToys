#include <CppUnitTest.h>

#include "../../Distributions.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    std::string utf16_bytes(std::wstring_view text)
    {
        return { reinterpret_cast<const char*>(text.data()), text.size() * sizeof(wchar_t) };
    }
}

namespace WslPathUnitTests
{
    TEST_CLASS(DistributionsTests)
    {
    public:
        TEST_METHOD(AcceptsOnlyCommandLineSafeDistributionNames)
        {
            Assert::IsTrue(wsl_path::is_valid_distribution_name(L"Ubuntu-24.04"));
            Assert::IsTrue(wsl_path::is_valid_distribution_name(L"my_distro.2"));
            for (const auto name : { L"", L"two words", L"a\"b", L"a&b", L"-d", L"x\\y" })
            {
                Assert::IsFalse(wsl_path::is_valid_distribution_name(name), name);
            }
            Assert::IsFalse(wsl_path::is_valid_distribution_name(std::wstring(65, L'a')));
        }

        TEST_METHOD(ParsesUtf16AndUtf8DistributionLists)
        {
            const std::vector<std::wstring> expected{ L"Ubuntu-24.04", L"Debian" };
            Assert::IsTrue(wsl_path::parse_distribution_list(utf16_bytes(L"Ubuntu-24.04\r\nDebian\r\n")) == expected);
            Assert::IsTrue(wsl_path::parse_distribution_list(utf16_bytes(L"\xFEFFUbuntu-24.04\r\n\r\nDebian")) == expected);
            Assert::IsTrue(wsl_path::parse_distribution_list("Ubuntu-24.04\nDebian\n") == expected);
            Assert::IsTrue(wsl_path::parse_distribution_list(utf16_bytes(L"There is no distribution with the supplied name.\r\n")).empty());
        }

        TEST_METHOD(ParsesOnlySingleAbsoluteWslpathResults)
        {
            Assert::IsTrue(wsl_path::parse_drive_root("/mnt/c/\n") == L"/mnt/c");
            Assert::IsTrue(wsl_path::parse_drive_root("/c/") == L"/c");
            for (const auto output : { "", "\n", "/\n", "mnt/c/\n", "/mnt/c/\n/mnt/d/\n", "wslpath: C:/: Invalid argument\n" })
            {
                Assert::IsFalse(wsl_path::parse_drive_root(output).has_value());
            }
            Assert::IsFalse(wsl_path::parse_drive_root(utf16_bytes(L"/mnt/c/\r\n")).has_value());
        }

        TEST_METHOD(DerivesSiblingDriveRootsFromTheAutomountLayout)
        {
            Assert::IsTrue(wsl_path::sibling_drive_root(L"/mnt/c", L'd') == L"/mnt/d");
            Assert::IsTrue(wsl_path::sibling_drive_root(L"/c", L'e') == L"/e");
            Assert::IsFalse(wsl_path::sibling_drive_root(L"/mnt/system", L'd').has_value());
        }
    };
}
