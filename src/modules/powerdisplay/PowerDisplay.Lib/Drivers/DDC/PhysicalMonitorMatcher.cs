// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using PowerDisplay.Common.Models;
using PowerDisplay.Models;

namespace PowerDisplay.Common.Drivers.DDC
{
    /// <summary>
    /// Pure matching logic for pairing <c>GetPhysicalMonitorsFromHMONITOR</c> slots with
    /// <c>QueryDisplayConfig</c> targets that share a single GDI display source (Duplicate/Clone mode).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS)</c> returns paths in CCD path priority order,
    /// whereas <c>GetPhysicalMonitorsFromHMONITOR</c> does not document a matching order contract.
    /// Pairing by raw array index therefore swaps handles and identities on duplicated displays.
    /// </para>
    /// <para>
    /// Matching runs in two phases:
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///     <see cref="MatchBeforeProbe"/>: zero-I2C matching by mutually unique physical monitor
    ///     description (<c>DISPLAY_DEVICE.DeviceString</c> or EDID <c>FriendlyName</c>), guarded
    ///     1-to-1 elimination, and a fail-closed safety gate whenever an unmatched target is
    ///     <see cref="DdcTargetDisposition.Blacklisted"/>.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     <see cref="MatchAfterProbe"/>: hardware-evidence matching using the MCCS <c>model(...)</c>
    ///     field (strictly tiered exact then whole-token containment, mutually unique), guarded
    ///     1-to-1 elimination, and a logged best-effort fallback (<c>EnumDisplayDevicesW</c> active
    ///     order, then <c>QueryDisplayConfig</c> order) for non-blacklisted ambiguous leftovers such
    ///     as duplicated identical-model monitors or maximum-compatibility probes without capabilities.
    ///     </description>
    ///   </item>
    /// </list>
    /// </para>
    /// </remarks>
    internal static class PhysicalMonitorMatcher
    {
        private static readonly HashSet<string> GenericModelTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "GENERIC",
            "PNP",
            "MONITOR",
            "DISPLAY",
            "LCD",
            "LED",
            "OLED",
        };

