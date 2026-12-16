// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Microsoft.UI.Xaml.Data;

namespace PowerToys.FileLocksmithUI.Converters
{
    public sealed partial class FileCountConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
#pragma warning disable CA1305 // Specify IFormatProvider
            return ((IReadOnlyCollection<string>)value).Count.ToString();
#pragma warning restore CA1305 // Specify IFormatProvider
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            return value;
        }
    }
}
