// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Integration tests for <see cref="McpOrchestrationExtensions"/> that verify
/// <see cref="McpOrchestrationExtensions.SetMcpStatus"/> creates the correct
/// <see cref="McpTaskCustomStatus"/> by running orchestrations through the
/// DTS emulator and reading back their custom status and output.
/// </summary>
/// <remarks>
/// Tests run sequentially within the "DtsEmulator" collection to avoid contention
/// on the shared task hub.
/// </remarks>
[Collection("DtsEmulator")]
[Trait("Category", "Integration")]
public class McpOrchestrationExtensionsIntegrationTests(DtsEmulatorFixture fixture)
{
    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task SetMcpStatus_SetsCorrectCustomStatus_WhenOrchestrationCompletes()
    {
        // Arrange — schedule the test orchestration which calls SetMcpStatus
        string instanceId = $"mcp-status-test-{Guid.NewGuid():N}";

        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(instanceId));

        // Wait for the orchestration to complete
        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            instanceId,
            getInputsAndOutputs: true,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Assert — orchestration completed successfully
        Assert.Equal(OrchestrationRuntimeStatus.Completed, metadata.RuntimeStatus);

        // Verify the output (the test orchestration returns "Processed: hello")
        Assert.NotNull(metadata.SerializedOutput);
        string? output = JsonSerializer.Deserialize<string>(metadata.SerializedOutput);
        Assert.Equal("Processed: hello", output);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task SetMcpStatus_CustomStatusVisibleAfterCompletion()
    {
        // Arrange — schedule the test orchestration
        string instanceId = $"mcp-status-visible-{Guid.NewGuid():N}";

        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(instanceId));

        // Wait for completion
        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            instanceId,
            getInputsAndOutputs: true,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Assert — the final SetMcpStatus call sets "Completed activity" with progress 1.0
        Assert.Equal(OrchestrationRuntimeStatus.Completed, metadata.RuntimeStatus);

        Assert.NotNull(metadata.SerializedCustomStatus);
        McpTaskCustomStatus? customStatus = JsonSerializer.Deserialize<McpTaskCustomStatus>(
            metadata.SerializedCustomStatus);

        Assert.NotNull(customStatus);
        Assert.Equal("working", customStatus.McpStatus);
        Assert.Equal("Completed activity", customStatus.Message);
        Assert.Equal(1.0, customStatus.Progress);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task StatusMapping_MapsCompletedOrchestration_ToMcpCompleted()
    {
        // Arrange
        string instanceId = $"mcp-mapping-test-{Guid.NewGuid():N}";

        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(instanceId));

        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            instanceId,
            getInputsAndOutputs: true,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Act
        (ModelContextProtocol.Protocol.McpTaskStatus status, string? message) =
            StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);

        // Assert
        Assert.Equal(ModelContextProtocol.Protocol.McpTaskStatus.Completed, status);
    }
}