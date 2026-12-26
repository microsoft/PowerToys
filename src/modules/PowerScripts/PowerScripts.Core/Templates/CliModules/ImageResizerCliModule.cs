// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using static PowerScripts.Core.Templates.CliRecipeBuilder;

namespace PowerScripts.Core.Templates.CliModules;

internal sealed class ImageResizerCliModule : PowerShellCliModule
{
    public override string Id => "image-resizer";

    public override string Name => "Image Resizer";

    public override string IconName => "ImageResizer";

    public override string Executable => @"WinUI3Apps\PowerToys.ImageResizerCLI.exe";

    public override int Order => 50;

    public override IReadOnlyList<PowerShellCliTemplate> CreateRecipes() =>
    [
        Describe(
            Query(
                "image-resizer-config",
                "Image Resizer: inspect saved configuration",
                "Read saved presets and resize/encoding defaults; does not resize or replace files.",
                "none",
                CliArgument.Literal("--show-config")),
            "--show-config"),
    ];
}
