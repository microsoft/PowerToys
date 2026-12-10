// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Keeps the user's keystrokes out of an insertion. SendInput doesn't keep a batch together while any low-level
/// keyboard hook is installed, and ours always is: a key typed meanwhile landed inside the paste's Ctrl (Ctrl+A), or
/// went in just before the erase and was erased in place of the trigger. So the worker brackets each insertion with
/// markers, and the keyboard hook, which sees every key event in the order the app will, guards it:
/// <list type="bullet">
/// <item>From the match itself, the hook holds every key event that isn't ours, after the key it swallowed
/// (<see cref="HoldAfterMatch"/>): a key typed straight after a trigger used to reach the app before the start marker,
/// which dropped the insertion and lost the swallowed key. The insertion takes those keys over when it begins.</item>
/// <item>At the start marker it decides whether the insertion still goes ahead: not if a key other than a modifier, or a
/// click, reached the app since the trigger matched. Either way, every key event that isn't ours is held from then on,
/// in order. Clicks aren't held. If it goes ahead, the swallowed key isn't sent back: the snippet takes its place, or the
/// worker gives it back after the snippet. If not, it goes back first, so what was typed stays as typed.</item>
/// <item>Once the hook has the end marker, the worker sends the held keys back, after the modifiers it let go of, with
/// another marker after them; then what was held meanwhile, until a round brings nothing. While they go back, only they
/// pass, in order, and what Keyboard Manager sends in place of one. Anything else, typed or injected, waits for the next
/// round, so a key-up never overtakes its own key-down.</item>
/// <item>Held text and presses only go back to the window they were typed for. On discard, a held modifier release whose
/// down already passed is finished by a worker. The hook rejects that cleanup if newer modifier input has arrived.</item>
/// </list>
/// The hook only holds keys and takes markers. Sending from the hook can nest its input handling and let a slow hook
/// elsewhere make Windows remove ours. Markers, not SendInput returning, confirm the drain. The guard never keeps the keyboard
/// for long. It ends by itself with no event of ours or renewal for <see cref="TimeoutMs"/>, or with <see cref="MaxHeld"/>
/// key events held, and so does a hold since a match the worker hasn't taken, <see cref="TimeoutMs"/> after a key press
/// or a release paired with a modifier Windows already received. The worker ends it once typing has held keys for <see cref="HoldCapMs"/>, and renews it while
/// a paste settles, for <see cref="Injector.PasteBusyCapMs"/> at most.
/// </summary>
internal sealed class InsertionGuard : IDisposable
{
    /// <summary>
    /// The virtual key the markers use, sent as a key-up with <see cref="KeyboardHook.InjectionSignature"/> and the
    /// insertion's id as its scan code. No key has it, and no app acts on it: the runner and Keyboard Manager send it
    /// themselves, so Start doesn't open when Win is let go of. Neither's hook acts on it, and ours swallows every marker.
    /// </summary>
    internal const int MarkerVk = 0xFF;

    /// <summary>How long the guard lasts with no event of ours or renewal, and the worker waits for the hook to take a marker.</summary>
    internal const int TimeoutMs = 2_000;

    /// <summary>How long the worker lets the guard hold keys while it types: a longer insertion goes on unguarded.</summary>
    internal const int HoldCapMs = 2_000;

    /// <summary>The most key events held: reaching it ends the guard.</summary>
    internal const int MaxHeld = 256;

    /// <summary>The most drain rounds <see cref="AwaitEnd"/> runs before ending the guard so continuous input cannot keep it draining.</summary>
    internal const int MaxDrainRounds = 8;

    private const int SlotCount = 8;

    // Covers the largest drain batch (up to 8 restored modifiers + MaxHeld keys + marker).
    private const int MaxReplayLookahead = MaxHeld + 16;

    /// <summary>The flag on injected input, <c>LLKHF_INJECTED</c>.</summary>
    private const uint Injected = 0x10;

    // Distinct from our normal tag (0x1) and ReturnedTriggerTag (0x5), with Keyboard Manager's injected bit preserved.
    private const long CleanupTagBits = HostInputTags.KeyboardManagerInjected | 0x2;
    private const long CleanupMask = ~0xFF0L;
    private static readonly long CleanupPrefix = (KeyboardHook.InjectionSignature.ToInt64() & ~0xFFFL) | CleanupTagBits;
    private static readonly int[] SlotVk =
    [
        Native.VK_LSHIFT,
        Native.VK_RSHIFT,
        Native.VK_LCONTROL,
        Native.VK_RCONTROL,
        Native.VK_LMENU,
        Native.VK_RMENU,
        Native.VK_LWIN,
        Native.VK_RWIN,
    ];

    /// <summary>The deadline of a hold since a match with no key pressed since it: there's none.</summary>
    private const long NoDeadline = long.MaxValue;

    private readonly object _lock = new();
    private readonly Func<long> _inputGeneration;
    private readonly Func<long> _clicks;
    private readonly Timer _timer;

    // Compact 8-slot L/R modifier tracker. _passedModifiers holds bits 0..7 atomically so idle modifier keys on
    // WH_KEYBOARD_LL need zero locks; _trackedModifierWork counts active held/discarded modifier releases plus
    // in-flight cleanup workers so the idle hook path detects any tracked work with a single volatile read.
    private readonly ModifierSlotState[] _slots = new ModifierSlotState[SlotCount];
    private readonly List<ReplayBatch> _replays = [];
    private int _passedModifiers;
    private int _trackedModifierWork;
    private int _pendingCleanup;
    private int _resending;
    private int _expiring;
    private int _expiringInsertion;
    private bool _disposed;

    // Under _lock. The insertion being sent: the id its markers carry, the input generation of its trigger, its window,
    // and how many of its markers the hook has taken.
    private byte _id;
    private long _generation;
    private IntPtr _target;
    private int _markers;
    private bool _committed;
    private volatile Phase _phase;

    // Under _lock. What's held, since when, and until when with no event of ours; while held keys go back, those sent
    // this round, and how many of them have come through.
    private List<Native.KBDLLHOOKSTRUCT> _held = [];
    private List<Native.KBDLLHOOKSTRUCT> _expected = [];
    private int _next;
    private long _holdStart;
    private long _deadline;

    // Kept through the drain's final marker: a mid-insertion replay changes the document but cannot start another match.
    private bool _matchReturnedKeys = true;

    // Under _lock. The keys held since a match the worker hasn't taken yet, the key the hook swallowed first; the match's
    // input generation, which the insertion that takes them over begins with; their window; and until when, once a key is
    // pressed since the match.
    // Kept apart from _held: a match among held keys going back holds what follows them for its own insertion.
    private List<Native.KBDLLHOOKSTRUCT> _afterMatch = [];
    private long _afterMatchGeneration;
    private IntPtr _afterMatchTarget;
    private long _afterMatchDeadline;
    private volatile bool _holdingAfterMatch;

    // Under _lock. Whether _held starts with the key the hook swallowed for this insertion's trigger, taken over from the
    // hold since the match: it goes back only if the insertion doesn't go ahead.
    private bool _swallowedFirst;

    // Under _lock. Whether the keys held since this insertion's match already went back to the app before Begin().
    private bool _keysWentBack;

    // Under _lock. The input generation of the last match whose held keys went back to the app, as they ran out.
    private long? _afterMatchSentBack;

