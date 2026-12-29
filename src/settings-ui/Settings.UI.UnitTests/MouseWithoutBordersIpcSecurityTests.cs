// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using StreamJsonRpc;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class MouseWithoutBordersIpcSecurityTests
    {
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task RpcHelpersOwnFreshVerifiedPipesAcrossDelayedClosureAndServerRestart(bool failFirstRequest)
        {
            var connect = typeof(MouseWithoutBordersViewModel).GetMethod("ConnectSettingsSyncHelperAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            var pipeName = UniquePipeName();
            NamedPipeClientStream previousStream = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var identity = WindowsIdentity.GetCurrent();
                await using var server = RestrictedNamedPipeServer.Create(pipeName, identity.User!);
                var wait = server.WaitForConnectionAsync();
                var task = (Task)connect.Invoke(null, new object[] { pipeName, Path.GetFileName(GetCurrentExecutablePath()) })!;
                await wait.WaitAsync(TimeSpan.FromSeconds(5));
                var failRequest = failFirstRequest && attempt == 0;
                using var rpc = JsonRpc.Attach(server, new PairingRpcTarget(failRequest));
                await task.WaitAsync(TimeSpan.FromSeconds(5));
                using var helper = (IDisposable)task.GetType().GetProperty("Result")!.GetValue(task)!;
                var stream = (NamedPipeClientStream)helper.GetType().GetProperty("Stream")!.GetValue(helper)!;
                var handle = stream.SafePipeHandle;
                Assert.AreNotSame(previousStream, stream);
                var endpoint = helper.GetType().GetProperty("Endpoint")!.GetValue(helper)!;
                var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic)!;
                var keyTask = (Task<string>)contract.GetMethod("GetCurrentPairingKey")!.Invoke(endpoint, null)!;
                if (failRequest)
                {
                    var remoteError = await Assert.ThrowsExactlyAsync<JsonRpcRemoteException>(() => keyTask.WaitAsync(TimeSpan.FromSeconds(5)));
                    Assert.AreEqual(-32000, remoteError.ErrorCode);
                    Assert.AreEqual("Synthetic pairing request failure.", remoteError.Message);
                    Assert.AreEqual(typeof(InvalidOperationException).FullName, remoteError.RemoteTypeName);
                }
                else
                {
                    Assert.AreEqual("test-pairing-key", await keyTask.WaitAsync(TimeSpan.FromSeconds(5)));
                }

                helper.Dispose();
                Assert.IsTrue(handle.IsClosed);

                // Leave the server alive after client disposal, as RPC read-loop cleanup can finish later.
                await Task.Delay(50);
                previousStream = stream;
            }
        }

        public sealed class PairingRpcTarget
        {
            private readonly bool _failRequest;

            public PairingRpcTarget(bool failRequest)
            {
                _failRequest = failRequest;
            }

            public Task<string> GetCurrentPairingKey() => _failRequest
                ? Task.FromException<string>(new InvalidOperationException("Synthetic pairing request failure."))
                : Task.FromResult("test-pairing-key");
        }

        [TestMethod]
        public async Task ShutdownWaitObservesThePipeServerProcessExit()
        {
            var pipeName = UniquePipeName();
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add($"$pipe = [System.IO.Pipes.NamedPipeServerStream]::new('{pipeName}'); try {{ $pipe.WaitForConnection(); [void]$pipe.ReadByte(); Start-Sleep -Milliseconds 200 }} finally {{ $pipe.Dispose() }}");
            using var server = Process.Start(start)!;
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await client.ConnectAsync(5000);
                await MouseWithoutBordersIpc.ShutdownAndWaitForServerExitAsync(
                    client,
                    () => client.WriteByte(1),
                    TimeSpan.FromSeconds(5));
                Assert.IsTrue(server.HasExited, "The shutdown wait must not complete before the server exits.");
            }
            finally
            {
                client.Dispose();
                if (!server.WaitForExit(3000))
                {
                    server.Kill(entireProcessTree: true);
                    Assert.Fail("The isolated pipe server did not exit within its cleanup timeout.");
                }
            }
        }

        [TestMethod]
        public async Task ShutdownWaitReportsTimeoutWhenTheServerRemainsAlive()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;
            var shutdownRequested = false;

            await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
                MouseWithoutBordersIpc.ShutdownAndWaitForServerExitAsync(
                    client,
                    () => shutdownRequested = true,
                    TimeSpan.FromMilliseconds(100)));

            Assert.IsTrue(shutdownRequested);
        }

        [TestMethod]
        public void PipeNameIsStableAndSessionQualified()
        {
            Assert.AreEqual(
                "PowerToys.MouseWithoutBorders.v2.SettingsSync.Session.42",
                MouseWithoutBordersIpc.GetSettingsSyncPipeName(42));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => MouseWithoutBordersIpc.GetSettingsSyncPipeName(-1));
        }

        [TestMethod]
        public async Task LegitimateSameSessionClientConnectionIsAccepted()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;

            var result = NamedPipePeerVerification.TryVerifyClient(
                server,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                out var rejectionReason);

            Assert.IsTrue(result, rejectionReason);
        }

        [TestMethod]
        public async Task LegitimateSameSessionServerConnectionIsAccepted()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;

            var result = NamedPipePeerVerification.TryVerifyServer(
                client,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                allowLocalSystem: false,
                out var rejectionReason);

            Assert.IsTrue(result, rejectionReason);
        }

        [TestMethod]
        public async Task UnexpectedClientPathIsRejected()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;

            var accepted = NamedPipePeerVerification.TryVerifyClient(
                server,
                "unexpected-settings.exe",
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                out var rejectionReason);

            Assert.IsFalse(accepted);
            Assert.AreEqual("wrong-image", rejectionReason);
        }

        [TestMethod]
        public async Task UnexpectedClientUserIsRejected()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;

            var accepted = NamedPipePeerVerification.TryVerifyClient(
                server,
                Path.GetFileName(GetCurrentExecutablePath()),
                new SecurityIdentifier(WellKnownSidType.AnonymousSid, null).Value,
                Process.GetCurrentProcess().SessionId,
                out var rejectionReason);

            Assert.IsFalse(accepted);
            Assert.AreEqual("wrong-user", rejectionReason);
        }

        [TestMethod]
        public async Task UnexpectedClientSessionIsRejected()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;

            var accepted = NamedPipePeerVerification.TryVerifyClient(
                server,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId + 1,
                out var rejectionReason);

            Assert.IsFalse(accepted);
            Assert.AreEqual("wrong-session", rejectionReason);
        }

        [TestMethod]
        public void DisconnectedPipeIsRejected()
        {
            using var server = new NamedPipeServerStream(UniquePipeName(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

            var accepted = NamedPipePeerVerification.TryVerifyClient(
                server,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                out var rejectionReason);

            Assert.IsFalse(accepted);
            Assert.AreEqual("pipe-not-connected", rejectionReason);
        }

        [TestMethod]
        public void InvalidPeerIdentityFailsClosed()
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("TryVerifyPeerProcess", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);

            var arguments = new object[]
            {
                uint.MaxValue,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                false,
                null,
            };

            var accepted = (bool)method!.Invoke(null, arguments)!;

            Assert.IsFalse(accepted);
            Assert.AreEqual("identity-unavailable", arguments[^1]);
        }

        [TestMethod]
        public async Task FakeServerAndPipeSquattingAreRejected()
        {
            var pipeName = UniquePipeName();
            using var currentIdentity = WindowsIdentity.GetCurrent();

            await using (var fakeServer = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!))
            {
                Assert.ThrowsExactly<Win32Exception>(() => RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!));

                var waitTask = fakeServer.WaitForConnectionAsync();
                await using var fakeClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await fakeClient.ConnectAsync(5000);
                await waitTask;

                var accepted = NamedPipePeerVerification.TryVerifyServer(
                    fakeClient,
                    MouseWithoutBordersIpc.MouseWithoutBordersExecutableFileName,
                    GetCurrentUserSid(),
                    Process.GetCurrentProcess().SessionId,
                    allowLocalSystem: false,
                    out var rejectionReason);

                Assert.IsFalse(accepted);
                Assert.AreEqual("wrong-image", rejectionReason);
            }

            await using var legitimateServer = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!);
            var legitimateWaitTask = legitimateServer.WaitForConnectionAsync();
            await using var legitimateClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await legitimateClient.ConnectAsync(5000);
            await legitimateWaitTask;

            var legitimateAccepted = NamedPipePeerVerification.TryVerifyServer(
                legitimateClient,
                Path.GetFileName(GetCurrentExecutablePath()),
                GetCurrentUserSid(),
                Process.GetCurrentProcess().SessionId,
                allowLocalSystem: false,
                out var legitimateRejectionReason);

            Assert.IsTrue(legitimateAccepted, legitimateRejectionReason);
        }

        [TestMethod]
        public void PipeDaclAllowsOnlyExpectedUserAndLocalSystem()
        {
            using var currentIdentity = WindowsIdentity.GetCurrent();
            using var server = RestrictedNamedPipeServer.Create(UniquePipeName(), currentIdentity.User!);
            var expectedIdentities = new[]
            {
                currentIdentity.User!,
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            };
            var accessRules = server.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier));

            Assert.AreEqual(expectedIdentities.Length, accessRules.Count);
            foreach (AuthorizationRule rule in accessRules)
            {
                var pipeRule = (PipeAccessRule)rule;
                Assert.AreEqual(AccessControlType.Allow, pipeRule.AccessControlType);
                Assert.AreEqual(
                    PipeAccessRights.FullControl,
                    pipeRule.PipeAccessRights & PipeAccessRights.FullControl);
                Assert.IsTrue(Array.Exists(expectedIdentities, sid => sid.Equals(pipeRule.IdentityReference)));
            }
        }

        [TestMethod]
        public async Task ServerRestartAllowsVerifiedReconnect()
        {
            var pipeName = UniquePipeName();
            using var currentIdentity = WindowsIdentity.GetCurrent();
            var executablePath = GetCurrentExecutablePath();
            var userSid = GetCurrentUserSid();
            var sessionId = Process.GetCurrentProcess().SessionId;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                await using var server = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!);
                var waitTask = server.WaitForConnectionAsync();
                await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await client.ConnectAsync(5000);
                await waitTask;

                var accepted = NamedPipePeerVerification.TryVerifyServer(
                    client,
                    Path.GetFileName(executablePath),
                    userSid,
                    sessionId,
                    allowLocalSystem: false,
                    out var rejectionReason);

                Assert.IsTrue(accepted, rejectionReason);
            }
        }

        [TestMethod]
        public void ProductIdentityRejectsRenamedMicrosoftSignedBinary()
        {
            var ownImagePath = GetCurrentExecutablePath();
            var ownExeName = Path.GetFileName(ownImagePath);
            var otherMicrosoftBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();

            Assert.IsTrue(HasExpectedProductIdentity(ownImagePath, ownImagePath, ownExeName));
            Assert.IsFalse(
                HasExpectedProductIdentity(ownImagePath, otherMicrosoftBinary, Path.GetFileName(otherMicrosoftBinary)),
                "A Microsoft-signed binary from another product must not pass as a PowerToys component.");
            Assert.IsFalse(
                HasExpectedProductIdentity(ownImagePath, ownImagePath, "PowerToys.Unexpected.exe"),
                "A component renamed to another executable name must be rejected.");
        }

        [TestMethod]
        public void IntactAuthenticodeSignatureAcceptsEmbeddedMicrosoftSignedDependency()
        {
            var signedBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();

            Assert.IsTrue(HasIntactAuthenticodeSignature(signedBinary));
        }

        [TestMethod]
        public void RealVerifierAcceptsEmbeddedMicrosoftSignedDependency()
        {
            var signedBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();

            Assert.IsTrue(HasTrustedMicrosoftSignature(signedBinary));
        }

        [TestMethod]
        public void RealVerifierRejectsUnsignedTestAssembly()
        {
            Assert.IsFalse(HasTrustedMicrosoftSignature(typeof(MouseWithoutBordersIpcSecurityTests).Assembly.Location));
        }

        [TestMethod]
        public void RealVerifierRejectsTamperedSignedBinary()
        {
            var signedBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();
            var artifactDirectory = CreateTestArtifactDirectory();
            var tamperedBinary = Path.Combine(artifactDirectory, Path.GetFileName(signedBinary));

            try
            {
                File.Copy(signedBinary, tamperedBinary, overwrite: true);
                TamperFile(tamperedBinary);

                Assert.IsFalse(HasTrustedMicrosoftSignature(tamperedBinary));
            }
            finally
            {
                if (Directory.Exists(artifactDirectory))
                {
                    Directory.Delete(artifactDirectory, recursive: true);
                }
            }
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(7)]
        public void CustomRootTrustChainAcceptsIntermediateFromExtraStore(int validityDays)
        {
            using var rootKey = RSA.Create(2048);
            using var root = CreateRootCertificate(rootKey, validityDays);
            using var intermediateKey = RSA.Create(2048);
            using var intermediate = CreateIntermediateCertificate(root, intermediateKey);
            using var leaf = CreateCodeSigningLeafCertificate(intermediate);

            Assert.AreEqual(root.NotBefore, intermediate.NotBefore);
            Assert.AreEqual(root.NotAfter, intermediate.NotAfter);
            Assert.AreEqual(intermediate.NotBefore, leaf.NotBefore);
            Assert.AreEqual(intermediate.NotAfter, leaf.NotAfter);

            using var chainWithoutIntermediate = CreateCodeSigningChain(root);
            Assert.IsFalse(chainWithoutIntermediate.Build(leaf));

            using var chainWithIntermediate = CreateCodeSigningChain(root);
            chainWithIntermediate.ChainPolicy.ExtraStore.Add(intermediate);
            Assert.IsTrue(chainWithIntermediate.Build(leaf));
        }

        [TestMethod]
        public void GeneratedCertificateChainUsesIssuerValidity()
        {
            using var rootKey = RSA.Create(2048);
            using var root = CreateRootCertificate(rootKey, validityDays: 1);
            using var intermediateKey = RSA.Create(2048);
            using var intermediate = CreateIntermediateCertificate(root, intermediateKey);
            using var leaf = CreateCodeSigningLeafCertificate(intermediate);

            Assert.AreEqual(root.NotBefore, intermediate.NotBefore);
            Assert.AreEqual(root.NotAfter, intermediate.NotAfter);
            Assert.AreEqual(intermediate.NotBefore, leaf.NotBefore);
            Assert.AreEqual(intermediate.NotAfter, leaf.NotAfter);
        }

        [TestMethod]
        public void DistinctValidMicrosoftSignerCertificatesPassSigningPolicy()
        {
            using var rootKey = RSA.Create(2048);
            using var root = CreateRootCertificate(rootKey);
            using var intermediateKey = RSA.Create(2048);
            using var intermediate = CreateIntermediateCertificate(root, intermediateKey);
            using var ownLeaf = CreateCodeSigningLeafCertificate(intermediate);
            using var peerLeaf = CreateCodeSigningLeafCertificate(intermediate);

            const string ownImage = @"C:\PowerToys\PowerToys.Settings.exe";
            const string peerImage = @"C:\PowerToys\PowerToys.MouseWithoutBorders.exe";
            const string unsignedImage = @"C:\PowerToys\Unsigned.exe";
            const string untrustedImage = @"C:\PowerToys\Untrusted.exe";

            using var untrustedRootKey = RSA.Create(2048);
            using var untrustedRoot = CreateRootCertificate(untrustedRootKey);
            using var untrustedIntermediateKey = RSA.Create(2048);
            using var untrustedIntermediate = CreateIntermediateCertificate(untrustedRoot, untrustedIntermediateKey);
            using var untrustedLeaf = CreateCodeSigningLeafCertificate(untrustedIntermediate);

            var signers = new Dictionary<string, X509Certificate2>(StringComparer.OrdinalIgnoreCase)
            {
                [ownImage] = ownLeaf,
                [peerImage] = peerLeaf,
                [untrustedImage] = untrustedLeaf,
            };

            bool? HasEmbeddedSignature(string path) => signers.ContainsKey(path);

            bool HasTrustedSigner(string path)
            {
                if (!signers.TryGetValue(path, out var signer) ||
                    !signer.Subject.Contains("Microsoft Corporation", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                using var chain = CreateCodeSigningChain(root);
                chain.ChainPolicy.ExtraStore.Add(intermediate);
                return chain.Build(signer);
            }

            Assert.IsFalse(
                CryptographicOperations.FixedTimeEquals(ownLeaf.RawData, peerLeaf.RawData),
                "The fixture must use distinct leaf certificates.");
            Assert.IsTrue(
                EvaluateSigningPolicy(ownImage, peerImage, HasEmbeddedSignature, HasTrustedSigner),
                "Distinct trusted Microsoft leaf certificates must not be rejected as untrusted-signature.");
            Assert.IsTrue(EvaluateSigningPolicy(peerImage, ownImage, HasEmbeddedSignature, HasTrustedSigner));
            Assert.IsFalse(EvaluateSigningPolicy(ownImage, unsignedImage, HasEmbeddedSignature, HasTrustedSigner));
            Assert.IsFalse(EvaluateSigningPolicy(ownImage, untrustedImage, HasEmbeddedSignature, HasTrustedSigner));
            Assert.IsTrue(
                EvaluateSigningPolicy(unsignedImage, peerImage, HasEmbeddedSignature, HasTrustedSigner),
                "Unsigned development builds skip the signer check.");
            Assert.IsFalse(
                EvaluateSigningPolicy(ownImage, peerImage, _ => null, HasTrustedSigner),
                "An unreadable own image must not pass as an unsigned development build.");
        }

        [TestMethod]
        public void SigningPolicyRejectsUnsignedAndTamperedPeers()
        {
            var signedBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();

            Assert.IsTrue(MeetsSigningPolicy(signedBinary, signedBinary));
            Assert.IsFalse(MeetsSigningPolicy(signedBinary, typeof(MouseWithoutBordersIpcSecurityTests).Assembly.Location));

            var artifactDirectory = CreateTestArtifactDirectory();
            var tamperedBinary = Path.Combine(artifactDirectory, Path.GetFileName(signedBinary));
            try
            {
                File.Copy(signedBinary, tamperedBinary, overwrite: true);
                TamperFile(tamperedBinary);
                Assert.IsFalse(MeetsSigningPolicy(signedBinary, tamperedBinary));
            }
            finally
            {
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void DirectoryRelationshipAcceptsEqualDirectories()
        {
            Assert.IsTrue(HaveEqualOrNestedDirectories(
                @"C:\Program Files\PowerToys",
                @"C:\Program Files\PowerToys"));
        }

        [TestMethod]
        public void DirectoryRelationshipAcceptsChildDirectory()
        {
            Assert.IsTrue(HaveEqualOrNestedDirectories(
                @"C:\Program Files\PowerToys",
                @"C:\Program Files\PowerToys\WinUI3Apps"));
        }

        [TestMethod]
        public void DirectoryRelationshipAcceptsParentDirectory()
        {
            Assert.IsTrue(HaveEqualOrNestedDirectories(
                @"C:\Program Files\PowerToys\WinUI3Apps",
                @"C:\Program Files\PowerToys"));
        }

        [TestMethod]
        public void DirectoryRelationshipRejectsPrefixSibling()
        {
            Assert.IsFalse(HaveEqualOrNestedDirectories(
                @"C:\Program Files\PowerToys",
                @"C:\Program Files\PowerToysOther"));
        }

        [TestMethod]
        public void DirectoryRelationshipRejectsSiblingDirectories()
        {
            Assert.IsFalse(HaveEqualOrNestedDirectories(
                @"C:\Program Files\PowerToys\WinUI3Apps",
                @"C:\Program Files\PowerToys\Modules"));
        }

        [TestMethod]
        public void PeerExecutableIdentityAcceptsSameInstallDirectoryThroughNtfsJunction()
        {
            var artifactDirectory = CreateTestArtifactDirectory();
            var artifactName = Path.GetFileName(artifactDirectory);
            var targetRoot = Path.Combine(artifactDirectory, "Data", "Target");
            var targetInstallDirectory = Path.Combine(targetRoot, "PowerToys");
            var junctionRoot = Path.Combine(artifactDirectory, "Junction");
            var junctionInstallDirectory = Path.Combine(junctionRoot, "PowerToys");
            var expectedSuffix = Path.Combine(artifactName, "Data", "Target", "PowerToys", "PowerToys.MouseWithoutBordersHelper.exe");

            try
            {
                Directory.CreateDirectory(targetInstallDirectory);
                var ownTargetPath = Path.Combine(targetInstallDirectory, "PowerToys.MouseWithoutBorders.exe");
                var peerTargetPath = Path.Combine(targetInstallDirectory, "PowerToys.MouseWithoutBordersHelper.exe");
                File.WriteAllBytes(ownTargetPath, Array.Empty<byte>());
                File.WriteAllBytes(peerTargetPath, Array.Empty<byte>());

                CreateDirectoryJunction(junctionRoot, targetRoot);
                var ownJunctionPath = Path.Combine(junctionInstallDirectory, "PowerToys.MouseWithoutBorders.exe");
                var peerJunctionPath = Path.Combine(junctionInstallDirectory, "PowerToys.MouseWithoutBordersHelper.exe");

                Assert.IsTrue(
                    TryVerifyPeerExecutableIdentity(
                        peerTargetPath,
                        ownJunctionPath,
                        "PowerToys.MouseWithoutBordersHelper.exe",
                        out var resolvedFromTarget,
                        out var rejectionFromTarget),
                    rejectionFromTarget);
                Assert.IsTrue(string.IsNullOrEmpty(rejectionFromTarget));

                Assert.IsTrue(
                    TryVerifyPeerExecutableIdentity(
                        peerJunctionPath,
                        ownTargetPath,
                        "PowerToys.MouseWithoutBordersHelper.exe",
                        out var resolvedFromJunction,
                        out var rejectionFromJunction),
                    rejectionFromJunction);
                Assert.IsTrue(string.IsNullOrEmpty(rejectionFromJunction));

                Assert.AreEqual(resolvedFromTarget, resolvedFromJunction, ignoreCase: true);
                Assert.IsTrue(
                    resolvedFromTarget.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase),
                    $"Expected resolved path '{resolvedFromTarget}' to end with '{expectedSuffix}'.");
            }
            finally
            {
                DeleteDirectoryJunction(junctionRoot);
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void PeerExecutableIdentityAndSigningPolicyAcceptSignedLongPathThroughNtfsJunction()
        {
            var signedBinary = GetKnownEmbeddedMicrosoftSignedDependencyPath();
            var signedFileName = Path.GetFileName(signedBinary);
            var artifactDirectory = CreateTestArtifactDirectory();
            var targetRoot = Path.Combine(artifactDirectory, "T");
            var junctionRoot = Path.Combine(artifactDirectory, "J");

            try
            {
                // Build a relative suffix exceeding legacy MAX_PATH independently of checkout-root length.
                var relativeNestedDirectory = string.Empty;
                while (Path.Combine("T", relativeNestedDirectory, signedFileName).Length < 270)
                {
                    relativeNestedDirectory = string.IsNullOrEmpty(relativeNestedDirectory)
                        ? "LongPowerToysInstallSegment1234567890"
                        : Path.Combine(relativeNestedDirectory, "LongPowerToysInstallSegment1234567890");
                }

                var nestedDirectory = Path.Combine(targetRoot, relativeNestedDirectory);
                Directory.CreateDirectory(nestedDirectory);
                var targetPeerPath = Path.Combine(nestedDirectory, signedFileName);
                File.Copy(signedBinary, targetPeerPath, overwrite: true);
                File.SetAttributes(targetPeerPath, File.GetAttributes(targetPeerPath) & ~FileAttributes.ReadOnly);

                CreateDirectoryJunction(junctionRoot, targetRoot);
                var junctionOwnPath = Path.Combine(junctionRoot, relativeNestedDirectory, signedFileName);

                Assert.IsTrue(
                    TryVerifyPeerExecutableIdentity(
                        targetPeerPath,
                        junctionOwnPath,
                        signedFileName,
                        out var resolvedPeerPath,
                        out var rejectionReason),
                    rejectionReason);
                Assert.IsTrue(string.IsNullOrEmpty(rejectionReason));

                Assert.IsTrue(
                    TryVerifyPeerExecutableIdentity(
                        junctionOwnPath,
                        targetPeerPath,
                        signedFileName,
                        out var resolvedOwnPath,
                        out var ownRejectionReason),
                    ownRejectionReason);
                Assert.IsTrue(string.IsNullOrEmpty(ownRejectionReason));
                Assert.AreEqual(resolvedPeerPath, resolvedOwnPath, ignoreCase: true);
                Assert.IsTrue(
                    resolvedPeerPath.StartsWith(@"\\?\", StringComparison.Ordinal),
                    $"Expected canonical long path '{resolvedPeerPath}' to retain extended-length prefix.");
                Assert.IsGreaterThanOrEqualTo(260, resolvedPeerPath.Length - 4, "Canonical target path must exceed legacy MAX_PATH.");

                Assert.IsTrue(
                    MeetsSigningPolicy(resolvedOwnPath, resolvedPeerPath),
                    $"Signing policy rejected canonical long path '{resolvedPeerPath}'.");
                Assert.IsTrue(
                    HasExpectedProductIdentity(resolvedOwnPath, resolvedPeerPath, signedFileName),
                    $"Product identity check rejected canonical long path '{resolvedPeerPath}'.");
            }
            finally
            {
                DeleteDirectoryJunction(junctionRoot);
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void PeerExecutableIdentityFailsClosedOnBrokenJunction()
        {
            var artifactDirectory = CreateTestArtifactDirectory();
            var targetRoot = Path.Combine(artifactDirectory, "Target");
            var junctionRoot = Path.Combine(artifactDirectory, "BrokenJunction");

            try
            {
                Directory.CreateDirectory(targetRoot);
                CreateDirectoryJunction(junctionRoot, targetRoot);
                Directory.Delete(targetRoot, recursive: false);

                var ownPath = Path.Combine(junctionRoot, "PowerToys.MouseWithoutBorders.exe");
                var peerPath = Path.Combine(junctionRoot, "PowerToys.MouseWithoutBordersHelper.exe");

                var accepted = TryVerifyPeerExecutableIdentity(
                    peerPath,
                    ownPath,
                    "PowerToys.MouseWithoutBordersHelper.exe",
                    out var resolvedPeerPath,
                    out var rejectionReason);

                Assert.IsFalse(accepted);
                Assert.AreEqual("identity-unavailable", rejectionReason);
                Assert.AreEqual(string.Empty, resolvedPeerPath);
            }
            finally
            {
                DeleteDirectoryJunction(junctionRoot);
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void DirectoryRelationshipPreservesVolumeGuidAndVerbatimPaths()
        {
            const string VolumeGuidRoot = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\PowerToys";
            const string VolumeGuidChild = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\PowerToys\WinUI3Apps";
            const string OtherVolumeGuidRoot = @"\\?\Volume{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\PowerToys";
            const string VerbatimDotRoot = @"\\?\C:\Install..";
            const string VerbatimDotChild = @"\\?\C:\Install..\WinUI3Apps";
            const string VerbatimSpaceRoot = @"\\?\C:\Install ";
            const string VerbatimSpaceChild = @"\\?\C:\Install \WinUI3Apps";

            Assert.AreEqual(VolumeGuidRoot, NormalizeDirectoryPath(VolumeGuidRoot));
            Assert.AreEqual(VerbatimDotRoot, NormalizeDirectoryPath(VerbatimDotRoot));
            Assert.AreEqual(VerbatimSpaceRoot, NormalizeDirectoryPath(VerbatimSpaceRoot));

            Assert.IsTrue(HaveEqualOrNestedDirectories(VolumeGuidRoot, VolumeGuidRoot));
            Assert.IsTrue(HaveEqualOrNestedDirectories(VolumeGuidRoot, VolumeGuidChild));
            Assert.IsFalse(HaveEqualOrNestedDirectories(VolumeGuidRoot, OtherVolumeGuidRoot));

            Assert.IsTrue(HaveEqualOrNestedDirectories(VerbatimDotRoot, VerbatimDotChild));
            Assert.IsTrue(HaveEqualOrNestedDirectories(VerbatimDotChild, VerbatimDotRoot));
            Assert.IsTrue(HaveEqualOrNestedDirectories(VerbatimSpaceRoot, VerbatimSpaceChild));
            Assert.IsTrue(HaveEqualOrNestedDirectories(VerbatimSpaceChild, VerbatimSpaceRoot));
            Assert.IsFalse(HaveEqualOrNestedDirectories(@"\\?\C:\Install.", @"C:\Install"));
        }

        [TestMethod]
        public void PeerExecutableIdentityPreservesLiteralTrailingDotInUnprefixedPeerPath()
        {
            var artifactDirectory = CreateTestArtifactDirectory();
            var dottedBase = Path.Combine(artifactDirectory, "Data.");
            var extendedDottedBase = ToExtendedTestPath(dottedBase);
            var extendedDottedInstallDirectory = Path.Combine(extendedDottedBase, "PowerToys");
            var undottedInstallDirectory = Path.Combine(artifactDirectory, "Data", "PowerToys");

            try
            {
                Directory.CreateDirectory(extendedDottedInstallDirectory);
                Directory.CreateDirectory(undottedInstallDirectory);

                var ownExtendedPath = Path.Combine(extendedDottedInstallDirectory, "PowerToys.MouseWithoutBorders.exe");
                var peerExtendedPath = Path.Combine(extendedDottedInstallDirectory, "PowerToys.MouseWithoutBordersHelper.exe");
                var decoyPeerPath = Path.Combine(undottedInstallDirectory, "PowerToys.MouseWithoutBordersHelper.exe");
                File.WriteAllBytes(ownExtendedPath, Array.Empty<byte>());
                File.WriteAllBytes(peerExtendedPath, Array.Empty<byte>());
                File.WriteAllBytes(decoyPeerPath, Array.Empty<byte>());

                var unprefixedDottedPeerPath = Path.Combine(dottedBase, "PowerToys", "PowerToys.MouseWithoutBordersHelper.exe");
                Assert.IsTrue(
                    TryVerifyPeerExecutableIdentity(
                        unprefixedDottedPeerPath,
                        ownExtendedPath,
                        "PowerToys.MouseWithoutBordersHelper.exe",
                        out var resolvedPeerPath,
                        out var rejectionReason),
                    rejectionReason);
                Assert.IsTrue(string.IsNullOrEmpty(rejectionReason));
                Assert.IsTrue(
                    resolvedPeerPath.EndsWith(@"\Data.\PowerToys\PowerToys.MouseWithoutBordersHelper.exe", StringComparison.OrdinalIgnoreCase),
                    $"Expected canonical path '{resolvedPeerPath}' to preserve the literal trailing dot.");

                var decoyAccepted = TryVerifyPeerExecutableIdentity(
                    decoyPeerPath,
                    ownExtendedPath,
                    "PowerToys.MouseWithoutBordersHelper.exe",
                    out _,
                    out var decoyRejection);
                Assert.IsFalse(decoyAccepted);
                Assert.AreEqual("wrong-image", decoyRejection);
            }
            finally
            {
                if (Directory.Exists(extendedDottedBase))
                {
                    Directory.Delete(extendedDottedBase, recursive: true);
                }

                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void DirectoryRelationshipAcceptsNestedSubdirectoryThroughNtfsJunction()
        {
            var artifactDirectory = CreateTestArtifactDirectory();
            var targetRoot = Path.Combine(artifactDirectory, "Data", "Programs");
            var targetInstallDirectory = Path.Combine(targetRoot, "PowerToys");
            var targetChildDirectory = Path.Combine(targetInstallDirectory, "WinUI3Apps");
            var junctionRoot = Path.Combine(artifactDirectory, "Programs");
            var junctionChildDirectory = Path.Combine(junctionRoot, "PowerToys", "WinUI3Apps");

            try
            {
                Directory.CreateDirectory(targetChildDirectory);
                CreateDirectoryJunction(junctionRoot, targetRoot);

                Assert.IsTrue(HaveEqualOrNestedDirectories(junctionChildDirectory, targetInstallDirectory));
                Assert.IsTrue(HaveEqualOrNestedDirectories(targetInstallDirectory, junctionChildDirectory));
            }
            finally
            {
                DeleteDirectoryJunction(junctionRoot);
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void PeerExecutableIdentityRejectsJunctionEscapingInstallDirectory()
        {
            var artifactDirectory = CreateTestArtifactDirectory();
            var installDirectory = Path.Combine(artifactDirectory, "PowerToys");
            var outsideDirectory = Path.Combine(artifactDirectory, "Outside");
            var escapeJunction = Path.Combine(installDirectory, "Escape");

            try
            {
                Directory.CreateDirectory(installDirectory);
                Directory.CreateDirectory(outsideDirectory);
                var ownPath = Path.Combine(installDirectory, "PowerToys.MouseWithoutBorders.exe");
                var outsidePeerPath = Path.Combine(outsideDirectory, "PowerToys.MouseWithoutBordersHelper.exe");
                File.WriteAllBytes(ownPath, Array.Empty<byte>());
                File.WriteAllBytes(outsidePeerPath, Array.Empty<byte>());

                CreateDirectoryJunction(escapeJunction, outsideDirectory);
                var escapedPeerPath = Path.Combine(escapeJunction, "PowerToys.MouseWithoutBordersHelper.exe");

                var accepted = TryVerifyPeerExecutableIdentity(
                    escapedPeerPath,
                    ownPath,
                    "PowerToys.MouseWithoutBordersHelper.exe",
                    out _,
                    out var rejectionReason);

                Assert.IsFalse(accepted);
                Assert.AreEqual("wrong-image", rejectionReason);
            }
            finally
            {
                DeleteDirectoryJunction(escapeJunction);
                CleanupArtifactDirectory(artifactDirectory);
            }
        }

        [TestMethod]
        public void SettingsSyncPayloadKeepsExistingJsonShape()
        {
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            var stateType = contract!.GetNestedType("MachineSocketState");
            var state = Activator.CreateInstance(stateType!);
            stateType!.GetField("Name")!.SetValue(state, "PC");
            stateType.GetField("Status")!.SetValue(state, Enum.ToObject(stateType.GetField("Status")!.FieldType, 9));

            Assert.AreEqual("""{"Name":"PC","Status":9}""", JsonConvert.SerializeObject(state));
        }

        [TestMethod]
        public async Task MachineSocketStatesRoundTripFromStreamJsonRpcServer()
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;
            using var serverRpc = JsonRpc.Attach(server, new PopulatedSocketStateTarget());
            var helperType = typeof(MouseWithoutBordersViewModel).GetNestedType("SyncHelper", BindingFlags.NonPublic);
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            var stateType = contract!.GetNestedType("MachineSocketState")!;
            using var helper = (IDisposable)Activator.CreateInstance(helperType!, new object[] { client })!;
            var endpoint = helperType!.GetProperty("Endpoint")!.GetValue(helper);

            var task = (Task)contract.GetMethod("RequestMachineSocketStateAsync")!.Invoke(endpoint, null)!;
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            var states = (Array)task.GetType().GetProperty("Result")!.GetValue(task)!;

            Assert.AreEqual(2, states.Length);
            Assert.AreEqual("PC-ALPHA", stateType.GetField("Name")!.GetValue(states.GetValue(0)));
            Assert.AreEqual(9, (int)stateType.GetField("Status")!.GetValue(states.GetValue(0))!);
            Assert.AreEqual("PC-BETA", stateType.GetField("Name")!.GetValue(states.GetValue(1)));
            Assert.AreEqual(4, (int)stateType.GetField("Status")!.GetValue(states.GetValue(1))!);
        }

        [TestMethod]
        [DataRow("GenerateNewKey")]
        [DataRow("ConnectToMachine")]
        [DataRow("Reconnect")]
        public async Task StateChangingSettingsRequestsWaitForServerCompletion(string methodName)
        {
            var pair = await CreateConnectedPairAsync();
            await using var server = pair.Server;
            await using var client = pair.Client;
            var target = new DelayedSettingsCommandTarget();
            using var serverRpc = JsonRpc.Attach(server, target);
            var helperType = typeof(MouseWithoutBordersViewModel).GetNestedType("SyncHelper", BindingFlags.NonPublic);
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            using var helper = (IDisposable)Activator.CreateInstance(helperType!, new object[] { client })!;
            var endpoint = helperType!.GetProperty("Endpoint")!.GetValue(helper);
            try
            {
                var arguments = methodName == "ConnectToMachine" ? new object[] { "fixture-peer", "fixture-value" } : Array.Empty<object>();
                var invocation = contract!.GetMethod(methodName)!.Invoke(endpoint, arguments);
                var operation = Assert.IsInstanceOfType<Task>(invocation, "State-changing requests need an acknowledgement before their channel is disposed.");
                await target.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.IsFalse(operation.IsCompleted, "Sending the request is not completion of the remote operation.");
                target.Release.SetResult();
                await operation.WaitAsync(TimeSpan.FromSeconds(5));
                if (methodName == "GenerateNewKey")
                {
                    Assert.AreEqual("fixture-generated-key", await (Task<string>)operation);
                }
            }
            finally
            {
                target.Release.TrySetResult();
            }
        }

        [TestMethod]
        public async Task DisposingSettingsSyncHelperClosesItsPipe()
        {
            var helperType = typeof(MouseWithoutBordersViewModel).GetNestedType("SyncHelper", BindingFlags.NonPublic);
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            for (var attempt = 0; attempt < 32; attempt++)
            {
                var pair = await CreateConnectedPairAsync();
                await using var server = pair.Server;
                await using var client = pair.Client;
                var pipeHandle = client.SafePipeHandle;
                using var serverRpc = JsonRpc.Attach(server, new SettingsCommandTarget());
                using var helper = (IDisposable)Activator.CreateInstance(helperType!, new object[] { client })!;
                var endpoint = helperType!.GetProperty("Endpoint")!.GetValue(helper);
                var polling = (Task)contract!.GetMethod("RequestMachineSocketStateAsync")!.Invoke(endpoint, null)!;
                await polling.WaitAsync(TimeSpan.FromSeconds(5));

                helper.Dispose();

                // Pending RPC reads can finish disposal asynchronously; do not race the pipe's property getter.
                await serverRpc.Completion.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.IsTrue(pipeHandle.IsClosed, "The owned handle must close once pending pipe I/O has completed.");
            }
        }

        [TestMethod]
        [DataRow("ConnectToMachine")]
        [DataRow("GenerateNewKey")]
        [DataRow("Reconnect")]
        public async Task SettingsRequestsAfterPollingUseFreshVerifiedRpcConnections(string methodName)
        {
            const int attempts = 16;
            var pipeName = UniquePipeName();
            var target = new SettingsCommandTarget();
            var expectedCalls = new List<string>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var serverTask = RunSettingsServerAsync(pipeName, target, attempts * 2, timeout.Token);
            NamedPipeClientStream previousStream = null;
            try
            {
                for (var attempt = 0; attempt < attempts; attempt++)
                {
                    foreach (var request in new[] { "RequestMachineSocketStateAsync", methodName })
                    {
                        using (var helper = await ConnectSettingsSyncHelperAsync(pipeName))
                        {
                            var stream = GetSettingsSyncHelperStream(helper);
                            Assert.AreNotSame(previousStream, stream, "Every RPC helper must have its own verified pipe.");
                            previousStream = stream;
                            await InvokeSettingsSyncHelperAsync(helper, request).WaitAsync(TimeSpan.FromSeconds(5));
                            expectedCalls.Add(request);
                        }

                        if (attempt == 0 && request == "RequestMachineSocketStateAsync")
                        {
                            await Task.Delay(100, timeout.Token);
                        }
                    }
                }

                await serverTask;
                CollectionAssert.AreEqual(expectedCalls, target.Calls.ToArray());
                if (methodName == "ConnectToMachine")
                {
                    Assert.AreEqual("fixture-peer", target.MachineName);
                    Assert.AreEqual("fixture-value", target.SecurityKey);
                }
            }
            finally
            {
                await StopSettingsServerAsync(timeout, serverTask);
            }
        }

        [TestMethod]
        [DataRow("ConnectToMachine")]
        [DataRow("GenerateNewKey")]
        [DataRow("Reconnect")]
        public async Task SettingsRequestDisconnectIsReportedWithoutReplayAndNextConnectionRecovers(string methodName)
        {
            var pipeName = UniquePipeName();
            using var currentIdentity = WindowsIdentity.GetCurrent();
            var target = new DelayedSettingsCommandTarget();
            await using (var server = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!))
            {
                var waitTask = server.WaitForConnectionAsync();
                using var helper = await ConnectSettingsSyncHelperAsync(pipeName);
                await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
                using var serverRpc = JsonRpc.Attach(server, target);
                try
                {
                    var operation = InvokeSettingsSyncHelperAsync(helper, methodName);
                    var errorVisible = false;
                    var successfulCompletions = 0;
                    var handledOperation = MouseWithoutBordersPage.TryExecuteSettingsCommandAsync(
                        () => operation,
                        visible => errorVisible = visible,
                        () => successfulCompletions++);
                    await target.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    serverRpc.Dispose();
                    server.Dispose();

                    await Assert.ThrowsExactlyAsync<IOException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5)));
                    Assert.IsFalse(await handledOperation.WaitAsync(TimeSpan.FromSeconds(5)));
                    Assert.IsTrue(errorVisible);
                    Assert.AreEqual(0, successfulCompletions);
                    Assert.AreEqual(1, target.InvocationCount, "State-changing requests must not be retried after an ambiguous disconnect.");
                }
                finally
                {
                    target.Release.TrySetResult();
                }

                await serverRpc.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }

            var recoveredTarget = new SettingsCommandTarget();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var serverTask = RunSettingsServerAsync(pipeName, recoveredTarget, 2, timeout.Token);
            try
            {
                foreach (var request in new[] { "RequestMachineSocketStateAsync", methodName })
                {
                    using var helper = await ConnectSettingsSyncHelperAsync(pipeName);
                    await InvokeSettingsSyncHelperAsync(helper, request).WaitAsync(TimeSpan.FromSeconds(5));
                }

                await serverTask;
                CollectionAssert.AreEqual(new[] { "RequestMachineSocketStateAsync", methodName }, recoveredTarget.Calls.ToArray());
                Assert.AreEqual(1, target.InvocationCount);
            }
            finally
            {
                await StopSettingsServerAsync(timeout, serverTask);
            }
        }

        [TestMethod]
        [DataRow("image", "wrong-image")]
        [DataRow("user", "wrong-user")]
        [DataRow("session", "wrong-session")]
        public async Task SettingsSyncFactoryRejectsUnexpectedPeerAndClosesCandidate(string identityMismatch, string rejectionReason)
        {
            var pipeName = UniquePipeName();
            using var currentIdentity = WindowsIdentity.GetCurrent();
            await using var server = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!);
            var waitTask = server.WaitForConnectionAsync();
            var expectedImage = identityMismatch == "image" ? "unexpected-settings-server.exe" : Path.GetFileName(GetCurrentExecutablePath());
            var expectedUser = identityMismatch == "user" ? new SecurityIdentifier(WellKnownSidType.AnonymousSid, null).Value : GetCurrentUserSid();
            var expectedSession = Process.GetCurrentProcess().SessionId + (identityMismatch == "session" ? 1 : 0);
            var connectionTask = ConnectSettingsSyncHelperAsync(pipeName, expectedImage, expectedUser, expectedSession);
            await waitTask.WaitAsync(TimeSpan.FromSeconds(5));

            var exception = await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => connectionTask);

            StringAssert.Contains(exception.Message, rejectionReason);
            var bytesRead = await server.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(0, bytesRead, "Rejected candidate pipes must be closed.");
        }

        [TestMethod]
        public async Task ShutdownNotificationIsDeliveredBeforeSettingsHelperDisposal()
        {
            var pipeName = UniquePipeName();
            var target = new SettingsCommandTarget();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var serverTask = RunSettingsServerAsync(pipeName, target, 1, timeout.Token, target.ShutdownReceived.Task);
            try
            {
                using (var helper = await ConnectSettingsSyncHelperAsync(pipeName))
                {
                    var shutdown = (Task)helper.GetType().GetMethod("ShutdownAsync")!.Invoke(helper, null)!;
                    await shutdown.WaitAsync(TimeSpan.FromSeconds(5));

                    // Keep the helper alive until the server has observed the flushed notification.
                    await target.ShutdownReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }

                await serverTask;
                Assert.AreEqual(1, target.Calls.Count);
                Assert.IsTrue(target.Calls.TryPeek(out var methodName));
                Assert.AreEqual("Shutdown", methodName);
            }
            finally
            {
                await StopSettingsServerAsync(timeout, serverTask);
            }
        }

        private static async Task StopSettingsServerAsync(CancellationTokenSource cancellation, Task serverTask)
        {
            await cancellation.CancelAsync();
            try
            {
                await serverTask;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }

        private static async Task RunSettingsServerAsync(string pipeName, object target, int connections, CancellationToken cancellationToken, Task notificationDelivery = null)
        {
            using var currentIdentity = WindowsIdentity.GetCurrent();
            for (var connection = 0; connection < connections; connection++)
            {
                await using var server = await CreateSettingsServerAsync(pipeName, currentIdentity.User!, cancellationToken);
                await server.WaitForConnectionAsync(cancellationToken);
                using var serverRpc = JsonRpc.Attach(server, target);
                await serverRpc.Completion.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                if (notificationDelivery != null)
                {
                    // Pipe EOF does not mean the queued notification handler has completed.
                    await notificationDelivery.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                }
            }
        }

        private static async Task<NamedPipeServerStream> CreateSettingsServerAsync(string pipeName, SecurityIdentifier allowedUser, CancellationToken cancellationToken)
        {
            const int ErrorPipeBusy = 231;
            while (true)
            {
                try
                {
                    return RestrictedNamedPipeServer.Create(pipeName, allowedUser);
                }
                catch (Win32Exception error) when (error.NativeErrorCode == ErrorPipeBusy)
                {
                    // The previous single-instance pipe stays open until its pending I/O completes.
                    // IpcChannel.StartVerifiedIpcServer retries Create the same way.
                    await Task.Delay(50, cancellationToken);
                }
            }
        }

        private static async Task<IDisposable> ConnectSettingsSyncHelperAsync(string pipeName, string expectedImage = null, string expectedUser = null, int? expectedSession = null)
        {
            var helperType = typeof(MouseWithoutBordersViewModel).GetNestedType("SyncHelper", BindingFlags.NonPublic);
            var connection = (Task)helperType!.GetMethod("ConnectAsync")!.Invoke(
                null,
                new object[]
                {
                    pipeName,
                    expectedImage ?? Path.GetFileName(GetCurrentExecutablePath()),
                    expectedUser ?? GetCurrentUserSid(),
                    expectedSession ?? Process.GetCurrentProcess().SessionId,
                })!;
            await connection.WaitAsync(TimeSpan.FromSeconds(5));
            return (IDisposable)connection.GetType().GetProperty("Result")!.GetValue(connection)!;
        }

        private static NamedPipeClientStream GetSettingsSyncHelperStream(IDisposable helper)
        {
            return (NamedPipeClientStream)helper.GetType().GetProperty("Stream")!.GetValue(helper)!;
        }

        private static Task InvokeSettingsSyncHelperAsync(IDisposable helper, string methodName)
        {
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            var endpoint = helper.GetType().GetProperty("Endpoint")!.GetValue(helper);
            var arguments = methodName == "ConnectToMachine" ? new object[] { "fixture-peer", "fixture-value" } : Array.Empty<object>();
            return (Task)contract!.GetMethod(methodName)!.Invoke(endpoint, arguments)!;
        }

        [TestMethod]
        public void PairingRpcContractMatchesApplicationContract()
        {
            var contract = typeof(MouseWithoutBordersViewModel).GetNestedType("ISettingsSyncHelper", BindingFlags.NonPublic);
            var generate = contract!.GetMethod("GenerateNewKey")!;
            var connect = contract.GetMethod("ConnectToMachine")!;

            Assert.AreEqual(typeof(Task<string>), generate.ReturnType);
            Assert.AreEqual(0, generate.GetParameters().Length);
            Assert.AreEqual(typeof(Task), connect.ReturnType);
            CollectionAssert.AreEqual(
                new[] { typeof(string), typeof(string) },
                connect.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
        }

        [TestMethod]
        public void ConnectTextFieldsRemainOwnedByPageWithoutBindings()
        {
            var document = XDocument.Load(FindRepositoryFile(@"src\settings-ui\Settings.UI\SettingsXAML\Views\MouseWithoutBordersPage.xaml"));
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            foreach (var property in new[] { "ConnectSecurityKey", "ConnectPCName" })
            {
                var textBox = document.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == property + "TextBox");
                Assert.IsNull(textBox.Attribute("Text"));
                Assert.AreEqual(
                    "{x:Bind ViewModel.CanConnectPairing, Mode=OneWay}",
                    (string)textBox.Ancestors().Single(element => element.Name.LocalName == "SettingsCard").Attribute("IsEnabled"));
            }
        }

        [TestMethod]
        [DataRow("MouseWithoutBorders_SettingsSyncErrorInfoBar")]
        [DataRow("MouseWithoutBorders_PairingUpdateFailed")]
        public void SettingsCommandAndPairingFailuresAreAnnounced(string resourceId)
        {
            var document = XDocument.Load(FindRepositoryFile(@"src\settings-ui\Settings.UI\SettingsXAML\Views\MouseWithoutBordersPage.xaml"));
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var infoBar = document.Descendants().Single(element => (string)element.Attribute(xaml + "Uid") == resourceId);
            Assert.AreEqual("Assertive", (string)infoBar.Attribute("AutomationProperties.LiveSetting"));
        }

        [TestMethod]
        public void PairingSetupResourceExplainsExplicitRepairInEitherMode()
        {
            var resourcePath = FindRepositoryFile(@"src\settings-ui\Settings.UI\Strings\en-us\Resources.resw");
            var document = XDocument.Load(resourcePath);
            var value = document
                .Descendants("data")
                .Single(element => (string)element.Attribute("name") == "MouseWithoutBorders_PairingSetupRequired.Title")
                .Element("value")!
                .Value;

            Assert.AreEqual(
                "The saved pairing key cannot be used in the current mode. Generate a new key or connect using a key from another computer.",
                value);
        }

        [TestMethod]
        public void PairingSetupWarningAndConnectSourceWiringDoesNotRequireAnExistingKey()
        {
            var viewModel = File.ReadAllText(FindRepositoryFile(@"src\settings-ui\Settings.UI\ViewModels\MouseWithoutBordersViewModel.cs"));
            StringAssert.Contains(viewModel, "public bool ShowPairingSetupRequired => PairingSetupRequired;");
            StringAssert.Contains(viewModel, "public bool CanConnectPairing => CanManagePairing;");
            StringAssert.Contains(viewModel, "public bool CanManagePairing => !_isPairingPending && !_isServiceModeChanging && !_hasServiceModeError && (!UseService || IsElevated);");

            var program = File.ReadAllText(FindRepositoryFile(@"src\modules\MouseWithoutBorders\App\Class\Program.cs"));
            var start = program.IndexOf("public Task ConnectToMachine(", StringComparison.Ordinal);
            var end = program.IndexOf("public async Task<string> GenerateNewKey(", start, StringComparison.Ordinal);
            var connect = program.Substring(start, end - start);
            StringAssert.Contains(connect, "EnsurePairingOperationAuthorized(Settings.IsProtectedMode, _canManageServicePairing);");
            StringAssert.Contains(connect, "Setting.Values.MyKey = securityKey;");
            Assert.IsFalse(connect.Contains("_settings.HasPairingKey", StringComparison.Ordinal));
            Assert.IsFalse(program.Contains("EnsureConnectOperationAvailable", StringComparison.Ordinal));
        }

        [TestMethod]
        public void StartupDoesNotReplaceUnavailableSavedPairingKey()
        {
            var source = File.ReadAllText(FindRepositoryFile(@"src\modules\MouseWithoutBorders\App\Core\InitAndCleanup.cs"));
            var start = source.IndexOf("catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException)", StringComparison.Ordinal);
            var end = source.IndexOf("Logger.Log(e.Message);", start, StringComparison.Ordinal);
            var failure = source.Substring(start, end - start);
            StringAssert.Contains(failure, "Encryption.MyKey = string.Empty;");
            StringAssert.Contains(failure, "Encryption.GeneratedKey = false;");
            Assert.IsFalse(failure.Contains("Setting.Values.MyKey =", StringComparison.Ordinal));
            Assert.IsFalse(failure.Contains("CreateRandomKey", StringComparison.Ordinal));
        }

        private static async Task<(NamedPipeServerStream Server, NamedPipeClientStream Client)> CreateConnectedPairAsync(string pipeName = null)
        {
            pipeName ??= UniquePipeName();
            using var currentIdentity = WindowsIdentity.GetCurrent();
            var server = RestrictedNamedPipeServer.Create(pipeName, currentIdentity.User!);
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            var waitTask = server.WaitForConnectionAsync();
            await client.ConnectAsync(5000);
            await waitTask;
            return (server, client);
        }

        private static string GetCurrentExecutablePath()
        {
            return Process.GetCurrentProcess().MainModule?.FileName
                ?? Environment.ProcessPath
                ?? throw new InvalidOperationException("The current process has no executable path.");
        }

        private static string GetCurrentUserSid()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value ?? throw new InvalidOperationException("The current process has no user SID.");
        }

        private static string UniquePipeName()
        {
            return $"PowerToys.MWB.v2.UnitTest.{Environment.ProcessId}.{Guid.NewGuid():N}";
        }

        private static string FindRepositoryFile(string relativePath)
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            Assert.Fail($"Could not locate {relativePath}.");
            return string.Empty;
        }

        private static string GetKnownEmbeddedMicrosoftSignedDependencyPath()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Microsoft.WindowsAppRuntime.dll");
            Assert.IsTrue(File.Exists(path), $"Expected Microsoft-signed dependency was not found: {path}");
            return path;
        }

        private static string CreateTestArtifactDirectory()
        {
            var path = Path.Combine(
                AppContext.BaseDirectory,
                "MouseWithoutBordersIpcSecurityTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TamperFile(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var offset = stream.Length > 4096 ? 4096 : 0;
            stream.Position = offset;
            var original = stream.ReadByte();
            Assert.AreNotEqual(-1, original);
            stream.Position = offset;
            stream.WriteByte(unchecked((byte)(original ^ 0x5A)));
        }

        private static void CleanupArtifactDirectory(string artifactDirectory)
        {
            if (Directory.Exists(artifactDirectory))
            {
                Directory.Delete(artifactDirectory, recursive: true);
            }
        }

        private static bool HasIntactAuthenticodeSignature(string path)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("HasIntactAuthenticodeSignature", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { path })!;
        }

        private static bool HasTrustedMicrosoftSignature(string path)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("HasTrustedMicrosoftSignature", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { path })!;
        }

        private static bool MeetsSigningPolicy(string ownImagePath, string peerImagePath)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("MeetsSigningPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { ownImagePath, peerImagePath })!;
        }

        private static bool EvaluateSigningPolicy(
            string ownImagePath,
            string peerImagePath,
            Func<string, bool?> hasEmbeddedSignature,
            Func<string, bool> hasTrustedMicrosoftSignature)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("EvaluateSigningPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { ownImagePath, peerImagePath, hasEmbeddedSignature, hasTrustedMicrosoftSignature })!;
        }

        private static bool HasExpectedProductIdentity(string ownImagePath, string peerImagePath, string expectedExeName)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("HasExpectedProductIdentity", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { ownImagePath, peerImagePath, expectedExeName })!;
        }

        private static bool HaveEqualOrNestedDirectories(string firstDirectory, string secondDirectory)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("HaveEqualOrNestedDirectories", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (bool)method!.Invoke(null, new object[] { firstDirectory, secondDirectory })!;
        }

        private static string NormalizeDirectoryPath(string directoryPath)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod("NormalizeDirectoryPath", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (string)method!.Invoke(null, new object[] { directoryPath })!;
        }

        private static string ToExtendedTestPath(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return path;
            }

            return path.StartsWith(@"\\", StringComparison.Ordinal)
                ? string.Concat(@"\\?\UNC\", path.AsSpan(2))
                : string.Concat(@"\\?\", path);
        }

        private static bool TryVerifyPeerExecutableIdentity(
            string peerImagePath,
            string ownImagePath,
            string expectedExeName,
            out string resolvedPeerImagePath,
            out string rejectionReason)
        {
            var method = typeof(NamedPipePeerVerification).GetMethod(
                "TryVerifyPeerExecutableIdentity",
                BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string), typeof(string), typeof(string), typeof(string).MakeByRefType(), typeof(string).MakeByRefType() },
                modifiers: null);
            Assert.IsNotNull(method);
            var arguments = new object[] { peerImagePath, ownImagePath, expectedExeName, string.Empty, string.Empty };
            var accepted = (bool)method!.Invoke(null, arguments)!;
            resolvedPeerImagePath = (string)arguments[3];
            rejectionReason = (string)arguments[4];
            return accepted;
        }

        private static void CreateDirectoryJunction(string junctionPath, string targetPath)
        {
            var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                Arguments = "/d /v:off /c mklink /J \"%PT_JUNCTION_LINK%\" \"%PT_JUNCTION_TARGET%\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.Environment["PT_JUNCTION_LINK"] = junctionPath;
            startInfo.Environment["PT_JUNCTION_TARGET"] = targetPath;

            using var process = Process.Start(startInfo)!;
            using var standardOutput = process.StandardOutput;
            using var standardError = process.StandardError;
            var stdoutTask = standardOutput.ReadToEndAsync();
            var stderrTask = standardError.ReadToEndAsync();
            try
            {
                Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync())
                    .WaitAsync(TimeSpan.FromSeconds(10))
                    .GetAwaiter()
                    .GetResult();
            }
            catch (TimeoutException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }

                Assert.Fail("mklink /J did not complete within timeout.");
            }

            Assert.AreEqual(0, process.ExitCode, $"mklink /J failed: {stdoutTask.Result} {stderrTask.Result}");
        }

        private static void DeleteDirectoryJunction(string junctionPath)
        {
            if (Directory.Exists(junctionPath))
            {
                Directory.Delete(junctionPath, recursive: false);
            }
        }

        private static X509Chain CreateCodeSigningChain(X509Certificate2 root)
        {
            var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(root);
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.3"));
            return chain;
        }

        private static X509Certificate2 CreateRootCertificate(RSA rootKey, int validityDays = 7)
        {
            var request = new CertificateRequest(
                "CN=MWB IPC Test Root",
                rootKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 1, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(validityDays));
        }

        private static X509Certificate2 CreateIntermediateCertificate(X509Certificate2 root, RSA intermediateKey)
        {
            var request = new CertificateRequest(
                "CN=MWB IPC Test Intermediate",
                intermediateKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            // Use the issuer's encoded interval, not a later clock sample that can exceed its expiry.
            using var intermediate = request.Create(root, root.NotBefore.ToUniversalTime(), root.NotAfter.ToUniversalTime(), RandomNumberGenerator.GetBytes(16));
            return intermediate.CopyWithPrivateKey(intermediateKey);
        }

        private static X509Certificate2 CreateCodeSigningLeafCertificate(X509Certificate2 intermediate)
        {
            using var leafKey = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=Microsoft Corporation Unit Test",
                leafKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            var enhancedKeyUsage = new OidCollection
            {
                new Oid("1.3.6.1.5.5.7.3.3"),
            };
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(enhancedKeyUsage, true));

            return request.Create(intermediate, intermediate.NotBefore.ToUniversalTime(), intermediate.NotAfter.ToUniversalTime(), RandomNumberGenerator.GetBytes(16));
        }

        private sealed class DelayedSettingsCommandTarget
        {
            private int _invocationCount;

            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public int InvocationCount => _invocationCount;

            public async Task<string> GenerateNewKey()
            {
                await WaitForRelease();
                return "fixture-generated-key";
            }

            public Task ConnectToMachine(string machineName, string securityKey) => WaitForRelease();

            public Task Reconnect() => WaitForRelease();

            private Task WaitForRelease()
            {
                Interlocked.Increment(ref _invocationCount);
                Entered.TrySetResult();
                return Release.Task;
            }
        }

        private sealed class SettingsCommandTarget
        {
            public ConcurrentQueue<string> Calls { get; } = new();

            public TaskCompletionSource ShutdownReceived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public string MachineName { get; private set; }

            public string SecurityKey { get; private set; }

            public Task<object[]> RequestMachineSocketStateAsync()
            {
                Calls.Enqueue(nameof(RequestMachineSocketStateAsync));
                return Task.FromResult(Array.Empty<object>());
            }

            public Task ConnectToMachine(string machineName, string securityKey)
            {
                MachineName = machineName;
                SecurityKey = securityKey;
                Calls.Enqueue(nameof(ConnectToMachine));
                return Task.CompletedTask;
            }

            public Task<string> GenerateNewKey()
            {
                Calls.Enqueue(nameof(GenerateNewKey));
                return Task.FromResult("fixture-generated-key");
            }

            public Task Reconnect()
            {
                Calls.Enqueue(nameof(Reconnect));
                return Task.CompletedTask;
            }

            public void Shutdown()
            {
                Calls.Enqueue(nameof(Shutdown));
                ShutdownReceived.TrySetResult();
            }
        }

        private sealed class PopulatedSocketStateTarget
        {
            public Task<object[]> RequestMachineSocketStateAsync()
            {
                return Task.FromResult(new object[]
                {
                    new { Name = "PC-ALPHA", Status = 9 },
                    new { Name = "PC-BETA", Status = 4 },
                });
            }
        }
    }
}
