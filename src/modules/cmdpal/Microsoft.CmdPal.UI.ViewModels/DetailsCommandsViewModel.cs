// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class DetailsCommandsViewModel(IDetailsElement detailsElement, WeakReference<IPageContext> context)
    : DetailsElementViewModel(detailsElement, context)
{
    public List<CommandViewModel> Commands { get; private set; } = [];

    public bool HasCommands => Commands.Count > 0;

    private readonly ExtensionObject<IDetailsCommands> _dataModel = new(detailsElement.Data as IDetailsCommands);

    public override void InitializeProperties()
    {
        base.InitializeProperties();
        var model = _dataModel.Unsafe;
        if (model is null)
        {
            return;
        }

        var commands = new List<CommandViewModel>();
        var toRelease = commands;
        try
        {
            foreach (var command in model.Commands ?? [])
            {
                var vm = ShareFallbackContext(new CommandViewModel(command, PageContext));

                // An extension can register the handler and then throw during initialization.
                commands.Add(vm);
                vm.InitializeProperties();
            }

            toRelease = Commands;
            Commands = commands;
            UpdateProperty(nameof(HasCommands), nameof(Commands));
        }
        finally
        {
            CleanupCommands(toRelease);
        }
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();
        CleanupCommands(Commands);
    }

    private static void CleanupCommands(IEnumerable<CommandViewModel> commands)
    {
        foreach (var command in commands)
        {
            command.SafeCleanup();
        }
    }
}
