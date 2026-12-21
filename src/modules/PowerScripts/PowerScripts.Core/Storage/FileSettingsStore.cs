// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Cryptography;
using System.Text;

namespace PowerScripts.Core.Storage;

/// <summary>
/// The default, file-backed <see cref="ISettingsStore"/>. Each blob key is a file name resolved under
/// a fixed base directory (the module data directory in production), so the on-disk layout is exactly
/// what the module has always written (<c>trust.json</c>, <c>config.json</c>). This is what keeps the
/// current developer/demo experience — including choosing a scripts folder — working unchanged.
///
/// <see cref="ReadBlob"/> treats an unreadable blob as absent for callers that fall back to defaults.
/// Snapshot reads and updates propagate errors other than absence.
/// </summary>
public sealed class FileSettingsStore : ISettingsStore
{
    private readonly string _baseDirectory;

    public FileSettingsStore(string baseDirectory)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? throw new ArgumentException("A base directory is required.", nameof(baseDirectory))
            : baseDirectory;
    }

    /// <summary>Gets the directory blob keys are resolved against.</summary>
    public string BaseDirectory => _baseDirectory;

    public string? ReadBlob(string key)
    {
        var path = ResolvePath(key);
        try
        {
            return ReadCurrent(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? ReadBlobSnapshot(string key) => WithBlobLock(key, ReadCurrent);

    public void WriteBlob(string key, string contents) => UpdateBlob(key, _ => contents);

    public bool UpdateBlob(string key, Func<string?, string?> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return WithBlobLock(key, path =>
        {
            var current = ReadCurrent(path);
            var contents = update(current);
            if (contents is null)
            {
                return false;
            }

            WriteAtomically(path, contents, replaceExisting: current is not null);
            return true;
        });
    }

    private T WithBlobLock<T>(string key, Func<string, T> action)
    {
        var path = Path.GetFullPath(ResolvePath(key));
        var identity = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        var mutexName = "Global\\PowerToys.PowerScripts.Settings." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        using var mutex = new Mutex(false, mutexName);
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
            {
                throw new IOException("PowerScripts settings are busy. Try again.");
            }
        }
        catch (AbandonedMutexException)
        {
            // We own the mutex now; atomic replacement leaves either the old or the new complete blob.
        }

        try
        {
            return action(path);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static string? ReadCurrent(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private void WriteAtomically(string path, string contents, bool replaceExisting)
    {
        Directory.CreateDirectory(_baseDirectory);
        var temporaryPath = Path.Combine(_baseDirectory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporaryPath, contents);
            if (replaceExisting)
            {
                // Unlike an overwriting move, Replace lets readers finish on their open snapshot.
                File.Replace(temporaryPath, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private string ResolvePath(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("A blob key is required.", nameof(key));
        }

        return Path.Combine(_baseDirectory, key);
    }
}
