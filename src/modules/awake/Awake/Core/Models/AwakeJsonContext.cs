// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Awake.Core.Native.Powrprof;

namespace Awake.Core.Models;

[JsonSourceGenerationOptions(IncludeFields = true)]
[JsonSerializable(typeof(AwakeSettings))]
[JsonSerializable(typeof(SystemPowerCapabilities))]
internal sealed partial class AwakeJsonContext : JsonSerializerContext
{
}
