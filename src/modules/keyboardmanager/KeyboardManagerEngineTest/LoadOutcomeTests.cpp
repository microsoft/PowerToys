#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <keyboardmanager/common/MappingConfiguration.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    // After a reload that did not end cleanly the engine waits half a second and loads once more
    // (KeyboardManager::LoadConfiguration). MappingConfiguration::IsWorthRetrying says for which
    // outcomes: during that half second the keys typed are still handled by the previous profile.
    TEST_CLASS (LoadOutcomeTests)
    {
    public:
        // The file could not be read: another program may have been writing it.
        TEST_METHOD (FailedLoad_IsTriedAgain)
        {
            Assert::IsTrue(MappingConfiguration::IsWorthRetrying(MappingConfiguration::LoadOutcome::Failed));
        }

        // The usual state of "default" before anything was saved to it: every switch to it would
        // otherwise wait half a second to find the file still not there.
        TEST_METHOD (ProfileWithoutAFile_IsNotTriedAgain)
        {
            Assert::IsFalse(MappingConfiguration::IsWorthRetrying(MappingConfiguration::LoadOutcome::ConfirmedAbsent));
        }

        // Also when an entry was skipped as malformed: it is malformed the second time too.
        TEST_METHOD (FileThatWasRead_IsNotTriedAgain)
        {
            Assert::IsFalse(MappingConfiguration::IsWorthRetrying(MappingConfiguration::LoadOutcome::Loaded));
        }
    };
}
