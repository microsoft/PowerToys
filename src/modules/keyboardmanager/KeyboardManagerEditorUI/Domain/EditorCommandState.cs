// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace KeyboardManagerEditorUI.Domain
{
    internal static class EditorCommandState
    {
        public static bool CanMutate(bool disposed, bool serviceRunning, bool hasMappingService) =>
            !disposed && serviceRunning && hasMappingService;
    }
}
