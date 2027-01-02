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
    };
}
