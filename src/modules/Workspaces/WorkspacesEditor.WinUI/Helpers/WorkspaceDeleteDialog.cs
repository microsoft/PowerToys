// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WorkspacesEditor.Helpers
{
    internal static class WorkspaceDeleteDialog
    {
        private static readonly ModalDialogCoordinator Coordinator = new();

        internal static bool IsDialogOpen => Coordinator.IsDialogOpen;

        internal static WorkspaceDeleteDialogOptions CreateOptions(Func<string, string> getString)
        {
            return new WorkspaceDeleteDialogOptions(
                Title: GetResourceOrDefault(getString, "Are_You_Sure", "Are you sure?"),
                Content: GetResourceOrDefault(getString, "Are_You_Sure_Description", "Are you sure you want to delete this Workspace?"),
                PrimaryButtonText: GetResourceOrDefault(getString, "Delete", "Delete"),
                CloseButtonText: GetResourceOrDefault(getString, "Cancel", "Cancel"),
                DefaultButton: ContentDialogButton.Close);
        }

        internal static async Task<bool> ConfirmDeleteAsync(FrameworkElement host)
        {
            var result = await Coordinator.TryShowAsync(
                dialogName: "DeleteWorkspaceConfirmationDialog",
                canShow: host != null && host.IsLoaded && host.XamlRoot != null,
                showDialogAsync: () =>
                {
                    var options = CreateOptions(key => ResourceLoaderInstance.ResourceLoader?.GetString(key));
                    var dialog = new ContentDialog
                    {
                        Title = options.Title,
                        Content = options.Content,
                        PrimaryButtonText = options.PrimaryButtonText,
                        CloseButtonText = options.CloseButtonText,
                        DefaultButton = options.DefaultButton,
                        RequestedTheme = host.ActualTheme,
                        XamlRoot = host.XamlRoot,
                    };

                    return dialog.ShowAsync().AsTask();
                },
                logError: (message, ex) => Logger.LogError(message, ex));

            return result == ContentDialogResult.Primary;
        }

        private static string GetResourceOrDefault(Func<string, string> getString, string key, string fallback)
        {
            string value = getString?.Invoke(key);
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
    }
}
