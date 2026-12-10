// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Immutable snapshot of the live engine options published atomically on settings reloads and read lock-free on
/// the keyboard hook and injection paths.
/// </summary>
internal sealed record EngineOptions(
    InjectionBackend Backend,
    int ClipboardThresholdChars,
    bool AcceptRemappedInput,
    bool RequireWordBoundary,
    bool WordBoundaryKeepTerminator)
{
    public static readonly EngineOptions Default = new(
        InjectionBackend.Auto,
        InjectionPolicy.DefaultClipboardThresholdChars,
        AcceptRemappedInput: true,
        RequireWordBoundary: true,
        WordBoundaryKeepTerminator: true);

    private static volatile EngineOptions _current = Default;

    public static EngineOptions Current
    {
        get => _current;
        set => _current = value ?? throw new ArgumentNullException(nameof(value));
    }

    public static void Update(Func<EngineOptions, EngineOptions> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);

        while (true)
        {
            EngineOptions snapshot = _current;
            EngineOptions updated = transform(snapshot);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _current, updated, snapshot), snapshot))
            {
                return;
            }
        }
    }
}
