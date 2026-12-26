// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed class KeyRecordingSession
    {
        private IReadOnlyList<string> _baseline = Array.Empty<string>();

        public void Begin(IEnumerable<string> keys)
        {
            _baseline = Array.AsReadOnly(keys.ToArray());
        }

        public IReadOnlyList<string> Stop(IEnumerable<string> recordedKeys, bool cancelled) =>
            cancelled ? _baseline : Array.AsReadOnly(recordedKeys.ToArray());
    }
}
