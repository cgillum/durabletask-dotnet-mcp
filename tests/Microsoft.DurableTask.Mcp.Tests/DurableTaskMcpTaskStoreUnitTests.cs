// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Unit tests for <see cref="DurableTaskMcpTaskStore"/> that use a mock
/// <see cref="DurableTaskClient"/> and do not require the DTS emulator.
/// </summary>
public class DurableTaskMcpTaskStoreUnitTests
{
    static DurableTaskMcpTaskStore CreateStore(
        MockDurableTaskClient? client = null,
        DurableTaskMcpOptions? options = null)
    {
        return new DurableTaskMcpTaskStore(
            client ?? new MockDurableTaskClient(),
            Options.Create(options ?? new DurableTaskMcpOptions()));
    }

    static (McpTaskMetadata Params, RequestId RequestId, JsonRpcRequest Request) DefaultRequest()
    {
        return (new McpTaskMetadata(), new RequestId(1), new JsonRpcRequest { Method = "tools/call" });
    }

    // ── CreateTaskAsync ──────────────────────────────────────────────

    [Fact]
    public async Task CreateTaskAsync_ReturnsWorkingTask()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask task = await store.CreateTaskAsync(p, rid, req);

        Assert.NotNull(task.TaskId);
        Assert.Equal(McpTaskStatus.Working, task.Status);
    }

    [Fact]
    public async Task CreateTaskAsync_GeneratesUniqueIds()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask task1 = await store.CreateTaskAsync(p, rid, req);
        McpTask task2 = await store.CreateTaskAsync(p, rid, req);

        Assert.NotEqual(task1.TaskId, task2.TaskId);
    }

    // ── TTL Capping ──────────────────────────────────────────────────

    [Fact]
    public async Task CreateTaskAsync_ClientTtl_RespectedWhenUnderMax()
    {
        DurableTaskMcpOptions options = new() { MaxTtl = TimeSpan.FromHours(2) };
        using DurableTaskMcpTaskStore store = CreateStore(options: options);

        McpTaskMetadata taskParams = new() { TimeToLive = TimeSpan.FromMinutes(30) };
        McpTask task = await store.CreateTaskAsync(
            taskParams, new RequestId(1), new JsonRpcRequest { Method = "tools/call" });

        Assert.Equal(TimeSpan.FromMinutes(30), task.TimeToLive);
    }

    [Fact]
    public async Task CreateTaskAsync_ClientTtl_CappedToMax()
    {
        DurableTaskMcpOptions options = new() { MaxTtl = TimeSpan.FromHours(1) };
        using DurableTaskMcpTaskStore store = CreateStore(options: options);

        McpTaskMetadata taskParams = new() { TimeToLive = TimeSpan.FromHours(48) };
        McpTask task = await store.CreateTaskAsync(
            taskParams, new RequestId(1), new JsonRpcRequest { Method = "tools/call" });

        Assert.Equal(TimeSpan.FromHours(1), task.TimeToLive);
    }

    [Fact]
    public async Task CreateTaskAsync_DefaultTtl_UsedWhenClientOmitsTtl()
    {
        DurableTaskMcpOptions options = new() { DefaultTtl = TimeSpan.FromMinutes(15) };
        using DurableTaskMcpTaskStore store = CreateStore(options: options);

        McpTaskMetadata taskParams = new();
        McpTask task = await store.CreateTaskAsync(
            taskParams, new RequestId(1), new JsonRpcRequest { Method = "tools/call" });

        Assert.Equal(TimeSpan.FromMinutes(15), task.TimeToLive);
    }

    // ── GetTaskAsync ─────────────────────────────────────────────────

    [Fact]
    public async Task GetTaskAsync_ReturnsNull_WhenTaskNotFound()
    {
        using DurableTaskMcpTaskStore store = CreateStore();

        McpTask? result = await store.GetTaskAsync("nonexistent");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsNull_WhenSessionMismatch()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(
            p, rid, req, sessionId: "session-a");

        McpTask? result = await store.GetTaskAsync(created.TaskId, sessionId: "session-b");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsTask_WhenSessionMatches()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(
            p, rid, req, sessionId: "session-a");

        McpTask? result = await store.GetTaskAsync(created.TaskId, sessionId: "session-a");

        Assert.NotNull(result);
        Assert.Equal(created.TaskId, result.TaskId);
    }

    [Fact]
    public async Task GetTaskAsync_QueriesBackendForLiveStatus()
    {
        MockDurableTaskClient mockClient = new();
        mockClient.SetInstance("test-id", OrchestrationRuntimeStatus.Completed);
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Completed);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.NotNull(result);
        Assert.Equal(McpTaskStatus.Completed, result.Status);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsCachedStatus_WhenBackendQueryDisabled()
    {
        MockDurableTaskClient mockClient = new();
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = false };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Completed);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.NotNull(result);
        Assert.Equal(McpTaskStatus.Working, result.Status);
    }

    [Fact]
    public async Task GetTaskAsync_FallsBackToCached_WhenBackendThrows()
    {
        MockDurableTaskClient mockClient = new() { GetInstanceShouldThrow = true };
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.NotNull(result);
        Assert.Equal(McpTaskStatus.Working, result.Status);
    }

    // ── StoreTaskResultAsync ─────────────────────────────────────────

    [Fact]
    public async Task StoreTaskResultAsync_StoresResultSuccessfully()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        JsonElement result = JsonDocument.Parse("""{"output":"done"}""").RootElement.Clone();

        McpTask updated = await store.StoreTaskResultAsync(
            created.TaskId, McpTaskStatus.Completed, result);

        Assert.Equal(McpTaskStatus.Completed, updated.Status);
    }

    [Fact]
    public async Task StoreTaskResultAsync_ReturnsGracefully_WhenAlreadyTerminal()
    {
        MockDurableTaskClient mockClient = new();
        DurableTaskMcpOptions options = new() { QueryBackendForStatus = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Completed);

        // GetTaskAsync will update the entry to Completed via backend query
        await store.GetTaskAsync(created.TaskId);

        // StoreTaskResultAsync should not throw when already terminal
        JsonElement result = JsonDocument.Parse("""{"output":"done"}""").RootElement.Clone();
        McpTask stored = await store.StoreTaskResultAsync(
            created.TaskId, McpTaskStatus.Completed, result);

        Assert.Equal(McpTaskStatus.Completed, stored.Status);
    }

    [Fact]
    public async Task StoreTaskResultAsync_Throws_WhenTaskNotFound()
    {
        using DurableTaskMcpTaskStore store = CreateStore();

        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.StoreTaskResultAsync("nonexistent", McpTaskStatus.Completed, result));
    }

    [Fact]
    public async Task StoreTaskResultAsync_Throws_WhenStatusNotTerminal()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.StoreTaskResultAsync(
                created.TaskId, McpTaskStatus.Working, result));
    }

    // ── CancelTaskAsync ──────────────────────────────────────────────

    [Fact]
    public async Task CancelTaskAsync_SetsStatusToCancelled()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        Assert.Equal(McpTaskStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task CancelTaskAsync_NoOp_WhenAlreadyTerminal()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();
        await store.StoreTaskResultAsync(created.TaskId, McpTaskStatus.Completed, result);

        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        // Should stay Completed, not become Cancelled
        Assert.Equal(McpTaskStatus.Completed, cancelled.Status);
    }

    [Fact]
    public async Task CancelTaskAsync_Throws_WhenTaskNotFound()
    {
        using DurableTaskMcpTaskStore store = CreateStore();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CancelTaskAsync("nonexistent"));
    }

    // ── UpdateTaskStatusAsync ────────────────────────────────────────

    [Fact]
    public async Task UpdateTaskStatusAsync_UpdatesStatus()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        McpTask updated = await store.UpdateTaskStatusAsync(
            created.TaskId, McpTaskStatus.InputRequired, "Need input");

        Assert.Equal(McpTaskStatus.InputRequired, updated.Status);
        Assert.Equal("Need input", updated.StatusMessage);
    }

    // ── ListTasksAsync ───────────────────────────────────────────────

    [Fact]
    public async Task ListTasksAsync_FallsBackToInMemory_WhenBackendThrows()
    {
        MockDurableTaskClient mockClient = new() { GetAllInstancesShouldThrow = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        ListTasksResult result = await store.ListTasksAsync();

        Assert.NotNull(result.Tasks);
        Assert.Contains(result.Tasks, t => t.TaskId == created.TaskId);
    }

    // ── Session Isolation ────────────────────────────────────────────

    [Fact]
    public async Task StoreTaskResultAsync_Throws_WhenSessionMismatch()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(
            p, rid, req, sessionId: "session-a");
        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.StoreTaskResultAsync(
                created.TaskId, McpTaskStatus.Completed, result, sessionId: "session-b"));
    }

    [Fact]
    public async Task CancelTaskAsync_Throws_WhenSessionMismatch()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(
            p, rid, req, sessionId: "session-a");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CancelTaskAsync(created.TaskId, sessionId: "session-b"));
    }

    // ── PollInterval ─────────────────────────────────────────────────

    [Fact]
    public async Task CreateTaskAsync_PollInterval_CopiedFromOptions()
    {
        DurableTaskMcpOptions options = new() { PollInterval = TimeSpan.FromSeconds(5) };
        using DurableTaskMcpTaskStore store = CreateStore(options: options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask task = await store.CreateTaskAsync(p, rid, req);

        Assert.Equal(TimeSpan.FromSeconds(5), task.PollInterval);
    }

    // ── Mock DurableTaskClient ───────────────────────────────────────

    /// <summary>
    /// Minimal <see cref="DurableTaskClient"/> subclass for unit testing.
    /// Only the methods used by <see cref="DurableTaskMcpTaskStore"/> are
    /// implemented; everything else throws <see cref="NotImplementedException"/>.
    /// </summary>
    sealed class MockDurableTaskClient : DurableTaskClient
    {
        readonly Dictionary<string, OrchestrationMetadata> instances = [];

        public MockDurableTaskClient() : base("mock") { }

        public bool GetInstanceShouldThrow { get; set; }

        public bool GetAllInstancesShouldThrow { get; set; }

        public void SetInstance(
            string instanceId,
            OrchestrationRuntimeStatus status,
            string? customStatus = null,
            string? output = null)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            this.instances[instanceId] = new OrchestrationMetadata(
                "TestOrchestration", instanceId)
            {
                RuntimeStatus = status,
                CreatedAt = now,
                LastUpdatedAt = now,
                SerializedCustomStatus = customStatus,
                SerializedOutput = output,
            };
        }

        public override Task<string> ScheduleNewOrchestrationInstanceAsync(
            TaskName orchestratorName,
            object? input = null,
            StartOrchestrationOptions? options = null,
            CancellationToken cancellation = default)
            => Task.FromResult(options?.InstanceId ?? Guid.NewGuid().ToString());

        public override Task RaiseEventAsync(
            string instanceId,
            string eventName,
            object? eventPayload = null,
            CancellationToken cancellation = default)
            => Task.CompletedTask;

        public override Task<OrchestrationMetadata> WaitForInstanceStartAsync(
            string instanceId,
            bool getInputsAndOutputs = false,
            CancellationToken cancellation = default)
            => throw new NotImplementedException();

        public override Task<OrchestrationMetadata> WaitForInstanceCompletionAsync(
            string instanceId,
            bool getInputsAndOutputs = false,
            CancellationToken cancellation = default)
        {
            if (this.instances.TryGetValue(instanceId, out OrchestrationMetadata? metadata))
            {
                return Task.FromResult(metadata);
            }

            throw new InvalidOperationException($"Instance not found: {instanceId}");
        }

        public override Task<OrchestrationMetadata?> GetInstancesAsync(
            string instanceId,
            bool getInputsAndOutputs = false,
            CancellationToken cancellation = default)
        {
            if (this.GetInstanceShouldThrow)
            {
                throw new InvalidOperationException("Simulated backend failure");
            }

            this.instances.TryGetValue(instanceId, out OrchestrationMetadata? metadata);
            return Task.FromResult(metadata);
        }

        public override AsyncPageable<OrchestrationMetadata> GetAllInstancesAsync(
            OrchestrationQuery? filter = null)
        {
            if (this.GetAllInstancesShouldThrow)
            {
                return new ThrowingAsyncPageable();
            }

            return new InMemoryAsyncPageable([.. this.instances.Values]);
        }

        public override Task SuspendInstanceAsync(
            string instanceId,
            string? reason = null,
            CancellationToken cancellation = default)
            => Task.CompletedTask;

        public override Task ResumeInstanceAsync(
            string instanceId,
            string? reason = null,
            CancellationToken cancellation = default)
            => Task.CompletedTask;

        public override ValueTask DisposeAsync() => default;
    }

    sealed class InMemoryAsyncPageable(IReadOnlyList<OrchestrationMetadata> items)
        : AsyncPageable<OrchestrationMetadata>
    {
        public override IAsyncEnumerable<Page<OrchestrationMetadata>> AsPages(
            string? continuationToken = null, int? pageSizeHint = null)
        {
            return GetPages();

            async IAsyncEnumerable<Page<OrchestrationMetadata>> GetPages()
            {
                await Task.CompletedTask;
                yield return new Page<OrchestrationMetadata>(items);
            }
        }
    }

    sealed class ThrowingAsyncPageable : AsyncPageable<OrchestrationMetadata>
    {
        public override IAsyncEnumerable<Page<OrchestrationMetadata>> AsPages(
            string? continuationToken = null, int? pageSizeHint = null)
        {
            return GetPages();

            async IAsyncEnumerable<Page<OrchestrationMetadata>> GetPages()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException("Simulated backend failure");
#pragma warning disable CS0162 // Unreachable code — yield break required for compiler
                yield break;
#pragma warning restore CS0162
            }
        }
    }
}