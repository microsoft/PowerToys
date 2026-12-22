// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.ProtectedStorage;

namespace ProtectedStorage.Client.Managed.UnitTests;

[TestClass]
public sealed class MaintenanceTests
{
    [TestMethod]
    public void StoppedServicePreservesStartupFailureAndDoesNotOfferIneffectiveRetry()
    {
        var failure = Assert.ThrowsExactly<ProtectedStorageException>(() => ServiceIdentity.RequireAvailableState(1, 13));
        Assert.AreEqual("ServiceUnavailable", failure.ErrorCode);
        Assert.AreEqual(13, failure.NativeCode);
        var stopped = Assert.ThrowsExactly<ProtectedStorageException>(() => ServiceIdentity.RequireAvailableState(1, 0));
        Assert.AreEqual(1062, stopped.NativeCode);
        ServiceIdentity.RequireAvailableState(2, 0);
        ServiceIdentity.RequireAvailableState(4, 0);
        var presentation = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For(failure.ErrorCode, true, true);
        Assert.AreEqual("ProtectedStorageServiceUnavailable", presentation.MessageKey);
        Assert.IsFalse(presentation.CanRetry);
        Assert.IsFalse(presentation.CanSetup);
    }

    [TestMethod]
    public void AuthorizationMismatchRequiresComponentRecoveryInsteadOfImmediateRetry()
    {
        foreach (string code in new[] { "Unauthorized", "TargetDenied" })
        {
            var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For(code, true, true);
            Assert.AreEqual("ProtectedStorageAccessDenied", failure.MessageKey);
            Assert.AreEqual("RetryAfterComponentRecovery", failure.RetryKind);
            Assert.IsFalse(failure.CanRetry);
            Assert.IsFalse(failure.CanSetup);
        }

        foreach (string code in new[] { "ConnectionClosed", "Timeout" })
        {
            var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For(code, true, true);
            Assert.IsTrue(failure.CanRetry);
            Assert.IsFalse(failure.CanSetup);
        }
    }

    [TestMethod]
    public void CaptureFailureIsNotPresentedAsInvalidInput()
    {
        var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For("CaptureFailed", false, true);
        Assert.AreEqual("ProtectedStorageCaptureFailed", failure.MessageKey);
        Assert.AreEqual("RetryNow", failure.RetryKind);
        Assert.IsTrue(failure.CanRetry);
        Assert.IsFalse(failure.CanSetup);
    }

    [TestMethod]
    public void ConfigurationConflictDoesNotOfferAnIdenticalStaleWriteRetry()
    {
        var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For("RevisionConflict", false, true);
        Assert.AreEqual("ProtectedStorageConflict", failure.MessageKey);
        Assert.IsFalse(failure.CanRetry);
        Assert.IsFalse(failure.CanSetup);
    }