        /// <summary>
        /// Phase 1 (zero I2C): match physical monitor slots to targets before issuing any DDC/CI
        /// syscalls, and enforce the fail-closed blacklist safety gate.
        /// </summary>
        public static PreProbeMatchResult MatchBeforeProbe(
            IReadOnlyList<PhysicalMonitorSlot> rawSlots,
            IReadOnlyList<DdcTargetDescriptor> targets,
            IReadOnlyList<GdiDisplayDeviceInfo> gdiDevices,
            bool topologyComplete)
        {
            var matches = new List<PhysicalMonitorMatch>();
            var unmatchedSlots = Enumerable.Range(0, rawSlots.Count).ToList();
            var unmatchedTargets = Enumerable.Range(0, targets.Count).ToList();

            var gdiByMonitorId = new Dictionary<string, GdiDisplayDeviceInfo>(MonitorIdComparer.Instance);
            foreach (var gdiDevice in gdiDevices)
            {
                if (!string.IsNullOrEmpty(gdiDevice.MonitorId))
                {
                    gdiByMonitorId.TryAdd(gdiDevice.MonitorId, gdiDevice);
                }
            }

            var targetGdiStrings = new Dictionary<int, string>();
            var targetGdiOrderByIndex = new Dictionary<int, int>();
            for (int t = 0; t < targets.Count; t++)
            {
                var monitorId = targets[t].MonitorId;
                if (!string.IsNullOrEmpty(monitorId) && gdiByMonitorId.TryGetValue(monitorId, out var gdiInfo))
                {
                    targetGdiOrderByIndex[t] = gdiInfo.DeviceIndex;
                    if (!string.IsNullOrWhiteSpace(gdiInfo.DeviceString))
                    {
                        targetGdiStrings[t] = gdiInfo.DeviceString.Trim();
                    }
                }
            }

            // Stage 1a: mutually unique physical description <-> DISPLAY_DEVICE.DeviceString.
            // Require every target on the source to have a resolved GdiDeviceString so a partial
            // EnumDisplayDevicesW enumeration cannot make a duplicate driver description look unique.
            // Generic descriptions (e.g. "Generic PnP Monitor") also require every physical slot to
            // have a valid handle and description with matching cardinality so a NULL/empty slot
            // cannot mask a second generic monitor.
            if (targetGdiStrings.Count == targets.Count)
            {
                var allowGenericGdiMatch =
                    rawSlots.Count == targets.Count &&
                    rawSlots.All(slot => slot.HasValidHandle && !string.IsNullOrWhiteSpace(slot.Description));

                ApplyMutuallyUniquePairs(
                    unmatchedSlots,
                    unmatchedTargets,
                    matches,
                    PhysicalMonitorMatchReason.UniqueGdiDescription,
                    (slotIdx, targetIdx) =>
                    {
                        var slot = rawSlots[slotIdx];
                        if (!slot.HasValidHandle || string.IsNullOrWhiteSpace(slot.Description))
                        {
                            return false;
                        }

                        if (!allowGenericGdiMatch && IsGenericMonitorDescription(slot.Description))
                        {
                            return false;
                        }

                        return targetGdiStrings.TryGetValue(targetIdx, out var deviceString) &&
                               string.Equals(slot.Description, deviceString, StringComparison.OrdinalIgnoreCase);
                    });
            }

            // Stage 1b: mutually unique non-generic physical description <-> EDID FriendlyName.
            ApplyMutuallyUniquePairs(
                unmatchedSlots,
                unmatchedTargets,
                matches,
                PhysicalMonitorMatchReason.UniqueFriendlyName,
                (slotIdx, targetIdx) =>
                {
                    var slot = rawSlots[slotIdx];
                    if (!slot.HasValidHandle ||
                        string.IsNullOrWhiteSpace(slot.Description) ||
                        IsGenericMonitorDescription(slot.Description))
                    {
                        return false;
                    }

                    var friendlyName = targets[targetIdx].DisplayInfo.FriendlyName?.Trim();
                    return !string.IsNullOrWhiteSpace(friendlyName) &&
                           !IsGenericMonitorDescription(friendlyName) &&
                           string.Equals(slot.Description, friendlyName, StringComparison.OrdinalIgnoreCase);
                });

            // Stage 1c: guarded 1-to-1 elimination when the full topology was resolved and slot
            // cardinality matches target cardinality.
            ApplyGuardedElimination(rawSlots.Count, targets.Count, topologyComplete, unmatchedSlots, unmatchedTargets, matches);

            // Stage 2: hard safety gate — never probe an unidentified handle when a blacklisted
            // target remains unresolved on the same HMONITOR.
            var blockedByBlacklist = unmatchedTargets.Any(
                targetIdx => targets[targetIdx].Disposition == DdcTargetDisposition.Blacklisted);

            return new PreProbeMatchResult(
                matches,
                unmatchedSlots,
                unmatchedTargets,
                blockedByBlacklist,
                targetGdiOrderByIndex);
        }