    public InsertionGuard(Func<long> inputGeneration, Func<IntPtr, bool> targetInFront, Func<long>? clicks = null)
    {
        _inputGeneration = inputGeneration;
        _clicks = clicks ?? (static () => 0);
        TargetInFront = targetInFront;
        _timer = new Timer(_ => Expire());
    }

    private enum Phase
    {
        Idle,
        PreHolding,
        AwaitingStart,
        AwaitingStartHolding,
        Holding,
        Draining,
        Unguarded,
        Cancelled,
    }

    private enum HeldReleaseState : byte
    {
        None,
        Held,
        Discarded,
    }

    private struct ModifierSlotState
    {
        public long Generation;
        public long ExternalGeneration;
        public HeldReleaseState ReleaseState;
        public List<Native.KBDLLHOOKSTRUCT>? ReleaseOwner;
        public Native.KBDLLHOOKSTRUCT ReleaseKey;
        public long ReleaseExternalGen;
        public bool CleanupActive;
        public long CleanupGeneration;
        public byte CleanupToken;
        public byte NextToken;
    }

    private sealed class ReplayBatch
    {
        public ReplayBatch(Native.INPUT[] keys, List<Native.KBDLLHOOKSTRUCT> source)
        {
            Keys = keys;
            Source = source;
            ReleaseIndex = new int[SlotCount];
            Array.Fill(ReleaseIndex, -1);
        }

        public Native.INPUT[] Keys { get; }

        public List<Native.KBDLLHOOKSTRUCT> Source { get; }

        public int[] ReleaseIndex { get; }

        public int Next { get; set; }
    }

    /// <summary>Gets or sets the clock, in milliseconds, that the guard's limits are measured on.</summary>
    internal Func<long> Clock { get; set; } = static () => Environment.TickCount64;

    /// <summary>
    /// Gets or sets how held keys are sent back. Until the hook is installed no real key can be held, so nothing is
    /// sent; tests capture them.
    /// </summary>
    internal Func<Native.INPUT[], uint> Resend { get; set; } = static _ => 0;

    /// <summary>Gets or sets the worker's final check that a modifier is still down in Windows before releasing it.</summary>
    internal Func<int, bool> ModifierIsDown { get; set; } = static vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Gets or sets whether a window is in front and may be driven: held keys go back only to their own.</summary>
    internal Func<IntPtr, bool> TargetInFront { get; set; }

    /// <summary>Gets or sets how long the worker waits for the hook to take a marker before it carries on without.</summary>
    internal int MarkerWaitMs { get; set; } = TimeoutMs;

    /// <summary>Gets a value indicating whether the insertion's window lost the front once it started: it stays cancelled.</summary>
    public bool Cancelled
    {
        get
        {
            lock (_lock)
            {
                return _phase == Phase.Cancelled || (_phase == Phase.Idle && _markers > 0 && _expiringInsertion > 0);
            }
        }
    }

