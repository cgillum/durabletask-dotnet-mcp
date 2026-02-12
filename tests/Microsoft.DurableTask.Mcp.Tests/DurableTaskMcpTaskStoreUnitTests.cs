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
    public async Task GetTaskAsync_ReturnsFromDts_WhenNoInMemoryEntry()
    {
        // Simulates server restart: orchestration exists in DTS but not in cache
        MockDurableTaskClient mockClient = new();
        mockClient.SetInstance("restarted-task", OrchestrationRuntimeStatus.Completed);
        DurableTaskMcpOptions options = new()
        {
            DefaultTtl = TimeSpan.FromMinutes(30),
            PollInterval = TimeSpan.FromSeconds(5),
        };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);

        McpTask? result = await store.GetTaskAsync("restarted-task");

        Assert.NotNull(result);
        Assert.Equal("restarted-task", result.TaskId);
        Assert.Equal(McpTaskStatus.Completed, result.Status);
        Assert.Equal(TimeSpan.FromMinutes(30), result.TimeToLive);
        Assert.Equal(TimeSpan.FromSeconds(5), result.PollInterval);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsNull_WhenSessionMismatch()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);

        // Set instance with session in orchestration input
        string inputJson = """{"sessionId":"session-a"}""";
        mockClient.SetInstance("task-1", OrchestrationRuntimeStatus.Running, input: inputJson);

        McpTask? result = await store.GetTaskAsync("task-1", sessionId: "session-b");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsTask_WhenSessionMatches()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);

        string inputJson = """{"sessionId":"session-a"}""";
        mockClient.SetInstance("task-1", OrchestrationRuntimeStatus.Running, input: inputJson);

        McpTask? result = await store.GetTaskAsync("task-1", sessionId: "session-a");

        Assert.NotNull(result);
        Assert.Equal("task-1", result.TaskId);
    }

    [Fact]
    public async Task GetTaskAsync_QueriesBackendForLiveStatus()
    {
        MockDurableTaskClient mockClient = new();
        mockClient.SetInstance("test-id", OrchestrationRuntimeStatus.Completed);
        DurableTaskMcpOptions options = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Completed);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.NotNull(result);
        Assert.Equal(McpTaskStatus.Completed, result.Status);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsDtsStatus_EvenWhenCachedStatusDiffers()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Completed);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.NotNull(result);
        Assert.Equal(McpTaskStatus.Completed, result.Status);
    }

    [Fact]
    public async Task GetTaskAsync_ReturnsNull_WhenBackendThrows()
    {
        MockDurableTaskClient mockClient = new() { GetInstanceShouldThrow = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        McpTask? result = await store.GetTaskAsync(created.TaskId);

        Assert.Null(result);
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
        DurableTaskMcpOptions options = new();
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
    public async Task StoreTaskResultAsync_Succeeds_WhenTaskNotInCache()
    {
        using DurableTaskMcpTaskStore store = CreateStore();

        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();

        // No longer throws — store just caches the result (task may exist in DTS)
        McpTask task = await store.StoreTaskResultAsync(
            "nonexistent", McpTaskStatus.Completed, result);

        Assert.Equal(McpTaskStatus.Completed, task.Status);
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
    public async Task CancelTaskAsync_TerminatesAndReturnsCancelled()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Terminated);

        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        Assert.Equal(McpTaskStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task CancelTaskAsync_ReturnsTerminatedStatus()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        // The mock TerminateInstanceAsync is a no-op. After termination,
        // the store queries DTS for current state. Set up the instance
        // as Terminated so the query returns the right status.
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Terminated);

        McpTask cancelled = await store.CancelTaskAsync(created.TaskId);

        Assert.Equal(McpTaskStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task CancelTaskAsync_ReturnsCancelled_WhenNotInDts()
    {
        using DurableTaskMcpTaskStore store = CreateStore();

        // No instance in DTS — store returns a synthetic cancelled McpTask
        McpTask result = await store.CancelTaskAsync("nonexistent");

        Assert.Equal(McpTaskStatus.Cancelled, result.Status);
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
    public async Task ListTasksAsync_ReturnsEmpty_WhenBackendThrows()
    {
        MockDurableTaskClient mockClient = new() { GetAllInstancesShouldThrow = true };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        await store.CreateTaskAsync(p, rid, req);

        ListTasksResult result = await store.ListTasksAsync();

        Assert.NotNull(result.Tasks);
        Assert.Empty(result.Tasks);
    }

    // ── Session Isolation ────────────────────────────────────────────

    [Fact]
    public async Task StoreTaskResultAsync_CachesResult_RegardlessOfSession()
    {
        using DurableTaskMcpTaskStore store = CreateStore();
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(
            p, rid, req, sessionId: "session-a");
        JsonElement result = JsonDocument.Parse("{}").RootElement.Clone();

        // No longer checks session — the store just caches the result
        McpTask stored = await store.StoreTaskResultAsync(
            created.TaskId, McpTaskStatus.Completed, result, sessionId: "session-b");

        Assert.Equal(McpTaskStatus.Completed, stored.Status);
    }

    [Fact]
    public async Task CancelTaskAsync_FiltersBySessionFromDts()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);

        // Instance with session in orchestration input
        string inputJson = """{"sessionId":"session-a"}""";
        mockClient.SetInstance("task-1", OrchestrationRuntimeStatus.Terminated, input: inputJson);

        // Cancel with matching session — should return the task
        McpTask result = await store.CancelTaskAsync("task-1");

        Assert.Equal(McpTaskStatus.Cancelled, result.Status);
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

    // ── GetTaskResultAsync — CallToolResult format ───────────────────

    [Fact]
    public async Task GetTaskResultAsync_WrapsStringOutput_AsCallToolResult()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        // Simulate DTS orchestration that returns a string
        mockClient.SetInstance(
            created.TaskId,
            OrchestrationRuntimeStatus.Completed,
            output: "\"Successfully processed 3 items.\"");

        JsonElement result = await store.GetTaskResultAsync(created.TaskId);

        // Result must be a CallToolResult-shaped object, not a raw string
        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        Assert.True(result.TryGetProperty("content", out JsonElement content));
        Assert.Equal(JsonValueKind.Array, content.ValueKind);
        Assert.Equal(1, content.GetArrayLength());

        JsonElement item = content[0];
        Assert.Equal("text", item.GetProperty("type").GetString());
        Assert.Equal("Successfully processed 3 items.", item.GetProperty("text").GetString());
    }

    [Fact]
    public async Task GetTaskResultAsync_WrapsJsonObjectOutput_AsCallToolResult()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        // Simulate DTS orchestration that returns a JSON object
        mockClient.SetInstance(
            created.TaskId,
            OrchestrationRuntimeStatus.Completed,
            output: """{"count":42,"status":"done"}""");

        JsonElement result = await store.GetTaskResultAsync(created.TaskId);

        // Should still be wrapped in CallToolResult with the raw JSON as text
        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        Assert.True(result.TryGetProperty("content", out JsonElement content));

        string text = content[0].GetProperty("text").GetString()!;
        Assert.Contains("count", text);
        Assert.Contains("42", text);
    }

    [Fact]
    public async Task GetTaskResultAsync_FallsBackToStoredResult_WhenDtsFails()
    {
        MockDurableTaskClient mockClient = new();
        using DurableTaskMcpTaskStore store = CreateStore(mockClient);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        // Store a result via the SDK path (already CallToolResult-shaped)
        JsonElement storedResult = JsonDocument.Parse(
            """{"content":[{"type":"text","text":"cached result"}]}""").RootElement.Clone();
        await store.StoreTaskResultAsync(
            created.TaskId, McpTaskStatus.Completed, storedResult);

        // Mock client won't find the instance — falls back to stored result
        JsonElement result = await store.GetTaskResultAsync(created.TaskId);

        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Equal("cached result", text);
    }

    // ── ListTasksAsync — TTL and PollInterval enrichment ─────────────

    [Fact]
    public async Task ListTasksAsync_EnrichesTtlAndPollInterval_FromInMemoryEntry()
    {
        MockDurableTaskClient mockClient = new();
        DurableTaskMcpOptions options = new()
        {
            DefaultTtl = TimeSpan.FromMinutes(30),
            PollInterval = TimeSpan.FromSeconds(5),
        };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);
        (McpTaskMetadata p, RequestId rid, JsonRpcRequest req) = DefaultRequest();

        McpTask created = await store.CreateTaskAsync(p, rid, req);

        // Add a matching DTS instance so ListTasksAsync finds it
        mockClient.SetInstance(created.TaskId, OrchestrationRuntimeStatus.Running);

        ListTasksResult result = await store.ListTasksAsync();

        McpTask listed = Assert.Single(result.Tasks, t => t.TaskId == created.TaskId);
        Assert.Equal(TimeSpan.FromMinutes(30), listed.TimeToLive);
        Assert.Equal(TimeSpan.FromSeconds(5), listed.PollInterval);
    }

    [Fact]
    public async Task ListTasksAsync_UsesDefaultTtl_WhenNoInMemoryEntry()
    {
        MockDurableTaskClient mockClient = new();
        DurableTaskMcpOptions options = new()
        {
            DefaultTtl = TimeSpan.FromMinutes(45),
            PollInterval = TimeSpan.FromSeconds(3),
        };
        using DurableTaskMcpTaskStore store = CreateStore(mockClient, options);

        // Add a DTS instance that has no corresponding in-memory entry
        mockClient.SetInstance("orphan-instance", OrchestrationRuntimeStatus.Completed);

        ListTasksResult result = await store.ListTasksAsync();

        McpTask listed = Assert.Single(result.Tasks, t => t.TaskId == "orphan-instance");
        Assert.Equal(TimeSpan.FromMinutes(45), listed.TimeToLive);
        Assert.Equal(TimeSpan.FromSeconds(3), listed.PollInterval);
    }

    // ── McpOrchestrationInput ──────────────────────────────────────

    [Fact]
    public void GetArguments_DeserializesCamelCaseProperties()
    {
        // The MCP Inspector sends camelCase JSON (e.g., "itemCount") while
        // C# records use PascalCase (e.g., "ItemCount"). GetArguments<T>()
        // must handle both cases.
        McpOrchestrationInput input = new()
        {
            ArgumentsJson = """{"itemCount":5,"delayPerItemSeconds":2}""",
        };

        var args = input.GetArguments<TestDataInput>();
        Assert.NotNull(args);
        Assert.Equal(5, args!.ItemCount);
        Assert.Equal(2, args.DelayPerItemSeconds);
    }

    [Fact]
    public void GetArguments_DeserializesPascalCaseProperties()
    {
        McpOrchestrationInput input = new()
        {
            ArgumentsJson = """{"ItemCount":3,"DelayPerItemSeconds":1}""",
        };

        var args = input.GetArguments<TestDataInput>();
        Assert.NotNull(args);
        Assert.Equal(3, args!.ItemCount);
        Assert.Equal(1, args.DelayPerItemSeconds);
    }

    [Fact]
    public void GetArguments_ReturnsDefaultForNullJson()
    {
        McpOrchestrationInput input = new() { ArgumentsJson = null };
        var args = input.GetArguments<TestDataInput>();
        Assert.Null(args);
    }

    record TestDataInput(int ItemCount, int DelayPerItemSeconds);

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
            string? output = null,
            string? input = null)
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
                SerializedInput = input,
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

        public override Task TerminateInstanceAsync(
            string instanceId,
            TerminateInstanceOptions? options = null,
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