        /// <summary>
        /// Order remaining valid unmatched physical slots for sequential DDC/CI probing so handles
        /// predicted to belong to <see cref="DdcTargetDisposition.Eligible"/> targets are probed
        /// before handles predicted to belong to <see cref="DdcTargetDisposition.WmiClaimed"/> targets.
        /// </summary>
        public static IReadOnlyList<int> OrderSlotsForProbing(
            IReadOnlyList<int> unmatchedSlotIndices,
            IReadOnlyList<PhysicalMonitorSlot> rawSlots,
            IReadOnlyList<DdcTargetDescriptor> targets,
            IReadOnlyDictionary<int, int> targetGdiOrderByIndex)
        {
            var validSlots = unmatchedSlotIndices
                .Where(slotIdx => rawSlots[slotIdx].HasValidHandle)
                .ToList();

            if (validSlots.Count <= 1)
            {
                return validSlots;
            }

            // Build reverse lookup: GDI active device index -> target disposition.
            var dispositionByGdiIndex = new Dictionary<int, DdcTargetDisposition>();
            foreach (var kvp in targetGdiOrderByIndex)
            {
                dispositionByGdiIndex.TryAdd(kvp.Value, targets[kvp.Key].Disposition);
            }

            return validSlots
                .OrderBy(slotIdx =>
                {
                    if (dispositionByGdiIndex.TryGetValue(slotIdx, out var gdiDisposition))
                    {
                        return gdiDisposition == DdcTargetDisposition.Eligible ? 0 : 1;
                    }

                    if (slotIdx < targets.Count)
                    {
                        return targets[slotIdx].Disposition == DdcTargetDisposition.Eligible ? 0 : 1;
                    }

                    return 0;
                })
                .ThenBy(slotIdx => slotIdx)
                .ToList();
        }

