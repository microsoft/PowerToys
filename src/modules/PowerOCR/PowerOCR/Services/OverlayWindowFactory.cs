// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using PowerOCR.Models;
using PowerOCR.ViewModels;

namespace PowerOCR.Services;

internal sealed class OverlayWindowFactory : IOverlayWindowFactory
{
    public OCROverlay Create(DisplayCapture capture, OverlaySessionViewModel viewModel, IOverlayManager manager)
    {
        return new OCROverlay(capture, viewModel, manager);
    }
}
