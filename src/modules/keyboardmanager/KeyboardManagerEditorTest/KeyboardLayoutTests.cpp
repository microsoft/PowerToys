#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <common/interop/keyboard_layout.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    std::wstring GetDecimalCharacter(HKL layout)
    {
        const UINT scanCode = MapVirtualKeyExW(VK_DECIMAL, MAPVK_VK_TO_VSC, layout);
        BYTE keyState[256]{};
        keyState[VK_CAPITAL] = 1;
        wchar_t translatedCharacter[3]{};
        constexpr UINT flags = 1 << 2;
        const int translatedLength = ToUnicodeEx(VK_DECIMAL, scanCode, keyState, translatedCharacter, ARRAYSIZE(translatedCharacter), flags, layout);

        return translatedLength == 0 ? L"." : translatedCharacter;
    }

    HKL FindLoadedLayoutWithDifferentDecimalCharacter(HKL currentLayout, const std::wstring& currentCharacter)
    {
        const int layoutCount = GetKeyboardLayoutList(0, nullptr);
        if (layoutCount <= 0)
        {
            return nullptr;
        }

        std::vector<HKL> layouts(static_cast<size_t>(layoutCount));
        if (GetKeyboardLayoutList(layoutCount, layouts.data()) != layoutCount)
        {
            return nullptr;
        }

        for (const HKL layout : layouts)
        {
            if (layout != currentLayout && GetDecimalCharacter(layout) != currentCharacter)
            {
                return layout;
            }
        }

        return nullptr;
    }

    // Restores the original keyboard layout when the test exits, even if it throws.
    class LayoutRestorer
    {
    public:
        explicit LayoutRestorer(HKL originalLayout) :
            m_originalLayout(originalLayout)
        {
        }

        ~LayoutRestorer()
        {
            ActivateKeyboardLayout(m_originalLayout, 0);
        }

    private:
        HKL m_originalLayout;
    };
}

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

        TEST_METHOD (GetKeyName_ShouldUseLayoutDependentDecimalCharacter)
        {
            const HKL originalLayout = GetKeyboardLayout(0);
            const std::wstring originalCharacter = GetDecimalCharacter(originalLayout);
            const HKL alternateLayout = FindLoadedLayoutWithDifferentDecimalCharacter(originalLayout, originalCharacter);
            if (alternateLayout == nullptr)
            {
                // Native CppUnitTestFramework has no "inconclusive" result; log and skip
                // instead of failing an environment that doesn't have a second keyboard
                // layout installed.
                Logger::WriteMessage(
                    L"Skipping: no installed keyboard layout has a different decimal character.");
                return;
            }

            LayoutMap layoutMap;
            Assert::AreEqual(originalCharacter + L" (Numpad)", layoutMap.GetKeyName(VK_DECIMAL));

            LayoutRestorer restorer(originalLayout);
            Assert::IsNotNull(ActivateKeyboardLayout(alternateLayout, 0));
            const std::wstring alternateCharacter = GetDecimalCharacter(alternateLayout);
            const std::wstring alternateName = alternateCharacter + L" (Numpad)";
            Assert::AreEqual(alternateName, layoutMap.GetKeyName(VK_DECIMAL));
            Assert::IsTrue(layoutMap.GetKeyFromName(alternateName) == VK_DECIMAL, alternateName.c_str());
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
