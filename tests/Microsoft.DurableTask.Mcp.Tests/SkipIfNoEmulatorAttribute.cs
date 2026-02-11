// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// A custom xUnit Fact attribute that skips the test if the DTS emulator is not available.
/// </summary>
public sealed class SkipIfNoEmulatorAttribute : FactAttribute
{
    public SkipIfNoEmulatorAttribute()
    {
        if (!DtsEmulatorFixture.IsAvailable)
        {
            this.Skip = "DTS emulator is not available at http://localhost:8080";
        }
    }
}