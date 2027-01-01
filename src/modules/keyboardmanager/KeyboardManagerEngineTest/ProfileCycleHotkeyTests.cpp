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
        // The modifiers and the key travel to the listener thread as one value.
        TEST_METHOD (PackedHotkey_GivesBackItsModifiersAndKey)
        {
            const auto hotkey = ProfileCycleHotkey::UnpackHotkey(ProfileCycleHotkey::PackHotkey(MOD_CONTROL | MOD_ALT, 'P'));
            Assert::AreEqual(static_cast<UINT>(MOD_CONTROL | MOD_ALT), hotkey.modifiers);
            Assert::AreEqual(static_cast<UINT>('P'), hotkey.vk);

            // The largest values of both parts stay apart.
            const auto widest = ProfileCycleHotkey::UnpackHotkey(ProfileCycleHotkey::PackHotkey(0xFFFFFFFFu, 0xFEu));
            Assert::AreEqual(0xFFFFFFFFu, widest.modifiers);
            Assert::AreEqual(0xFEu, widest.vk);
        }

        TEST_METHOD (PackedHotkeyThatIsOff_HasNoKey)
        {
            Assert::AreEqual(0u, ProfileCycleHotkey::UnpackHotkey(ProfileCycleHotkey::PackHotkey(0, 0)).vk);
            Assert::AreEqual(0u, ProfileCycleHotkey::UnpackHotkey(0).modifiers);
        }

        // Stop() right after Start() often lands while the listener thread is still starting.
        // Each Stop() must return, whether the thread had reached its message loop or not.
        TEST_METHOD (StopRightAfterStart_ReturnsEveryTime)
        {
            ProfileCycleHotkey hotkey([] {});
            for (int i = 0; i < 50; ++i)
            {
                hotkey.Start();
                hotkey.Stop();
            }
        }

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

        TEST_METHOD (FirstAndLastKeyboardKey_AreAccepted)
        {
            Assert::AreEqual(static_cast<UINT>(VK_BACK), ProfileCycleHotkey::ParseHotkey(VK_BACK, false, true, false, false).value().vk);
            Assert::AreEqual(0xFEu, ProfileCycleHotkey::ParseHotkey(0xFE, false, false, true, false).value().vk);
        }

        // Codes 1, 2, 4, 5 and 6 are mouse buttons and 7 is reserved: not keys a hotkey can end in.
        TEST_METHOD (MouseButton_IsRejected)
        {
            for (const int code : { VK_LBUTTON, VK_RBUTTON, VK_MBUTTON, VK_XBUTTON1, VK_XBUTTON2, 7 })
            {
                Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(code, false, true, false, false).has_value());
            }
        }

        // Code 3 stands between the mouse buttons but is a keyboard key (Ctrl+Break).
        TEST_METHOD (BreakKey_IsAccepted)
        {
            Assert::AreEqual(static_cast<UINT>(VK_CANCEL), ProfileCycleHotkey::ParseHotkey(VK_CANCEL, false, true, true, false).value().vk);
        }

        // Each of the four members sets its own modifier and no other.
        TEST_METHOD (Entry_EachModifierMember_SetsItsOwnModifier)
        {
            Assert::AreEqual(static_cast<UINT>(MOD_WIN), ProfileCycleHotkey::ParseHotkeyEntry(json::JsonObject::Parse(LR"({ "code": 80, "win": true })")).value().modifiers);
            Assert::AreEqual(static_cast<UINT>(MOD_CONTROL), ProfileCycleHotkey::ParseHotkeyEntry(json::JsonObject::Parse(LR"({ "code": 80, "ctrl": true })")).value().modifiers);
            Assert::AreEqual(static_cast<UINT>(MOD_ALT), ProfileCycleHotkey::ParseHotkeyEntry(json::JsonObject::Parse(LR"({ "code": 80, "alt": true })")).value().modifiers);
            Assert::AreEqual(static_cast<UINT>(MOD_CONTROL | MOD_SHIFT), ProfileCycleHotkey::ParseHotkeyEntry(json::JsonObject::Parse(LR"({ "code": 80, "ctrl": true, "shift": true })")).value().modifiers);
            Assert::AreEqual(static_cast<UINT>(MOD_WIN | MOD_CONTROL | MOD_ALT | MOD_SHIFT), ProfileCycleHotkey::ParseHotkeyEntry(json::JsonObject::Parse(LR"({ "code": 80, "win": true, "ctrl": true, "alt": true, "shift": true })")).value().modifiers);
        }

        // { "code": 16, "ctrl": true } would be Ctrl+Shift with no key: a combination that is pressed
        // all the time on the way to other shortcuts.
        TEST_METHOD (ModifierAsTheKey_IsRejected)
        {
            for (const int code : { VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN, VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU })
            {
                Assert::IsFalse(ProfileCycleHotkey::ParseHotkey(code, false, true, true, false).has_value());
            }
        }

        TEST_METHOD (Entry_WellFormed_IsAccepted)
        {
            const auto entry = json::JsonObject::Parse(LR"({ "code": 80, "ctrl": true, "alt": true })");
            const auto hotkey = ProfileCycleHotkey::ParseHotkeyEntry(entry);
            Assert::IsTrue(hotkey.has_value());
            Assert::AreEqual(80u, hotkey->vk);
            Assert::AreEqual(static_cast<UINT>(MOD_CONTROL | MOD_ALT), hotkey->modifiers);
        }

        TEST_METHOD (Entry_WithoutCode_IsRejected)
        {
            const auto entry = json::JsonObject::Parse(LR"({ "ctrl": true })");
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkeyEntry(entry).has_value());
        }

        // A member of the wrong type is a refused hotkey, not an error: an error would discard the
        // keyboard assignments that the same file holds.
        TEST_METHOD (Entry_CodeWrittenAsText_IsRejected)
        {
            const auto entry = json::JsonObject::Parse(LR"({ "code": "80", "ctrl": true })");
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkeyEntry(entry).has_value());
        }

        // "ctrl": "true" is not taken as false: with "alt": true next to it, that would register
        // another combination than the one that was written.
        TEST_METHOD (Entry_ModifierWrittenAsText_IsRejected)
        {
            const auto entry = json::JsonObject::Parse(LR"({ "code": 80, "ctrl": "true", "alt": true })");
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkeyEntry(entry).has_value());
        }

        TEST_METHOD (Entry_ModifierWrittenAsNull_IsRejected)
        {
            const auto entry = json::JsonObject::Parse(LR"({ "code": 80, "ctrl": true, "shift": null })");
            Assert::IsFalse(ProfileCycleHotkey::ParseHotkeyEntry(entry).has_value());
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
