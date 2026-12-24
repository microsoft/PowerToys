// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class WslPathProperties
    {
        public WslPathProperties()
        {
            StartStoppedDistributions = new BoolProperty(false);
        }

        // When off, a stopped distribution is assumed to use the default /mnt automount root.
        [JsonPropertyName("start_stopped_distributions")]
        public BoolProperty StartStoppedDistributions { get; set; }
    }
}
