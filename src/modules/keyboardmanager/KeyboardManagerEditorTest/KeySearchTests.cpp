#include "pch.h"

#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <keyboardmanager/KeyboardManagerEditorLibrary/KeySearch.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace KeySearchTests
{
    TEST_CLASS (KeySearchTests)
    {
    private:
        std::vector<std::pair<DWORD, std::wstring>> sampleKeys{
            { 0x13, L"Pause" },
            { 0xFA, L"Play" },
            { 0xB3, L"Play/Pause Media" },
            { 0xB0, L"Next Track" },
            { 0x41, L"A" },
        };

    public:
        TEST_METHOD (FindBestMatchIndex_ShouldPreferExactPlay_WhenQueryIsPlay)
        {
            Assert::AreEqual(1, KeySearch::FindBestMatchIndex(sampleKeys, L"Play"));
        }

        TEST_METHOD (FindBestMatchIndex_ShouldReturnPlayPauseMedia_WhenQueryIsPlaySlashPause)
        {
            Assert::AreEqual(2, KeySearch::FindBestMatchIndex(sampleKeys, L"Play/Pause"));
        }

        TEST_METHOD (FindBestMatchIndex_ShouldReturnPlayPauseMedia_WhenQueryUsesSpace)
        {
            Assert::AreEqual(2, KeySearch::FindBestMatchIndex(sampleKeys, L"play pause"));
        }

        TEST_METHOD (FindBestMatchIndex_ShouldPreferExactPause_WhenQueryIsPause)
        {
            Assert::AreEqual(0, KeySearch::FindBestMatchIndex(sampleKeys, L"Pause"));
        }

        TEST_METHOD (Normalize_ShouldTreatSlashAndSpacesAsEquivalent)
        {
            Assert::AreEqual(std::wstring(L"play pause media"), KeySearch::Normalize(L"Play/Pause Media"));
            Assert::AreEqual(std::wstring(L"play pause"), KeySearch::Normalize(L" play-pause "));
        }
    };
}
