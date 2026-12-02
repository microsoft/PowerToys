#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <keyboardmanager/KeyboardManagerEngineLibrary/AutoSwitchPolicy.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    // The rules by which typing on a keyboard requests that keyboard's profile (KeyboardManager::
    // OnRawKeyEvent feeds this class). Two key-downs in a row are needed, and a failed switch is
    // not tried again for five seconds, as in the engine.
    TEST_CLASS (AutoSwitchPolicyTests)
    {
    private:
        static constexpr int Threshold = 2;
        static constexpr uint64_t RetryDelayMs = 5000;

    public:
        TEST_METHOD (KeyboardOfTheProfileTheEngineIsHeadingTo_RequestsNothing)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            for (uint64_t t = 1000; t < 1010; ++t)
            {
                Assert::IsFalse(policy.OnKeyDown(L"Home", L"Home", t));
            }

            // A profile's name is a file name: letter case makes no difference.
            Assert::IsFalse(policy.OnKeyDown(L"home", L"Home", 1010));
            Assert::IsFalse(policy.OnKeyDown(L"home", L"Home", 1011));
        }

        TEST_METHOD (SwitchIsRequestedAtTheSecondKeyDownInARow)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));

            // The count starts again after a request.
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1002));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1003));
        }

        // Two keyboards used in alternation: no keyboard gets two key-downs in a row.
        TEST_METHOD (KeyDownFromAnotherKeyboard_StartsTheCountAgain)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Home", 1001)); // the live profile's keyboard
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1002));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 1003)); // a third keyboard
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1004));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1005));
        }

        // While the switch to Work is in flight the engine is heading to Work: Work's keyboard asks
        // for nothing more, and the live profile's keyboard can ask for the switch back.
        TEST_METHOD (WhileASwitchIsInFlight_OnlyTheOtherKeyboardCanRequest)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnKeyDown(L"Work", L"Home", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));
            policy.OnSwitchRequested();

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Work", 1002));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Work", 1003));

            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 1004));
            Assert::IsTrue(policy.OnKeyDown(L"Home", L"Work", 1005));
        }

        // The switch could not be saved: the same keyboard does not try again on its next key-downs,
        // only once the delay has passed.
        TEST_METHOD (AfterAFailedSwitch_TheProfileIsLeftAloneForTheDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnKeyDown(L"Work", L"Home", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));
            policy.OnSwitchFailed(L"Work", 1001);

            for (uint64_t t = 1002; t < 6001; t += 7)
            {
                Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", t));
            }

            // Key-downs during the pause do not count towards the next request.
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 6001));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 6002));
        }

        // The profile's file cannot be parsed: the switch is saved, and the reload fails later, when
        // the request has already been reported as made. The keyboard's next key-downs must not ask
        // again (each round would load the file twice and log three errors).
        TEST_METHOD (SwitchSavedButItsReloadFailed_TheProfileIsLeftAloneForTheDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnKeyDown(L"Work", L"Home", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));
            policy.OnSwitchRequested();

            // The reload failed at 1600 and the engine is heading to Home again.
            policy.OnSwitchFailed(L"Work", 1600);

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1700));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1701));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 6599));

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 6600));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 6601));
        }

        // A failure that is found out long after it happened (nobody typed meanwhile) pauses nothing.
        TEST_METHOD (FailureOlderThanTheDelay_DoesNotPause)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 60000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 60001));
        }

        TEST_METHOD (FailedSwitch_DoesNotPauseOtherProfiles)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 1001));
            Assert::IsTrue(policy.OnKeyDown(L"Play", L"Home", 1002));

            // The same profile in another spelling is still paused.
            Assert::IsFalse(policy.OnKeyDown(L"work", L"Home", 1003));
            Assert::IsFalse(policy.OnKeyDown(L"work", L"Home", 1004));
        }

        TEST_METHOD (SavedSwitch_EndsThePause)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchRequested();
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1001));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1002));
        }

        // A reload failed while a switch to Work was requested and nothing is staged: that request
        // has failed, and the tracker must be told.
        TEST_METHOD (ReloadFailedForRequest_RequestWithNothingStaged_HasFailed)
        {
            Assert::IsTrue(AutoSwitchPolicy::ReloadFailedForRequest(L"Work", L""));
        }

        // The request was for Work, but an older stage for Play is what remains: Work has failed.
        TEST_METHOD (ReloadFailedForRequest_AnotherProfileStillStaged_HasFailed)
        {
            Assert::IsTrue(AutoSwitchPolicy::ReloadFailedForRequest(L"Work", L"Play"));
        }

        // The requested profile is the one that is staged (it waits for a held key to be released):
        // the engine is still heading to it, so a reload that failed meanwhile is not its failure.
        TEST_METHOD (ReloadFailedForRequest_RequestedProfileIsStaged_HasNotFailed)
        {
            Assert::IsFalse(AutoSwitchPolicy::ReloadFailedForRequest(L"Work", L"Work"));
            Assert::IsFalse(AutoSwitchPolicy::ReloadFailedForRequest(L"work", L"Work"));
        }

        // No switch was requested (an editor save, the cycle hotkey): nothing to tell the tracker.
        TEST_METHOD (ReloadFailedForRequest_NothingRequested_HasNotFailed)
        {
            Assert::IsFalse(AutoSwitchPolicy::ReloadFailedForRequest(L"", L""));
            Assert::IsFalse(AutoSwitchPolicy::ReloadFailedForRequest(L"", L"Play"));
        }
    };
}
