// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

internal sealed class ThemePackageService(ThemeDefinitionValidator validator)
{
    internal const int MaximumPackageBytes = 64 * 1024;

    // Keep the portable format strict without changing how local settings or the catalog are read.
    private static readonly JsonSerializationContext PackageContext = new(new JsonSerializerOptions(JsonSerializationContext.Default.Options)
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        MaxDepth = 16,
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    });

    public async Task<ThemeDefinition> ReadAsync(string path)
    {
        ValidateExtension(path);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        var bytes = CreatePackageBuffer(file);
        await file.ReadExactlyAsync(bytes).ConfigureAwait(false);
        return Parse(bytes);
    }

    public ThemeDefinition ReadWindows98Theme()
    {
        using var stream = typeof(ThemePackageService).Assembly.GetManifestResourceStream("Assets.Themes.Windows98.cmdpaltheme")
            ?? throw new InvalidDataException("The Windows 98 theme package is missing.");
        var bytes = CreatePackageBuffer(stream);
        stream.ReadExactly(bytes);
        return Parse(bytes);
    }

    private static byte[] CreatePackageBuffer(Stream stream)
    {
        var length = stream.Length;
        if (length is <= 0 or > MaximumPackageBytes)
        {
            throw new InvalidDataException("Invalid theme package size.");
        }

        return new byte[(int)length];
    }

    private ThemeDefinition Parse(ReadOnlySpan<byte> bytes)
    {
        ThemePackage? package;
        try
        {
            package = JsonSerializer.Deserialize(bytes, PackageContext.ThemePackage);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid theme package JSON.", ex);
        }

        if (package is not { Format: ThemePackage.FormatName, FormatVersion: ThemePackage.CurrentVersion })
        {
            throw new InvalidDataException("Unrecognized theme package format or version.");
        }

        ValidateTheme(package.Theme);
        return package.Theme;
    }

    public async Task WriteAsync(string path, ThemeDefinition theme)
    {
        ValidateExtension(path);
        ValidateTheme(theme);
        var package = new ThemePackage
        {
            Format = ThemePackage.FormatName,
            FormatVersion = ThemePackage.CurrentVersion,
            Theme = theme,
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(package, PackageContext.ThemePackage);
        if (bytes.Length > MaximumPackageBytes)
        {
            throw new InvalidDataException("Theme package is too large.");
        }

        // Only replace the chosen file once the complete package has been written.
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temporaryPath = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, bytes).ConfigureAwait(false);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static void ValidateExtension(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ThemePackage.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Invalid theme package file extension.");
        }
    }

    private void ValidateTheme(ThemeDefinition theme)
    {
        if (theme?.Metadata is null || !validator.ValidateTheme(theme).IsValid ||
            theme.Name.Length > ThemeDefinitionValidator.MaximumNameLength || theme.Name.Any(char.IsControl))
        {
            throw new InvalidDataException("Invalid packaged theme or metadata.");
        }
    }
}
