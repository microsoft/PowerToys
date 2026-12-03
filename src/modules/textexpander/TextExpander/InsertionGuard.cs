// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;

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
    /// The virtual key the markers use, sent as a key-up with <see cref="KeyboardHook.InjectionSignature"/> (or
    /// <see cref="InputTagProtocol.ExpiryMarkerTag"/>) and a monotonic id as its scan code. No key has it, and no app acts on it.
    /// </summary>
    internal const int MarkerVk = 0xFF;

    /// <summary>How long the guard lasts with no event of ours or renewal.</summary>
    internal const int TimeoutMs = 2_000;

    /// <summary>Default maximum time the worker waits for the hook to observe a start, end, or cleanup marker.</summary>
    internal const int DefaultMarkerWaitMs = 500;

    /// <summary>How long the worker lets the guard hold keys while it types: a longer insertion goes on unguarded.</summary>
    internal const int HoldCapMs = 2_000;

    /// <summary>The most key events held: reaching it ends the guard.</summary>
    internal const int MaxHeld = 256;

    /// <summary>The most drain rounds <see cref="AwaitEnd"/> runs before ending the guard so continuous input cannot keep it draining.</summary>
    internal const int MaxDrainRounds = 8;

    // Covers the largest drain batch (up to 8 restored modifiers + MaxHeld keys + marker).
    private const int MaxReplayLookahead = MaxHeld + 16;

    /// <summary>The flag on injected input, <c>LLKHF_INJECTED</c>.</summary>
    private const uint Injected = 0x10;

    /// <summary>The deadline of a hold since a match with no key pressed since it: there's none.</summary>
    private const long NoDeadline = long.MaxValue;

    private readonly object _lock = new();
    private readonly Func<long> _inputGeneration;
    private readonly Func<long> _clicks;
    private readonly Timer _timer;

    // Under _lock. Only a modifier down that passed this hook can need a release after held input is discarded.
    // The event generation invalidates a queued release when newer input arrives. The external generation keeps
    // the original release's identity as held input is replayed or taken over by another match.
    private readonly bool[] _passedModifierDown = new bool[256];
    private readonly long[] _modifierGeneration = new long[256];
    private readonly long[] _externalModifierGeneration = new long[256];
    private readonly List<HeldModifierRelease> _modifierReleases = [];
    private readonly Dictionary<IntPtr, ModifierCleanup> _cleanup = [];
    private readonly List<ReplayBatch> _replays = [];
    private volatile ExpiryReplay? _expiryReplay;
    private uint _cleanupSequence;
    private byte _expiryMarkerId;
    private int _pendingCleanup;
    private int _resending;
    private bool _disposed;

    private sealed class HeldModifierRelease(List<Native.KBDLLHOOKSTRUCT> owner, int index, Native.KBDLLHOOKSTRUCT key, long generation)
    {
        public List<Native.KBDLLHOOKSTRUCT> Owner { get; set; } = owner;

        public int Index { get; set; } = index;

        public bool Discarded { get; set; }

        public Native.KBDLLHOOKSTRUCT Key { get; } = key;

        public long Generation { get; } = generation;
    }

    private sealed class ModifierCleanup(Native.KBDLLHOOKSTRUCT key, long generation)
    {
        public Native.KBDLLHOOKSTRUCT Key { get; } = key;

        public long Generation { get; } = generation;

        public bool Completed { get; set; }
    }

    private sealed class ReplayBatch(Native.INPUT[] keys, bool fromExpiry, byte expiryMarkerId = 0)
    {
        public Native.INPUT[] Keys { get; } = keys;

        public bool FromExpiry { get; } = fromExpiry;

        public byte ExpiryMarkerId { get; } = expiryMarkerId;

        public bool MarkerSeen { get; set; }

        public Dictionary<int, HeldModifierRelease> Releases { get; } = [];

        public int Next { get; set; }
    }

    // Reserved under _lock before the timer removes either hold. Fresh keys wait behind the detached batches.
    private sealed class ExpiryReplay(IntPtr target, long deadline)
    {
        public IntPtr Target { get; } = target;

        public long Deadline { get; } = deadline;

        public List<Native.KBDLLHOOKSTRUCT> Pending { get; set; } = [];
    }

    // Under _lock. The insertion being sent: the id its markers carry, the input generation of its trigger, its window,
    // and how many of its markers the hook has taken; over once it's done, or while none is being sent.
    private byte _id;
    private long _generation;
    private IntPtr _target;
    private int _markers;
    private bool _over = true;
    private bool _committed;
    private bool _cancelled;

    // Under _lock. What's held, since when, and until when with no event of ours; while held keys go back, those sent
    // this round, and how many of them have come through.
    private List<Native.KBDLLHOOKSTRUCT> _held = [];
    private List<Native.KBDLLHOOKSTRUCT> _expected = [];
    private int _next;
    private long _holdStart;
    private long _deadline;
    private volatile Mode _mode;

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

    // Under _lock. Whether the keys held since this insertion's match went back to the app instead of to it.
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

    private enum Mode
    {
        None,
        Holding,
        Draining,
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

    /// <summary>Gets or sets how long the worker waits for the hook to observe a marker.</summary>
    internal int MarkerWaitMs { get; set; } = DefaultMarkerWaitMs;

    /// <summary>Gets a value indicating whether the insertion's window lost the front once it started: it stays cancelled.</summary>
    public bool Cancelled
    {
        get
        {
            lock (_lock)
            {
                return _cancelled || (_over && _markers > 0 && _expiryReplay is not null);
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
                return _mode == Mode.Holding && Clock() - _holdStart >= HoldCapMs;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the user's keys are being held, so none reaches the app while the paste keeps its Ctrl down.
    /// </summary>
    public bool Holding => _mode == Mode.Holding;

    /// <summary>
    /// Gets how many clicks have reached apps. Clicks aren't held, and unlike the input generation, the keys held and
    /// sent back never move it.
    /// </summary>
    public long Clicks => _clicks();

    /// <summary>
    /// Whether no key other than a modifier, and no click, has reached the app since the input generation was
    /// <paramref name="generation"/>, so the caret is still where the trigger was typed.
    /// </summary>
    public bool Unchanged(long generation) => _inputGeneration() == generation;

    /// <summary>
    /// Checked right before the erase and while a paste settles: whether the guard is still on, renewing its deadline
    /// so it can't run out before the erase or paste finishes.
    /// </summary>
    public bool Renew()
    {
        lock (_lock)
        {
            if (_disposed || _over)
            {
                return false;
            }

            _deadline = Clock() + TimeoutMs;
            return true;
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
            StartHoldingLocked();
        }
    }

    /// <summary>
    /// Run before opening a choice window after a prior prompt started <see cref="Hold"/> during clipboard resolution.
    /// Ends the hold and returns held keys as they came. Returns <see langword="false"/> if a non-modifier key-down
    /// was already typed so the caller cancels instead of stealing typed input into the choice window.
    /// </summary>
    public bool ReleaseHoldBeforeAWindow()
    {
        List<Native.KBDLLHOOKSTRUCT> keys;
        IntPtr target;
        bool typedOn = false;
        lock (_lock)
        {
            if (_mode != Mode.Holding || !_over)
            {
                return true;
            }

            for (int i = 0; i < _held.Count; i++)
            {
                if ((_held[i].Flags & Native.LLKHF_UP) == 0 && !KeyboardHook.IsModifierKey(_held[i].VkCode))
                {
                    typedOn = true;
                    break;
                }
            }

            target = _target;
            keys = EndLocked();
        }

        SendBackAsTheyCame(keys, target);
        return !typedOn;
    }

    /// <summary>
    /// Run in the hook as a trigger matches, before its work is queued: holds the user's keys from now on, after
    /// <paramref name="swallowed"/>, the key the hook swallowed, for the insertion into <paramref name="target"/> the worker
    /// begins with input generation <paramref name="generation"/>, which takes them over (<see cref="Begin"/>).
    /// </summary>
    public bool HoldAfterMatch(IntPtr target, long generation, Native.KBDLLHOOKSTRUCT swallowed)
    {
        if ((swallowed.Flags & Native.LLKHF_LOWER_IL_INJECTED) != 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (_disposed || _holdingAfterMatch)
            {
                return false;
            }

            // Matching runs after the downstream hooks, so this event has already been remapped. Returning it must
            // change the input generation without firing the same trigger again, even if its hook callback arrives late.
            _afterMatch.Add(swallowed with { DwExtraInfo = InputTagProtocol.ReturnedTriggerTag(KeyboardHook.InjectionSignature) });
            _afterMatchGeneration = generation;
            _afterMatchTarget = target;
            _afterMatchDeadline = NoDeadline;
            _holdingAfterMatch = true;
            return true;
        }
    }

    /// <summary>
    /// Runs a hold since a match once, on a guard of its own, before the hook is installed: the first trigger the user types
    /// then compiles nothing, and starts no timer thread, on the hook's thread.
    /// </summary>
    internal static void WarmUp()
    {
        using var guard = new InsertionGuard(static () => 0, static _ => false);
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

        SendBackAsTheyCame(keys, target);
    }

    /// <summary>
    /// Run before a window of ours opens for the match with input generation <paramref name="generation"/>. With no key
    /// but a modifier pressed since the swallowed one, ends its hold: what it held after that key goes back, so no key
    /// stays down, and the swallowed key stays with the worker. Returns false when keys were typed on.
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

            for (int i = 1; i < _afterMatch.Count; i++)
            {
                if ((_afterMatch[i].Flags & Native.LLKHF_UP) == 0 && !KeyboardHook.IsModifierKey(_afterMatch[i].VkCode))
                {
                    return false;
                }
            }

            target = _afterMatchTarget;
            keys = TakeAfterMatchLocked();
            RemoveSwallowedLocked(keys);
        }

        SendBackAsTheyCame(keys, target);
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
            while (!_disposed && (_pendingCleanup != 0 || _modifierReleases.Any(release => release.Discarded
                || (!ReferenceEquals(release.Owner, _held) && !ReferenceEquals(release.Owner, _expected) && !ReferenceEquals(release.Owner, _afterMatch)))))
            {
                Monitor.Wait(_lock);
            }

            if (_disposed)
            {
                return _id;
            }

            // A fresh id, so a marker of an earlier insertion arriving late is told apart. A scan code carries one byte.
            _id = (byte)((_id % 255) + 1);
            _generation = generation;
            _target = target;
            _markers = 0;
            _over = false;
            _cancelled = false;

            // The keys held since its match ran out as the worker came to it: they're on their way to the app, and may get to
            // the hook after the start marker. It doesn't go ahead.
            _keysWentBack = _afterMatchSentBack == generation;
            if (_holdingAfterMatch && _afterMatchGeneration == generation)
            {
                // Holding first: without the lock, the hook checks for a hold since a match before it checks the mode.
                if (_mode == Mode.None)
                {
                    StartHoldingLocked();

                    // Typing holds keys for HoldCapMs at most, counted from the first key pressed since the match, since when
                    // the user has been waiting; with none, from now. Not from the match: a slow start would be overdue at once.
                    if (_afterMatchDeadline != NoDeadline)
                    {
                        _holdStart = _afterMatchDeadline - TimeoutMs;
                    }
                }

                List<Native.KBDLLHOOKSTRUCT> keys = TakeAfterMatchLocked();
                foreach (HeldModifierRelease release in _modifierReleases)
                {
                    if (ReferenceEquals(release.Owner, _held))
                    {
                        release.Owner = keys;
                        release.Index += keys.Count;
                    }
                }

                keys.AddRange(_held);
                Zero(_held);
                _held = keys;
                _swallowedFirst = true;
            }

            return _id;
        }
    }

    /// <summary>
    /// Waits for the hook to take the start marker, and returns whether the insertion goes ahead. If the marker does
    /// not arrive within <see cref="MarkerWaitMs"/> (or the guard ends first), aborts safely and returns the swallowed
    /// trigger and held keys instead of erasing unguarded.
    /// </summary>
    public bool AwaitStart()
    {
        List<Native.KBDLLHOOKSTRUCT> held;
        IntPtr target;
        lock (_lock)
        {
            if (Wait(MarkerWaitMs, () => _markers > 0 || _over))
            {
                return !_over && _committed;
            }

            target = _target;
            held = EndLocked();
        }

        SendBack(held, target);
        return false;
    }

    /// <summary>
    /// Once the hook has the end marker, waited for at most <see cref="MarkerWaitMs"/> if <paramref name="markerSent"/>,
    /// sends back what it held, after <paramref name="pressAgain"/>, the modifiers let go of, with a marker after them;
    /// once that one is in, what was held meanwhile, and so on until nothing is. With another window in front, what's
    /// held is dropped instead. If a marker doesn't come, the guard ends here. Returns <see langword="true"/> only for
    /// a confirmed complete drain.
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
                    if (!Wait(MarkerWaitMs, () => _over || _markers >= awaited))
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

                    if (_over)
                    {
                        return false;
                    }

                    if (_held.Count == 0 && pressAgain.Length == 0)
                    {
                        DiscardLocked(EndLocked());
                        return true;
                    }

                    if (rounds >= MaxDrainRounds || (rounds > 0 && Clock() >= drainDeadline))
                    {
                        break;
                    }

                    rounds++;

                    // Kept, so the hook knows them coming back: zeroed once the next round or the end replaces them.
                    _matchReturnedKeys = matchReturnedKeys;
                    _mode = Mode.Draining;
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
            _cancelled = true;
            DiscardLocked(EndLocked());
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
            held = EndLocked();
        }

        SendBack(held, target);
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
            if (!_over && _markers > 0 && window != _target)
            {
                _cancelled = true;
                DiscardLocked(EndLocked());
            }

            if (_holdingAfterMatch && window != _afterMatchTarget)
            {
                DiscardLocked(TakeAfterMatchLocked());
            }

            if (_expiryReplay is { } expiry && window != expiry.Target)
            {
                EndExpiryReplayLocked();
            }
        }
    }

    /// <summary>
    /// The guard's part in the keyboard hook, ahead of everything else: whether a key event is swallowed.
    /// </summary>
    public bool Swallows(Native.KBDLLHOOKSTRUCT key) => Swallows(key, observePassed: true);

    internal bool Swallows(Native.KBDLLHOOKSTRUCT key, bool observePassed)
        => Swallows(key, observePassed, out _);

    internal bool Swallows(Native.KBDLLHOOKSTRUCT key, bool observePassed, out bool mayMatch)
    {
        mayMatch = true;
        if (InputTagProtocol.IsCleanupTag(key.DwExtraInfo))
        {
            lock (_lock)
            {
                if (!_cleanup.TryGetValue(key.DwExtraInfo, out ModifierCleanup? cleanup))
                {
                    // Stale cleanup tag (arrived after ReleaseModifier timed out or exited): swallow instead of passing through.
                    return true;
                }

                // Checked here, at the same place as physical input, rather than only before SendInput: a newer
                // modifier press can arrive while that call is waiting for this hook.
                if (!CanReleaseLocked(key, cleanup))
                {
                    cleanup.Completed = true;
                    Monitor.PulseAll(_lock);
                    return true;
                }

                if (observePassed)
                {
                    PassedLocked(key);
                    cleanup.Completed = true;
                    Monitor.PulseAll(_lock);
                }

                return false;
            }
        }

        bool replayed = false;
        HeldModifierRelease? release = null;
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
                        replay.Releases.TryGetValue(index, out release);
                        replay.Next = index + 1;
                        if (replay.FromExpiry)
                        {
                            Monitor.PulseAll(_lock);
                        }

                        break;
                    }
                }
            }
        }

        if (!KeyboardHook.IsModifierKey(key.VkCode) || key.DwExtraInfo == new IntPtr(HostInputTags.KeyboardManagerSuppressed))
        {
            return SwallowsCore(key, out mayMatch, replayed);
        }

        lock (_lock)
        {
            int vk = ModifierKey(key);
            _modifierGeneration[vk]++;
            if (key.DwExtraInfo != KeyboardHook.InjectionSignature && !replayed)
            {
                _externalModifierGeneration[vk]++;
            }

            bool swallowed = SwallowsCore(key, out mayMatch, replayed, release);
            if (!swallowed)
            {
                if (observePassed)
                {
                    PassedLocked(key);
                }

                if (release is not null)
                {
                    _modifierReleases.Remove(release);
                }
            }

            return swallowed;
        }
    }

    /// <summary>
    /// Notifies the guard that a downstream hook consumed <paramref name="key"/> so an async
    /// <see cref="ReleaseModifier"/> waiting on hook observation wakes cleanly.
    /// </summary>
    internal void DownstreamConsumed(Native.KBDLLHOOKSTRUCT key)
    {
        if (!InputTagProtocol.IsCleanupTag(key.DwExtraInfo))
        {
            return;
        }

        lock (_lock)
        {
            if (_cleanup.TryGetValue(key.DwExtraInfo, out ModifierCleanup? cleanup))
            {
                cleanup.Completed = true;
                Monitor.PulseAll(_lock);
            }
        }
    }

    /// <summary>
    /// Records a key only after the remaining hooks let it through. A remapped original may have passed our guard but
    /// been swallowed by Keyboard Manager. Tests that call <see cref="Swallows(Native.KBDLLHOOKSTRUCT)"/> directly model an unblocked next hook.
    /// </summary>
    internal bool Passed(Native.KBDLLHOOKSTRUCT key)
    {
        if (InputTagProtocol.IsCleanupTag(key.DwExtraInfo))
        {
            lock (_lock)
            {
                if (!_cleanup.TryGetValue(key.DwExtraInfo, out ModifierCleanup? cleanup))
                {
                    return false;
                }

                cleanup.Completed = true;
                Monitor.PulseAll(_lock);

                // Another hook can inject input reentrantly. A cleanup must still be current after CallNextHookEx returns.
                if (!CanReleaseLocked(key, cleanup))
                {
                    return false;
                }

                PassedLocked(key);
                return true;
            }
        }

        if (!KeyboardHook.IsModifierKey(key.VkCode) || key.DwExtraInfo == new IntPtr(HostInputTags.KeyboardManagerSuppressed))
        {
            return true;
        }

        lock (_lock)
        {
            PassedLocked(key);
            return true;
        }
    }

    private bool SwallowsCore(Native.KBDLLHOOKSTRUCT key, out bool mayMatch, bool replayed, HeldModifierRelease? replayedRelease = null)
    {
        mayMatch = true;
        bool ours = key.DwExtraInfo == KeyboardHook.InjectionSignature;
        if (ours && key.VkCode == MarkerVk)
        {
            Mark((byte)key.ScanCode);
            return true;
        }

        if (InputTagProtocol.IsExpiryMarkerTag(key.DwExtraInfo, KeyboardHook.InjectionSignature) && key.VkCode == MarkerVk)
        {
            byte markerId = (byte)key.ScanCode;
            lock (_lock)
            {
                foreach (ReplayBatch replay in _replays)
                {
                    if (replay.FromExpiry && replay.ExpiryMarkerId == markerId)
                    {
                        replay.MarkerSeen = true;
                        Monitor.PulseAll(_lock);
                        break;
                    }
                }
            }

            return true;
        }

        // Input a lower-integrity app injected is never held: sent again, it would carry our integrity level. The hold since
        // a match is read first: an insertion taking it over starts holding before it ends it.
        if ((!_holdingAfterMatch && _mode == Mode.None && _expiryReplay is null) || (key.Flags & Native.LLKHF_LOWER_IL_INJECTED) != 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (ours)
            {
                if (_mode != Mode.None)
                {
                    _deadline = Clock() + TimeoutMs;
                }

                return false;
            }

            // Keyboard Manager can replace a replayed event with an injected remap, such as Caps Lock becoming Ctrl.
            bool remapped = (key.Flags & Injected) != 0 && (key.DwExtraInfo.ToInt64() & HostInputTags.KeyboardManagerInjected) != 0;

            if (_expiryReplay is { } expiry && !replayed && !remapped && expiry.Pending.Count < MaxHeld && Clock() < expiry.Deadline)
            {
                HoldLocked(expiry.Pending, key, replayedRelease);
                return true;
            }

            // While held keys go back, the next one of them passes, and so does what Keyboard Manager sends in place of one.
            bool passes = _mode == Mode.None;
            if (_mode == Mode.Draining && (key.Flags & Injected) != 0)
            {
                if (_next < _expected.Count && SameKey(_expected[_next], key))
                {
                    _next++;
                    passes = true;
                }
                else if (replayed)
                {
                    int index = _next + 1;
                    while (index < _expected.Count && !SameKey(_expected[index], key))
                    {
                        index++;
                    }

                    if (index < _expected.Count)
                    {
                        _next = index + 1;
                        passes = true;
                    }
                    else if (remapped)
                    {
                        passes = true;
                    }
                }
                else if (remapped)
                {
                    passes = true;
                }
            }

            // Anything else, typed or injected, waits: let through, a key-up overtook its own key-down going back.
            if (!passes)
            {
                HoldLocked(_held, key, replayedRelease);
                return true;
            }

            mayMatch = _mode != Mode.Draining || _matchReturnedKeys;

            // Held keys going back can set off a trigger: what comes after it waits for that insertion. A key press or
            // release of a modifier Windows still holds starts its time limit; the swallowed key's own up needn't.
            if (_holdingAfterMatch)
            {
                HoldLocked(_afterMatch, key, replayedRelease);
                bool isUp = (key.Flags & Native.LLKHF_UP) != 0;
                bool passedModifierUp = isUp && KeyboardHook.IsModifierKey(key.VkCode)
                    && _passedModifierDown[ModifierKey(key)];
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
                _cancelled = true;
                DiscardLocked(EndLocked());
                DiscardLocked(TakeAfterMatchLocked());
                EndExpiryReplayLocked();

                // A timer or worker may have detached a replay list and be checking its target. Its release records
                // stay here until that operation finishes; disposal takes them over before closing the send gate.
                foreach (HeldModifierRelease release in _modifierReleases)
                {
                    release.Discarded = true;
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
                    Array.Clear(_passedModifierDown);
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

    /// <summary>The trailing marker of an expiry replay batch with id <paramref name="id"/>.</summary>
    internal static Native.INPUT ExpiryMarker(byte id) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = MarkerVk,
                WScan = id,
                DwFlags = Native.KEYEVENTF_KEYUP,
                DwExtraInfo = InputTagProtocol.ExpiryMarkerTag(KeyboardHook.InjectionSignature),
            },
        },
    };

    /// <summary>
    /// The held key events to send back when the guard ends without its markers: nothing comes back pressed.
    /// Unclosed modifiers are dropped; non-modifier key events occurring under a dropped unclosed non-Shift modifier
    /// (Ctrl, Alt, Win) are also dropped so shortcuts like Ctrl+C/Ctrl+V never replay as literal text.
    /// Any remaining unclosed non-modifier key-down receives a synthetic key-up at the end.
    /// </summary>
    internal static Native.INPUT[] ToResend(IReadOnlyList<Native.KBDLLHOOKSTRUCT> held)
    {
        int count = held.Count;
        if (count == 0)
        {
            return [];
        }

        // Pass 1 (backward): find unclosed modifier key-downs that must be dropped.
        bool[] droppedModifierDown = new bool[count];
        Span<bool> seenUp = stackalloc bool[256];
        for (int i = count - 1; i >= 0; i--)
        {
            Native.KBDLLHOOKSTRUCT key = held[i];
            int vk = ModifierKey(key);
            if ((key.Flags & Native.LLKHF_UP) != 0)
            {
                seenUp[vk] = true;
            }
            else if (KeyboardHook.IsModifierKey(key.VkCode) && !seenUp[vk])
            {
                droppedModifierDown[i] = true;
            }
        }

        // Pass 2 (forward): drop unclosed modifiers and any non-modifier events under a dropped non-Shift modifier.
        var kept = new List<Native.KBDLLHOOKSTRUCT>(count);
        bool droppedShortcutModifier = false;
        for (int i = 0; i < count; i++)
        {
            Native.KBDLLHOOKSTRUCT key = held[i];
            if (droppedModifierDown[i])
            {
                if (IsNonShiftModifier(ModifierKey(key)))
                {
                    droppedShortcutModifier = true;
                }

                continue;
            }

            if (droppedShortcutModifier && !KeyboardHook.IsModifierKey(key.VkCode))
            {
                continue;
            }

            kept.Add(key);
        }

        // Close any kept non-modifier key-down whose key-up did not survive into kept.
        Span<bool> released = stackalloc bool[256];
        var keys = new List<Native.INPUT>(kept.Count);
        var keyUps = new List<Native.INPUT>();
        for (int i = kept.Count - 1; i >= 0; i--)
        {
            Native.KBDLLHOOKSTRUCT key = kept[i];
            int vk = ModifierKey(key);
            if ((key.Flags & Native.LLKHF_UP) == 0 && !released[vk] && !KeyboardHook.IsModifierKey(key.VkCode))
            {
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
    /// taken. Run by a timer; tests call it.
    /// </summary>
    internal void Expire()
    {
        List<Native.KBDLLHOOKSTRUCT>? held = null;
        List<Native.KBDLLHOOKSTRUCT>? afterMatch = null;
        IntPtr target = IntPtr.Zero;
        IntPtr afterMatchTarget = IntPtr.Zero;
        ExpiryReplay? expiry = null;
        lock (_lock)
        {
            if (_disposed || _expiryReplay is not null)
            {
                return;
            }

            long now = Clock();
            bool expireInsertion = _mode != Mode.None && (_deadline - now <= 0 || _held.Count >= MaxHeld);
            bool expireMatch = _holdingAfterMatch && (_afterMatchDeadline - now <= 0 || _afterMatch.Count >= MaxHeld);
            if (expireInsertion && _held.Count > 0)
            {
                expiry = _expiryReplay = new ExpiryReplay(_target, now + TimeoutMs);
            }
            else if (expireMatch)
            {
                expiry = _expiryReplay = new ExpiryReplay(_afterMatchTarget, now + TimeoutMs);
            }

            if (expireInsertion)
            {
                target = _target;
                held = EndLocked();
            }

            if (expireMatch)
            {
                afterMatchTarget = _afterMatchTarget;
                _afterMatchSentBack = _afterMatchGeneration;
                afterMatch = TakeAfterMatchLocked();
            }

            if (expiry is null)
            {
                ArmTimerLocked();
            }
        }

        try
        {
            if (expiry is not null)
            {
                lock (_lock)
                {
                    // A normal drain may already be sending an older batch. Wait before checking the replay target.
                    _ = Wait(ExpiryReplayWaitMs(expiry), () => _resending == 0 || !ReferenceEquals(_expiryReplay, expiry));
                }
            }

            // Held since a match among keys going back, those were typed before what that insertion still held for later.
            if (afterMatch is not null)
            {
                SendBackAsTheyCame(afterMatch, afterMatchTarget, expiry);
            }

            if (held is not null)
            {
                SendBack(held, target, expiry);
            }

            if (expiry is not null)
            {
                DrainExpiryReplay(expiry);
            }
        }
        finally
        {
            if (expiry is not null)
            {
                lock (_lock)
                {
                    if (ReferenceEquals(_expiryReplay, expiry))
                    {
                        EndExpiryReplayLocked();
                    }
                }
            }
        }
    }

    private void DrainExpiryReplay(ExpiryReplay expiry)
    {
        while (true)
        {
            List<Native.KBDLLHOOKSTRUCT> pending;
            lock (_lock)
            {
                if (!ReferenceEquals(_expiryReplay, expiry))
                {
                    return;
                }

                if (expiry.Pending.Count == 0)
                {
                    EndExpiryReplayLocked();
                    return;
                }

                pending = expiry.Pending;
                expiry.Pending = [];
            }

            SendBackAsTheyCame(pending, expiry.Target, expiry);
        }
    }

    // Called with _lock. End only once every batch has drained or the original target is gone.
    private void EndExpiryReplayLocked()
    {
        if (_expiryReplay is { } expiry)
        {
            _expiryReplay = null;
            DiscardLocked(expiry.Pending);
            ArmTimerLocked();
        }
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

    /// <summary>Takes a marker the hook saw, and wakes the worker: the start marker decides, and the worker sends what's held.</summary>
    private void Mark(byte id)
    {
        lock (_lock)
        {
            // A marker of an insertion that's over, arriving late.
            if (_over || id != _id)
            {
                return;
            }

            if (++_markers == 1)
            {
                // The decision that counts: the hook has seen every key and click that reached the app before this. But not
                // the keys held since the match that ran out as the worker came to it: they may get here after this.
                _committed = Unchanged(_generation) && !_keysWentBack;
                if (_mode == Mode.None)
                {
                    StartHoldingLocked();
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
    private void StartHoldingLocked()
    {
        _mode = Mode.Holding;
        _holdStart = Clock();
        _deadline = _holdStart + TimeoutMs;
        ArmTimerLocked();
    }

    /// <summary>Called under <c>_lock</c>: ends the guard and the insertion, wakes the worker, and returns what was held.</summary>
    private List<Native.KBDLLHOOKSTRUCT> EndLocked()
    {
        _mode = Mode.None;
        _over = true;
        _swallowedFirst = false;
        DiscardLocked(_expected);
        List<Native.KBDLLHOOKSTRUCT> held = _held;
        _held = [];
        Monitor.PulseAll(_lock);
        return held;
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
    private void HoldLocked(List<Native.KBDLLHOOKSTRUCT> keys, Native.KBDLLHOOKSTRUCT key, HeldModifierRelease? replayedRelease = null)
    {
        int index = keys.Count;
        keys.Add(key);
        if (KeyboardHook.IsModifierKey(key.VkCode) && (key.Flags & Native.LLKHF_UP) != 0 && key.DwExtraInfo != new IntPtr(HostInputTags.KeyboardManagerSuppressed))
        {
            if (replayedRelease is not null)
            {
                // A trigger among replayed keys takes this exact release over; the old insertion no longer owns it.
                replayedRelease.Owner = keys;
                replayedRelease.Index = index;
                replayedRelease.Discarded = false;
            }
            else
            {
                _modifierReleases.Add(new HeldModifierRelease(keys, index, key, _externalModifierGeneration[ModifierKey(key)]));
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
        if (_mode != Mode.None)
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

    /// <summary>Sends <paramref name="held"/> back as <see cref="ToResend"/> does if <paramref name="target"/> is in front, and zeroes it.</summary>
    private void SendBack(List<Native.KBDLLHOOKSTRUCT> held, IntPtr target, ExpiryReplay? expiry = null)
    {
        Native.INPUT[] resend = [];
        try
        {
            if (held.Count > 0 && TargetInFront(target))
            {
                resend = ToResend(held);
                _ = ResendWhileAlive(resend, held, expiry);
            }
        }
        finally
        {
            Array.Clear(resend);
            lock (_lock)
            {
                DiscardLocked(held);
            }
        }
    }

    /// <summary>
    /// Sends keys held since a match back exactly as they came if <paramref name="target"/> is in front, and zeroes them.
    /// Held without a break since the match, so a key still down has its key-up still to come: unlike
    /// <see cref="ToResend"/>, nothing is added or left out, and a modifier the user still holds stays down.
    /// </summary>
    private void SendBackAsTheyCame(List<Native.KBDLLHOOKSTRUCT> keys, IntPtr target, ExpiryReplay? expiry = null)
    {
        Native.INPUT[] resend = [];
        try
        {
            if (keys.Count > 0 && TargetInFront(target))
            {
                resend = new Native.INPUT[keys.Count];
                for (int i = 0; i < keys.Count; i++)
                {
                    resend[i] = ToInput(keys[i]);
                }

                _ = ResendWhileAlive(resend, keys, expiry);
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

    private static int ModifierKey(Native.KBDLLHOOKSTRUCT key) => key.VkCode switch
    {
        Native.VK_SHIFT => key.ScanCode == 0x36 ? Native.VK_RSHIFT : Native.VK_LSHIFT,
        Native.VK_CONTROL => (key.Flags & Native.LLKHF_EXTENDED) != 0 ? Native.VK_RCONTROL : Native.VK_LCONTROL,
        Native.VK_MENU => (key.Flags & Native.LLKHF_EXTENDED) != 0 ? Native.VK_RMENU : Native.VK_LMENU,
        _ => (int)(key.VkCode & 0xFF),
    };

    private static bool IsNonShiftModifier(int vk) => vk is Native.VK_CONTROL
        or Native.VK_LCONTROL
        or Native.VK_RCONTROL
        or Native.VK_MENU
        or Native.VK_LMENU
        or Native.VK_RMENU
        or Native.VK_LWIN
        or Native.VK_RWIN;

    private void PassedLocked(Native.KBDLLHOOKSTRUCT key)
    {
        int vk = ModifierKey(key);
        _modifierGeneration[vk]++;
        _passedModifierDown[vk] = (key.Flags & (Native.LLKHF_UP | Native.LLKHF_LOWER_IL_INJECTED)) == 0;
    }

    private bool CanReleaseLocked(Native.KBDLLHOOKSTRUCT key, ModifierCleanup cleanup)
    {
        int vk = ModifierKey(cleanup.Key);
        return KeyboardHook.IsModifierKey(key.VkCode)
            && (key.Flags & Native.LLKHF_UP) != 0
            && ModifierKey(key) == vk
            && _passedModifierDown[vk]
            && _modifierGeneration[vk] == cleanup.Generation;
    }

    /// <summary>Removes the swallowed trigger key while keeping the held releases' positions with their own events.</summary>
    private void RemoveSwallowedLocked(List<Native.KBDLLHOOKSTRUCT> keys)
    {
        keys[0] = default;
        keys.RemoveAt(0);
        for (int i = _modifierReleases.Count - 1; i >= 0; i--)
        {
            HeldModifierRelease release = _modifierReleases[i];
            if (ReferenceEquals(release.Owner, keys))
            {
                if (release.Index == 0)
                {
                    _modifierReleases.RemoveAt(i);
                }
                else
                {
                    release.Index--;
                }
            }
        }
    }

    /// <summary>Drops text and unsent presses; only a release paired with a down Windows already received can go back.</summary>
    private void DiscardLocked(List<Native.KBDLLHOOKSTRUCT> keys)
    {
        foreach (HeldModifierRelease release in _modifierReleases)
        {
            if (ReferenceEquals(release.Owner, keys))
            {
                release.Discarded = true;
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

        for (int i = _modifierReleases.Count - 1; i >= 0; i--)
        {
            HeldModifierRelease release = _modifierReleases[i];
            if (release.Discarded)
            {
                QueueReleaseLocked(release);
                _modifierReleases.RemoveAt(i);
            }
        }
    }

    private void QueueReleaseLocked(HeldModifierRelease release)
    {
        int vk = ModifierKey(release.Key);
        if (!_passedModifierDown[vk] || release.Generation != _externalModifierGeneration[vk] || (release.Key.Flags & Native.LLKHF_LOWER_IL_INJECTED) != 0)
        {
            return;
        }

        // Counted before the worker is queued: disposal must not unhook in the gap before that worker starts.
        var cleanup = new ModifierCleanup(release.Key with { VkCode = (uint)vk }, _modifierGeneration[vk]);
        _pendingCleanup++;
        ThreadPool.QueueUserWorkItem(_ => ReleaseModifier(cleanup));
    }

    private void ReleaseModifier(ModifierCleanup cleanup)
    {
        IntPtr signature = IntPtr.Zero;
        Native.INPUT[] input = [];
        try
        {
            lock (_lock)
            {
                while (_resending != 0)
                {
                    Monitor.Wait(_lock);
                }

                if (!CanReleaseLocked(cleanup.Key, cleanup))
                {
                    return;
                }

                while (true)
                {
                    uint sequence = unchecked(++_cleanupSequence);
                    if (sequence == 0)
                    {
                        sequence = ++_cleanupSequence;
                    }

                    IntPtr candidate = InputTagProtocol.CreateCleanupTag(KeyboardHook.InjectionSignature, sequence);
                    if (_cleanup.TryAdd(candidate, cleanup))
                    {
                        signature = candidate;
                        break;
                    }
                }
            }

            // Only the paired key-up, never text or a down, may reach a different foreground window. Its original
            // integrity was not lower than ours. Keyboard Manager leaves this tagged release alone.
            if (!ModifierIsDown(ModifierKey(cleanup.Key)))
            {
                return;
            }

            input = [ToInput(cleanup.Key with { DwExtraInfo = signature })];
            uint sent = Resend(input);
            if (sent > 0)
            {
                lock (_lock)
                {
                    // Wait for the hook callback (or downstream consumption) without short-circuiting on _disposed,
                    // because Dispose() keeps pumping sent messages while waiting on _pendingCleanup == 0.
                    _ = Wait(MarkerWaitMs, () => cleanup.Completed);
                }
            }
        }
        finally
        {
            Array.Clear(input);
            lock (_lock)
            {
                if (signature != IntPtr.Zero)
                {
                    _cleanup.Remove(signature);
                }

                _pendingCleanup--;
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

    private ReplayBatch BeginResendLocked(Native.INPUT[] keys, List<Native.KBDLLHOOKSTRUCT> source, bool fromExpiry = false, byte expiryMarkerId = 0)
    {
        var replay = new ReplayBatch(keys, fromExpiry, expiryMarkerId);
        int next = 0;
        foreach (HeldModifierRelease release in _modifierReleases.Where(release => ReferenceEquals(release.Owner, source)).OrderBy(release => release.Index))
        {
            for (; next < keys.Length; next++)
            {
                if (SameInput(keys[next], release.Key))
                {
                    replay.Releases.Add(next++, release);
                    break;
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

    private uint ResendWhileAlive(Native.INPUT[] keys, List<Native.KBDLLHOOKSTRUCT> source, ExpiryReplay? expiry)
    {
        if (keys.Length == 0)
        {
            return 0;
        }

        ReplayBatch replay;
        Native.INPUT[] batch;
        bool hasExpiryMarker = expiry is not null;
        lock (_lock)
        {
            if (_disposed || (expiry is not null && !ReferenceEquals(_expiryReplay, expiry)))
            {
                return 0;
            }

            byte markerId = 0;
            if (hasExpiryMarker)
            {
                markerId = _expiryMarkerId = (byte)((_expiryMarkerId % 255) + 1);
                batch = [.. keys, ExpiryMarker(markerId)];
            }
            else
            {
                batch = keys;
            }

            replay = BeginResendLocked(keys, source, fromExpiry: hasExpiryMarker, expiryMarkerId: markerId);
        }

        try
        {
            uint sent = Resend(batch);
            if (expiry is not null && sent > 0)
            {
                bool markerQueued = sent == (uint)batch.Length;
                lock (_lock)
                {
                    // Wait for the trailing ExpiryMarker (or replay.Next if partial send didn't queue the marker)
                    // so an upstream hook consuming the last user key never stalls the expiry wait for 2s.
                    _ = Wait(
                        ExpiryReplayWaitMs(expiry),
                        () => (markerQueued ? replay.MarkerSeen : replay.Next >= sent) || !ReferenceEquals(_expiryReplay, expiry));
                }
            }

            return sent;
        }
        finally
        {
            if (hasExpiryMarker)
            {
                Array.Clear(batch);
            }

            EndResend(replay);
        }
    }

    private int ExpiryReplayWaitMs(ExpiryReplay expiry)
        => (int)Math.Clamp(expiry.Deadline - Clock(), 0, MarkerWaitMs);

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
