// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Defines the "DtsEmulator" test collection. All integration test classes in this
/// collection share a single <see cref="DtsEmulatorFixture"/> instance and run
/// sequentially to avoid contention on the shared DTS task hub.
/// </summary>
[CollectionDefinition("DtsEmulator")]
public sealed class DtsEmulatorCollection : ICollectionFixture<DtsEmulatorFixture>
{
}