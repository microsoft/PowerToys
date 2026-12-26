#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <algorithm>
#include <vector>

#include <common/interop/keyboard_layout.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace KeyboardLayoutTests
{
    namespace
    {
        // Loads a Windows keyboard layout for testing and unloads it on destruction if it was not already loaded.
        class ScopedKeyboardLayout
        {
        public:
            explicit ScopedKeyboardLayout(const wchar_t* layoutId)
            {
                const int existingCount = GetKeyboardLayoutList(0, nullptr);
                std::vector<HKL> existingLayouts;
                if (existingCount > 0)
                {
                    existingLayouts.resize(static_cast<size_t>(existingCount));
                    const int actualCount = GetKeyboardLayoutList(existingCount, existingLayouts.data());
                    existingLayouts.resize(actualCount > 0 ? static_cast<size_t>(actualCount) : 0);
                }

                layout = LoadKeyboardLayoutW(layoutId, KLF_NOTELLSHELL);
                if (layout != nullptr)
                {
                    wasAlreadyLoaded = std::find(existingLayouts.begin(), existingLayouts.end(), layout) != existingLayouts.end();
                }
            }

            ScopedKeyboardLayout(const ScopedKeyboardLayout&) = delete;
            ScopedKeyboardLayout& operator=(const ScopedKeyboardLayout&) = delete;
            ScopedKeyboardLayout(ScopedKeyboardLayout&&) = delete;
            ScopedKeyboardLayout& operator=(ScopedKeyboardLayout&&) = delete;

            ~ScopedKeyboardLayout() noexcept
            {
                if (layout != nullptr && !wasAlreadyLoaded)
                {
                    UnloadKeyboardLayout(layout);
                }
            }

            HKL Get() const noexcept
            {
                return layout;
            }

        private:
            HKL layout = nullptr;
            bool wasAlreadyLoaded = false;
        };
    }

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

        // Test that standard German layout does not apply Shift-Lock-like Caps Lock mappings to punctuation and digits
        TEST_METHOD (GermanLayout_ShouldMapUnshiftedPunctuationAndDigits_NotShiftLockedSymbols)
        {
            // Arrange
            ScopedKeyboardLayout germanLayout(L"00000407");
            Assert::IsNotNull(germanLayout.Get());
            LayoutMap layoutMap(germanLayout.Get());

            // Assert: punctuation keys affected by Caps Lock in the standard German layout must show their unshifted symbols
            Assert::AreEqual(std::wstring(L"."), layoutMap.GetKeyName(VK_OEM_PERIOD));
            Assert::AreEqual(std::wstring(L","), layoutMap.GetKeyName(VK_OEM_COMMA));
            Assert::AreEqual(std::wstring(L"+"), layoutMap.GetKeyName(VK_OEM_PLUS));
            Assert::AreEqual(std::wstring(L"#"), layoutMap.GetKeyName(VK_OEM_2));
            Assert::AreEqual(std::wstring(L"\u00DF"), layoutMap.GetKeyName(VK_OEM_4)); // ß (not '?')
            Assert::AreEqual(std::wstring(L"-"), layoutMap.GetKeyName(VK_OEM_MINUS));

            // Assert: dead keys keep their base symbols
            Assert::AreEqual(std::wstring(L"^"), layoutMap.GetKeyName(VK_OEM_5));
            Assert::AreEqual(std::wstring(L"\u00B4"), layoutMap.GetKeyName(VK_OEM_6)); // ´

            // Assert: top-row digits 0-9 show digits, not their shifted symbols (=, !, ", §, $, %, &, /, (, ))
            for (DWORD vk = '0'; vk <= '9'; ++vk)
            {
                const std::wstring expected(1, static_cast<wchar_t>(vk));
                Assert::AreEqual(expected, layoutMap.GetKeyName(vk));
            }

            // Assert: letters and accented letters remain uppercase
            Assert::AreEqual(std::wstring(L"A"), layoutMap.GetKeyName('A'));
            Assert::AreEqual(std::wstring(L"Z"), layoutMap.GetKeyName('Z'));
            Assert::AreEqual(std::wstring(L"\u00DC"), layoutMap.GetKeyName(VK_OEM_1)); // Ü
            Assert::AreEqual(std::wstring(L"\u00D6"), layoutMap.GetKeyName(VK_OEM_3)); // Ö
            Assert::AreEqual(std::wstring(L"\u00C4"), layoutMap.GetKeyName(VK_OEM_7)); // Ä

            // Assert: reverse lookup and key list contain '.' mapped to VK_OEM_PERIOD and no spurious ':'
            Assert::AreEqual(static_cast<DWORD>(VK_OEM_PERIOD), layoutMap.GetKeyFromName(L"."));
            Assert::AreEqual(static_cast<DWORD>(VK_OEM_COMMA), layoutMap.GetKeyFromName(L","));
            Assert::AreEqual(static_cast<DWORD>(0), layoutMap.GetKeyFromName(L":"));

            const auto keyNameList = layoutMap.GetKeyNameList(false);
            const bool hasDotPeriod = std::any_of(keyNameList.begin(), keyNameList.end(), [](const auto& pair) {
                return pair.first == VK_OEM_PERIOD && pair.second == L".";
            });
            Assert::IsTrue(hasDotPeriod);
        }

        // Test that US English layout retains uppercase letters, digits, and unshifted punctuation
        TEST_METHOD (UsEnglish_ShouldPreserveUppercaseLettersDigitsAndPunctuation)
        {
            // Arrange
            ScopedKeyboardLayout usLayout(L"00000409");
            Assert::IsNotNull(usLayout.Get());
            LayoutMap layoutMap(usLayout.Get());

            // Assert
            Assert::AreEqual(std::wstring(L"A"), layoutMap.GetKeyName('A'));
            Assert::AreEqual(std::wstring(L"Z"), layoutMap.GetKeyName('Z'));
            Assert::AreEqual(std::wstring(L"0"), layoutMap.GetKeyName('0'));
            Assert::AreEqual(std::wstring(L"9"), layoutMap.GetKeyName('9'));
            Assert::AreEqual(std::wstring(L"."), layoutMap.GetKeyName(VK_OEM_PERIOD));
            Assert::AreEqual(std::wstring(L","), layoutMap.GetKeyName(VK_OEM_COMMA));
            Assert::AreEqual(std::wstring(L";"), layoutMap.GetKeyName(VK_OEM_1));
            Assert::AreEqual(std::wstring(L"/"), layoutMap.GetKeyName(VK_OEM_2));
            Assert::AreEqual(std::wstring(L"-"), layoutMap.GetKeyName(VK_OEM_MINUS));
            Assert::AreEqual(std::wstring(L"="), layoutMap.GetKeyName(VK_OEM_PLUS));
        }

        // Test that Turkish Q and Turkish F (0xF000-range variant HKL) preserve linguistic casing for I and İ
        TEST_METHOD (TurkishLayouts_ShouldPreserveLinguisticUppercaseForDottedAndDotlessI)
        {
            // Turkish Q (standard HKL 0x041F041F)
            {
                ScopedKeyboardLayout turkishQ(L"0000041F");
                Assert::IsNotNull(turkishQ.Get());
                LayoutMap layoutMap(turkishQ.Get());

                Assert::AreEqual(std::wstring(L"I"), layoutMap.GetKeyName('I'));
                Assert::AreEqual(std::wstring(L"\u0130"), layoutMap.GetKeyName(VK_OEM_7)); // İ
                Assert::AreEqual(static_cast<DWORD>('I'), layoutMap.GetKeyFromName(L"I"));
                Assert::AreEqual(static_cast<DWORD>(VK_OEM_7), layoutMap.GetKeyFromName(L"\u0130"));
            }

            // Turkish F (variant HKL with 0xF000-range device handle falling back to input language ID)
            {
                ScopedKeyboardLayout turkishF(L"0001041F");
                Assert::IsNotNull(turkishF.Get());
                LayoutMap layoutMap(turkishF.Get());

                Assert::AreEqual(std::wstring(L"I"), layoutMap.GetKeyName('I'));
                Assert::AreEqual(std::wstring(L"\u0130"), layoutMap.GetKeyName(VK_OEM_4)); // İ
                Assert::AreEqual(static_cast<DWORD>('I'), layoutMap.GetKeyFromName(L"I"));
                Assert::AreEqual(static_cast<DWORD>(VK_OEM_4), layoutMap.GetKeyFromName(L"\u0130"));
            }
        }

        // Test that Greek keeps sigma (S) and final sigma (W) distinct so GetKeyFromName does not collide
        TEST_METHOD (Greek_ShouldKeepSigmaAndFinalSigmaDistinct)
        {
            // Arrange
            ScopedKeyboardLayout greekLayout(L"00000408");
            Assert::IsNotNull(greekLayout.Get());
            LayoutMap layoutMap(greekLayout.Get());

            // Assert
            Assert::AreEqual(std::wstring(L"\u03A3"), layoutMap.GetKeyName('S')); // Σ
            Assert::AreEqual(std::wstring(L"\u03C2"), layoutMap.GetKeyName('W')); // ς
            Assert::AreEqual(static_cast<DWORD>('S'), layoutMap.GetKeyFromName(L"\u03A3"));
            Assert::AreEqual(static_cast<DWORD>('W'), layoutMap.GetKeyFromName(L"\u03C2"));
        }

        // Test that standard French layout shows unshifted punctuation keys and uppercase letters
        TEST_METHOD (FrenchLayout_ShouldMapUnshiftedPunctuationAndUppercaseLetters)
        {
            // Arrange
            ScopedKeyboardLayout frenchLayout(L"0000040C");
            Assert::IsNotNull(frenchLayout.Get());
            LayoutMap layoutMap(frenchLayout.Get());

            // Assert
            Assert::AreEqual(std::wstring(L"A"), layoutMap.GetKeyName('A'));
            Assert::AreEqual(std::wstring(L";"), layoutMap.GetKeyName(VK_OEM_PERIOD));
            Assert::AreEqual(std::wstring(L","), layoutMap.GetKeyName(VK_OEM_COMMA));
            Assert::AreEqual(std::wstring(L":"), layoutMap.GetKeyName(VK_OEM_2));
            Assert::AreEqual(std::wstring(L"="), layoutMap.GetKeyName(VK_OEM_PLUS));
            Assert::AreEqual(std::wstring(L"$"), layoutMap.GetKeyName(VK_OEM_1));
            Assert::AreEqual(std::wstring(L"!"), layoutMap.GetKeyName(VK_OEM_8));
        }
    };
}

