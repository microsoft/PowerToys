/*
 * Copyright (c) Microsoft Corporation
 * The Microsoft Corporation licenses this file to you under the MIT license.
 * See the LICENSE file in the project root for more information.
 */

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using PowerOCR.Core.Ocr;
using Windows.Management.Deployment;

namespace PowerOCR.Services;

/// <summary>
/// Copies the OneOCR binaries from the installed Snipping Tool package to the
/// per-user PowerToys data directory. The binaries are not bundled with PowerToys.
/// </summary>
public sealed partial class OneOcrEngineInstaller : IOneOcrEngineProvider, IDisposable
{
    private const string PackageName = "Microsoft.ScreenSketch";
    private const string BackupDirectoryPrefix = "OneOCR-backup-";
    private const string StagingDirectoryPrefix = "OneOCR-staging-";
    private const string InvalidDirectoryPrefix = "OneOCR-invalid-";

    private static readonly string[] RequiredFiles =
    {
        "oneocr.dll",
        "oneocr.onemodel",
        "onnxruntime.dll",
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly string _engineDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft",
        "PowerToys",
        "PowerOCR",
        "OneOCR");

    private bool _attempted;
    private bool _available;

    public async Task<bool> EnsureAvailableAsync(CancellationToken cancellationToken)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            Logger.LogWarning("OneOCR installation skipped: the current process is not x64.");
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await Task.Run(
                () => EnsureAvailableCore(cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool EnsureAvailableCore(CancellationToken cancellationToken)
    {
        if (_attempted)
        {
            return _available;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            string parentDirectory = Path.GetDirectoryName(_engineDirectory)!;
            Directory.CreateDirectory(parentDirectory);

            RecoverPreviousEngine(parentDirectory);

            string? sourceDirectory = FindSourceDirectory(out string? packageVersion);

            if (sourceDirectory is null || packageVersion is null)
            {
                Logger.LogWarning(
                    "Snipping Tool package or its OneOCR binaries were not found. " +
                    "The existing OneOCR installation will be preserved if valid.");

                _available = HasValidEngine(_engineDirectory);
                _attempted = true;
                return _available;
            }

            string versionFile = Path.Combine(_engineDirectory, ".package-version");
            bool versionMatches =
                File.Exists(versionFile)
                && string.Equals(
                    File.ReadAllText(versionFile).Trim(),
                    packageVersion,
                    StringComparison.Ordinal);

            if (versionMatches && HasValidEngine(_engineDirectory))
            {
                _available = true;
                _attempted = true;
                return true;
            }

            cancellationToken.ThrowIfCancellationRequested();

            string stagingDirectory = Path.Combine(
                parentDirectory,
                StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));

            string backupDirectory = Path.Combine(
                parentDirectory,
                BackupDirectoryPrefix + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(stagingDirectory);

                foreach (string fileName in RequiredFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string sourceFile = Path.Combine(sourceDirectory, fileName);
                    string destinationFile = Path.Combine(stagingDirectory, fileName);
                    File.Copy(sourceFile, destinationFile, overwrite: false);
                }

                File.WriteAllText(
                    Path.Combine(stagingDirectory, ".package-version"),
                    packageVersion);

                if (!HasValidEngine(stagingDirectory))
                {
                    throw new InvalidOperationException(
                        "The staged OneOCR engine is incomplete.");
                }

                cancellationToken.ThrowIfCancellationRequested();

                bool hadPreviousEngine = HasValidEngine(_engineDirectory);

                if (Directory.Exists(_engineDirectory))
                {
                    if (hadPreviousEngine)
                    {
                        Directory.Move(_engineDirectory, backupDirectory);
                    }
                    else
                    {
                        string invalidDirectory = Path.Combine(
                            parentDirectory,
                            InvalidDirectoryPrefix + Guid.NewGuid().ToString("N"));

                        Directory.Move(_engineDirectory, invalidDirectory);

                        Logger.LogWarning(
                            $"The existing OneOCR directory was invalid and was preserved at: {invalidDirectory}");
                    }
                }

                bool stagingInstalled = false;

                try
                {
                    Directory.Move(stagingDirectory, _engineDirectory);
                    stagingInstalled = true;

                    if (!HasValidEngine(_engineDirectory))
                    {
                        throw new InvalidOperationException(
                            "The installed OneOCR engine failed its file integrity check.");
                    }
                }
                catch (Exception installationException)
                {
                    if (stagingInstalled && Directory.Exists(_engineDirectory))
                    {
                        string failedDirectory = Path.Combine(
                            parentDirectory,
                            InvalidDirectoryPrefix + Guid.NewGuid().ToString("N"));

                        try
                        {
                            Directory.Move(_engineDirectory, failedDirectory);
                        }
                        catch (Exception preservationException)
                        {
                            Logger.LogWarning(
                                $"Could not preserve the failed OneOCR installation: {preservationException}");
                        }
                    }

                    if (hadPreviousEngine
                        && !Directory.Exists(_engineDirectory)
                        && Directory.Exists(backupDirectory))
                    {
                        try
                        {
                            Directory.Move(backupDirectory, _engineDirectory);
                        }
                        catch (Exception rollbackException)
                        {
                            Logger.LogError(
                                "Could not restore the previous OneOCR engine after installation failed.",
                                rollbackException);

                            throw new AggregateException(
                                "OneOCR installation failed and rollback was unsuccessful.",
                                installationException,
                                rollbackException);
                        }
                    }

                    throw;
                }

                KeepLatestValidBackup(parentDirectory);

                Logger.LogInfo(
                    $"OneOCR engine prepared from Snipping Tool version {packageVersion}.");

                _available = true;
                _attempted = true;
                return true;
            }
            finally
            {
                if (Directory.Exists(stagingDirectory))
                {
                    Directory.Delete(stagingDirectory, recursive: true);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Logger.LogError("OneOCR engine preparation failed.", exception);

            _available = HasValidEngine(_engineDirectory);
            _attempted = true;
            return _available;
        }
    }

    private void RecoverPreviousEngine(string parentDirectory)
    {
        if (HasValidEngine(_engineDirectory))
        {
            return;
        }

        if (Directory.Exists(_engineDirectory))
        {
            string invalidDirectory = Path.Combine(
                parentDirectory,
                InvalidDirectoryPrefix + Guid.NewGuid().ToString("N"));

            Directory.Move(_engineDirectory, invalidDirectory);

            Logger.LogWarning(
                $"The current OneOCR directory is invalid and was preserved at: {invalidDirectory}");
        }

        string[] backupDirectories = Directory
            .EnumerateDirectories(parentDirectory, BackupDirectoryPrefix + "*")
            .Where(HasValidEngine)
            .OrderByDescending(GetBackupTimestamp)
            .ToArray();

        foreach (string backupDirectory in backupDirectories)
        {
            try
            {
                Directory.Move(backupDirectory, _engineDirectory);

                if (HasValidEngine(_engineDirectory))
                {
                    Logger.LogWarning(
                        $"Restored the previous OneOCR engine from backup: {backupDirectory}");
                    return;
                }

                Logger.LogError(
                    $"The restored OneOCR backup is invalid: {backupDirectory}");

                string failedDirectory = Path.Combine(
                    parentDirectory,
                    InvalidDirectoryPrefix + Guid.NewGuid().ToString("N"));

                if (Directory.Exists(_engineDirectory))
                {
                    Directory.Move(_engineDirectory, failedDirectory);
                }
            }
            catch (Exception exception)
            {
                Logger.LogError(
                    $"Could not restore OneOCR backup: {backupDirectory}",
                    exception);
            }
        }
    }

    private static void KeepLatestValidBackup(string parentDirectory)
    {
        string[] validBackups = Directory
            .EnumerateDirectories(parentDirectory, BackupDirectoryPrefix + "*")
            .Where(HasValidEngine)
            .OrderByDescending(GetBackupTimestamp)
            .ToArray();

        foreach (string oldBackup in validBackups.Skip(1))
        {
            try
            {
                Directory.Delete(oldBackup, recursive: true);
            }
            catch (Exception exception)
            {
                Logger.LogWarning(
                    $"Could not remove an older OneOCR backup: {exception}");
            }
        }
    }

    private static long GetBackupTimestamp(string directory)
    {
        string directoryName = Path.GetFileName(directory);
        string timestamp = directoryName.Substring(BackupDirectoryPrefix.Length)
            .Split('-')[0];

        return long.TryParse(
            timestamp,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out long ticks)
            ? ticks
            : Directory.GetLastWriteTimeUtc(directory).Ticks;
    }

    private static string? FindSourceDirectory(out string? packageVersion)
    {
        packageVersion = null;

        try
        {
            PackageManager packageManager = new();
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            string? userSid = identity.User?.Value;

            if (string.IsNullOrWhiteSpace(userSid))
            {
                Logger.LogWarning("Could not determine the current user's SID.");
                return null;
            }

            Logger.LogInfo(
                $"Searching for {PackageName} package for user SID: {userSid}.");

            var package = packageManager
                .FindPackagesForUser(userSid)
                .FirstOrDefault(item =>
                    string.Equals(
                        item.Id.Name,
                        PackageName,
                        StringComparison.OrdinalIgnoreCase));

            if (package is null)
            {
                Logger.LogWarning(
                    $"Package {PackageName} was not found for the current user.");
                return null;
            }

            packageVersion = package.Id.Version.ToString();

            string directory = Path.Combine(
                package.InstalledLocation.Path,
                "SnippingTool");

            Logger.LogInfo(
                $"Found {PackageName}, version {packageVersion}. " +
                $"Snipping Tool directory: {directory}");

            if (!HasValidEngine(directory))
            {
                Logger.LogWarning(
                    $"Snipping Tool package was found, but required OneOCR files are missing: {directory}");
                return null;
            }

            return directory;
        }
        catch (Exception exception)
        {
            Logger.LogError("Could not locate Snipping Tool package.", exception);

            return null;
        }
    }

    private static bool HasValidEngine(string directory)
    {
        return RequiredFiles.All(file =>
        {
            string path = Path.Combine(directory, file);
            return File.Exists(path) && new FileInfo(path).Length > 0;
        });
    }

    public void Dispose()
    {
        _gate.Dispose();
    }
}
