# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

import json
import sys

json.load(sys.stdin)
if sys.platform == "win32":
    import winsound

    winsound.Beep(880, 200)
else:
    sys.exit("This sample requires Windows Python and a working sound device.")
