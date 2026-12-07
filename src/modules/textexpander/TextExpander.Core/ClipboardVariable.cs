// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

namespace Microsoft.PowerToys.TextExpander;

/// <summary>What a clipboard variable inserts from its copy: all of it, or only one kind of part found in it.</summary>
public enum ClipboardPart
{
    /// <summary>The whole copy, as in {{clipboard}}.</summary>
    All,

    /// <summary>An email address, as in {{clipboard:email}}.</summary>
    Email,

    /// <summary>A web link, as in {{clipboard:link}}.</summary>
    Link,

    /// <summary>A phone number, as in {{clipboard:phone}}.</summary>
    Phone,

    /// <summary>A number, as in {{clipboard:number}}.</summary>
    Number,
}

/// <summary>
/// A clipboard variable: what's on the clipboard now, or with <c>:pick</c> one of the recent copies in clipboard history;
/// all of it, or one kind of part found in it. The default is {{clipboard}}. When the snippet runs, one match goes straight
/// in, and two or more ask which (see <see cref="ClipboardChoice"/>). None inserts nothing, and the rest of the snippet
/// expands (see <see cref="ClipboardGap"/>).
/// </summary>
/// <param name="PickCopy">Whether it's taken from the recent copies in clipboard history rather than what's on the clipboard now.</param>
/// <param name="Part">What's inserted.</param>
public readonly record struct ClipboardVariable(bool PickCopy = false, ClipboardPart Part = ClipboardPart.All)
{
    internal const string Name = "clipboard";

    /// <summary>
    /// Gets a value indicating whether the snippet may show a window to choose when it runs: a part may have two or more
    /// matches, and clipboard history two or more copies.
    /// </summary>
    public bool MayAsk => PickCopy || Part != ClipboardPart.All;

    /// <summary>
    /// Reads <paramref name="token"/> as one whole clipboard variable, such as <c>{{clipboard:pick:link}}</c>. Anything
    /// else, including a variable with text around it or one with a mistake that leaves it as typed, isn't one.
    /// </summary>
    public static bool TryParse(string? token, out ClipboardVariable variable)
        => TryParse(token.AsSpan(), out variable);

    /// <summary>
    /// Reads <paramref name="token"/> as one whole clipboard variable, such as <c>{{clipboard:pick:link}}</c>. Anything
    /// else, including a variable with text around it or one with a mistake that leaves it as typed, isn't one.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> token, out ClipboardVariable variable)
    {
        switch (token)
        {
            case "{{clipboard}}":
                variable = new(false, ClipboardPart.All);
                return true;
            case "{{clipboard:email}}":
                variable = new(false, ClipboardPart.Email);
                return true;
            case "{{clipboard:link}}":
                variable = new(false, ClipboardPart.Link);
                return true;
            case "{{clipboard:phone}}":
                variable = new(false, ClipboardPart.Phone);
                return true;
            case "{{clipboard:number}}":
                variable = new(false, ClipboardPart.Number);
                return true;
            case "{{clipboard:pick}}":
                variable = new(true, ClipboardPart.All);
                return true;
            case "{{clipboard:pick:email}}":
                variable = new(true, ClipboardPart.Email);
                return true;
            case "{{clipboard:pick:link}}":
                variable = new(true, ClipboardPart.Link);
                return true;
            case "{{clipboard:pick:phone}}":
                variable = new(true, ClipboardPart.Phone);
                return true;
            case "{{clipboard:pick:number}}":
                variable = new(true, ClipboardPart.Number);
                return true;
            default:
                variable = default;
                return false;
        }
    }

    /// <summary>Gets the variable as a snippet writes it, such as <c>{{clipboard:pick:link}}</c>.</summary>
    public string ToToken() => (PickCopy, Part) switch
    {
        (false, ClipboardPart.Email) => "{{clipboard:email}}",
        (false, ClipboardPart.Link) => "{{clipboard:link}}",
        (false, ClipboardPart.Phone) => "{{clipboard:phone}}",
        (false, ClipboardPart.Number) => "{{clipboard:number}}",
        (false, _) => "{{clipboard}}",
        (true, ClipboardPart.Email) => "{{clipboard:pick:email}}",
        (true, ClipboardPart.Link) => "{{clipboard:pick:link}}",
        (true, ClipboardPart.Phone) => "{{clipboard:pick:phone}}",
        (true, ClipboardPart.Number) => "{{clipboard:pick:number}}",
        (true, _) => "{{clipboard:pick}}",
    };
}