        /// <summary>
        /// Attempt to match a single probed MCCS <c>model(...)</c> value to a unique candidate target.
        /// Used during sequential probing to detect when all <see cref="DdcTargetDisposition.Eligible"/>
        /// targets have already been identified so remaining WMI-claimed handles need not be probed.
        /// </summary>
        public static bool TryMatchUniqueModel(
            string? capabilitiesModel,
            IReadOnlyList<int> candidateTargetIndices,
            IReadOnlyList<DdcTargetDescriptor> targets,
            out int matchedTargetIndex,
            out PhysicalMonitorMatchReason reason)
        {
            matchedTargetIndex = -1;
            reason = default;

            if (string.IsNullOrWhiteSpace(capabilitiesModel) || candidateTargetIndices.Count == 0)
            {
                return false;
            }

            var exactMatches = new List<int>();
            var tokenMatches = new List<int>();

            foreach (var targetIdx in candidateTargetIndices)
            {
                var quality = EvaluateModelMatch(capabilitiesModel, targets[targetIdx].DisplayInfo.FriendlyName);
                if (quality == ModelMatchQuality.ExactNormalized)
                {
                    exactMatches.Add(targetIdx);
                }
                else if (quality == ModelMatchQuality.TokenContained)
                {
                    tokenMatches.Add(targetIdx);
                }
            }

            if (exactMatches.Count == 1)
            {
                matchedTargetIndex = exactMatches[0];
                reason = PhysicalMonitorMatchReason.CapabilitiesModelExact;
                return true;
            }

            if (exactMatches.Count > 1)
            {
                return false;
            }

            if (tokenMatches.Count == 1)
            {
                matchedTargetIndex = tokenMatches[0];
                reason = PhysicalMonitorMatchReason.CapabilitiesModelTokens;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Phase 2 (post-probe): reconcile remaining physical monitor slots against remaining targets
        /// using MCCS <c>model(...)</c> evidence, guarded 1-to-1 elimination, and logged best-effort
        /// fallback for non-blacklisted ambiguous leftovers.
        /// </summary>
        public static PostProbeMatchResult MatchAfterProbe(
            PreProbeMatchResult preProbe,
            IReadOnlyList<PhysicalMonitorSlot> rawSlots,
            IReadOnlyList<DdcTargetDescriptor> targets,
            IReadOnlyDictionary<int, string?> probedModelsBySlotIndex,
            bool topologyComplete)
        {
            var matches = new List<PhysicalMonitorMatch>(preProbe.Matches);
            var unmatchedSlots = new List<int>(preProbe.UnmatchedSlotIndices);
            var unmatchedTargets = new List<int>(preProbe.UnmatchedTargetIndices);

            if (preProbe.BlockedByUnresolvedBlacklist)
            {
                return new PostProbeMatchResult(matches, unmatchedSlots, unmatchedTargets, UsedFallbackOrdering: false);
            }

            // Stage 3a (Tier 1): mutually unique normalized exact match on MCCS model(...).
            ApplyMutuallyUniquePairs(
                unmatchedSlots,
                unmatchedTargets,
                matches,
                PhysicalMonitorMatchReason.CapabilitiesModelExact,
                (slotIdx, targetIdx) =>
                    rawSlots[slotIdx].HasValidHandle &&
                    probedModelsBySlotIndex.TryGetValue(slotIdx, out var model) &&
                    EvaluateModelMatch(model, targets[targetIdx].DisplayInfo.FriendlyName) == ModelMatchQuality.ExactNormalized);

            // Stage 3a (Tier 2): mutually unique whole-token containment match on MCCS model(...).
            ApplyMutuallyUniquePairs(
                unmatchedSlots,
                unmatchedTargets,
                matches,
                PhysicalMonitorMatchReason.CapabilitiesModelTokens,
                (slotIdx, targetIdx) =>
                    rawSlots[slotIdx].HasValidHandle &&
                    probedModelsBySlotIndex.TryGetValue(slotIdx, out var model) &&
                    EvaluateModelMatch(model, targets[targetIdx].DisplayInfo.FriendlyName) == ModelMatchQuality.TokenContained);

            // Stage 3b: guarded 1-to-1 elimination once other targets in the clone group are matched.
            ApplyGuardedElimination(rawSlots.Count, targets.Count, topologyComplete, unmatchedSlots, unmatchedTargets, matches);

            // Defensive safety invariant: never apply heuristic fallback if a blacklisted target is unresolved.
            if (unmatchedTargets.Any(t => targets[t].Disposition == DdcTargetDisposition.Blacklisted))
            {
                return new PostProbeMatchResult(matches, unmatchedSlots, unmatchedTargets, UsedFallbackOrdering: false);
            }

            // Stage 4: best-effort fallback for non-blacklisted ambiguous leftovers (e.g. identical-model
            // duplicated monitors or maximum-compatibility probes without an MCCS model string).
            var usedFallback = false;
            var remainingValidSlots = unmatchedSlots.Where(s => rawSlots[s].HasValidHandle).ToList();

            if (remainingValidSlots.Count > 0 && unmatchedTargets.Count > 0)
            {
                usedFallback = true;

                // Step 4a: prefer EnumDisplayDevicesW active enumeration order when available.
                var gdiPairs = new List<(int SlotIdx, int TargetIdx)>();
                foreach (var slotIdx in remainingValidSlots)
                {
                    var matchingTargets = unmatchedTargets
                        .Where(t => preProbe.TargetGdiOrderByIndex.TryGetValue(t, out var gdiIndex) && gdiIndex == slotIdx)
                        .ToList();

                    if (matchingTargets.Count == 1)
                    {
                        gdiPairs.Add((slotIdx, matchingTargets[0]));
                    }
                }

                foreach (var (slotIdx, targetIdx) in gdiPairs)
                {
                    if (unmatchedSlots.Contains(slotIdx) && unmatchedTargets.Contains(targetIdx))
                    {
                        matches.Add(new PhysicalMonitorMatch(slotIdx, targetIdx, PhysicalMonitorMatchReason.FallbackGdiDeviceOrder));
                        unmatchedSlots.Remove(slotIdx);
                        unmatchedTargets.Remove(targetIdx);
                    }
                }

                // Step 4b: pair any still-unmatched valid slots with remaining targets in QDC order.
                remainingValidSlots = unmatchedSlots.Where(s => rawSlots[s].HasValidHandle).ToList();
                var pairCount = Math.Min(remainingValidSlots.Count, unmatchedTargets.Count);
                for (int k = 0; k < pairCount; k++)
                {
                    var slotIdx = remainingValidSlots[k];
                    var targetIdx = unmatchedTargets[0];
                    matches.Add(new PhysicalMonitorMatch(slotIdx, targetIdx, PhysicalMonitorMatchReason.FallbackQueryDisplayConfigOrder));
                    unmatchedSlots.Remove(slotIdx);
                    unmatchedTargets.RemoveAt(0);
                }
            }

            return new PostProbeMatchResult(matches, unmatchedSlots, unmatchedTargets, usedFallback);
        }

        /// <summary>
        /// Evaluates how well an MCCS <c>model(...)</c> string matches an EDID <c>FriendlyName</c>.
        /// Uses case-insensitive alphanumeric normalization and whole-token containment so real-world
        /// variations like <c>model(U2722D)</c> vs <c>"DELL U2722D"</c> or <c>model(Z32)</c> vs
        /// <c>"HP Z32"</c> match cleanly without allowing arbitrary substring false positives
        /// (e.g. <c>"U2722D"</c> never matches <c>"DELL U2722DE"</c>).
        /// </summary>
        internal static ModelMatchQuality EvaluateModelMatch(string? capabilitiesModel, string? friendlyName)
        {
            if (string.IsNullOrWhiteSpace(capabilitiesModel) || string.IsNullOrWhiteSpace(friendlyName))
            {
                return ModelMatchQuality.None;
            }

            var modelTokens = TokenizeAlphanumeric(capabilitiesModel);
            var friendlyTokens = TokenizeAlphanumeric(friendlyName);

            if (modelTokens.Count == 0 || friendlyTokens.Count == 0)
            {
                return ModelMatchQuality.None;
            }

            var compactModel = string.Concat(modelTokens);
            var compactFriendly = string.Concat(friendlyTokens);
            if (compactModel.Length >= 2 &&
                string.Equals(compactModel, compactFriendly, StringComparison.Ordinal))
            {
                return ModelMatchQuality.ExactNormalized;
            }

            if (IsMeaningfulTokenSubset(modelTokens, friendlyTokens) ||
                IsMeaningfulTokenSubset(friendlyTokens, modelTokens))
            {
                return ModelMatchQuality.TokenContained;
            }

            return ModelMatchQuality.None;
        }

        internal static bool IsGenericMonitorDescription(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return true;
            }

            return description.Contains("Generic", StringComparison.OrdinalIgnoreCase) ||
                   description.Contains("PnP", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMeaningfulTokenSubset(List<string> subset, List<string> superset)
        {
            var hasDistinguishingToken = false;
            foreach (var token in subset)
            {
                if (!superset.Contains(token, StringComparer.Ordinal))
                {
                    return false;
                }

                if (token.Length >= 2 && !GenericModelTokens.Contains(token))
                {
                    hasDistinguishingToken = true;
                }
            }

            return hasDistinguishingToken;
        }

        private static List<string> TokenizeAlphanumeric(string text)
        {
            var tokens = new List<string>();
            var start = -1;

            for (int i = 0; i <= text.Length; i++)
            {
                var isAlnum = i < text.Length && char.IsLetterOrDigit(text[i]);
                if (isAlnum && start < 0)
                {
                    start = i;
                }
                else if (!isAlnum && start >= 0)
                {
                    tokens.Add(text.Substring(start, i - start).ToUpperInvariant());
                    start = -1;
                }
            }

            return tokens;
        }

        private static void ApplyMutuallyUniquePairs(
            List<int> unmatchedSlots,
            List<int> unmatchedTargets,
            List<PhysicalMonitorMatch> matches,
            PhysicalMonitorMatchReason reason,
            Func<int, int, bool> predicate)
        {
            var candidateTargetsBySlot = new Dictionary<int, List<int>>();
            var candidateSlotsByTarget = new Dictionary<int, List<int>>();

            foreach (var slotIdx in unmatchedSlots)
            {
                foreach (var targetIdx in unmatchedTargets)
                {
                    if (!predicate(slotIdx, targetIdx))
                    {
                        continue;
                    }

                    if (!candidateTargetsBySlot.TryGetValue(slotIdx, out var targetList))
                    {
                        targetList = new List<int>();
                        candidateTargetsBySlot[slotIdx] = targetList;
                    }

                    targetList.Add(targetIdx);

                    if (!candidateSlotsByTarget.TryGetValue(targetIdx, out var slotList))
                    {
                        slotList = new List<int>();
                        candidateSlotsByTarget[targetIdx] = slotList;
                    }

                    slotList.Add(slotIdx);
                }
            }

            var accepted = new List<(int SlotIdx, int TargetIdx)>();
            foreach (var kvp in candidateTargetsBySlot)
            {
                if (kvp.Value.Count != 1)
                {
                    continue;
                }

                var targetIdx = kvp.Value[0];
                if (candidateSlotsByTarget.TryGetValue(targetIdx, out var matchingSlots) &&
                    matchingSlots.Count == 1 &&
                    matchingSlots[0] == kvp.Key)
                {
                    accepted.Add((kvp.Key, targetIdx));
                }
            }

            foreach (var (slotIdx, targetIdx) in accepted)
            {
                matches.Add(new PhysicalMonitorMatch(slotIdx, targetIdx, reason));
                unmatchedSlots.Remove(slotIdx);
                unmatchedTargets.Remove(targetIdx);
            }
        }

        private static void ApplyGuardedElimination(
            int totalSlots,
            int totalTargets,
            bool topologyComplete,
            List<int> unmatchedSlots,
            List<int> unmatchedTargets,
            List<PhysicalMonitorMatch> matches)
        {
            if (topologyComplete &&
                totalSlots == totalTargets &&
                unmatchedSlots.Count == 1 &&
                unmatchedTargets.Count == 1)
            {
                matches.Add(new PhysicalMonitorMatch(
                    unmatchedSlots[0],
                    unmatchedTargets[0],
                    PhysicalMonitorMatchReason.Elimination));
                unmatchedSlots.Clear();
                unmatchedTargets.Clear();
            }
        }
    }

    /// <summary>
    /// Routing disposition for a <see cref="MonitorDisplayInfo"/> entry passed into
    /// <see cref="DdcCiController"/>. Preserving non-eligible entries (WMI-claimed and blacklisted)
    /// keeps per-source target cardinality intact on duplicated displays so physical handles never
    /// shift onto the wrong target or bypass the BSOD blacklist.
    /// </summary>
    internal enum DdcTargetDisposition
    {
        Eligible,
        WmiClaimed,
        Blacklisted,
    }

    internal readonly record struct DdcTargetDescriptor(
        MonitorDisplayInfo DisplayInfo,
        DdcTargetDisposition Disposition)
    {
        public string MonitorId => MonitorIdentity.FromDevicePath(DisplayInfo.DevicePath);
    }

    internal readonly record struct PhysicalMonitorSlot(
        int SlotIndex,
        IntPtr Handle,
        string Description)
    {
        public bool HasValidHandle => Handle != IntPtr.Zero;
    }

    internal enum PhysicalMonitorMatchReason
    {
        SingleTargetFastPath,
        UniqueGdiDescription,
        UniqueFriendlyName,
        CapabilitiesModelExact,
        CapabilitiesModelTokens,
        Elimination,
        FallbackGdiDeviceOrder,
        FallbackQueryDisplayConfigOrder,
    }

    internal readonly record struct PhysicalMonitorMatch(
        int SlotIndex,
        int TargetIndex,
        PhysicalMonitorMatchReason Reason);

    internal enum ModelMatchQuality
    {
        None,
        TokenContained,
        ExactNormalized,
    }

    internal readonly record struct PreProbeMatchResult(
        IReadOnlyList<PhysicalMonitorMatch> Matches,
        IReadOnlyList<int> UnmatchedSlotIndices,
        IReadOnlyList<int> UnmatchedTargetIndices,
        bool BlockedByUnresolvedBlacklist,
        IReadOnlyDictionary<int, int> TargetGdiOrderByIndex);

    internal readonly record struct PostProbeMatchResult(
        IReadOnlyList<PhysicalMonitorMatch> Matches,
        IReadOnlyList<int> UnmatchedSlotIndices,
        IReadOnlyList<int> UnmatchedTargetIndices,
        bool UsedFallbackOrdering);
}
