// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace CoreWidgetProvider.Helpers;

/// <summary>One metric that <see cref="DataManager"/> samples every second. Hold its lock for each call.</summary>
internal interface ISampledStats
{
    /// <summary>Reads the current values and adds them to the chart history.</summary>
    /// <returns>Whether the read succeeded. If not, the history is unchanged.</returns>
    bool GetData();

    /// <summary>Removes every sample from the chart history.</summary>
    void ClearHistory();
}
