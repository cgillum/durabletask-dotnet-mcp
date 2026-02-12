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
/// This store uses the <see cref="DurableTaskClient"/> as the durable source of truth.
/// When a task-augmented <c>tools/call</c> request arrives, the store schedules the
/// mapped orchestration (configured via <see cref="DurableTaskMcpOptions.MapToolToOrchestration"/>)
/// with an <see cref="McpOrchestrationInput"/> containing the tool arguments and MCP metadata
/// (TTL, PollInterval, SessionId). This ensures all task state survives server restarts.
/// </para>
/// <para>
/// The MCP task ID is used as the orchestration instance ID, providing a direct 1:1 mapping.
/// </para>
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
    // In-memory cache for request metadata not stored in DTS (RequestId, Request, StoredResult).
    // These are only needed for the MCP SDK's internal bookkeeping during the current session.
    readonly ConcurrentDictionary<string, TaskEntry> tasks = new();
    readonly DurableTaskClient durableClient = client ?? throw new ArgumentNullException(nameof(client));
    readonly DurableTaskMcpOptions mcpOptions = options?.Value ?? new DurableTaskMcpOptions();
    readonly ILogger log = logger ?? NullLogger<DurableTaskMcpTaskStore>.Instance;

    /// <inheritdoc/>
    public async Task<McpTask> CreateTaskAsync(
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

        // Extract tool name from the request to find the mapped orchestration
        string? toolName = request.Params?["name"]?.GetValue<string>();

        if (toolName is not null && this.mcpOptions.TryGetOrchestration(toolName, out string? orchestrationName))
        {
            // Extract tool arguments
            string? argumentsJson = request.Params?["arguments"]?.ToJsonString();

            // Build the orchestration input with MCP metadata
            McpOrchestrationInput orchestrationInput = new()
            {
                ArgumentsJson = argumentsJson,
                TimeToLiveMs = ttl.HasValue ? (long)ttl.Value.TotalMilliseconds : null,
                PollIntervalMs = (long)this.mcpOptions.PollInterval.TotalMilliseconds,
                SessionId = sessionId,
            };

            await this.durableClient.ScheduleNewOrchestrationInstanceAsync(
                orchestrationName!,
                orchestrationInput,
                new StartOrchestrationOptions(taskId),
                cancellationToken);

            Log.TaskCreated(this.log, taskId, sessionId ?? "(none)", ttl?.ToString() ?? "none");
        }
        else
        {
            Log.TaskCreated(this.log, taskId, sessionId ?? "(none)", ttl?.ToString() ?? "none");
        }

        // Cache minimal metadata for the MCP SDK's internal needs
        TaskEntry entry = new()
        {
            TaskId = taskId,
            RequestId = requestId,
            Request = request,
        };

        this.tasks.TryAdd(taskId, entry);

        return new McpTask
        {
            TaskId = taskId,
            Status = McpTaskStatus.Working,
            CreatedAt = now,
            LastUpdatedAt = now,
            TimeToLive = ttl,
            PollInterval = this.mcpOptions.PollInterval,
        };
    }

    /// <inheritdoc/>
    public async Task<McpTask?> GetTaskAsync(
        string taskId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            OrchestrationMetadata? metadata = await this.durableClient.GetInstanceAsync(
                taskId,
                getInputsAndOutputs: true,
                cancellation: cancellationToken);

            if (metadata is not null)
            {
                McpOrchestrationInput? input = TryDeserializeInput(metadata.SerializedInput);

                // Session filtering using the session ID stored in the orchestration input
                if (sessionId is not null && input?.SessionId is not null && input.SessionId != sessionId)
                {
                    return null;
                }

                (McpTaskStatus mappedStatus, string? message) =
                    StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);

                Log.BackendStatusMapped(
                    this.log,
                    taskId,
                    metadata.RuntimeStatus.ToString(),
                    mappedStatus,
                    metadata.SerializedCustomStatus ?? "(null)");

                return this.BuildMcpTask(metadata, input, mappedStatus, message);
            }
        }
        catch (Exception ex)
        {
            Log.BackendStatusQueryFailed(this.log, ex, taskId, McpTaskStatus.Working);
        }

        return null;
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

        // Cache the result for the MCP SDK's GetTaskResultAsync fallback
        if (this.tasks.TryGetValue(taskId, out TaskEntry? entry))
        {
            TaskEntry updated = new(entry) { StoredResult = result };
            this.tasks.TryUpdate(taskId, updated, entry);
        }

        Log.TaskResultStored(this.log, taskId, status);

        return Task.FromResult(new McpTask
        {
            TaskId = taskId,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            LastUpdatedAt = DateTimeOffset.UtcNow,
        });
    }

    /// <inheritdoc/>
    public async Task<JsonElement> GetTaskResultAsync(
        string taskId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        // Read result from DTS — the durable source of truth.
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
                return WrapOutputAsCallToolResult(output);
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
        if (this.tasks.TryGetValue(taskId, out TaskEntry? entry) && entry.StoredResult is { } storedResult)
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
        // The MCP SDK calls this during elicitation flows. For DTS-backed stores,
        // the orchestration manages its own status via SetMcpStatus/WaitForMcpInputAsync.
        // We return a synthetic McpTask since the real status comes from DTS.
        return Task.FromResult(new McpTask
        {
            TaskId = taskId,
            Status = status,
            StatusMessage = statusMessage,
            CreatedAt = DateTimeOffset.UtcNow,
            LastUpdatedAt = DateTimeOffset.UtcNow,
        });
    }

    /// <inheritdoc/>
    public async Task<ListTasksResult> ListTasksAsync(
        string? cursor = null,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        List<McpTask> taskList = [];
        string? nextCursor = null;

        try
        {
            OrchestrationQuery query = new()
            {
                PageSize = this.mcpOptions.PageSize,
                ContinuationToken = cursor,
                FetchInputsAndOutputs = true,
            };

            AsyncPageable<OrchestrationMetadata> results =
                this.durableClient.GetAllInstancesAsync(query);

            await foreach (Page<OrchestrationMetadata> page in
                results.AsPages().WithCancellation(cancellationToken))
            {
                foreach (OrchestrationMetadata metadata in page.Values)
                {
                    McpOrchestrationInput? input = TryDeserializeInput(metadata.SerializedInput);

                    // Filter by session using the session ID stored in the orchestration input
                    if (sessionId is not null && input?.SessionId is not null
                        && input.SessionId != sessionId)
                    {
                        continue;
                    }

                    (McpTaskStatus mappedStatus, string? message) =
                        StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);

                    taskList.Add(this.BuildMcpTask(metadata, input, mappedStatus, message));
                }

                nextCursor = page.ContinuationToken;
                break;
            }
        }
        catch (Exception ex)
        {
            Log.ListTasksQueryFailed(
                this.log, ex, cursor ?? "(none)", sessionId ?? "(none)", this.tasks.Count);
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
        try
        {
            await this.durableClient.TerminateInstanceAsync(
                taskId, "Cancelled via MCP tasks/cancel", cancellationToken);
            Log.OrchestrationTerminated(this.log, taskId);
        }
        catch (Exception ex)
        {
            Log.OrchestrationTerminateFailed(this.log, ex, taskId);
        }

        // Query DTS for the current state after termination
        OrchestrationMetadata? metadata = await this.durableClient.GetInstanceAsync(
            taskId, getInputsAndOutputs: true, cancellation: cancellationToken);

        if (metadata is not null)
        {
            McpOrchestrationInput? input = TryDeserializeInput(metadata.SerializedInput);
            (McpTaskStatus mappedStatus, string? message) =
                StatusMapping.ToMcpStatus(metadata.RuntimeStatus, metadata.SerializedCustomStatus);
            return this.BuildMcpTask(metadata, input, mappedStatus, message);
        }

        return new McpTask
        {
            TaskId = taskId,
            Status = McpTaskStatus.Cancelled,
            StatusMessage = "Cancelled by client request.",
            CreatedAt = DateTimeOffset.UtcNow,
            LastUpdatedAt = DateTimeOffset.UtcNow,
        };
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    /// <summary>
    /// Builds an <see cref="McpTask"/> from DTS metadata and the orchestration input.
    /// TTL and PollInterval are read from the orchestration input when available,
    /// falling back to configured defaults.
    /// </summary>
    McpTask BuildMcpTask(
        OrchestrationMetadata metadata,
        McpOrchestrationInput? input,
        McpTaskStatus status,
        string? statusMessage) => new()
        {
            TaskId = metadata.InstanceId,
            Status = status,
            StatusMessage = statusMessage,
            CreatedAt = metadata.CreatedAt,
            LastUpdatedAt = metadata.LastUpdatedAt,
            TimeToLive = input?.TimeToLive ?? this.mcpOptions.DefaultTtl,
            PollInterval = input?.PollInterval ?? this.mcpOptions.PollInterval,
        };

    /// <summary>
    /// Wraps a raw orchestration output string in a CallToolResult-shaped JSON object.
    /// </summary>
    static JsonElement WrapOutputAsCallToolResult(string serializedOutput)
    {
        string textContent = serializedOutput;
        if (serializedOutput.StartsWith('"') && serializedOutput.EndsWith('"'))
        {
            textContent = JsonSerializer.Deserialize<string>(serializedOutput) ?? serializedOutput;
        }

        string resultJson = JsonSerializer.Serialize(new
        {
            content = new[] { new { type = "text", text = textContent } },
        });
        using JsonDocument doc = JsonDocument.Parse(resultJson);
        return doc.RootElement.Clone();
    }

    static McpOrchestrationInput? TryDeserializeInput(string? serializedInput)
    {
        if (string.IsNullOrEmpty(serializedInput))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<McpOrchestrationInput>(serializedInput);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Minimal in-memory entry for MCP SDK bookkeeping. Only tracks data that
    /// the SDK needs during the current session and cannot be stored in DTS.
    /// </summary>
    sealed class TaskEntry
    {
        public required string TaskId { get; init; }
        public required RequestId RequestId { get; init; }
        public required JsonRpcRequest Request { get; init; }
        public JsonElement? StoredResult { get; init; }

        [SetsRequiredMembers]
        public TaskEntry(TaskEntry source)
        {
            this.TaskId = source.TaskId;
            this.RequestId = source.RequestId;
            this.Request = source.Request;
            this.StoredResult = source.StoredResult;
        }

        public TaskEntry() { }
    }
}