// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Windows.Globalization.NumberFormatting;

namespace PowerScripts.Editor.Helpers;

internal sealed partial class FileCountFormatter : INumberFormatter2, INumberParser
{
    private readonly DecimalFormatter _formatter = new() { FractionDigits = 0 };
    private readonly string _unlimited;

    public FileCountFormatter(string unlimited)
    {
        _unlimited = unlimited;
    }

    public string FormatDouble(double value) => value == 0 ? _unlimited : _formatter.FormatDouble(value);

    public string FormatInt(long value) => value == 0 ? _unlimited : _formatter.FormatInt(value);

    public string FormatUInt(ulong value) => value == 0 ? _unlimited : _formatter.FormatUInt(value);

    public double? ParseDouble(string text) => IsUnlimited(text) ? 0 : _formatter.ParseDouble(text);

    public long? ParseInt(string text) => IsUnlimited(text) ? 0 : _formatter.ParseInt(text);

    public ulong? ParseUInt(string text) => IsUnlimited(text) ? 0 : _formatter.ParseUInt(text);

    private bool IsUnlimited(string text) => string.Equals(text?.Trim(), _unlimited, StringComparison.OrdinalIgnoreCase);
}
