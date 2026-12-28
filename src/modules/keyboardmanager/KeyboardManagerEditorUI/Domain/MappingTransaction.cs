// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class MappingTransaction
    {
        public static MappingCommitResult Commit(Func<bool> saveCandidate, Func<bool> commitMetadata, Action restoreOriginal)
        {
            MappingCommitResult result;
            try
            {
                result = !saveCandidate() ? MappingCommitResult.SaveSettingsFailed :
                    !commitMetadata() ? MappingCommitResult.CommitMetadataFailed : MappingCommitResult.Committed;
            }
            catch
            {
                restoreOriginal();
                throw;
            }

            if (result != MappingCommitResult.Committed)
            {
                restoreOriginal();
            }

            return result;
        }
    }
}
