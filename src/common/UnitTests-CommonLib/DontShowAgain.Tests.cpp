#include "pch.h"

#include <common/notifications/dont_show_again.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace notifications;

namespace UnitTestsCommonLib
{
    TEST_CLASS (DontShowAgainTests)
    {
        static constexpr wchar_t TestKey[] = LR"(Software\PowerToysDontShowAgainTests)";
        static constexpr int64_t IntervalInDays = 30;

        static void SetDismissedDaysAgo(const int64_t days)
        {
            const int64_t timestamp = timeutil::now() - days * 24 * 60 * 60;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetKeyValueW(HKEY_CURRENT_USER, TestKey, nullptr, REG_QWORD, &timestamp, sizeof(timestamp)));
        }

    public:
        TEST_METHOD_INITIALIZE(Setup)
        {
            RegDeleteTreeW(HKEY_CURRENT_USER, TestKey);
        }

        TEST_METHOD_CLEANUP(Cleanup)
        {
            RegDeleteTreeW(HKEY_CURRENT_USER, TestKey);
        }

        TEST_METHOD (NeverDismissed_IsNotDisabled)
        {
            Assert::IsFalse(is_toast_disabled(TestKey, IntervalInDays));
            Assert::IsFalse(is_toast_permanently_disabled(TestKey));
        }

        TEST_METHOD (JustDismissed_IsDisabled)
        {
            Assert::IsTrue(disable_toast(TestKey));

            Assert::IsTrue(is_toast_disabled(TestKey, IntervalInDays));
            Assert::IsTrue(is_toast_permanently_disabled(TestKey));
        }

        TEST_METHOD (DismissedBeforeInterval_OnlyPermanentStaysDisabled)
        {
            SetDismissedDaysAgo(45);

            Assert::IsFalse(is_toast_disabled(TestKey, IntervalInDays));
            Assert::IsTrue(is_toast_permanently_disabled(TestKey));
        }

        TEST_METHOD (EnabledAfterDismissal_IsNotDisabled)
        {
            Assert::IsTrue(disable_toast(TestKey));

            enable_toast(TestKey);

            Assert::IsFalse(is_toast_disabled(TestKey, IntervalInDays));
            Assert::IsFalse(is_toast_permanently_disabled(TestKey));
        }
    };
}
