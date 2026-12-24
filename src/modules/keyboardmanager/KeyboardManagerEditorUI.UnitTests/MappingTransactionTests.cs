// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class MappingTransactionTests
    {
        private static readonly string[] SaveRestoreCalls = { "save", "restore" };
        private static readonly string[] SaveMetadataRestoreCalls = { "save", "metadata", "restore" };
        private static readonly string[] SaveMetadataCalls = { "save", "metadata" };
        private static readonly string[] TriggerKeys = { "Ctrl", "A" };
        private static readonly string[] RecordedKeys = { "C" };
        private static readonly string[] ActionKeys = { "B" };
        private static readonly string[] NewActionKeys = { "D" };

        [TestMethod]
        public void SaveFailureRestoresOriginalNativeStateWithoutCommittingMetadata()
        {
            var boundary = new Boundary { SaveResult = false };
            Assert.AreEqual(MappingCommitResult.SaveSettingsFailed, boundary.Commit());
            CollectionAssert.AreEqual(SaveRestoreCalls, boundary.Calls);
            Assert.AreEqual("original", boundary.Native);
            Assert.AreEqual("original", boundary.Metadata);
        }

        [TestMethod]
        public void MetadataFailureRestoresNativeStateAndRetainsOriginalMetadata()
        {
            var boundary = new Boundary { MetadataResult = false };
            Assert.AreEqual(MappingCommitResult.CommitMetadataFailed, boundary.Commit());
            CollectionAssert.AreEqual(SaveMetadataRestoreCalls, boundary.Calls);
            Assert.AreEqual("original", boundary.Native);
            Assert.AreEqual("original", boundary.Metadata);
        }

        [TestMethod]
        public void SuccessfulCommitSavesNativeBeforeMetadataWithoutRestoration()
        {
            var boundary = new Boundary();
            Assert.AreEqual(MappingCommitResult.Committed, boundary.Commit());
            CollectionAssert.AreEqual(SaveMetadataCalls, boundary.Calls);
            Assert.AreEqual("candidate", boundary.Native);
            Assert.AreEqual("candidate", boundary.Metadata);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void BoundaryExceptionAfterPossibleWriteRestoresOriginalAndPropagates(bool throwOnSave)
        {
            var boundary = new Boundary { ThrowOnSave = throwOnSave, ThrowOnMetadata = !throwOnSave };
            var exception = Assert.ThrowsExactly<InvalidOperationException>(() => boundary.Commit());
            Assert.AreEqual("write failed", exception.Message);
            Assert.AreEqual("restore", boundary.Calls.Last());
            Assert.AreEqual(throwOnSave ? 2 : 3, boundary.Calls.Count);
            Assert.AreEqual("original", boundary.Native);
            Assert.AreEqual("original", boundary.Metadata);
        }

        [TestMethod]
        public void RestorationFailureCannotReportACommittedTransaction()
        {
            var boundary = new Boundary { MetadataResult = false, ThrowOnRestore = true };
            Assert.ThrowsExactly<InvalidOperationException>(() => boundary.Commit());
            CollectionAssert.AreEqual(SaveMetadataRestoreCalls, boundary.Calls);
            Assert.AreEqual("original", boundary.Metadata);
            Assert.AreEqual("candidate", boundary.Native, "A failed restoration remains an observable failure, not a successful commit.");
        }

        [TestMethod]
        [DataRow(false, true, true, true)]
        [DataRow(true, true, true, false)]
        [DataRow(false, false, true, false)]
        [DataRow(false, true, false, false)]
        public void MutationGuardRequiresLiveServiceAndUndisposedEditor(bool disposed, bool running, bool hasService, bool expected)
        {
            Assert.AreEqual(expected, EditorCommandState.CanMutate(disposed, running, hasService));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void RecordingSessionsIsolateColumnsAndSnapshotBeforeMutableInputChanges(bool cancelled)
        {
            var trigger = new KeyRecordingSession();
            var action = new KeyRecordingSession();
            var keys = new List<string> { "Ctrl", "A" };
            trigger.Begin(keys);
            keys.Clear();
            keys.Add("B");
            action.Begin(keys);
            keys[0] = "C";
            IReadOnlyList<string> stopped = trigger.Stop(keys, cancelled);
            keys[0] = "D";
            CollectionAssert.AreEqual(
                cancelled ? TriggerKeys : RecordedKeys,
                stopped.ToArray());
            CollectionAssert.AreEqual(ActionKeys, action.Stop(keys, cancelled: true).ToArray());
            action.Begin(keys);
            keys.Clear();
            CollectionAssert.AreEqual(NewActionKeys, action.Stop(keys, cancelled: true).ToArray(), "Starting a new recording must replace, not append to, the cancellation baseline.");
        }

        private sealed class Boundary
        {
            public List<string> Calls { get; } = new();

            public string Native { get; private set; } = "original";

            public string Metadata { get; private set; } = "original";

            public bool SaveResult { get; init; } = true;

            public bool MetadataResult { get; init; } = true;

            public bool ThrowOnSave { get; init; }

            public bool ThrowOnMetadata { get; init; }

            public bool ThrowOnRestore { get; init; }

            public MappingCommitResult Commit() => MappingTransaction.Commit(
                () =>
                {
                    Calls.Add("save");
                    Native = "candidate";
                    if (ThrowOnSave)
                    {
                        throw new InvalidOperationException("write failed");
                    }

                    return SaveResult;
                },
                () =>
                {
                    Calls.Add("metadata");
                    if (ThrowOnMetadata)
                    {
                        throw new InvalidOperationException("write failed");
                    }

                    if (MetadataResult)
                    {
                        Metadata = "candidate";
                    }

                    return MetadataResult;
                },
                () =>
                {
                    Calls.Add("restore");
                    if (ThrowOnRestore)
                    {
                        throw new InvalidOperationException("restore failed");
                    }

                    Native = "original";
                });
        }
    }
}
