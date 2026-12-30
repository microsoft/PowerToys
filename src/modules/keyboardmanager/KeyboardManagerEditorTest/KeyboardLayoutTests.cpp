#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <common/interop/keyboard_layout.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace KeyboardLayoutTests
{
    TEST_CLASS (KeyboardLayoutTests)
    {
    public:
        // Test that VK_CLEAR (Numpad 5 with Num Lock off) and VK_OEM_CLEAR have different names in the key list
        TEST_METHOD (GetKeyName_ShouldReturnDifferentNames_ForClearAndOemClear)
        {
            // Arrange
            LayoutMap layoutMap;

            // Act
            auto clearName = layoutMap.GetKeyName(VK_CLEAR);
            auto oemClearName = layoutMap.GetKeyName(VK_OEM_CLEAR);

            // Assert
            Assert::AreEqual(std::wstring(L"Clear (Numpad)"), clearName);
            Assert::AreEqual(std::wstring(L"Clear"), oemClearName);
        }

        // Test that the editors can turn the names of VK_CLEAR and VK_OEM_CLEAR back into the right key codes
        TEST_METHOD (GetKeyFromName_ShouldReturnOriginalKey_ForClearAndOemClear)
        {
            // Arrange
            LayoutMap layoutMap;

            // Act
            auto clearKey = layoutMap.GetKeyFromName(layoutMap.GetKeyName(VK_CLEAR));
            auto oemClearKey = layoutMap.GetKeyFromName(layoutMap.GetKeyName(VK_OEM_CLEAR));

            // Assert
            Assert::IsTrue(clearKey == VK_CLEAR);
            Assert::IsTrue(oemClearKey == VK_OEM_CLEAR);
        }

        // Test that numpad keys and their main keyboard lookalikes each survive the
        // editors' name round trip
        TEST_METHOD (GetKeyFromName_ShouldKeepNumpadKeysDistinctFromMainKeys)
        {
            // Arrange
            LayoutMap layoutMap;
            constexpr DWORD numpadDivide = VK_DIVIDE | (1u << 31);
            constexpr DWORD keys[] = {
                VK_MULTIPLY,
                VK_ADD,
                VK_SUBTRACT,
                numpadDivide,
                VK_OEM_2,
                VK_OEM_MINUS,
            };

            for (const DWORD key : keys)
            {
                // Act
                auto roundTripped = layoutMap.GetKeyFromName(layoutMap.GetKeyName(key));

                // Assert
                Assert::IsTrue(roundTripped == key, layoutMap.GetKeyName(key).c_str());
            }
        }

        // The editors save a key by its name, so no numpad key may share one with any
        // other listed key.
        TEST_METHOD (GetKeyNameList_ShouldGiveEveryNumpadKeyAUniqueName)
        {
            // Arrange
            LayoutMap layoutMap;
            constexpr DWORD numpadOrigin = 1u << 31;
            std::vector<DWORD> numpadKeys{ VK_MULTIPLY, VK_ADD, VK_SUBTRACT, VK_DECIMAL, VK_CLEAR };
            for (DWORD key = VK_NUMPAD0; key <= VK_NUMPAD9; key++)
            {
                numpadKeys.push_back(key);
            }

            // Add numpad keys that require the numpad-origin bit to distinguish them from
            // their main keyboard lookalikes
            constexpr DWORD numpadKeysWithOriginBit[] = {
                VK_LEFT,
                VK_RIGHT,
                VK_UP,
                VK_DOWN,
                VK_INSERT,
                VK_DELETE,
                VK_PRIOR,
                VK_NEXT,
                VK_HOME,
                VK_END,
                VK_RETURN,
                VK_DIVIDE
            };
            for (const DWORD key : numpadKeysWithOriginBit)
            {
                numpadKeys.push_back(key | numpadOrigin);
            }

            // Act
            const auto keyNames = layoutMap.GetKeyNameList(false);

            // Assert
            for (const DWORD key : numpadKeys)
            {
                const auto name = layoutMap.GetKeyName(key);
                const auto matches = std::count_if(keyNames.begin(), keyNames.end(), [&](const auto& entry) { return entry.second == name; });
                Assert::AreEqual(1, static_cast<int>(matches), name.c_str());
                Assert::IsTrue(layoutMap.GetKeyFromName(name) == key, name.c_str());
            }
        }
    };
}
