// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Integration tests for <see cref="DurableTaskMcpTaskStore"/> against the DTS emulator.
/// </summary>
/// <remarks>
/// Tests run sequentially within the "DtsEmulator" collection to avoid contention
/// on the shared task hub.
/// </remarks>
[Collection("DtsEmulator")]
[Trait("Category", "Integration")]
public class DurableTaskMcpTaskStoreIntegrationTests(DtsEmulatorFixture fixture)
{
    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task CreateTaskAsync_ReturnsWorkingStatus()
    {
        // Arrange
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = new(
            fixture.Client,
            Options.Create(options));

        McpTaskMetadata taskParams = new();
        RequestId requestId = new(1);
        JsonRpcRequest request = new() { Method = "tools/call" };

        // Act
        McpTask task = await store.CreateTaskAsync(taskParams, requestId, request);

        // Assert
        Assert.NotNull(task);
        Assert.NotNull(task.TaskId);
        Assert.Equal(McpTaskStatus.Working, task.Status);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task GetTaskAsync_ReturnsLiveStatus_AfterOrchestrationCompletes()
    {
        // Arrange
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = new(
            fixture.Client,
            Options.Create(options));

        McpTaskMetadata taskParams = new();
        RequestId requestId = new(2);
        JsonRpcRequest request = new() { Method = "tools/call" };

        McpTask created = await store.CreateTaskAsync(taskParams, requestId, request);

        // Schedule an orchestration with the same ID as the task
        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(created.TaskId));

        // Wait for the orchestration to complete so the status is deterministic
        await fixture.Client.WaitForInstanceCompletionAsync(
            created.TaskId,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Act
        McpTask? retrieved = await store.GetTaskAsync(created.TaskId);

        // Assert — should reflect the completed orchestration status from DTS
        Assert.NotNull(retrieved);
        Assert.Equal(created.TaskId, retrieved.TaskId);
        Assert.Equal(McpTaskStatus.Completed, retrieved.Status);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task CancelTaskAsync_TerminatesOrchestration()
    {
        // Arrange
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = new(
            fixture.Client,
            Options.Create(options));

        McpTaskMetadata taskParams = new();
        RequestId requestId = new(3);
        JsonRpcRequest request = new() { Method = "tools/call" };

        McpTask created = await store.CreateTaskAsync(taskParams, requestId, request);

        // Schedule the long-running orchestration so it stays in Running state
        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "SlowOrchestration",
            new StartOrchestrationOptions(created.TaskId));

        // Wait for it to be running before cancelling
        await fixture.Client.WaitForInstanceStartAsync(
            created.TaskId,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Act
        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        // Assert — store reports cancelled immediately
        Assert.Equal(McpTaskStatus.Cancelled, cancelled.Status);

        // Verify the orchestration is terminated in DTS
        OrchestrationMetadata metadata = await fixture.Client.WaitForInstanceCompletionAsync(
            created.TaskId,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        Assert.Equal(OrchestrationRuntimeStatus.Terminated, metadata.RuntimeStatus);
    }

    [SkipIfNoEmulator]
    [Trait("Category", "Integration")]
    public async Task ListTasksAsync_ReturnsInstancesFromDts()
    {
        // Arrange
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = new(
            fixture.Client,
            Options.Create(options));

        McpTaskMetadata taskParams = new();
        RequestId requestId = new(4);
        JsonRpcRequest request = new() { Method = "tools/call" };

        McpTask created = await store.CreateTaskAsync(taskParams, requestId, request);

        // Schedule an orchestration and wait for it to complete
        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(created.TaskId));

        await fixture.Client.WaitForInstanceCompletionAsync(
            created.TaskId,
            cancellation: new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        // Act
        ListTasksResult result = await store.ListTasksAsync();

        // Assert
        Assert.NotNull(result);
        Assert.NotNull(result.Tasks);
        Assert.Contains(result.Tasks, t => t.TaskId == created.TaskId);
    }
}