// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp.Tests;

[Trait("Category", "Integration")]
public class DurableTaskMcpTaskStoreIntegrationTests(DtsEmulatorFixture fixture) : IClassFixture<DtsEmulatorFixture>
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
    public async Task GetTaskAsync_ReturnsLiveStatus_AfterOrchestrationStarts()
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

        // Give the orchestration time to start
        await Task.Delay(TimeSpan.FromSeconds(3));

        // Act
        McpTask? retrieved = await store.GetTaskAsync(created.TaskId);

        // Assert
        Assert.NotNull(retrieved);
        Assert.NotNull(retrieved.TaskId);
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

        // Schedule an orchestration that will run long enough for us to cancel
        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(created.TaskId));

        // Act
        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        // Assert
        Assert.Equal(McpTaskStatus.Cancelled, cancelled.Status);

        // Verify the orchestration is terminated in DTS
        await Task.Delay(TimeSpan.FromSeconds(2));
        OrchestrationMetadata? metadata = await fixture.Client.GetInstanceAsync(created.TaskId);
        Assert.NotNull(metadata);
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

        // Schedule an orchestration so DTS has something to list
        await fixture.Client.ScheduleNewOrchestrationInstanceAsync(
            "TestOrchestration",
            new StartOrchestrationOptions(created.TaskId));

        // Give the orchestration time to register
        await Task.Delay(TimeSpan.FromSeconds(2));

        // Act
        ListTasksResult result = await store.ListTasksAsync();

        // Assert
        Assert.NotNull(result);
        Assert.NotNull(result.Tasks);
        Assert.Contains(result.Tasks, t => t.TaskId == created.TaskId);
    }
}