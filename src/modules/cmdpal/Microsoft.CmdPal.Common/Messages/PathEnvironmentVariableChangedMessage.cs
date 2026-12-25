// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Common.Messages;

/// <summary>
/// Sent on a background thread after the Command Palette process PATH has been updated.
/// </summary>
public sealed partial record PathEnvironmentVariableChangedMessage;
