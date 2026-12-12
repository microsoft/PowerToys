#include "pch.h"
#include "helpers_variables.h"
#include "TestSupport.h"
#include <CppUnitTest.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace newplus::helpers::variables;
using namespace newplus_unit_tests;

namespace NewPlusUnitTests
{
    TEST_CLASS(EnvironmentVariablesTests)
    {
    public:
        TEST_METHOD(NoPercentFastPathReturnsUnchanged)
        {
            Assert::AreEqual(std::wstring(L"PlainTemplate.txt"), resolve_environment_variables(L"PlainTemplate.txt"));
            Assert::AreEqual(std::wstring(L""), resolve_environment_variables(L""));
        }

        TEST_METHOD(ResolvesSingleAndMultipleVarsCaseInsensitively)
        {
            ScopedEnvVar var1(L"PT_NEWPLUS_UT_FIRST", L"Alpha");
            ScopedEnvVar var2(L"PT_NEWPLUS_UT_SECOND", L"Beta");

            Assert::AreEqual(std::wstring(L"Alpha.txt"), resolve_environment_variables(L"%PT_NEWPLUS_UT_FIRST%.txt"));
            Assert::AreEqual(std::wstring(L"Alpha.txt"), resolve_environment_variables(L"%pt_newplus_ut_first%.txt"));
            Assert::AreEqual(std::wstring(L"pre_Alpha_mid_Beta_post"),
                             resolve_environment_variables(L"pre_%PT_NEWPLUS_UT_FIRST%_mid_%PT_NEWPLUS_UT_SECOND%_post"));
        }

        TEST_METHOD(UnknownVariableStripsDelimitersMatchingExistingBehavior)
        {
            ScopedEnvVar unset(L"PT_NEWPLUS_UT_MISSING", nullptr);
            Assert::AreEqual(std::wstring(L"PT_NEWPLUS_UT_MISSING.txt"),
                             resolve_environment_variables(L"%PT_NEWPLUS_UT_MISSING%.txt"));
        }

        TEST_METHOD(PercentEdgeCases)
        {
            ScopedEnvVar var(L"PT_NEWPLUS_UT_EDGE", L"Val");

            // Unmatched single '%'
            Assert::AreEqual(std::wstring(L"50% off.txt"), resolve_environment_variables(L"50% off.txt"));

            // Adjacent empty "%%" surrounding a var matches inner %VAR%
            Assert::AreEqual(std::wstring(L"%Val%"), resolve_environment_variables(L"%%PT_NEWPLUS_UT_EDGE%%"));

            // Var followed by trailing unmatched '%'
            Assert::AreEqual(std::wstring(L"Val_tail%"), resolve_environment_variables(L"%PT_NEWPLUS_UT_EDGE%_tail%"));

            // Pure "%%" remains "%%"
            Assert::AreEqual(std::wstring(L"%%"), resolve_environment_variables(L"%%"));
        }

        TEST_METHOD(ResolveDateTimeAndCombinedFilenameVariables)
        {
            ScopedEnvVar var(L"PT_NEWPLUS_UT_USER", L"Dev");

            // No '$' fast path returns unchanged
            Assert::AreEqual(std::wstring(L"SimpleFile.txt"), resolve_date_time_variables(L"SimpleFile.txt"));

            // Combined filename resolution handles env vars, parent folder name, and invalid char replacement
            const auto resolved = resolve_variables_in_filename(L"%PT_NEWPLUS_UT_USER%_$PARENT_FOLDER_NAME_a:b.txt", L"MyProject");
            Assert::AreEqual(std::wstring(L"Dev_MyProject_a b.txt"), resolved.wstring());
        }
    };
}
