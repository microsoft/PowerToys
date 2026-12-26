#pragma once

#include <atomic>
#include <cstdint>
#include <string>
#include <vector>

#include <keyboardmanager/common/SettingsFile.h>

// The decision part of per-keyboard auto-switch: told which profile the keyboard of a key-down is
// assigned to, it says whether a switch to that profile should be requested now. It reads no file,
// no clock and no key state, and takes no lock, so that the rules can be tested without an engine:
//  - a keyboard whose profile the engine is already heading to requests nothing;
//  - a switch needs a few key-downs in a row for the same profile (hysteresis, so that two keyboards
//    used in quick alternation do not make the profile flip back and forth); a key-down from any
//    other identified keyboard, with or without a profile, starts the count again;
//  - a profile whose switch failed a moment ago is left alone for a while. Without that pause every
//    second key-down on its keyboard would try again, and each try costs file access, up to half a
//    second of waiting and error lines in the log.
// Not thread safe: the engine uses it from the keyboard tracker's thread only, except for
// OnWatchingStarted.
class AutoSwitchPolicy
{
public:
    // `threshold`: key-downs in a row needed for a switch. `failedSwitchRetryDelayMs`: how long a
    // profile is left alone after a switch to it failed. `maxFailedSwitchRetryDelayMs`: the longest
    // that pause becomes for a profile that fails again and again.
    AutoSwitchPolicy(const int threshold, const uint64_t failedSwitchRetryDelayMs, const uint64_t maxFailedSwitchRetryDelayMs) noexcept :
        m_threshold(threshold), m_failedSwitchRetryDelayMs(failedSwitchRetryDelayMs), m_maxFailedSwitchRetryDelayMs(maxFailedSwitchRetryDelayMs)
    {
    }

    // A key-down (not a modifier, not injected) from a keyboard assigned to `target`. `heading` is the
    // profile the engine is heading to: the requested or staged one while a switch is in flight,
    // otherwise the live one. `nowMs` is any monotonic millisecond clock, the same one the failure
    // times come from. Returns true when a switch to `target` should be requested now.
    bool OnKeyDown(const std::wstring& target, const std::wstring& heading, const uint64_t nowMs)
    {
        if (m_startCountAgain.exchange(false))
        {
            ForgetKeyDowns();
        }

        // Nothing to do. This also drops the requests a keyboard would repeat while its switch is in
        // flight. Typing on the live profile's keyboard while a switch away from it is pending does
        // not match, so it counts towards a switch back like any other.
        if (KeyboardManagerSettingsFile::IsSameProfile(target, heading))
        {
            ForgetKeyDowns();
            return false;
        }

        const Failure* const failure = FindFailure(target);
        if (failure != nullptr && nowMs < failure->failedAtMs + failure->delayMs)
        {
            ForgetKeyDowns();
            return false;
        }

        if (target == m_countedTarget)
        {
            ++m_count;
        }
        else
        {
            m_countedTarget = target;
            m_count = 1;
        }

        if (m_count < m_threshold)
        {
            return false;
        }

        ForgetKeyDowns();
        return true;
    }

    // A key-down (not a modifier, not injected) from a keyboard that has no profile assigned, or from
    // one that could not be identified, or one that was still on its way when the feature was turned
    // off (later ones do not get here: see OnWatchingStarted). It asks for no
    // switch, but it ends the run of key-downs counted so far: the key-downs that request a switch
    // have to come in a row, with no typing on another keyboard in between.
    void OnKeyDownWithoutProfile() noexcept
    {
        ForgetKeyDowns();
    }

    // The engine starts watching key-downs again, after auto-switch was off or no keyboard had an
    // assignment. No key-down reached this class while that lasted, so none could end the run counted
    // before. The next key-down ends it instead: a key-down counted before the stop and the first one
    // after it are not two in a row. This is the one function that may be called from another thread
    // (the settings thread).
    void OnWatchingStarted() noexcept
    {
        m_startCountAgain.store(true);
    }

