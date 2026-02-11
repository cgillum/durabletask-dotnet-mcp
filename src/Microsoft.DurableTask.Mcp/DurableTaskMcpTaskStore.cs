// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// An <see cref="IMcpTaskStore"/> implementation backed by the Durable Task SDK.
/// Maps MCP task lifecycle to Durable Task orchestration instances.
/// </summary>
/// <remarks>
/// <para>
/// This store uses the <see cref="DurableTaskClient"/> to query orchestration status and manage
/// orchestration lifecycle. Task metadata (TTL, request info) is tracked in-memory, while the
/// orchestration state is durably stored in the Durable Task backend (e.g., Durable Task Scheduler).
/// </para>
/// <para>
/// The MCP task ID is used as the orchestration instance ID, providing a direct 1:1 mapping.
/// Tool handlers are responsible for scheduling orchestrations using the task ID obtained from
/// <see cref="McpTaskContext.CurrentTaskId"/>.
/// </para>
/// </remarks>
/// <remarks>
/// Initializes a new instance of the <see cref="DurableTaskMcpTaskStore"/> class.
/// </remarks>
/// <param name="client">The Durable Task client used to manage orchestration instances.</param>
/// <param name="options">Configuration options for the task store.</param>
/// <param name="logger">Optional logger for diagnostic output.</param>
[Experimental("MCPEXP0001")]
public sealed class DurableTaskMcpTaskStore(
    DurableTaskClient client,
    IOptions<DurableTaskMcpOptions>? options = null,
    ILogger<DurableTaskMcpTaskStore>? logger = null) : IMcpTaskStore, IDisposable
{
    readonly ConcurrentDictionary<string, TaskEntry> tasks = new();
    readonly DurableTaskClient durableClient = client ?? throw new ArgumentNullException(nameof(client));
    readonly DurableTaskMcpOptions mcpOptions = options?.Value ?? new DurableTaskMcpOptions();
    readonly ILogger log = logger ?? NullLogger<DurableTaskMcpTaskStore>.Instance;

    /// <inheritdoc/>
    public Task<McpTask> CreateTaskAsync(
        McpTaskMetadata taskParams,
        RequestId requestId,
        JsonRpcRequest request,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        string taskId = Guid.CreateVersion7().ToString();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Determine effective TTL
        TimeSpan? ttl = taskParams.TimeToLive ?? this.mcpOptions.DefaultTtl;
        if (ttl.HasValue && this.mcpOptions.MaxTtl.HasValue && ttl.Value > this.mcpOptions.MaxTtl.Value)
        {
            ttl = this.mcpOptions.MaxTtl.Value;
        }

        TaskEntry entry = new()
        {
            TaskId = taskId,
            Status = McpTaskStatus.Working,
            CreatedAt = now,
            LastUpdatedAt = now,
            TimeToLive = ttl,
            PollInterval = this.mcpOptions.PollInterval,
            RequestId = requestId,
            Request = request,
            SessionId = sessionId,
        };

        if (!this.tasks.TryAdd(taskId, entry))
        {
            throw new InvalidOperationException($"Task ID collision: {taskId}");
        }

        Log.TaskCreated(
            this.log,
            taskId,
            sessionId ?? "(none)",
            ttl?.ToString() ?? "none");
        return Task.FromResult(entry.ToMcpTask());
    }

    /// <inheritdoc/>
    public async Task<McpTask?> GetTaskAsync(
        string taskId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.tasks.TryGetValue(taskId, out TaskEntry? entry))
        {
            return null;
        }

        if (sessionId is not null && entry.SessionId != sessionId)
        {
            return null;
        }

        // If not yet terminal and backend querying is enabled, fetch live status from DTS
        if (this.mcpOptions.QueryBackendForStatus && !StatusMapping.IsTerminal(entry.Status))
        {
            try
            {
                OrchestrationMetadata? metadata = await this.durableClient.GetInstanceAsync(
                    taskId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);

                if (metadata is not null)
                {
                    (McpTaskStatus mappedStatus, string? message) =
                        StatusMapping.ToMcpStatus(
                            metadata.RuntimeStatus,
                            metadata.SerializedCustomStatus);

                    Log.BackendStatusMapped(
                        this.log,
                        taskId,
                        metadata.RuntimeStatus.ToString(),
                        mappedStatus,
                        metadata.SerializedCustomStatus ?? "(null)");

                    // Update local entry with live status
                    TaskEntry updated = new(entry)
                    {
                        Status = mappedStatus,
                        StatusMessage = message,
                        LastUpdatedAt = metadata.LastUpdatedAt,
                    };

                    this.tasks.TryUpdate(taskId, updated, entry);
                    return updated.ToMcpTask();
                }
                else
                {
                    Log.NoOrchestrationInstanceFound(this.log, taskId, entry.Status);
                }
            }
            catch (Exception ex)
            {
                Log.BackendStatusQueryFailed(this.log, ex, taskId, entry.Status);
            }
        }

        return entry.ToMcpTask();
    }

    /// <inheritdoc/>
    public Task<McpTask> StoreTaskResultAsync(
        string taskId,
        McpTaskStatus status,
        JsonElement result,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (status is not (McpTaskStatus.Completed or McpTaskStatus.Failed))
        {
            throw new ArgumentException(
                $"Status must be {nameof(McpTaskStatus.Completed)} or {nameof(McpTaskStatus.Failed)}.",
                nameof(status));
        }

        while (true)
        {
            if (!this.tasks.TryGetValue(taskId, out TaskEntry? entry))
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            if (sessionId is not null && entry.SessionId != sessionId)
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            if (StatusMapping.IsTerminal(entry.Status))
            {
                // The task was already moved to a terminal state (e.g., by GetTaskAsync polling
                // the backend). This is expected in DTS-backed scenarios where the backend status
                // can be observed before StoreTaskResultAsync is called.
                Log.TaskResultStored(this.log, taskId, entry.Status);
                return Task.FromResult(entry.ToMcpTask());
            }

            TaskEntry updated = new(entry)
            {
                Status = status,
                LastUpdatedAt = DateTimeOffset.UtcNow,
                StoredResult = result,
            };

            if (this.tasks.TryUpdate(taskId, updated, entry))
            {
                Log.TaskResultStored(this.log, taskId, status);
                return Task.FromResult(updated.ToMcpTask());
            }
        }
    }

    /// <inheritdoc/>
    public async Task<JsonElement> GetTaskResultAsync(
        string taskId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.tasks.TryGetValue(taskId, out TaskEntry? entry))
        {
            throw new InvalidOperationException($"Task not found: {taskId}");
        }

        if (sessionId is not null && entry.SessionId != sessionId)
        {
            throw new InvalidOperationException($"Task not found: {taskId}");
        }

        // Prefer DTS as the source of truth: wait for the orchestration to complete and
        // read its output. This survives server restarts.
        try
        {
            Log.RetrievingResultFromDts(this.log, taskId);

            OrchestrationMetadata metadata = await this.durableClient.WaitForInstanceCompletionAsync(
                taskId,
                getInputsAndOutputs: true,
                cancellation: cancellationToken);

            string? output = metadata.SerializedOutput;
            if (output is not null)
            {
                Log.ResultRetrievedFromDts(this.log, taskId, metadata.RuntimeStatus.ToString());
                using JsonDocument doc = JsonDocument.Parse(output);
                return doc.RootElement.Clone();
            }

            Log.OrchestrationCompletedWithoutOutput(this.log, taskId, metadata.RuntimeStatus.ToString());
        }
        catch (OperationCanceledException)
        {
            Log.ResultRetrievalCancelled(this.log, taskId);
            throw;
        }
        catch (Exception ex)
        {
            Log.ResultRetrievalFailed(this.log, ex, taskId);
        }

        // Fallback to the in-memory cached result stored by StoreTaskResultAsync
        if (entry.StoredResult is { } storedResult)
        {
            return storedResult;
        }

        throw new InvalidOperationException($"No result available for task: {taskId}");
    }

    /// <inheritdoc/>
    public Task<McpTask> UpdateTaskStatusAsync(
        string taskId,
        McpTaskStatus status,
        string? statusMessage,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (!this.tasks.TryGetValue(taskId, out TaskEntry? entry))
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            if (sessionId is not null && entry.SessionId != sessionId)
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            TaskEntry updated = new(entry)
            {
                Status = status,
                StatusMessage = statusMessage,
                LastUpdatedAt = DateTimeOffset.UtcNow,
            };

            if (this.tasks.TryUpdate(taskId, updated, entry))
            {
                return Task.FromResult(updated.ToMcpTask());
            }
        }
    }

    /// <inheritdoc/>
    public async Task<ListTasksResult> ListTasksAsync(
        string? cursor = null,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        // Query DTS for orchestration instances and map to MCP tasks.
        // Filter by session ID using in-memory metadata (DTS doesn't natively
        // store session IDs; see design.md §7.3).
        List<McpTask> taskList = [];
        string? nextCursor = null;

        try
        {
            OrchestrationQuery query = new()
            {
                PageSize = this.mcpOptions.PageSize,
                ContinuationToken = cursor,
            };

            AsyncPageable<OrchestrationMetadata> results =
                this.durableClient.GetAllInstancesAsync(query);

            // Use AsPages() to capture the continuation token for pagination
            await foreach (Page<OrchestrationMetadata> page in
                results.AsPages().WithCancellation(cancellationToken))
            {
                foreach (OrchestrationMetadata metadata in page.Values)
                {
                    // Filter by session if required
                    if (sessionId is not null
                        && this.tasks.TryGetValue(metadata.InstanceId, out TaskEntry? entry)
                        && entry.SessionId != sessionId)
                    {
                        continue;
                    }

                    (McpTaskStatus mappedStatus, string? message) =
                        StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);

                    taskList.Add(new McpTask
                    {
                        TaskId = metadata.InstanceId,
                        Status = mappedStatus,
                        StatusMessage = message,
                        CreatedAt = metadata.CreatedAt,
                        LastUpdatedAt = metadata.LastUpdatedAt,
                    });
                }

                nextCursor = page.ContinuationToken;

                // Only process the first page; the cursor handles further pagination
                break;
            }
        }
        catch (Exception ex)
        {
            Log.ListTasksQueryFailed(
                this.log,
                ex,
                cursor ?? "(none)",
                sessionId ?? "(none)",
                this.tasks.Count);

            // Fallback to in-memory list
            IEnumerable<TaskEntry> fallback = this.tasks.Values
                .Where(e => sessionId is null || e.SessionId == sessionId);

            if (cursor is not null)
            {
                fallback = fallback.Where(e => string.CompareOrdinal(e.TaskId, cursor) > 0);
            }

            taskList = fallback
                .OrderBy(e => e.TaskId, StringComparer.Ordinal)
                .Take(this.mcpOptions.PageSize)
                .Select(e => e.ToMcpTask())
                .ToList();
        }

        return new ListTasksResult
        {
            Tasks = [.. taskList],
            NextCursor = nextCursor,
        };
    }

    /// <inheritdoc/>
    public async Task<McpTask> CancelTaskAsync(
        string taskId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (!this.tasks.TryGetValue(taskId, out TaskEntry? entry))
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            if (sessionId is not null && entry.SessionId != sessionId)
            {
                throw new InvalidOperationException($"Task not found: {taskId}");
            }

            // If already terminal, return unchanged
            if (StatusMapping.IsTerminal(entry.Status))
            {
                Log.CancelSkippedAlreadyTerminal(this.log, taskId, entry.Status);
                return entry.ToMcpTask();
            }

            // Terminate the underlying orchestration in DTS
            try
            {
                await this.durableClient.TerminateInstanceAsync(taskId, "Cancelled via MCP tasks/cancel", cancellationToken);
                Log.OrchestrationTerminated(this.log, taskId);
            }
            catch (Exception ex)
            {
                Log.OrchestrationTerminateFailed(this.log, ex, taskId);
            }

            TaskEntry updated = new(entry)
            {
                Status = McpTaskStatus.Cancelled,
                StatusMessage = "Cancelled by client request.",
                LastUpdatedAt = DateTimeOffset.UtcNow,
            };

            if (this.tasks.TryUpdate(taskId, updated, entry))
            {
                return updated.ToMcpTask();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // No background resources to clean up in prototype
    }

    /// <summary>
    /// Internal task entry tracking MCP task metadata alongside orchestration state.
    /// </summary>
    sealed class TaskEntry
    {
        public required string TaskId { get; init; }
        public required McpTaskStatus Status { get; init; }
        public string? StatusMessage { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public required DateTimeOffset LastUpdatedAt { get; init; }
        public TimeSpan? TimeToLive { get; init; }
        public TimeSpan? PollInterval { get; init; }
        public required RequestId RequestId { get; init; }
        public required JsonRpcRequest Request { get; init; }
        public required string? SessionId { get; init; }
        public JsonElement? StoredResult { get; init; }

        [SetsRequiredMembers]
        public TaskEntry(TaskEntry source)
        {
            this.TaskId = source.TaskId;
            this.Status = source.Status;
            this.StatusMessage = source.StatusMessage;
            this.CreatedAt = source.CreatedAt;
            this.LastUpdatedAt = source.LastUpdatedAt;
            this.TimeToLive = source.TimeToLive;
            this.PollInterval = source.PollInterval;
            this.RequestId = source.RequestId;
            this.Request = source.Request;
            this.SessionId = source.SessionId;
            this.StoredResult = source.StoredResult;
        }

        public TaskEntry() { }

        public McpTask ToMcpTask() => new()
        {
            TaskId = this.TaskId,
            Status = this.Status,
            StatusMessage = this.StatusMessage,
            CreatedAt = this.CreatedAt,
            LastUpdatedAt = this.LastUpdatedAt,
            TimeToLive = this.TimeToLive,
            PollInterval = this.PollInterval,
        };
    }
}