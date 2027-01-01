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
        static constexpr uint64_t MaxRetryDelayMs = 60000;

    public:
        TEST_METHOD (KeyboardOfTheProfileTheEngineIsHeadingTo_RequestsNothing)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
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
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));

            // The count starts again after a request.
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1002));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1003));
        }

        // Two keyboards used in alternation: no keyboard gets two key-downs in a row.
        TEST_METHOD (KeyDownFromAnotherKeyboard_StartsTheCountAgain)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Home", 1001)); // the live profile's keyboard
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1002));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 1003)); // a third keyboard
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1004));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1005));
        }

        // Review: a keyboard without a profile requests nothing, but typing on it comes between the
        // key-downs of an assigned keyboard. One key on Work's keyboard, typing elsewhere, then one more
        // key on Work's keyboard are not two key-downs in a row.
        TEST_METHOD (KeyDownFromAKeyboardWithoutProfile_StartsTheCountAgain)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            policy.OnKeyDownWithoutProfile();
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1001));

            // Two in a row still switch.
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1002));

            // With nothing counted it changes nothing.
            policy.OnKeyDownWithoutProfile();
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1003));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1004));
        }

        // Copilot review: auto-switch is turned off after one key-down on Work's keyboard and turned on
        // again later. No key-down reaches the policy in between, so the engine tells it when it
        // starts watching again. The first key-down after that is not the second in a row.
        TEST_METHOD (WatchingStartedAgain_StartsTheCountAgain)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1000));
            policy.OnWatchingStarted();
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 9000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 9001));

            // It is taken once: the key-downs after it count as usual.
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 9002));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 9003));

            // Told twice with nothing in between is the same as once, and with nothing counted it
            // changes nothing.
            policy.OnWatchingStarted();
            policy.OnWatchingStarted();
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 9004));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 9005));
        }

        // While the switch to Work is in flight the engine is heading to Work: Work's keyboard asks
        // for nothing more, and the live profile's keyboard can ask for the switch back.
        TEST_METHOD (WhileASwitchIsInFlight_OnlyTheOtherKeyboardCanRequest)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnKeyDown(L"Work", L"Home", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Work", 1002));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Work", 1003));

            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 1004));
            Assert::IsTrue(policy.OnKeyDown(L"Home", L"Work", 1005));
        }

        // The switch could not be saved: the same keyboard does not try again on its next key-downs,
        // only once the delay has passed.
        TEST_METHOD (AfterAFailedSwitch_TheProfileIsLeftAloneForTheDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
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
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnKeyDown(L"Work", L"Home", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1001));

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
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 60000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 60001));
        }

        TEST_METHOD (FailedSwitch_DoesNotPauseOtherProfiles)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 1001));
            Assert::IsTrue(policy.OnKeyDown(L"Play", L"Home", 1002));

            // The same profile in another spelling is still paused.
            Assert::IsFalse(policy.OnKeyDown(L"work", L"Home", 1003));
            Assert::IsFalse(policy.OnKeyDown(L"work", L"Home", 1004));
        }

        // Three profiles. The switch to Work failed, and then the user types on Play's keyboard:
        // that switch is saved and Play loads. Work is still left alone until its own pause is over.
        TEST_METHOD (SwitchToAnotherProfile_KeepsThePauseOfTheFailedOne)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000);

            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 1100));
            Assert::IsTrue(policy.OnKeyDown(L"Play", L"Home", 1101));
            policy.OnProfileApplied(L"Play");

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Play", 1200));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Play", 1201));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Play", 5999));

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Play", 6000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Play", 6001));
        }

        // Work.json and Play.json cannot be parsed. Work failed, and then the switch to Play fails
        // too. Each profile keeps its own pause: the failure of Play does not let Work's keyboard
        // try again before Work's pause is over.
        TEST_METHOD (FailedSwitchToAnotherProfile_KeepsThePauseOfTheFailedOne)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000); // paused until 6000
            policy.OnSwitchFailed(L"Play", 2000); // paused until 7000

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 2100));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 2101));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 5999));

            // Work is free again at its own time, not at Play's.
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 6000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 6001));

            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 6998));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 6999));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 7000));
            Assert::IsTrue(policy.OnKeyDown(L"Play", L"Home", 7001));
        }

        // Work fails, Play fails after Work's pause, and Work fails again soon after its first
        // failure: the failure of Play in between does not make Work start at the short pause.
        TEST_METHOD (FailureOfAnotherProfileInBetween_DoesNotShortenTheLongerPause)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Play", 7000);
            policy.OnSwitchFailed(L"work", 8000); // 10 s pause, until 18000

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 17998));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 17999));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 18000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 18001));
        }

        // Work and Play both failed. Work became live since (and Home again): that ends the pause
        // of Work only.
        TEST_METHOD (ProfileThatBecameLiveSince_DoesNotEndThePauseOfAnotherProfile)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Play", 2000);
            policy.OnProfileApplied(L"Work");
            policy.OnProfileApplied(L"Home");

            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 2100));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 2101));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 2102));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 2103));
        }

        // Two keyboards whose profiles both keep failing, used in turn: the pause of each doubles
        // as if the other were not there.
        TEST_METHOD (TwoProfilesThatKeepFailing_EachIsLeftAloneLongerEachTime)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000); // 5 s, until 6000
            policy.OnSwitchFailed(L"Play", 2000); // 5 s, until 7000
            policy.OnSwitchFailed(L"Work", 6500); // 10 s, until 16500
            policy.OnSwitchFailed(L"Play", 7500); // 10 s, until 17500

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16498));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16499));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 17498));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 17499));

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 17500));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 17501));
        }

        // Work.json stays unparsable while the user keeps typing on Work's keyboard: every try after
        // a pause fails again, and the pause doubles (5 s, 10 s, 20 s, 40 s) up to the maximum.
        // Home stays live all the time, and the engine says so at every key-down.
        TEST_METHOD (ProfileThatKeepsFailing_IsLeftAloneLongerEachTime)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            uint64_t failedAt = 1000;
            policy.OnSwitchFailed(L"Work", failedAt);

            for (const uint64_t expectedPause : { 5000u, 10000u, 20000u, 40000u, 60000u, 60000u })
            {
                policy.OnProfileApplied(L"Home");

                // Still paused just before the pause ends.
                Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", failedAt + expectedPause - 2));
                Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", failedAt + expectedPause - 1));

                // Two key-downs after it: requested, saved, and the reload fails 600 ms later.
                Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", failedAt + expectedPause));
                Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", failedAt + expectedPause + 1));
                failedAt += expectedPause + 600;
                policy.OnSwitchFailed(L"Work", failedAt);
            }
        }

        // The longer pause is for a profile that fails try after try. When nobody typed on its
        // keyboard for a while after the pause, the next failure starts at the short pause again.
        TEST_METHOD (FailureLongAfterThePreviousOne_PausesForTheShortDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Work", 6600); // 10 s pause, until 16600
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16598));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16599));

            policy.OnSwitchFailed(L"Work", 100000);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 104999));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 105000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 105001));
        }

        TEST_METHOD (FailureOfAnotherProfile_PausesForTheShortDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Play", 6600);
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 11599));
            Assert::IsFalse(policy.OnKeyDown(L"Play", L"Home", 11600));
            Assert::IsTrue(policy.OnKeyDown(L"Play", L"Home", 11601));

            // And Work, failing long after its own last failure, gets the short delay too.
            policy.OnSwitchFailed(L"Work", 12000);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16999));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 17000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 17001));
        }

        // "Soon after" is twice the pause the last failure got, the end included.
        TEST_METHOD (FailureAtTheEndOfTheWindow_PausesLonger)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Work", 11000); // 10 s pause, until 21000
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 20998));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 20999));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 21000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 21001));
        }

        TEST_METHOD (FailureJustPastTheWindow_PausesForTheShortDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Work", 11001); // 5 s pause, until 16001
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16000));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 16001));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 16002));
        }

        // Work's file was corrected and Work became the live profile since: its earlier failures are
        // over. If it fails again soon after (the file was broken again), the pause is the short
        // one. Only the pause is looked at here; the headings of the key-downs do not matter.
        TEST_METHOD (ProfileThatBecameLiveSince_PausesForTheShortDelay)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnSwitchFailed(L"Work", 6600); // would be paused until 16600
            policy.OnProfileApplied(L"work");

            policy.OnSwitchFailed(L"Work", 7000);
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 11999));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 12000));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 12001));
        }

        TEST_METHOD (AnotherProfileApplied_DoesNotEndThePause)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnProfileApplied(L"Home");
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 5998));
            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 5999));
        }

        // Work failed and is paused. The user corrects Work.json, goes to Work with the cycle hotkey
        // (it loads) and back to Home. Work has loaded since its failure, so typing on Work's
        // keyboard is not held back by the old pause.
        TEST_METHOD (ProfileThatBecameLiveSince_IsNotPausedAnyMore)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnSwitchFailed(L"Work", 1000);
            policy.OnProfileApplied(L"Work");
            policy.OnProfileApplied(L"Home");

            Assert::IsFalse(policy.OnKeyDown(L"Work", L"Home", 1002));
            Assert::IsTrue(policy.OnKeyDown(L"Work", L"Home", 1003));
        }

        // Home is live, a switch to Work is staged and waits for a held key, and typing on Home's
        // keyboard asks for Home again. That request fails (Home.json was broken after it was
        // loaded, or settings.json cannot be written). Home being live all along does not end this
        // pause, and when the next try fails too, the pause doubles as for any other profile.
        TEST_METHOD (FailureOfTheLiveProfile_IsPausedLikeAnyOther)
        {
            AutoSwitchPolicy policy(Threshold, RetryDelayMs, MaxRetryDelayMs);
            policy.OnProfileApplied(L"Home");
            policy.OnKeyDown(L"Home", L"Work", 1000);
            Assert::IsTrue(policy.OnKeyDown(L"Home", L"Work", 1001));
            policy.OnSwitchFailed(L"Home", 1001);
            policy.OnProfileApplied(L"Home");

            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 1002));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 1003));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 6000));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 6001));
            Assert::IsTrue(policy.OnKeyDown(L"Home", L"Work", 6002));

            // The second try fails as well: 10 s, until 16002.
            policy.OnSwitchFailed(L"Home", 6002);
            policy.OnProfileApplied(L"Home");
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 16001));
            Assert::IsFalse(policy.OnKeyDown(L"Home", L"Work", 16002));
            Assert::IsTrue(policy.OnKeyDown(L"Home", L"Work", 16003));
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
