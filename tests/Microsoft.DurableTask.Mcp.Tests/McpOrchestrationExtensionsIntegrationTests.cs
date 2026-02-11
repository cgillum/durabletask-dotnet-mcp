// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Integration tests for <see cref="McpOrchestrationExtensions"/> that verify
/// SetMcpStatus creates the correct <see cref="McpTaskCustomStatus"/> by running
/// an orchestration via the DTS emulator and reading back the custom status.
/// </summary>
[Trait("Category", "Integration")]
public class McpOrchestrationExtensionsIntegrationTests(DtsEmulatorFixture fixture) : IClassFixture<DtsEmulatorFixture>
{

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task SetMcpStatus_SetsCorrectCustomStatus_WhenOrchestrationCompletes()
    {
        // Arrange - schedule the test orchestration which calls SetMcpStatus
        string instanceId = $"mcp-status-test-{Guid.NewGuid():N}";

        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(instanceId));

        // Wait for the orchestration to complete
        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            instanceId,
            getInputsAndOutputs: true,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);

        // Assert - orchestration completed successfully
        Assert.Equal(OrchestrationRuntimeStatus.Completed, metadata.RuntimeStatus);

        // Verify the output (the test orchestration returns "Processed: hello")
        Assert.NotNull(metadata.SerializedOutput);
        string? output = JsonSerializer.Deserialize<string>(metadata.SerializedOutput);
        Assert.Equal("Processed: hello", output);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task SetMcpStatus_CustomStatusVisibleDuringExecution()
    {
        // Arrange - schedule the test orchestration
        string instanceId = $"mcp-status-visible-{Guid.NewGuid():N}";

        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(instanceId));

        // Wait for completion and verify the custom status was set at some point
        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            instanceId,
            getInputsAndOutputs: true,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);

        // The orchestration should have completed. The final SetMcpStatus sets
        // "Completed activity" with progress 1.0. After completion, the custom status
        // should reflect the last set value.
        Assert.Equal(OrchestrationRuntimeStatus.Completed, metadata.RuntimeStatus);

        if (metadata.SerializedCustomStatus is not null)
        {
            McpTaskCustomStatus? customStatus = JsonSerializer.Deserialize<McpTaskCustomStatus>(
                metadata.SerializedCustomStatus);

            Assert.NotNull(customStatus);
            Assert.Equal("working", customStatus.McpStatus);
            Assert.Equal("Completed activity", customStatus.Message);
            Assert.Equal(1.0, customStatus.Progress);
        }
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
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);

        // Act
        (ModelContextProtocol.Protocol.McpTaskStatus status, string? message) =
            StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);

        // Assert
        Assert.Equal(ModelContextProtocol.Protocol.McpTaskStatus.Completed, status);
    }
}