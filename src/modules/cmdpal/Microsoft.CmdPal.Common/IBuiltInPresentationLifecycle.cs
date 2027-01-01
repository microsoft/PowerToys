// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.CmdPal.Common;

/// <summary>Optional notifications for built-in pages. Each presentation has its own ID.</summary>
/// <remarks>Repeated notifications for the same ID and an end without a matching start must be safe.</remarks>
public interface IBuiltInPresentationLifecycle
{
    void OnPresentationStarted(Guid presentationId);

    void OnPresentationEnded(Guid presentationId);
}