    /// <summary>Gets a value indicating whether keys have been held for <see cref="HoldCapMs"/>, time to let them go.</summary>
    public bool Overdue
    {
        get
        {
            lock (_lock)
            {
                return Holding && Clock() - _holdStart >= HoldCapMs;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the user's keys are being held, so none reaches the app while the paste keeps its Ctrl
    /// down. Not while the insertion goes in unguarded.
    /// </summary>
    public bool Holding => _phase is Phase.PreHolding or Phase.AwaitingStartHolding or Phase.Holding;

    /// <summary>Gets a value indicating whether any keystrokes are currently held for replay.</summary>
    internal bool HasHeldKeys
    {
        get
        {
            lock (_lock)
            {
                return _held.Count > 0;
            }
        }
    }

    /// <summary>
    /// Gets how many clicks have reached apps. Clicks aren't held, and unlike the input generation, the keys held and
    /// sent back never move it.
    /// </summary>
    public long Clicks => _clicks();

    private bool IsActiveInsertion => _phase is Phase.AwaitingStart or Phase.AwaitingStartHolding or Phase.Holding or Phase.Draining;

    private bool IsHoldingOrDraining => _phase is Phase.PreHolding or Phase.AwaitingStartHolding or Phase.Holding or Phase.Draining;

    /// <summary>
    /// Whether no key other than a modifier, and no click, has reached the app since the input generation was
    /// <paramref name="generation"/>, so the caret is still where the trigger was typed.
    /// </summary>
    public bool Unchanged(long generation) => _inputGeneration() == generation;

    /// <summary>
    /// Checked right before the erase: whether the guard is still on, renewing its deadline so it can't run out before
    /// the erase goes out. A slow clipboard borrow can outlast it. True too when the insertion goes in unguarded because
    /// the start marker never came. Renewed too while a paste settles, which sends nothing of ours.
    /// </summary>
    public bool Renew()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            if (_phase is Phase.Holding or Phase.Draining)
            {
                _deadline = Clock() + TimeoutMs;
                return true;
            }

            return _phase == Phase.Unguarded;
        }
    }

    /// <summary>
    /// Starts holding keys for an insertion into <paramref name="target"/> that hasn't begun: once a prompt's answer is
    /// accepted, what's typed right away is meant for after the expansion.
    /// </summary>
    public void Hold(IntPtr target)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _target = target;
            StartHoldingLocked(Phase.PreHolding);
        }
    }

    /// <summary>
    /// Run in the hook as a trigger matches, before its work is queued: holds the user's keys from now on, after
    /// <paramref name="swallowed"/>, the key the hook swallowed, for the insertion into <paramref name="target"/> the worker
    /// begins with input generation <paramref name="generation"/>, which takes them over (<see cref="Begin"/>). Ends by
    /// itself <see cref="TimeoutMs"/> after the first key press or passed modifier's release since, or at <see cref="MaxHeld"/> key events, sending them
    /// back. With nothing pressed, it delays nobody, so it waits for the insertion, which a busy machine can be slow to
    /// begin. Returns false, holding nothing, while keys are held since another match: none reaches the matcher then but a
    /// lower-integrity app's. Arms no timer: the key that matched must be answered quickly, or Windows passes it on.
    /// </summary>
    public bool HoldAfterMatch(IntPtr target, long generation, Native.KBDLLHOOKSTRUCT swallowed)
    {
        lock (_lock)
        {
            if (_disposed || _holdingAfterMatch)
            {
                return false;
            }

            // Matching runs after the downstream hooks, so this event has already been remapped. Returning it must
            // change the input generation without firing the same trigger again, even if its hook callback arrives late.
            _afterMatch.Add(swallowed with { DwExtraInfo = HostInputTags.ReturnedTriggerTag(KeyboardHook.InjectionSignature) });
            _afterMatchGeneration = generation;
            _afterMatchTarget = target;
            _afterMatchDeadline = NoDeadline;
            _holdingAfterMatch = true;
            return true;
        }
    }

    /// <summary>
    /// Runs a hold since a match and modifier tracking once, on a guard of its own, before the hook is installed:
    /// the first trigger or modifier the user types then compiles nothing, and starts no timer thread, on the hook's thread.
    /// </summary>
    internal static void WarmUp()
    {
        using var guard = new InsertionGuard(static () => 0, static _ => false);
        var shiftDown = new Native.KBDLLHOOKSTRUCT { VkCode = Native.VK_LSHIFT };
        var shiftUp = new Native.KBDLLHOOKSTRUCT { VkCode = Native.VK_LSHIFT, Flags = Native.LLKHF_UP };
        _ = guard.Swallows(shiftDown);
        _ = guard.Passed(shiftDown);
        _ = guard.Swallows(shiftUp);
        _ = guard.Passed(shiftUp);

        var key = new Native.KBDLLHOOKSTRUCT { VkCode = Native.VK_PACKET };
        if (guard.HoldAfterMatch(IntPtr.Zero, 0, key))
        {
            _ = guard.Swallows(key);
            guard.ReleaseAfterMatch(0);
        }
    }

    /// <summary>
    /// Ends the hold since the match with input generation <paramref name="generation"/>, when no insertion took it over:
    /// the key the hook swallowed goes back, then the keys typed after it, if their window is in front. Does nothing for
    /// another match's.
    /// </summary>
    public void ReleaseAfterMatch(long generation)
    {
        List<Native.KBDLLHOOKSTRUCT> keys;
        IntPtr target;
        lock (_lock)
        {
            if (!_holdingAfterMatch || _afterMatchGeneration != generation)
            {
                return;
            }

            target = _afterMatchTarget;
            keys = TakeAfterMatchLocked();
        }

        SendBack(keys, target, asTheyCame: true);
    }

    /// <summary>
    /// Run before a window of ours opens for the match with input generation <paramref name="generation"/>. With no key
    /// but a modifier pressed since the swallowed one, ends its hold: what it held after that key goes back, so no key
    /// stays down, and the swallowed key stays with the worker, which gives it back after the window as before. A
    /// modifier held through the trigger repeats, which isn't typing on. Returns false, holding on, when keys were typed
    /// on: the window would take them, so the worker cancels the snippet and gives everything back as typed.
    /// </summary>
    public bool ReleaseAfterMatchBeforeAWindow(long generation)
    {
        List<Native.KBDLLHOOKSTRUCT> keys;
        IntPtr target;
        lock (_lock)
        {
            if (!_holdingAfterMatch || _afterMatchGeneration != generation)
            {
                return true;
            }

            if (HasNonModifierKeyDown(_afterMatch, startIndex: 1))
            {
                return false;
            }

            target = _afterMatchTarget;
            keys = TakeAfterMatchLocked();
            RemoveSwallowedLocked(keys);
        }

        SendBack(keys, target, asTheyCame: true);
        return true;
    }

    /// <summary>
    /// Readies the guard for an insertion into <paramref name="target"/>, for a trigger matched at input generation
    /// <paramref name="generation"/>, and returns the id its markers carry. The keys held since that match are its own from
    /// now on, the swallowed key first.
    /// </summary>
    public byte Begin(long generation, IntPtr target)
    {
        lock (_lock)
        {
            // Only the insertion worker calls Begin. Finish an older discarded release before it samples modifiers:
            // otherwise its temporary key-up could cancel cleanup and its later pressAgain leave that key down again.
            // A detached replay is included until it has either returned the up or decided to discard it.
            while (!_disposed && (_pendingCleanup != 0 || HasDetachedOrDiscardedReleaseLocked()))
            {
                Monitor.Wait(_lock);
            }

            if (_disposed)
            {
                _phase = Phase.Cancelled;
                return _id;
            }

            bool wasPreHolding = _phase == Phase.PreHolding;

            // A fresh id, so a marker of an earlier insertion arriving late is told apart. A scan code carries one byte.
            _id = (byte)((_id % 255) + 1);
            _generation = generation;
            _target = target;
            _markers = 0;

            // The keys held since its match ran out as the worker came to it: they're on their way to the app, and may get to
            // the hook after the start marker. It doesn't go ahead.
            _keysWentBack = _afterMatchSentBack == generation;
            if (_holdingAfterMatch && _afterMatchGeneration == generation)
            {
                // Holding first: without the lock, the hook checks for a hold since a match before it checks the phase.
                if (!wasPreHolding)
                {
                    StartHoldingLocked(Phase.AwaitingStartHolding);

                    // Typing holds keys for HoldCapMs at most, counted from the first key pressed since the match, since when
                    // the user has been waiting; with none, from now. Not from the match: a slow start would be overdue at once.
                    if (_afterMatchDeadline != NoDeadline)
                    {
                        _holdStart = _afterMatchDeadline - TimeoutMs;
                    }
                }
                else
                {
                    _phase = Phase.AwaitingStartHolding;
                }

                List<Native.KBDLLHOOKSTRUCT> keys = TakeAfterMatchLocked();
                for (int slot = 0; slot < SlotCount; slot++)
                {
                    if (_slots[slot].ReleaseState != HeldReleaseState.None && ReferenceEquals(_slots[slot].ReleaseOwner, _held))
                    {
                        _slots[slot].ReleaseOwner = keys;
                    }
                }

                keys.AddRange(_held);
                Zero(_held);
                _held = keys;
                _swallowedFirst = true;
            }
            else
            {
                _phase = wasPreHolding ? Phase.AwaitingStartHolding : Phase.AwaitingStart;
            }

            return _id;
        }
    }

    /// <summary>
    /// Waits for the hook to take the start marker, and returns whether the insertion goes ahead: not if the guard ended
    /// first, since what it held has gone back where the erase would take it. If the marker doesn't come, because another
    /// hook swallowed it or ours is gone, the guard ends, and the insertion goes in unguarded only if nothing was typed
    /// since its match (<see cref="EndWithoutMarkerLocked"/>), whether this wait or the timer ends it.
    /// </summary>
    public bool AwaitStart()
    {
        List<Native.KBDLLHOOKSTRUCT> held;
        IntPtr target;
        bool unguarded;
        lock (_lock)
        {
            if (Wait(MarkerWaitMs, () => _markers > 0 || !IsActiveInsertion))
            {
                if (IsActiveInsertion)
                {
                    return _committed;
                }

                // Even an insertion that may proceed without its marker must wait until the timer has returned
                // the held modifier events, so the worker observes their state before its first edit.
                return _phase == Phase.Unguarded && Wait(MarkerWaitMs, () => _expiring == 0) && !_disposed && Unchanged(_generation);
            }

            target = _target;
            held = EndWithoutMarkerLocked(out unguarded);
        }

        SendBack(held, target, asTheyCame: false);
        return unguarded;
    }

    /// <summary>
    /// Once the hook has the end marker, waited for at most <see cref="MarkerWaitMs"/> if <paramref name="markerSent"/>,
    /// sends back what it held, after <paramref name="pressAgain"/>, the modifiers let go of, with a marker after them;
    /// once that one is in, what was held meanwhile, and so on until nothing is. With another window in front, what's
    /// held is dropped instead. If a marker doesn't come, the guard ends here. Returns true only after a confirmed
    /// complete drain. A mid-insertion drain sets <paramref name="matchReturnedKeys"/> false so its keys cannot queue
    /// work at a position the remainder of this insertion is about to change.
    /// </summary>
    public bool AwaitEnd(bool markerSent, Native.INPUT[] pressAgain, bool matchReturnedKeys = true)
    {
        int awaited = 2;
        int rounds = 0;
        long drainDeadline = Clock() + HoldCapMs;
        ReplayBatch? activeReplay = null;
        Native.INPUT[]? activeBatch = null;
        try
        {
            while (markerSent)
            {
                Native.INPUT[] batch;
                IntPtr target;
                lock (_lock)
                {
                    if (!Wait(MarkerWaitMs, () => !IsActiveInsertion || _markers >= awaited))
                    {
                        break;
                    }

                    // The drain marker arrived (or the guard ended): the hook has observed the previous batch.
                    if (activeReplay is not null)
                    {
                        EndResendLocked(activeReplay);
                        activeReplay = null;
                    }

                    if (activeBatch is not null)
                    {
                        Array.Clear(activeBatch);
                        activeBatch = null;
                    }

                    if (!IsActiveInsertion)
                    {
                        return false;
                    }

                    if (_held.Count == 0 && pressAgain.Length == 0)
                    {
                        DiscardLocked(EndLocked(Phase.Idle));
                        return true;
                    }

                    if (rounds >= MaxDrainRounds || (rounds > 0 && Clock() >= drainDeadline))
                    {
                        break;
                    }

                    rounds++;

                    // Kept, so the hook knows them coming back: zeroed once the next round or the end replaces them.
                    _matchReturnedKeys = matchReturnedKeys;
                    _phase = Phase.Draining;
                    DiscardLocked(_expected);
                    _expected = _held;
                    _held = [];
                    _next = 0;
                    batch = [.. pressAgain, .. _expected.Select(ToInput), Marker(_id)];
                    activeReplay = BeginResendLocked(batch, _expected);
                    activeBatch = batch;
                    target = _target;
                    awaited = _markers + 1;
                }

                if (!TargetInFront(target))
                {
                    Drop();
                    return false;
                }

                markerSent = Resend(batch) == (uint)batch.Length;
                if (!markerSent)
                {
                    // Short send or failure: no tail marker was queued for this batch.
                    break;
                }

                pressAgain = [];
            }
        }
        finally
        {
            if (activeReplay is not null)
            {
                EndResend(activeReplay);
            }

            if (activeBatch is not null)
            {
                Array.Clear(activeBatch);
            }
        }

        Abandon();
        return false;
    }

    /// <summary>Ends the guard and drops what it held, zeroed: its window isn't in front, so it can't go back.</summary>
    public void Drop()
    {
        lock (_lock)
        {
            DiscardLocked(EndLocked(Phase.Cancelled));
        }
    }

    /// <summary>
    /// Ends the guard without its markers, as a fallback. Held keys go back as they came, with a key-up for any key
    /// still down but no modifier still down, if their window is in front; otherwise they're dropped. Does nothing
    /// without a guard.
    /// </summary>
    public void Abandon()
    {
        List<Native.KBDLLHOOKSTRUCT> held;
        IntPtr target;
        lock (_lock)
        {
            target = _target;
            held = EndLocked(Phase.Idle);
        }

        SendBack(held, target, asTheyCame: false);
    }

    /// <summary>
    /// Takes a change of the window in front. Once an insertion has started, any window but its own ends the guard,
    /// drops what it held, and cancels the rest. Before then, as when a prompt hands focus back, the worker checks. Keys
    /// held since a match are dropped too when another window comes to the front: they were typed for the match's.
    /// </summary>
    public void ForegroundChanged(IntPtr window)
    {
        lock (_lock)
        {
            if (_phase is Phase.Holding or Phase.Draining && window != _target)
            {
                DiscardLocked(EndLocked(Phase.Cancelled));
            }

            if (_holdingAfterMatch && window != _afterMatchTarget)
            {
                DiscardLocked(TakeAfterMatchLocked());
            }
        }
    }

    /// <summary>
    /// The guard's part in the keyboard hook, ahead of everything else: whether a key event is swallowed. Markers always
    /// are. While guarding, so is every other key event that isn't ours, held to be sent back, but for the held keys
    /// coming back. Since a match the worker hasn't taken, so is every one that gets past that. It never sends anything or
    /// asks about a window: the worker and the timer do.
    /// </summary>
    public bool Swallows(Native.KBDLLHOOKSTRUCT key) => Swallows(key, observePassed: true);

    internal bool Swallows(Native.KBDLLHOOKSTRUCT key, bool observePassed)
        => Swallows(key, observePassed, out _);

    internal bool Swallows(Native.KBDLLHOOKSTRUCT key, bool observePassed, out bool mayMatch)
    {
        mayMatch = true;
        if (IsCleanupTag(key.DwExtraInfo))
        {
            int cleanupSlot = CleanupSlot(key.DwExtraInfo);
            byte token = CleanupToken(key.DwExtraInfo);
            lock (_lock)
            {
                // Checked here, at the same place as physical input, rather than only before SendInput: a newer
                // modifier press can arrive while that call is waiting for this hook.
                if (!CanReleaseLocked(cleanupSlot, token, key))
                {
                    return true;
                }

                if (observePassed)
                {
                    PassedLocked(cleanupSlot, key);
                }

                return false;
            }
        }

        int slot = ModifierSlot(key);
        bool replayed = false;
        bool isTrackedRelease = false;
        List<Native.KBDLLHOOKSTRUCT>? replayedSource = null;
        if (Volatile.Read(ref _resending) != 0 && (key.Flags & (Injected | Native.LLKHF_LOWER_IL_INJECTED)) == Injected)
        {
            lock (_lock)
            {
                foreach (ReplayBatch replay in _replays)
                {
                    // An earlier hook can consume one of the batch's events. Recognize the remainder
                    // instead of holding it again, with a bounded search on the hook thread.
                    int end = Math.Min(replay.Keys.Length, replay.Next + MaxReplayLookahead);
                    int index = replay.Next;
                    while (index < end && !SameInput(replay.Keys[index], key))
                    {
                        index++;
                    }

                    if (index < end)
                    {
                        replayed = true;
                        replay.Next = index + 1;
                        if (slot >= 0 && replay.ReleaseIndex[slot] == index)
                        {
                            isTrackedRelease = true;
                            replayedSource = replay.Source;
                        }

                        break;
                    }
                }
            }
        }

        if (slot < 0 || key.DwExtraInfo == HostInputTags.KeyboardManagerSuppressed)
        {
            return SwallowsCore(key, out mayMatch, replayed);
        }

        // Fast lock-free idle path for system-wide modifier presses/releases when nothing is held or pending cleanup.
        if (!replayed && !_holdingAfterMatch && !IsHoldingOrDraining && Volatile.Read(ref _trackedModifierWork) == 0)
        {
            if (observePassed)
            {
                SetPassedDown(slot, (key.Flags & (Native.LLKHF_UP | Native.LLKHF_LOWER_IL_INJECTED)) == 0);
                if (Volatile.Read(ref _trackedModifierWork) != 0)
                {
                    lock (_lock)
                    {
                        _slots[slot].Generation++;
                    }
                }
            }

            return false;
        }

        lock (_lock)
        {
            _slots[slot].Generation++;
            if (key.DwExtraInfo != KeyboardHook.InjectionSignature && !replayed)
            {
                _slots[slot].ExternalGeneration++;
            }

            bool swallowed = SwallowsCore(key, out mayMatch, replayed, isTrackedRelease, replayedSource);
            if (!swallowed)
            {
                if (observePassed)
                {
                    PassedLocked(slot, key);
                }

                if (isTrackedRelease
                    && _slots[slot].ReleaseState != HeldReleaseState.None
                    && ReferenceEquals(_slots[slot].ReleaseOwner, replayedSource))
                {
                    ClearReleaseLocked(slot);
                }
            }

            return swallowed;
        }
    }

    /// <summary>
    /// Records a key only after the remaining hooks let it through. A remapped original may have passed our guard but
    /// been swallowed by Keyboard Manager. Tests that call <see cref="Swallows(Native.KBDLLHOOKSTRUCT)"/> directly model an unblocked next hook.
    /// </summary>
    internal bool Passed(Native.KBDLLHOOKSTRUCT key)
    {
        int slot = ModifierSlot(key);
        if (slot < 0 || key.DwExtraInfo == HostInputTags.KeyboardManagerSuppressed)
        {
            return true;
        }

        bool isCleanup = IsCleanupTag(key.DwExtraInfo);
        if (!isCleanup && Volatile.Read(ref _trackedModifierWork) == 0)
        {
            SetPassedDown(slot, (key.Flags & (Native.LLKHF_UP | Native.LLKHF_LOWER_IL_INJECTED)) == 0);
            if (Volatile.Read(ref _trackedModifierWork) == 0)
            {
                return true;
            }
        }

        lock (_lock)
        {
            // Another hook can inject input reentrantly. A cleanup must still be current after CallNextHookEx returns.
            if (isCleanup && !CanReleaseLocked(CleanupSlot(key.DwExtraInfo), CleanupToken(key.DwExtraInfo), key))
            {
                return false;
            }

            PassedLocked(slot, key);
            return true;
        }
    }

    private bool SwallowsCore(
        Native.KBDLLHOOKSTRUCT key,
        out bool mayMatch,
        bool replayed,
        bool isTrackedRelease = false,
        List<Native.KBDLLHOOKSTRUCT>? replayedSource = null)
    {
        mayMatch = true;
        bool ours = key.DwExtraInfo == KeyboardHook.InjectionSignature;
        if (ours && key.VkCode == MarkerVk)
        {
            Mark((byte)key.ScanCode);
            return true;
        }

        // Input a lower-integrity app injected is never held: sent again, it would carry our integrity level. The hold since
        // a match is read first: an insertion taking it over starts holding before it ends it.
        if ((!_holdingAfterMatch && !IsHoldingOrDraining) || (key.Flags & Native.LLKHF_LOWER_IL_INJECTED) != 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (ours)
            {
                if (IsHoldingOrDraining)
                {
                    _deadline = Clock() + TimeoutMs;
                }

                return false;
            }

            // Keyboard Manager can replace a replayed event with an injected remap, such as Caps Lock becoming Ctrl.
            bool remapped = (key.Flags & Injected) != 0 && (key.DwExtraInfo & HostInputTags.KeyboardManagerInjected) != 0;

            // While held keys go back, the next one of them passes, and so does what Keyboard Manager sends in place of one.
            bool passes = !IsHoldingOrDraining;
            if (_phase == Phase.Draining && (key.Flags & Injected) != 0)
            {
                int limit = replayed ? _expected.Count : Math.Min(_next + 1, _expected.Count);
                int index = _next;
                while (index < limit && !SameKey(_expected[index], key))
                {
                    index++;
                }

                if (index < limit)
                {
                    _next = index + 1;
                    passes = true;
                }
                else if (remapped)
                {
                    passes = true;
                }
            }

            // Anything else, typed or injected, waits: let through, a key-up overtook its own key-down going back.
            if (!passes)
            {
                HoldLocked(_held, key, isTrackedRelease, replayedSource);
                return true;
            }

            mayMatch = _phase != Phase.Draining || _matchReturnedKeys;

            // Held keys going back can set off a trigger: what comes after it waits for that insertion. A key press or
            // release of a modifier Windows still holds starts its time limit; the swallowed key's own up needn't.
            if (_holdingAfterMatch)
            {
                HoldLocked(_afterMatch, key, isTrackedRelease, replayedSource);
                bool isUp = (key.Flags & Native.LLKHF_UP) != 0;
                int slot = ModifierSlot(key);
                bool passedModifierUp = isUp && slot >= 0 && IsPassedDown(slot);
                if (_afterMatchDeadline == NoDeadline && (!isUp || passedModifierUp))
                {
                    _afterMatchDeadline = Clock() + TimeoutMs;
                    ArmTimerLocked();
                }

                return true;
            }

            return false;
        }
    }

    public void Dispose() => Dispose(pump: null);

    /// <summary>
    /// Stops holding input and finishes release-only cleanup before the hook is removed. Its installing thread supplies
    /// a sent-message pump, so SendInput remains on the worker and its hook callbacks can finish while this waits.
    /// </summary>
    internal void Dispose(Action? pump)
    {
        lock (_lock)
        {
            if (!_disposed)
            {
                DiscardLocked(EndLocked(Phase.Cancelled));
                DiscardLocked(TakeAfterMatchLocked());

                // A timer or worker may have detached a replay list and be checking its target. Its release records
                // stay here until that operation finishes; disposal takes them over before closing the send gate.
                for (int slot = 0; slot < SlotCount; slot++)
                {
                    if (_slots[slot].ReleaseState == HeldReleaseState.Held)
                    {
                        _slots[slot].ReleaseState = HeldReleaseState.Discarded;
                    }
                }

                QueueDiscardedReleasesLocked();
                _disposed = true;
            }
        }

        _timer.Dispose();
        while (true)
        {
            lock (_lock)
            {
                QueueDiscardedReleasesLocked();
                if (_pendingCleanup == 0 && _resending == 0)
                {
                    Interlocked.Exchange(ref _passedModifiers, 0);
                    return;
                }

                Monitor.Wait(_lock, pump is null ? Timeout.Infinite : 1);
            }

            pump?.Invoke();
        }
    }

    /// <summary>The marker of the insertion with id <paramref name="id"/>.</summary>
    internal static Native.INPUT Marker(byte id) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = MarkerVk,
                WScan = id,
                DwFlags = Native.KEYEVENTF_KEYUP,
                DwExtraInfo = KeyboardHook.InjectionSignature,
            },
        },
    };

    /// <summary>
    /// The held key events to send back when the guard ends without its markers: as they came, with the same tag, but
    /// nothing comes back pressed. A key still down at the end gets a key-up (its real one, if it comes later, is a
    /// harmless extra), and a modifier still down is dropped, since its real key-up may already have gone by.
    /// </summary>
    internal static Native.INPUT[] ToResend(IReadOnlyList<Native.KBDLLHOOKSTRUCT> held)
    {
        // Walked backwards, so each key-down knows whether its key-up follows.
        Span<bool> released = stackalloc bool[256];
        var keys = new List<Native.INPUT>(held.Count);
        var keyUps = new List<Native.INPUT>();
        for (int i = held.Count - 1; i >= 0; i--)
        {
            Native.KBDLLHOOKSTRUCT key = held[i];
            int vk = (int)(key.VkCode & 0xFF);
            if ((key.Flags & Native.LLKHF_UP) == 0 && !released[vk])
            {
                if (KeyboardHook.IsModifierKey(key.VkCode))
                {
                    continue;
                }

                keyUps.Add(ToInput(key with { Flags = key.Flags | Native.LLKHF_UP }));
            }

            released[vk] = true;
            keys.Add(ToInput(key));
        }

        keys.Reverse();
        keyUps.Reverse();
        return [.. keys, .. keyUps];
    }

    /// <summary>
    /// Ends the guard once no event of ours or renewal has come for <see cref="TimeoutMs"/>, so a stalled worker can't keep
    /// the keyboard, or once <see cref="MaxHeld"/> key events are held; and so, too, a hold since a match the worker hasn't
    /// taken. Fails open immediately, returning detached held batches once if their target window is still in front.
    /// </summary>
    internal void Expire()
    {
        List<Native.KBDLLHOOKSTRUCT>? held = null;
        List<Native.KBDLLHOOKSTRUCT>? afterMatch = null;
        IntPtr target = IntPtr.Zero;
        IntPtr afterMatchTarget = IntPtr.Zero;
        bool hasWork = false;
        bool expiringInsertion = false;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            long now = Clock();
            bool expireInsertion = IsHoldingOrDraining && (_deadline - now <= 0 || _held.Count >= MaxHeld);
            bool expireMatch = _holdingAfterMatch && (_afterMatchDeadline - now <= 0 || _afterMatch.Count >= MaxHeld);
            bool hadInsertionMarkers = _markers > 0;

            if (expireInsertion)
            {
                target = _target;

                // Still waiting for its start marker, the insertion may go in unguarded, as when the wait for it ends.
                held = _phase is Phase.AwaitingStart or Phase.AwaitingStartHolding
                    ? EndWithoutMarkerLocked(out _)
                    : EndLocked(Phase.Idle);
            }

            if (expireMatch)
            {
                afterMatchTarget = _afterMatchTarget;
                _afterMatchSentBack = _afterMatchGeneration;
                afterMatch = TakeAfterMatchLocked();
            }

            hasWork = (held is { Count: > 0 }) || (afterMatch is { Count: > 0 });
            expiringInsertion = expireInsertion && hadInsertionMarkers && held is { Count: > 0 };
            if (hasWork)
            {
                _expiring++;
                if (expiringInsertion)
                {
                    _expiringInsertion++;
                }
            }

            ArmTimerLocked();
        }

        try
        {
            // Held since a match among keys going back, those were typed before what that insertion still held for later.
            if (afterMatch is not null)
            {
                SendBack(afterMatch, afterMatchTarget, asTheyCame: true);
            }

            if (held is not null)
            {
                SendBack(held, target, asTheyCame: false);
            }
        }
        finally
        {
            if (hasWork)
            {
                lock (_lock)
                {
                    _expiring--;
                    if (expiringInsertion)
                    {
                        _expiringInsertion--;
                    }

                    Monitor.PulseAll(_lock);
                }
            }
        }
    }

    private static bool HasNonModifierKeyDown(List<Native.KBDLLHOOKSTRUCT> keys, int startIndex)
    {
        for (int i = startIndex; i < keys.Count; i++)
        {
            if ((keys[i].Flags & Native.LLKHF_UP) == 0 && !KeyboardHook.IsModifierKey(keys[i].VkCode))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A held key event as it came, to send back: the same key, scan code and flags, and the same tag, so ordinary typing
    /// goes untagged and a key Keyboard Manager already remapped isn't remapped twice. SendInput sets the injected flag.
    /// </summary>
    private static Native.INPUT ToInput(Native.KBDLLHOOKSTRUCT key)
    {
        // A character another app typed, as the touch keyboard does, goes back as the character.
        bool packet = key.VkCode == Native.VK_PACKET;
        uint flags = packet ? Native.KEYEVENTF_UNICODE : (key.Flags & Native.LLKHF_EXTENDED) != 0 ? Native.KEYEVENTF_EXTENDEDKEY : 0;
        if ((key.Flags & Native.LLKHF_UP) != 0)
        {
            flags |= Native.KEYEVENTF_KEYUP;
        }

        return new Native.INPUT
        {
            Type = Native.INPUT_KEYBOARD,
            U = new Native.InputUnion
            {
                Ki = new Native.KEYBDINPUT
                {
                    WVk = packet ? (ushort)0 : (ushort)key.VkCode,
                    WScan = (ushort)key.ScanCode,
                    DwFlags = flags,
                    DwExtraInfo = key.DwExtraInfo,
                },
            },
        };
    }

    /// <summary>Whether <paramref name="key"/> is <paramref name="sent"/> coming back. Its other flags are the system's.</summary>
    private static bool SameKey(Native.KBDLLHOOKSTRUCT sent, Native.KBDLLHOOKSTRUCT key)
        => sent.VkCode == key.VkCode
            && sent.ScanCode == key.ScanCode
            && sent.DwExtraInfo == key.DwExtraInfo
            && ((sent.Flags ^ key.Flags) & (Native.LLKHF_EXTENDED | Native.LLKHF_UP)) == 0;

    /// <summary>Keystrokes don't stay behind in memory.</summary>
    private static void Zero(List<Native.KBDLLHOOKSTRUCT> keys)
    {
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(keys).Clear();
        keys.Clear();
    }

    private static int ModifierSlot(Native.KBDLLHOOKSTRUCT key) => key.VkCode switch
    {
        Native.VK_LSHIFT => 0,
        Native.VK_RSHIFT => 1,
        Native.VK_SHIFT => key.ScanCode == 0x36 ? 1 : 0,
        Native.VK_LCONTROL => 2,
        Native.VK_RCONTROL => 3,
        Native.VK_CONTROL => (key.Flags & Native.LLKHF_EXTENDED) != 0 ? 3 : 2,
        Native.VK_LMENU => 4,
        Native.VK_RMENU => 5,
        Native.VK_MENU => (key.Flags & Native.LLKHF_EXTENDED) != 0 ? 5 : 4,
        Native.VK_LWIN => 6,
        Native.VK_RWIN => 7,
        _ => -1,
    };

    private static bool IsCleanupTag(IntPtr extra) => (extra.ToInt64() & CleanupMask) == CleanupPrefix;

    private static IntPtr CleanupTag(int slot, byte token) => new(CleanupPrefix | ((long)(token & 0x1F) << 7) | ((long)(slot & 0x7) << 4));

    private static int CleanupSlot(IntPtr extra) => (int)((extra.ToInt64() >> 4) & 0x7);

    private static byte CleanupToken(IntPtr extra) => (byte)((extra.ToInt64() >> 7) & 0x1F);

    private bool IsPassedDown(int slot) => (Volatile.Read(ref _passedModifiers) & (1 << slot)) != 0;

    private void SetPassedDown(int slot, bool down)
    {
        int mask = 1 << slot;
        if (down)
        {
            _ = Interlocked.Or(ref _passedModifiers, mask);
        }
        else
        {
            _ = Interlocked.And(ref _passedModifiers, ~mask);
        }
    }

    private void SetReleaseLocked(
        int slot,
        HeldReleaseState state,
        List<Native.KBDLLHOOKSTRUCT>? owner,
        Native.KBDLLHOOKSTRUCT key,
        long externalGen)
    {
        HeldReleaseState previous = _slots[slot].ReleaseState;
        if (previous == HeldReleaseState.None && state != HeldReleaseState.None)
        {
            Volatile.Write(ref _trackedModifierWork, _trackedModifierWork + 1);
        }
        else if (previous != HeldReleaseState.None && state == HeldReleaseState.None)
        {
            Volatile.Write(ref _trackedModifierWork, _trackedModifierWork - 1);
        }

        _slots[slot].ReleaseState = state;
        _slots[slot].ReleaseOwner = owner;
        _slots[slot].ReleaseKey = key;
        _slots[slot].ReleaseExternalGen = externalGen;
    }

    private void ClearReleaseLocked(int slot)
        => SetReleaseLocked(slot, HeldReleaseState.None, null, default, 0);

    private void IncrementPendingCleanupLocked()
    {
        _pendingCleanup++;
        Volatile.Write(ref _trackedModifierWork, _trackedModifierWork + 1);
    }

    private void DecrementPendingCleanupLocked()
    {
        _pendingCleanup--;
        Volatile.Write(ref _trackedModifierWork, _trackedModifierWork - 1);
    }

    private bool HasDetachedOrDiscardedReleaseLocked()
    {
        for (int slot = 0; slot < SlotCount; slot++)
        {
            HeldReleaseState state = _slots[slot].ReleaseState;
            if (state == HeldReleaseState.Discarded)
            {
                return true;
            }

            if (state == HeldReleaseState.Held)
            {
                List<Native.KBDLLHOOKSTRUCT>? owner = _slots[slot].ReleaseOwner;
                if (!ReferenceEquals(owner, _held) && !ReferenceEquals(owner, _expected) && !ReferenceEquals(owner, _afterMatch))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Takes a marker the hook saw, and wakes the worker: the start marker decides, and the worker sends what's held.</summary>
    private void Mark(byte id)
    {
        lock (_lock)
        {
            // A marker of an insertion that's over, arriving late.
            if (!IsActiveInsertion || id != _id)
            {
                return;
            }

            if (++_markers == 1)
            {
                // The decision that counts: the hook has seen every key and click that reached the app before this. But not
                // the keys held since the match that ran out as the worker came to it: they may get here after this.
                _committed = Unchanged(_generation) && !_keysWentBack;
                if (_phase == Phase.AwaitingStart)
                {
                    StartHoldingLocked(Phase.Holding);
                }
                else
                {
                    _phase = Phase.Holding;
                }

                // Going ahead, the worker gives the swallowed key back after the snippet, or it's the trigger's own last
                // character. Not, it goes back first, with the keys typed after it, so what was typed stays as typed.
                if (_swallowedFirst)
                {
                    _swallowedFirst = false;
                    if (_committed && _held.Count > 0)
                    {
                        RemoveSwallowedLocked(_held);
                    }
                }
            }

            _deadline = Clock() + TimeoutMs;
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>Called under <c>_lock</c>: holds from now on, for at most <see cref="TimeoutMs"/> without an event of ours or renewal.</summary>
    private void StartHoldingLocked(Phase phase)
    {
        _phase = phase;
        _holdStart = Clock();
        _deadline = _holdStart + TimeoutMs;
        ArmTimerLocked();
    }

    /// <summary>Called under <c>_lock</c>: ends the guard and the insertion, wakes the worker, and returns what was held.</summary>
    private List<Native.KBDLLHOOKSTRUCT> EndLocked(Phase nextPhase)
    {
        _phase = nextPhase;
        _swallowedFirst = false;
        DiscardLocked(_expected);
        List<Native.KBDLLHOOKSTRUCT> held = _held;
        _held = [];
        Monitor.PulseAll(_lock);
        return held;
    }

    /// <summary>
    /// Called under <c>_lock</c> once the start marker didn't come in time, by the wait for it or by the timer: ends the
    /// guard, and returns what goes back. The insertion goes in unguarded only if nothing is where its erase would take it:
    /// nothing went back to the app already, and no key but a modifier was pressed since its match. The key the hook
    /// swallowed doesn't count, and doesn't go back: going ahead, the insertion takes its place or gives it back.
    /// </summary>
    private List<Native.KBDLLHOOKSTRUCT> EndWithoutMarkerLocked(out bool unguarded)
    {
        int first = _swallowedFirst ? 1 : 0;
        unguarded = !_keysWentBack && !HasNonModifierKeyDown(_held, first);

        if (unguarded && first == 1 && _held.Count > 0)
        {
            RemoveSwallowedLocked(_held);
        }

        return EndLocked(unguarded ? Phase.Unguarded : Phase.Idle);
    }

    /// <summary>Called under <c>_lock</c>: ends the hold since a match, and returns what it held, the swallowed key first.</summary>
    private List<Native.KBDLLHOOKSTRUCT> TakeAfterMatchLocked()
    {
        _holdingAfterMatch = false;
        List<Native.KBDLLHOOKSTRUCT> keys = _afterMatch;
        _afterMatch = [];
        return keys;
    }

    /// <summary>Called under <c>_lock</c>: holds <paramref name="key"/> in <paramref name="keys"/>; with too many, the timer ends that hold at once.</summary>
    private void HoldLocked(
        List<Native.KBDLLHOOKSTRUCT> keys,
        Native.KBDLLHOOKSTRUCT key,
        bool isTrackedRelease = false,
        List<Native.KBDLLHOOKSTRUCT>? replayedSource = null)
    {
        keys.Add(key);
        int slot = ModifierSlot(key);
        if (slot >= 0 && (key.Flags & Native.LLKHF_UP) != 0 && key.DwExtraInfo != HostInputTags.KeyboardManagerSuppressed)
        {
            if (isTrackedRelease
                && _slots[slot].ReleaseState != HeldReleaseState.None
                && ReferenceEquals(_slots[slot].ReleaseOwner, replayedSource))
            {
                // A trigger among replayed keys takes this exact release over; the old insertion no longer owns it.
                SetReleaseLocked(slot, HeldReleaseState.Held, keys, _slots[slot].ReleaseKey, _slots[slot].ReleaseExternalGen);
            }
            else
            {
                SetReleaseLocked(slot, HeldReleaseState.Held, keys, key, _slots[slot].ExternalGeneration);
            }
        }

        if (keys.Count == MaxHeld)
        {
            _timer.Change(0, Timeout.Infinite);
        }
    }

    /// <summary>Called under <c>_lock</c>: sets the timer for the earlier of the guard's deadline and the hold since a match's.</summary>
    private void ArmTimerLocked()
    {
        long now = Clock();
        long due = long.MaxValue;
        if (IsHoldingOrDraining)
        {
            due = _deadline - now;
        }

        if (_holdingAfterMatch && _afterMatchDeadline != NoDeadline)
        {
            due = Math.Min(due, _afterMatchDeadline - now);
        }

        if (due != long.MaxValue)
        {
            _timer.Change((int)Math.Clamp(due, 0, TimeoutMs), Timeout.Infinite);
        }
    }

    /// <summary>
    /// Sends <paramref name="keys"/> back if <paramref name="target"/> is in front, and zeroes them. When
    /// <paramref name="asTheyCame"/> is true, replays verbatim (used for holds since a match where held modifiers
    /// stay down); otherwise uses <see cref="ToResend"/> so nothing comes back stuck down.
    /// </summary>
    private void SendBack(List<Native.KBDLLHOOKSTRUCT> keys, IntPtr target, bool asTheyCame)
    {
        Native.INPUT[] resend = [];
        try
        {
            if (keys.Count > 0 && TargetInFront(target))
            {
                if (asTheyCame)
                {
                    resend = new Native.INPUT[keys.Count];
                    for (int i = 0; i < keys.Count; i++)
                    {
                        resend[i] = ToInput(keys[i]);
                    }
                }
                else
                {
                    resend = ToResend(keys);
                }

                _ = ResendWhileAlive(resend, keys);
            }
        }
        finally
        {
            Array.Clear(resend);
            lock (_lock)
            {
                DiscardLocked(keys);
            }
        }
    }

    private void PassedLocked(int slot, Native.KBDLLHOOKSTRUCT key)
    {
        _slots[slot].Generation++;
        SetPassedDown(slot, (key.Flags & (Native.LLKHF_UP | Native.LLKHF_LOWER_IL_INJECTED)) == 0);
    }

    private bool CanReleaseLocked(int slot, byte token, Native.KBDLLHOOKSTRUCT key)
        => slot >= 0
            && slot < SlotCount
            && (key.Flags & Native.LLKHF_UP) != 0
            && ModifierSlot(key) == slot
            && _slots[slot].CleanupActive
            && _slots[slot].CleanupToken == token
            && IsPassedDown(slot)
            && _slots[slot].Generation == _slots[slot].CleanupGeneration;

    /// <summary>Removes the swallowed trigger key at index 0.</summary>
    private static void RemoveSwallowedLocked(List<Native.KBDLLHOOKSTRUCT> keys)
    {
        keys[0] = default;
        keys.RemoveAt(0);
    }

    /// <summary>Drops text and unsent presses; only a release paired with a down Windows already received can go back.</summary>
    private void DiscardLocked(List<Native.KBDLLHOOKSTRUCT> keys)
    {
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (_slots[slot].ReleaseState == HeldReleaseState.Held && ReferenceEquals(_slots[slot].ReleaseOwner, keys))
            {
                _slots[slot].ReleaseState = HeldReleaseState.Discarded;
            }
        }

        QueueDiscardedReleasesLocked();
        Zero(keys);
        Monitor.PulseAll(_lock);
    }

    private void QueueDiscardedReleasesLocked()
    {
        // An in-flight replay still owns its modifier context, even if a timeout ended the guard. Its held text must
        // reach the app before any cleanup. A short send may restore a modifier without reaching its up; check after it.
        if (_resending != 0)
        {
            return;
        }

        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (_slots[slot].ReleaseState != HeldReleaseState.Discarded)
            {
                continue;
            }

            Native.KBDLLHOOKSTRUCT key = _slots[slot].ReleaseKey;
            long externalGen = _slots[slot].ReleaseExternalGen;
            ClearReleaseLocked(slot);

            if (!IsPassedDown(slot)
                || externalGen != _slots[slot].ExternalGeneration
                || (key.Flags & Native.LLKHF_LOWER_IL_INJECTED) != 0)
            {
                continue;
            }

            // Counted before the worker is queued: disposal must not unhook in the gap before that worker starts.
            long expectedGeneration = _slots[slot].Generation;
            Native.KBDLLHOOKSTRUCT cleanupKey = key with { VkCode = (uint)SlotVk[slot] };
            int targetSlot = slot;
            IncrementPendingCleanupLocked();
            ThreadPool.QueueUserWorkItem(_ => ReleaseModifier(targetSlot, cleanupKey, expectedGeneration));
        }
    }

    private void ReleaseModifier(int slot, Native.KBDLLHOOKSTRUCT key, long expectedGeneration)
    {
        bool activated = false;
        byte token = 0;
        Native.INPUT[] input = [];
        try
        {
            IntPtr signature;
            lock (_lock)
            {
                while (_resending != 0 || _slots[slot].CleanupActive)
                {
                    Monitor.Wait(_lock);
                }

                if (!IsPassedDown(slot) || _slots[slot].Generation != expectedGeneration)
                {
                    return;
                }

                token = (byte)((_slots[slot].NextToken + 1) & 0x1F);
                _slots[slot].NextToken = token;
                _slots[slot].CleanupActive = true;
                _slots[slot].CleanupToken = token;
                _slots[slot].CleanupGeneration = expectedGeneration;
                activated = true;
                signature = CleanupTag(slot, token);
            }

            // Only the paired key-up, never text or a down, may reach a different foreground window. Its original
            // integrity was not lower than ours. Keyboard Manager leaves this tagged release alone.
            if (!ModifierIsDown(SlotVk[slot]))
            {
                return;
            }

            input = [ToInput(key with { DwExtraInfo = signature })];
            _ = Resend(input);
        }
        finally
        {
            Array.Clear(input);
            lock (_lock)
            {
                if (activated && _slots[slot].CleanupActive && _slots[slot].CleanupToken == token)
                {
                    _slots[slot].CleanupActive = false;
                }

                DecrementPendingCleanupLocked();
                Monitor.PulseAll(_lock);
            }
        }
    }

    private static bool SameInput(Native.INPUT input, Native.KBDLLHOOKSTRUCT key)
    {
        Native.KEYBDINPUT sent = input.U.Ki;
        bool unicode = (sent.DwFlags & Native.KEYEVENTF_UNICODE) != 0;
        return key.DwExtraInfo == sent.DwExtraInfo
            && key.VkCode == (unicode ? Native.VK_PACKET : sent.WVk)
            && (sent.WScan == 0 || sent.WScan == key.ScanCode)
            && ((sent.DwFlags & Native.KEYEVENTF_KEYUP) != 0) == ((key.Flags & Native.LLKHF_UP) != 0)
            && ((sent.DwFlags & Native.KEYEVENTF_EXTENDEDKEY) != 0) == ((key.Flags & Native.LLKHF_EXTENDED) != 0);
    }

    private ReplayBatch BeginResendLocked(Native.INPUT[] keys, List<Native.KBDLLHOOKSTRUCT> source)
    {
        var replay = new ReplayBatch(keys, source);
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (_slots[slot].ReleaseState != HeldReleaseState.None && ReferenceEquals(_slots[slot].ReleaseOwner, source))
            {
                for (int i = keys.Length - 1; i >= 0; i--)
                {
                    if (SameInput(keys[i], _slots[slot].ReleaseKey))
                    {
                        replay.ReleaseIndex[slot] = i;
                        break;
                    }
                }
            }
        }

        _replays.Add(replay);
        Volatile.Write(ref _resending, _resending + 1);
        return replay;
    }

    private void EndResend(ReplayBatch replay)
    {
        lock (_lock)
        {
            EndResendLocked(replay);
        }
    }

    private void EndResendLocked(ReplayBatch replay)
    {
        _replays.Remove(replay);
        Volatile.Write(ref _resending, _resending - 1);
        QueueDiscardedReleasesLocked();
        Monitor.PulseAll(_lock);
    }

    private uint ResendWhileAlive(Native.INPUT[] keys, List<Native.KBDLLHOOKSTRUCT> source)
    {
        ReplayBatch replay;
        lock (_lock)
        {
            if (_disposed)
            {
                return 0;
            }

            replay = BeginResendLocked(keys, source);
        }

        try
        {
            return Resend(keys);
        }
        finally
        {
            EndResend(replay);
        }
    }

    /// <summary>Called under <c>_lock</c>: waits up to <paramref name="timeoutMs"/> for <paramref name="done"/>.</summary>
    private bool Wait(int timeoutMs, Func<bool> done)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!done())
        {
            long left = deadline - Environment.TickCount64;
            if (left <= 0)
            {
                return false;
            }

            Monitor.Wait(_lock, (int)left);
        }

        return true;
    }
}
