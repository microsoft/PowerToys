#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <cmath>
#include <limits>

#include <keyboardmanager/KeyboardManagerEngineLibrary/ProfileCycleHotkey.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    // The cycle hotkey comes from a "cycleHotkey" entry that is written into deviceProfiles.json by
    // hand. ProfileCycleHotkey::ParseHotkey decides whether such an entry may be registered.
    TEST_CLASS (ProfileCycleHotkeyTests)
    {
    public:
        TEST_METHOD (KeyWithCtrlAndAlt_IsAccepted)
        {
            const auto hotkey = ProfileCycleHotkey::ParseHotkey(80, false, true, true, false);
            Assert::IsTrue(hotkey.has_value());
            Assert::AreEqual(80u, hotkey->vk);
            Assert::AreEqual(static_cast<UINT>(MOD_CONTROL | MOD_ALT), hotkey->modifiers);
        }

        TEST_METHOD (ShiftTogetherWithWin_IsAccepted)
        {
            const auto hotkey = ProfileCycleHotkey::ParseHotkey(VK_F13, true, false, false, true);
            Assert::IsTrue(hotkey.has_value());
            Assert::AreEqual(static_cast<UINT>(VK_F13), hotkey->vk);
            Assert::AreEqual(static_cast<UINT>(MOD_WIN | MOD_SHIFT), hotkey->modifiers);
        }

        TEST_METHOD (FirstAndLastVirtualKey_AreAccepted)
        {
            Assert::IsTrue(ProfileCycleHotkey::ParseHotkey(1, false, true, false, false).has_value());
            Assert::AreEqual(0xFEu, ProfileCycleHotkey::ParseHotkey(0xFE, false, false, true, false).value().vk);
        }

        // "cycleHotkey": { "code": 65 } with the modifiers forgotten or misspelled would take the
        // letter A away from every program.
        TEST_METHOD (KeyWithoutModifier_IsRejected)
        {
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(65, false, false, false, false).has_value());
        }

        // Shift+A is how a capital A is typed.
        TEST_METHOD (KeyWithShiftOnly_IsRejected)
        {
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(65, false, false, false, true).has_value());
        }

        TEST_METHOD (CodeThatIsNotAVirtualKey_IsRejected)
        {
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(0, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(-1, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(0xFF, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(256, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(65601, false, true, false, false).has_value()); // 0x10041: 'A' if cut to 16 bits
        }

        // Numbers a conversion to an integer type is not defined for.
        TEST_METHOD (CodeOutsideEveryIntegerType_IsRejected)
        {
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(1e20, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(-1e20, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(std::numeric_limits<double>::infinity(), false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(std::numeric_limits<double>::quiet_NaN(), false, true, false, false).has_value());
        }

        TEST_METHOD (CodeThatIsNotAWholeNumber_IsRejected)
        {
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(65.5, false, true, false, false).has_value());
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(0.5, false, true, false, false).has_value());
        }
    };
}
