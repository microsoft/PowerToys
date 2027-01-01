#pragma once

#include <atomic>
#include <chrono>
#include <mutex>

// The lock that keeps the live remap tables from being compared or replaced by a reload (settings
// thread) while the low-level hooks handle an event with them (hook thread), and the other way round.
//
// A reload holds it only while it compares the loaded tables with the live ones and, when they
// differ, exchanges them: no file is read under it. The hook therefore waits for it, for a bounded
// time, instead of passing the event through. An event that passed through unhandled while a
// reload held the lock would skip the remap handlers: for the key-up of a held remapped key or
// shortcut that leaves the mapped key down, although a reload that changes no remap (a save of the
// keyboard assignments) keeps the tables and their state. Only when the lock cannot be had in time
// does the event pass through, as every event did before.
//
// Recursive, as the mutex it replaces was: where injected input is delivered to the hook at once on
// the thread that sends it (the unit tests' mocked input), a handler's output comes back in here.
class RemapTablesLock
{
public:
    using Lock = std::unique_lock<std::recursive_timed_mutex>;

    // The longest a hook event waits for a reload. Far above what comparing and exchanging the
    // tables takes, and below the time Windows allows a low-level hook (LowLevelHooksTimeout, 300 ms
    // unless changed, 1000 ms at most).
    static constexpr std::chrono::milliseconds HookWait{ 100 };

    // Settings thread (and the initial load, before any hook is installed).
    Lock ForReload()
    {
        return Lock(m_mutex);
    }

    // Hook thread. The returned lock owns the mutex when the event may be handled with the live
    // tables. It does not when the lock could not be had within `wait`, or when `loading` is set
    // (the tables are being replaced by this thread's own caller chain): the event then passes
    // through.
    Lock ForHookEvent(const std::atomic_bool& loading, const std::chrono::milliseconds wait = HookWait) noexcept
    {
        Lock lock(m_mutex, std::defer_lock);
        try
        {
            if (!lock.try_lock())
            {
                (void)lock.try_lock_for(wait);
            }
        }
        catch (...)
        {
            // Not locked: pass the event through.
        }

        if (lock.owns_lock() && loading.load())
        {
            lock.unlock();
        }

        return lock;
    }

private:
    std::recursive_timed_mutex m_mutex;
};