    [TestMethod]
    public void ShippingClientCannotSelectTheLocalTestNamespace()
    {
        Assert.IsFalse(StorageIdentity.IsLocalTest);
        Assert.AreEqual("PowerToysProtectedStorage", StorageIdentity.ProductName);
        Assert.AreEqual(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "Workspaces"),
            StorageIdentity.WorkspacesDirectory);
    }

    [TestMethod]
    public void RetainedDiagnosticsDoNotRequireCleanupOrRestart()
    {
        const string output = """
            {"operationId":"00112233445566778899AABBCCDDEEFF","state":"Ready","nativeCode":0,"retryKind":"None","cleanupPending":false,"diagnosticsRetained":true,"dataRetained":false}
            """;
        var result = MaintenanceResult.Parse(0, output);
        Assert.IsTrue(result.Succeeded);
        Assert.IsTrue(result.DiagnosticsRetained);
        Assert.IsFalse(result.CleanupPending);
        Assert.IsFalse(result.RequiresRestart);
    }

    [TestMethod]
    public void FirstSetupAndCommunicationFailuresHaveDifferentActions()
    {
        var initial = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For("NotProvisioned", true, true);
        Assert.AreEqual("ProtectedStorageNotProvisioned", initial.MessageKey);
        Assert.IsTrue(initial.CanSetup);
        Assert.IsFalse(initial.CanRetry);
        foreach (string error in new[] { "ConnectionClosed", "Timeout", "Unauthorized" })
        {
            var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For(error, true, true);
            Assert.IsFalse(failure.CanSetup);
            Assert.AreNotEqual(initial.MessageKey, failure.MessageKey);
        }
    }

    [TestMethod]
    public void LauncherFailuresAreNotPresentedAsInvalidStoragePayloads()
    {
        var busy = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For("LaunchBusy", false, false);
        Assert.AreEqual("ProtectedStorageLaunchBusy", busy.MessageKey);
        Assert.IsFalse(busy.CanSetup);
        Assert.IsFalse(busy.CanRetry);
        var failure = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For("LaunchFailed", false, false);
        Assert.AreEqual("ProtectedStorageLaunchFailed", failure.MessageKey);
        Assert.IsFalse(failure.CanSetup);
        Assert.IsFalse(failure.CanRetry);
    }

    [TestMethod]
    public void UnsignedNativeTrustFailurePreservesTheProcessExitBits()
    {
        const uint nativeCode = 0x800b0100;
        const string output = """
            {"operationId":"00112233445566778899AABBCCDDEEFF","state":"Failed","nativeCode":2148204800,"retryKind":"RetryAfterInputFix","cleanupPending":false,"dataRetained":true}
            """;
        var result = MaintenanceResult.Parse(unchecked((int)nativeCode), output);
        Assert.AreEqual(nativeCode, result.NativeCode);
        var error = Assert.ThrowsExactly<ProtectedStorageException>(result.ThrowIfFailed);
        Assert.AreEqual(unchecked((int)nativeCode), error.NativeCode);
    }

    [TestMethod]
    public void RetainedDowngradeSurfacesRequiredVersionInsteadOfUnknownOutcome()
    {
        const string output = """
            {"operationId":"00112233445566778899AABBCCDDEEFF","state":"Failed","nativeCode":1638,"retryKind":"RetryAfterInputFix","cleanupPending":false,"dataRetained":true,"installedVersion":"0.101.6020"}
            """;
        var result = MaintenanceResult.Parse(1638, output);
        Assert.IsFalse(result.Succeeded);
        Assert.IsTrue(result.DataRetained);
        Assert.AreEqual("0.101.6020", result.InstalledVersion);

        var error = Assert.ThrowsExactly<ProtectedStorageException>(result.ThrowIfFailed);
        Assert.AreEqual("IncompatibleVersion", error.ErrorCode);
        Assert.AreEqual(1638, error.NativeCode);
        Assert.AreEqual("0.101.6020", error.Detail);

        var presentation = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.For(error.ErrorCode, true, true);
        Assert.IsFalse(presentation.CanSetup);
        Assert.IsFalse(presentation.CanRetry);

        string formatted = WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.FormatMaintenanceFailure(
            error,
            key => key == "ProtectedStorageVersionRequiredFormat" ? "Requires {0} or newer." : key);
        Assert.AreEqual("Requires 0.101.6020 or newer.", formatted);

        Assert.AreEqual(
            "ProtectedStorageVersionRequired",
            WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.MaintenanceFailureMessageKey(new ProtectedStorageException("IncompatibleVersion")));
        Assert.AreEqual(
            "ProtectedStorageSetupAuthorizationRequired",
            WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.MaintenanceFailureMessageKey(new ProtectedStorageException("SetupAuthorizationRequired")));
        Assert.AreEqual(
            "ProtectedStorageSetupFailed",
            WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.MaintenanceFailureMessageKey(new ProtectedStorageException("SetupFailed")));
        Assert.AreEqual(
            "ProtectedStorageRunNormally",
            WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.MaintenanceFailureMessageKey(new ProtectedStorageException("OwnerContextRequired")));
        Assert.AreEqual(
            "ProtectedStorageSetupUnknown",
            WorkspacesCsharpLibrary.Data.WorkspacesFailurePresentation.MaintenanceFailureMessageKey(new ProtectedStorageException("SetupOutcomeUnknown")));
    }

    [TestMethod]
    public void SetupIsResolvedBesideMainPowerToysNotTheEditorSubfolder()
    {
        string root = Path.Combine(Directory.GetCurrentDirectory(), $"setup-path-{Guid.NewGuid():N}");
        string editor = Path.Combine(root, "Editor");
        Directory.CreateDirectory(editor);
        try
        {
            File.WriteAllText(Path.Combine(root, "PowerToys.exe"), string.Empty);
            string expected = Path.Combine(root, "PowerToys.ProtectedStorageSetup.exe");
            File.WriteAllText(expected, string.Empty);
            File.WriteAllText(Path.Combine(editor, "PowerToys.ProtectedStorageSetup.exe"), string.Empty);
            Assert.AreEqual(expected, ProtectedStorageSetupClient.FindSetupPath(editor));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void NativeRebootResultsRemainSuccessfulButRequireReadinessAction()
    {
        foreach (uint code in new uint[] { 3010, 1641 })
        {
            var result = new MaintenanceResult(Guid.NewGuid(), "Ready", code, "RetryAfterRestart", true, true);
            Assert.IsTrue(result.Succeeded);
            result.ThrowIfFailed();
            Assert.IsTrue(result.RequiresRestart);
            var error = Assert.ThrowsExactly<ProtectedStorageException>(result.ThrowIfRestartRequired);
            Assert.AreEqual("SetupRestartRequired", error.ErrorCode);
            Assert.AreEqual(unchecked((int)code), error.NativeCode);
        }
    }

    [TestMethod]
    public void SetupResultParsesOnlyTheFinalJsonObservation()
    {
        const string output = """
            diagnostic output
            {"operationId":"00112233445566778899AABBCCDDEEFF","state":"NotProvisioned","nativeCode":0,"retryKind":"None","cleanupPending":false,"dataRetained":true,"productCode":"","installedVersion":""}
            """;
        var result = MaintenanceResult.Parse(0, output);
        Assert.AreEqual("NotProvisioned", result.State);
        Assert.AreEqual(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), result.OperationId);
        Assert.AreEqual(string.Empty, result.InstalledVersion);
        Assert.IsTrue(result.DataRetained);
        Assert.ThrowsExactly<ProtectedStorageException>(() => MaintenanceResult.Parse(5, output));
        Assert.ThrowsExactly<ProtectedStorageException>(() => MaintenanceResult.Parse(0, output.Replace("00112233445566778899AABBCCDDEEFF", "00112233-4455-6677-8899-aabbccddeeff", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void UnknownMaintenanceOutcomeIsNeverClassifiedAsOrdinaryRetry()
    {
        var result = new MaintenanceResult(Guid.NewGuid(), "Failed", 1603, "InspectUnknownOutcome", false, false);
        var error = Assert.ThrowsExactly<ProtectedStorageException>(result.ThrowIfFailed);
        Assert.AreEqual("SetupOutcomeUnknown", error.ErrorCode);
        Assert.AreEqual(result.OperationId, error.OperationId);
    }

    [TestMethod]
    public void CapabilitiesRequireSupportedProtocolAndStorageSemantics()
    {
        var capabilities = new StorageCapabilities(1, 0, PipeProtocol.MaximumBlob, PipeProtocol.MaximumMetadata, ProtectedStoreClient.ReleaseVersion, false, false, new HashSet<string> { "cas" });
        Assert.ThrowsExactly<ProtectedStorageException>(() => capabilities.RequireReady(1024, ["cas", "write-query"]));
        Assert.ThrowsExactly<ProtectedStorageException>(() => (capabilities with { Maintenance = true }).RequireReady(1024, ["cas"]));
        (capabilities with { Release = new Version(99, 0, 0, 0) }).RequireReady(1024, ["cas"]);
        Assert.ThrowsExactly<ArgumentException>(() => new ProtectedStorageSetupClient().RetryFailedOperationAsync(Guid.Empty));
    }
}
