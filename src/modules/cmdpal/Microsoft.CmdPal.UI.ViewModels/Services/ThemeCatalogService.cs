// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using ManagedCommon;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

public sealed class ThemeCatalogService : IThemeCatalogService
{
    private const int MaximumCatalogFileSize = 1024 * 1024;

    private readonly string _filePath;
    private readonly ThemeDefinitionValidator _validator;
    private ThemeCatalog _catalog = new();

    public ThemeCatalogService(IApplicationInfoService appInfoService, ThemeDefinitionValidator validator)
    {
        ArgumentNullException.ThrowIfNull(appInfoService);
        _validator = validator;
        _filePath = Path.Combine(appInfoService.ConfigDirectory, "themes.json");
        Load();
    }

    public ThemeCatalog Catalog => Volatile.Read(ref _catalog);

    public string? LoadError { get; private set; }

    public event EventHandler? CatalogChanged;

    public bool TryGetTheme(string id, out ThemeDefinition? theme)
    {
        theme = Catalog.Themes.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        return theme is not null;
    }

    public bool TrySave(ThemeCatalog catalog, out string? errorMessage)
    {
        var validation = _validator.ValidateCatalog(catalog);
        if (!validation.IsValid)
        {
            errorMessage = validation.FirstError;
            return false;
        }

        var temporaryPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var json = JsonSerializer.SerializeToUtf8Bytes(catalog, JsonSerializationContext.Default.ThemeCatalog);
            if (json.Length > MaximumCatalogFileSize)
            {
                errorMessage = "The theme catalog is too large to save.";
                return false;
            }

            File.WriteAllBytes(temporaryPath, json);

            if (LoadError is not null)
            {
                // A failed load can mean a newer schema. Preserve both originals outside normal backup rotation.
                var recovery = Path.Combine(Path.GetDirectoryName(_filePath)!, $"ThemeRecovery-{Guid.NewGuid():N}");
                Directory.CreateDirectory(recovery);
                foreach (var path in new[] { _filePath, _filePath + ".bak" })
                {
                    if (File.Exists(path))
                    {
                        File.Copy(path, Path.Combine(recovery, Path.GetFileName(path)));
                    }
                }
            }
            else if (File.Exists(_filePath))
            {
                File.Copy(_filePath, _filePath + ".bak", overwrite: true);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
            Interlocked.Exchange(ref _catalog, catalog);
            LoadError = null;
            CatalogChanged?.Invoke(this, EventArgs.Empty);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Theme catalog could not be saved: {ex.Message}";
            Logger.LogError($"Failed to save theme catalog at '{_filePath}'.", ex);
            TryDeleteTemporaryFile(temporaryPath);
            return false;
        }
    }

    private void Load()
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        try
        {
            if (new FileInfo(_filePath).Length > MaximumCatalogFileSize)
            {
                LoadError = "The saved theme catalog is too large and was not loaded.";
                return;
            }

            var json = File.ReadAllText(_filePath);
            var catalog = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.ThemeCatalog);
            if (catalog is null)
            {
                LoadError = "The saved theme catalog is empty or unreadable.";
                return;
            }

            var validation = _validator.ValidateCatalog(catalog);
            if (!validation.IsValid)
            {
                LoadError = validation.FirstError ?? "The saved theme catalog is invalid.";
                return;
            }

            _catalog = catalog;
        }
        catch (Exception ex)
        {
            LoadError = $"The saved theme catalog could not be loaded: {ex.Message}";
            Logger.LogError($"Failed to load theme catalog at '{_filePath}'.", ex);
        }
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Failed to remove temporary theme catalog '{path}': {ex.Message}");
        }
    }
}
