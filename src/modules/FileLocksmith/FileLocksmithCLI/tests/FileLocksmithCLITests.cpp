#include "pch.h"
#include "CppUnitTest.h"
#include "../CLILogic.h"
#include "../resource.h"
#include <common/version/version.h>
#include <initializer_list>
#include <map>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace FileLocksmithCLIUnitTests
{
    struct MockProcessFinder : IProcessFinder
    {
        std::vector<ProcessResult> results;
        int callCount = 0;
        std::vector<std::wstring> receivedPaths;
        std::vector<ProcessResult> find(const std::vector<std::wstring>& paths) override
        {
            ++callCount;
            receivedPaths = paths;
            return results;
        }
    };

    struct MockProcessTerminator : IProcessTerminator
    {
        bool shouldSucceed = true;
        std::vector<DWORD> terminatedPids;
        bool terminate(DWORD pid) override
        {
            terminatedPids.push_back(pid);
            return shouldSucceed;
        }
    };

    struct MockStringProvider : IStringProvider
    {
        std::map<UINT, std::wstring> strings;
        std::wstring GetString(UINT id) override
        {
            if (strings.count(id)) return strings[id];
            return L"String_" + std::to_wstring(id);
        }
    };

    TEST_CLASS(CLITests)
    {
    public:
        
        TEST_METHOD(TestNoArgs)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe" };
            auto result = run_command(1, argv, finder, terminator, strings);
            
            Assert::AreEqual(1, result.exit_code);
            Assert::AreEqual(std::wstring(L"help"), result.command_name);
        }

        TEST_METHOD(TestHelp)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe", (wchar_t*)L"--help" };
            auto result = run_command(2, argv, finder, terminator, strings);
            
            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"help"), result.command_name);
        }

        TEST_METHOD(TestFindProcesses)
        {
            MockProcessFinder finder;
            finder.results = { { L"process", 123, L"user", { L"file1" } } };
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe", (wchar_t*)L"file1" };
            auto result = run_command(2, argv, finder, terminator, strings);
            
            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"query"), result.command_name);
            Assert::IsTrue(result.output.find(L"123") != std::wstring::npos);
            Assert::IsTrue(result.output.find(L"process") != std::wstring::npos);
        }

        TEST_METHOD(TestJsonOutput)
        {
            MockProcessFinder finder;
            finder.results = { { L"process", 123, L"user", { L"file1" } } };
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe", (wchar_t*)L"file1", (wchar_t*)L"--json" };
            auto result = run_command(3, argv, finder, terminator, strings);
            
            Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(result.output.c_str());

            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"query-json"), result.command_name);
            Assert::IsTrue(result.output.find(L"\"pid\"") != std::wstring::npos);
            Assert::IsTrue(result.output.find(L"123") != std::wstring::npos);
        }

        TEST_METHOD(TestKill)
        {
            MockProcessFinder finder;
            finder.results = { { L"process", 123, L"user", { L"file1" } } };
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe", (wchar_t*)L"file1", (wchar_t*)L"--kill" };
            auto result = run_command(3, argv, finder, terminator, strings);
            
            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"kill"), result.command_name);
            Assert::AreEqual((size_t)1, terminator.terminatedPids.size());
            Assert::AreEqual((DWORD)123, terminator.terminatedPids[0]);
        }

        TEST_METHOD(TestTimeout)
        {
            MockProcessFinder finder;
            // Always return results so it waits
            finder.results = { { L"process", 123, L"user", { L"file1" } } };
            MockProcessTerminator terminator;
            MockStringProvider strings;
            
            wchar_t* argv[] = { (wchar_t*)L"exe", (wchar_t*)L"file1", (wchar_t*)L"--wait", (wchar_t*)L"--timeout", (wchar_t*)L"100" };
            auto result = run_command(5, argv, finder, terminator, strings);
            
            Assert::AreEqual(1, result.exit_code);
            Assert::AreEqual(std::wstring(L"query-wait"), result.command_name);
        }

        TEST_METHOD(TestVersion)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;

            auto result = run_args({ L"exe", L"--version" }, finder, terminator, strings);

            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"version"), result.command_name);
            Assert::AreEqual(L"PowerToys File Locksmith CLI " + get_std_product_version(false) + L"\n", result.output);
            Assert::AreEqual(std::wstring(), result.error_output);
            Assert::AreEqual(0, finder.callCount);
        }

        TEST_METHOD(TestHelpAliases)
        {
            for (const wchar_t* flag : { L"-h", L"-?", L"/?" })
            {
                MockProcessFinder finder;
                MockProcessTerminator terminator;
                MockStringProvider strings;
                strings.strings[IDS_USAGE] = L"usage text";

                auto result = run_args({ L"exe", flag }, finder, terminator, strings);

                Assert::AreEqual(0, result.exit_code);
                Assert::AreEqual(std::wstring(L"help"), result.command_name);
                Assert::AreEqual(std::wstring(L"usage text"), result.output);
                Assert::AreEqual(std::wstring(), result.error_output);
                Assert::AreEqual(0, finder.callCount);
            }
        }

        TEST_METHOD(TestUnknownOptions)
        {
            for (const wchar_t* flag : { L"--bogus-flag", L"-x", L"-" })
            {
                MockProcessFinder finder;
                MockProcessTerminator terminator;
                MockStringProvider strings;
                strings.strings[IDS_ERROR_UNKNOWN_OPTION] = L"Error: Unknown option: %1\n";

                auto result = run_args({ L"exe", flag }, finder, terminator, strings);

                Assert::AreEqual(1, result.exit_code);
                Assert::AreEqual(std::wstring(L"unknown"), result.command_name);
                Assert::AreEqual(std::wstring(), result.output);
                Assert::AreEqual(std::wstring(L"Error: Unknown option: ") + flag + L"\n", result.error_output);
                Assert::AreEqual(0, finder.callCount);
            }
        }

        TEST_METHOD(TestVersionWithUnknownOption)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;
            strings.strings[IDS_ERROR_UNKNOWN_OPTION] = L"Error: Unknown option: %1\n";

            auto result = run_args({ L"exe", L"--version", L"--bogus-flag" }, finder, terminator, strings);

            Assert::AreEqual(1, result.exit_code);
            Assert::AreEqual(std::wstring(L"unknown"), result.command_name);
            Assert::AreEqual(std::wstring(), result.output);
            Assert::AreEqual(std::wstring(L"Error: Unknown option: --bogus-flag\n"), result.error_output);
            Assert::AreEqual(0, finder.callCount);
        }

        TEST_METHOD(TestVersionWithOtherArgumentsRejected)
        {
            const std::vector<std::vector<const wchar_t*>> cases = {
                { L"exe", L"--version", L"file.txt" },
                { L"exe", L"--kill", L"file.txt", L"--version" },
                { L"exe", L"--version", L"--json" },
                { L"exe", L"--version", L"--timeout", L"100" },
                { L"exe", L"--version", L"--timeout", L"abc" },
                { L"exe", L"--version", L"--" },
                { L"exe", L"--version", L"--", L"--bogus" },
            };

            for (const auto& args : cases)
            {
                MockProcessFinder finder;
                MockProcessTerminator terminator;
                MockStringProvider strings;
                strings.strings[IDS_ERROR_VERSION_WITH_ARGS] = L"Error: --version cannot be combined with other options or file paths.\n";

                auto result = run_args_vec(args, finder, terminator, strings);

                Assert::AreEqual(1, result.exit_code);
                Assert::AreEqual(std::wstring(L"version"), result.command_name);
                Assert::AreEqual(std::wstring(), result.output);
                Assert::AreEqual(std::wstring(L"Error: --version cannot be combined with other options or file paths.\n"), result.error_output);
                Assert::AreEqual(0, finder.callCount);
            }
        }

        TEST_METHOD(TestHelpOverridesUnknownOptionRegardlessOfOrder)
        {
            const std::vector<std::vector<const wchar_t*>> cases = {
                { L"exe", L"--help", L"--bogus-flag" },
                { L"exe", L"--bogus-flag", L"--help" },
                { L"exe", L"--bogus-flag", L"-h" },
            };

            for (const auto& args : cases)
            {
                MockProcessFinder finder;
                MockProcessTerminator terminator;
                MockStringProvider strings;
                strings.strings[IDS_USAGE] = L"usage text";

                auto result = run_args_vec(args, finder, terminator, strings);

                Assert::AreEqual(0, result.exit_code);
                Assert::AreEqual(std::wstring(L"help"), result.command_name);
                Assert::AreEqual(std::wstring(L"usage text"), result.output);
                Assert::AreEqual(std::wstring(), result.error_output);
                Assert::AreEqual(0, finder.callCount);
            }
        }

        TEST_METHOD(TestJsonWithUnknownOptionWritesErrorToStderr)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;
            strings.strings[IDS_ERROR_UNKNOWN_OPTION] = L"Error: Unknown option: %1\n";

            auto result = run_args({ L"exe", L"--json", L"--bogus-flag" }, finder, terminator, strings);

            Assert::AreEqual(1, result.exit_code);
            Assert::AreEqual(std::wstring(L"unknown"), result.command_name);
            Assert::AreEqual(std::wstring(), result.output);
            Assert::AreEqual(std::wstring(L"Error: Unknown option: --bogus-flag\n"), result.error_output);
            Assert::AreEqual(0, finder.callCount);
        }

        TEST_METHOD(TestEndOfOptionsSeparator)
        {
            for (const wchar_t* literalArg : { L"--version", L"--bogus-flag", L"-h", L"-", L"--" })
            {
                MockProcessFinder finder;
                MockProcessTerminator terminator;
                MockStringProvider strings;

                auto result = run_args({ L"exe", L"--", literalArg }, finder, terminator, strings);

                Assert::AreEqual(0, result.exit_code);
                Assert::AreEqual(std::wstring(L"query"), result.command_name);
                Assert::AreEqual(std::wstring(), result.error_output);
                Assert::AreEqual(1, finder.callCount);
                Assert::AreEqual(size_t{ 1 }, finder.receivedPaths.size());
                Assert::AreEqual(std::wstring(literalArg), finder.receivedPaths[0]);
            }
        }

        TEST_METHOD(TestEndOfOptionsSeparatorWithPriorFlags)
        {
            MockProcessFinder finder;
            finder.results = { { L"process", 123, L"user", { L"-file.txt" } } };
            MockProcessTerminator terminator;
            MockStringProvider strings;

            auto result = run_args({ L"exe", L"--json", L"--", L"-file.txt", L"--kill" }, finder, terminator, strings);

            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"query-json"), result.command_name);
            Assert::AreEqual(std::wstring(), result.error_output);
            Assert::AreEqual(1, finder.callCount);
            Assert::AreEqual(size_t{ 2 }, finder.receivedPaths.size());
            Assert::AreEqual(std::wstring(L"-file.txt"), finder.receivedPaths[0]);
            Assert::AreEqual(std::wstring(L"--kill"), finder.receivedPaths[1]);
            Assert::AreEqual(size_t{ 0 }, terminator.terminatedPids.size());
        }

        TEST_METHOD(TestEndOfOptionsWithoutPaths)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;
            strings.strings[IDS_ERROR_NO_PATHS] = L"Error: No paths specified.\n";

            auto result = run_args({ L"exe", L"--" }, finder, terminator, strings);

            Assert::AreEqual(1, result.exit_code);
            Assert::AreEqual(std::wstring(L"query"), result.command_name);
            Assert::AreEqual(std::wstring(L"Error: No paths specified.\n"), result.output);
            Assert::AreEqual(std::wstring(), result.error_output);
            Assert::AreEqual(0, finder.callCount);
        }

        TEST_METHOD(TestDriveRelativePathAllowed)
        {
            MockProcessFinder finder;
            MockProcessTerminator terminator;
            MockStringProvider strings;

            auto result = run_args({ L"exe", L"/foo/bar.txt" }, finder, terminator, strings);

            Assert::AreEqual(0, result.exit_code);
            Assert::AreEqual(std::wstring(L"query"), result.command_name);
            Assert::AreEqual(std::wstring(), result.error_output);
            Assert::AreEqual(1, finder.callCount);
            Assert::AreEqual(size_t{ 1 }, finder.receivedPaths.size());
            Assert::AreEqual(std::wstring(L"/foo/bar.txt"), finder.receivedPaths[0]);
        }

    private:
        static CommandResult run_args(
            std::initializer_list<const wchar_t*> rawArgs,
            IProcessFinder& finder,
            IProcessTerminator& terminator,
            IStringProvider& strings)
        {
            return run_args_vec(std::vector<const wchar_t*>(rawArgs.begin(), rawArgs.end()), finder, terminator, strings);
        }

        static CommandResult run_args_vec(
            const std::vector<const wchar_t*>& rawArgs,
            IProcessFinder& finder,
            IProcessTerminator& terminator,
            IStringProvider& strings)
        {
            std::vector<std::wstring> ownedArgs(rawArgs.begin(), rawArgs.end());
            std::vector<wchar_t*> argv;
            argv.reserve(ownedArgs.size());
            for (auto& arg : ownedArgs)
            {
                argv.push_back(arg.data());
            }

            return run_command(static_cast<int>(argv.size()), argv.data(), finder, terminator, strings);
        }
    };
}
