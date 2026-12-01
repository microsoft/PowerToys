// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Stands in for the engine's Windows App SDK language override in the WinForms UI-test process,
/// matching the engine's fallback to the OS UI culture.
/// </summary>
internal static class PowerToysLanguage
{
    public static bool IsRightToLeft() => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
}
