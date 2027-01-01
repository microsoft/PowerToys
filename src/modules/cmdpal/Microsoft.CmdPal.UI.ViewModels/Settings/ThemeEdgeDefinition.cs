// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeEdgeDefinition
{
    public int Left { get; init; }

    public int Top { get; init; }

    public int Right { get; init; }

    public int Bottom { get; init; }

    public static ThemeEdgeDefinition Uniform(int value) => new() { Left = value, Top = value, Right = value, Bottom = value };

    internal bool IsWithin(int maximum) =>
        Left >= 0 && Left <= maximum && Top >= 0 && Top <= maximum &&
        Right >= 0 && Right <= maximum && Bottom >= 0 && Bottom <= maximum;
}
