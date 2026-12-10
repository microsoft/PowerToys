// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// The XAML application behind the {{prompt}} window. It runs on <see cref="PromptHost"/>'s thread
/// and shows nothing of its own; the engine itself is not a XAML app.
/// </summary>
public partial class PromptApp : Application
{
    public PromptApp()
    {
        PowerToysLanguage.Apply();

        // The prompt thread stays up between prompts, because Application.Start can't run twice in
        // one process. Without this, closing the first prompt window would end it.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;

        InitializeComponent();
    }
}
