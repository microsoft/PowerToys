#include <CppUnitTest.h>

#include "../../PathConversion.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace WslPathUnitTests
{
    TEST_CLASS(PathConversionTests)
    {
    public:
        TEST_METHOD(ConvertsDrivePathsWithoutQuotingOrChangingTheirCase)
        {
            Assert::IsTrue(wsl_path::convert(L"D:\\My Files\\caf\u00E9.txt") == L"/mnt/d/My Files/caf\u00E9.txt");
            Assert::IsTrue(wsl_path::convert(L"C:\\") == L"/mnt/c/");
        }

        TEST_METHOD(ConvertsBothWslShareNamesAndDistroRoots)
        {
            Assert::IsTrue(wsl_path::convert(LR"(\\WSL.Localhost\Ubuntu\home\me)") == L"/home/me");
            Assert::IsTrue(wsl_path::convert(LR"(\\wsl$\Debian)") == L"/");
        }

        TEST_METHOD(ConvertsExtendedLengthPaths)
        {
            const auto leaf = std::wstring(300, L'a');
            Assert::IsTrue(wsl_path::convert(LR"(\\?\C:\src\)" + leaf) == L"/mnt/c/src/" + leaf);
            Assert::IsTrue(wsl_path::convert(LR"(\\?\UNC\wsl$\Ubuntu\etc\hosts)") == L"/etc/hosts");
        }

        TEST_METHOD(RejectsUnmappablePathsAndAmbiguousLines)
        {
            for (const auto path : { L"", L"C:relative", LR"(\\server\share\file)", LR"(\\wsl.localhost\)", LR"(\\wsl$\\home)", LR"(\\?\GLOBALROOT\Device)", L"C:\\one\n two" })
            {
                Assert::IsFalse(wsl_path::convert(path).has_value(), path);
            }
        }

        TEST_METHOD(UsesResolvedDriveRootsOnlyForDrivePaths)
        {
            const wsl_path::drive_root_resolver custom = [](wchar_t drive) -> std::optional<std::wstring> {
                return drive == L'd' ? std::nullopt : std::optional<std::wstring>{ std::wstring{ L"/media/" } + drive };
            };
            Assert::IsTrue(wsl_path::convert(LR"(C:\src\a b)", custom) == L"/media/c/src/a b");
            Assert::IsTrue(wsl_path::convert(LR"(C:\)", custom) == L"/media/c/");
            Assert::IsTrue(wsl_path::convert(LR"(\\wsl.localhost\Ubuntu\home)", custom) == L"/home");
            Assert::IsFalse(wsl_path::convert(LR"(D:\data)", custom).has_value());
        }
    };
}