    // A switch to `profile` failed at `failedAtMs`: it could not be saved, the profile's file is gone,
    // or it was saved and the reload that was to load the profile failed. The profile is left alone
    // until the delay has passed. Whatever the kind of failure, a profile that fails again soon
    // after its last failure (within twice the pause that failure got, i.e. the user kept typing on
    // its keyboard and the next try failed too) gets twice that pause, up to the maximum: a file
    // that cannot be parsed fails the same way until somebody corrects it. Any other failure gets
    // the short delay. Each profile has its own pause: a switch to another profile, saved or failed,
    // changes nothing for this one.
    void OnSwitchFailed(const std::wstring& profile, const uint64_t failedAtMs)
    {
        // A failure of another profile that is too old to matter to a later one is dropped here,
        // so that the list stays short.
        std::erase_if(m_failures, [&](const Failure& failure) {
            return failedAtMs > failure.failedAtMs && failedAtMs - failure.failedAtMs > 2 * failure.delayMs && !KeyboardManagerSettingsFile::IsSameProfile(failure.profile, profile);
        });

        uint64_t delayMs = m_failedSwitchRetryDelayMs;
        Failure* const last = FindFailure(profile);
        if (last != nullptr && IsSoonAfter(*last, failedAtMs))
        {
            delayMs = 2 * last->delayMs;
            if (delayMs > m_maxFailedSwitchRetryDelayMs)
            {
                delayMs = m_maxFailedSwitchRetryDelayMs;
            }
        }

        if (last != nullptr)
        {
            last->failedAtMs = failedAtMs;
            last->delayMs = delayMs;
        }
        else
        {
            m_failures.push_back({ profile, failedAtMs, delayMs });
        }
    }

    // `profile` is the live profile; the engine says so at each key-down it looks at while
    // auto-switch is on (not a modifier, not injected), before it reports a failure. A profile that
    // was live only between two such key-downs is not seen. When the live profile has changed to one
    // that failed, that profile has loaded since its failure (by the cycle hotkey or the editor,
    // say), so its pause and the memory of the failure are over. While the live profile stays the
    // same nothing is forgotten: the live profile can fail too (a request to go back to it while a
    // switch away is staged), and that is paused, and paused longer when it fails again, like any
    // other failure.
    void OnProfileApplied(const std::wstring& profile)
    {
        if (KeyboardManagerSettingsFile::IsSameProfile(profile, m_liveProfile))
        {
            return;
        }

        m_liveProfile = profile;
        std::erase_if(m_failures, [&](const Failure& failure) {
            return KeyboardManagerSettingsFile::IsSameProfile(failure.profile, profile);
        });
    }

    // Whether a failed reload is the failure of a requested switch. `requested` is the profile that
    // was requested when the reload ran (empty when none was), `pendingStage` the profile still staged
    // after it (empty when none is). The engine is still heading to a staged profile, so only a
    // request for another profile has failed.
    static bool ReloadFailedForRequest(const std::wstring& requested, const std::wstring& pendingStage) noexcept
    {
        return !requested.empty() && !KeyboardManagerSettingsFile::IsSameProfile(requested, pendingStage);
    }

private:
    // The last failed switch to a profile: when it failed and the pause it got.
    struct Failure
    {
        std::wstring profile;
        uint64_t failedAtMs = 0;
        uint64_t delayMs = 0;
    };

    void ForgetKeyDowns() noexcept
    {
        m_countedTarget.clear();
        m_count = 0;
    }

    Failure* FindFailure(const std::wstring& profile) noexcept
    {
        for (Failure& failure : m_failures)
        {
            if (KeyboardManagerSettingsFile::IsSameProfile(failure.profile, profile))
            {
                return &failure;
            }
        }

        return nullptr;
    }

    // Whether `nowMs` is within twice the pause of `failure`, counted from the failure, the end
    // included. A time before the failure is not.
    static bool IsSoonAfter(const Failure& failure, const uint64_t nowMs) noexcept
    {
        return nowMs >= failure.failedAtMs && nowMs - failure.failedAtMs <= 2 * failure.delayMs;
    }

    const int m_threshold;
    const uint64_t m_failedSwitchRetryDelayMs;
    const uint64_t m_maxFailedSwitchRetryDelayMs;

    // The profile the last key-downs in a row asked for, and how many of them there were.
    std::wstring m_countedTarget;
    int m_count = 0;

    // Set by OnWatchingStarted, taken by the next OnKeyDown, which then starts the count again.
    std::atomic_bool m_startCountAgain{ false };

    // The profiles a switch failed for lately, one entry for each.
    std::vector<Failure> m_failures;

    // The live profile as last told by OnProfileApplied (empty: not told yet).
    std::wstring m_liveProfile;
};
