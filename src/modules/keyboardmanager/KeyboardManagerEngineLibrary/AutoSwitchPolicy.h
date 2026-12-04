#pragma once

#include <cstdint>
#include <string>

#include <keyboardmanager/common/SettingsFile.h>

// The decision part of per-keyboard auto-switch: told which profile the keyboard of a key-down is
// assigned to, it says whether a switch to that profile should be requested now. It reads no file,
// no clock and no key state, and takes no lock, so that the rules can be tested without an engine:
//  - a keyboard whose profile the engine is already heading to requests nothing;
//  - a switch needs a few key-downs in a row for the same profile (hysteresis, so that two keyboards
//    used in quick alternation do not make the profile flip back and forth);
//  - a profile whose switch failed a moment ago is left alone for a while. Without that pause every
//    second key-down on its keyboard would try again, and each try costs file access, up to half a
//    second of waiting and error lines in the log.
// Not thread safe: the engine uses it from the keyboard tracker's thread only.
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
        // Nothing to do. This also drops the requests a keyboard would repeat while its switch is in
        // flight. Typing on the live profile's keyboard while a switch away from it is pending does
        // not match, so it counts towards a switch back like any other.
        if (KeyboardManagerSettingsFile::IsSameProfile(target, heading))
        {
            ForgetKeyDowns();
            return false;
        }

        if (nowMs < m_retryNotBeforeMs && KeyboardManagerSettingsFile::IsSameProfile(target, m_failedTarget))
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

    // The switch to `target` that OnKeyDown asked for was saved and its reload was asked for. That
    // ends the pause of that profile, but not the memory of its last failure: whether the profile
    // can be loaded is only known later. The pause of another profile stays: a switch to Play says
    // nothing about Work, which failed a moment ago, and Work's keyboard must still wait.
    void OnSwitchRequested(const std::wstring& target)
    {
        if (KeyboardManagerSettingsFile::IsSameProfile(target, m_failedTarget))
        {
            m_retryNotBeforeMs = 0;
        }
    }

    // A switch to `profile` failed at `failedAtMs`: it could not be saved, the profile's file is gone,
    // or it was saved and the reload that was to load the profile failed. The profile is left alone
    // until the delay has passed. Whatever the kind of failure, a profile that fails again soon
    // after its last failure (within twice the pause that failure got, i.e. the user kept typing on
    // its keyboard and the next try failed too) gets twice that pause, up to the maximum: a file
    // that cannot be parsed fails the same way until somebody corrects it. Any other failure gets
    // the short delay.
    void OnSwitchFailed(const std::wstring& profile, const uint64_t failedAtMs)
    {
        uint64_t delayMs = m_failedSwitchRetryDelayMs;
        const bool sameProfileAgain = m_lastDelayMs != 0 && KeyboardManagerSettingsFile::IsSameProfile(profile, m_failedTarget);
        if (sameProfileAgain && failedAtMs >= m_lastFailedAtMs && failedAtMs - m_lastFailedAtMs <= 2 * m_lastDelayMs)
        {
            delayMs = 2 * m_lastDelayMs;
            if (delayMs > m_maxFailedSwitchRetryDelayMs)
            {
                delayMs = m_maxFailedSwitchRetryDelayMs;
            }
        }

        m_failedTarget = profile;
        m_lastFailedAtMs = failedAtMs;
        m_lastDelayMs = delayMs;
        m_retryNotBeforeMs = failedAtMs + delayMs;
    }

    // `profile` is the live profile; the engine says so at each key-down it looks at while
    // auto-switch is on (not a modifier, not injected), before it reports a failure. A profile that
    // was live only between two such key-downs is not seen. When the live profile has changed to the
    // one that failed last, that profile has loaded since its failure (by the cycle hotkey or the
    // editor, say), so its pause and the memory of the failure are over. While the live profile
    // stays the same nothing is forgotten: the live
    // profile can fail too (a request to go back to it while a switch away is staged), and that is
    // paused, and paused longer when it fails again, like any other failure.
    void OnProfileApplied(const std::wstring& profile)
    {
        if (KeyboardManagerSettingsFile::IsSameProfile(profile, m_liveProfile))
        {
            return;
        }

        m_liveProfile = profile;
        if (KeyboardManagerSettingsFile::IsSameProfile(profile, m_failedTarget))
        {
            m_failedTarget.clear();
            m_retryNotBeforeMs = 0;
            m_lastDelayMs = 0;
        }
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
    void ForgetKeyDowns() noexcept
    {
        m_countedTarget.clear();
        m_count = 0;
    }

    const int m_threshold;
    const uint64_t m_failedSwitchRetryDelayMs;
    const uint64_t m_maxFailedSwitchRetryDelayMs;

    // The profile the last key-downs in a row asked for, and how many of them there were.
    std::wstring m_countedTarget;
    int m_count = 0;

    // The profile a switch last failed for, and the time before which it is not tried again.
    std::wstring m_failedTarget;
    uint64_t m_retryNotBeforeMs = 0;

    // When that failure was and the pause it got (0: no failure yet).
    uint64_t m_lastFailedAtMs = 0;
    uint64_t m_lastDelayMs = 0;

    // The live profile as last told by OnProfileApplied (empty: not told yet).
    std::wstring m_liveProfile;
};
