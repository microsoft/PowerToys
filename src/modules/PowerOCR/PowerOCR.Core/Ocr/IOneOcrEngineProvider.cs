/*
 * Copyright (c) Microsoft Corporation
 * The Microsoft Corporation licenses this file to you under the MIT license.
 * See the LICENSE file in the project root for more information.
 */

namespace PowerOCR.Core.Ocr;

/// <summary>
/// Makes the OneOCR engine available before the first recognition attempt.
/// </summary>
public interface IOneOcrEngineProvider
{
    Task<bool> EnsureAvailableAsync(CancellationToken cancellationToken);
}
