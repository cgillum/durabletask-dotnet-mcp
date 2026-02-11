// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Source-generated log messages for <see cref="DurableTaskMcpTaskStore"/>.
/// </summary>
static partial class Log
{
    // ── CreateTaskAsync ──────────────────────────────────────────────

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Created MCP task {TaskId} (session: {SessionId}, TTL: {Ttl})")]
    public static partial void TaskCreated(
        ILogger logger,
        string taskId,
        string sessionId,
        string ttl);

    // ── GetTaskAsync ─────────────────────────────────────────────────

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Debug,
        Message = "Task {TaskId} backend status: {RuntimeStatus} -> {McpStatus} (customStatus: {CustomStatus})")]
    public static partial void BackendStatusMapped(
        ILogger logger,
        string taskId,
        string runtimeStatus,
        McpTaskStatus mcpStatus,
        string customStatus);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Debug,
        Message = "Task {TaskId} has no orchestration instance in DTS yet, using cached status ({CachedStatus})")]
    public static partial void NoOrchestrationInstanceFound(
        ILogger logger,
        string taskId,
        McpTaskStatus cachedStatus);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "Failed to query DTS for task {TaskId} status (cached: {CachedStatus}). " +
                  "Verify the DTS endpoint is reachable and the task hub name is correct.")]
    public static partial void BackendStatusQueryFailed(
        ILogger logger,
        Exception exception,
        string taskId,
        McpTaskStatus cachedStatus);

    // ── StoreTaskResultAsync ─────────────────────────────────────────

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Debug,
        Message = "Stored result for task {TaskId} with status {Status}")]
    public static partial void TaskResultStored(
        ILogger logger,
        string taskId,
        McpTaskStatus status);

    // ── GetTaskResultAsync ───────────────────────────────────────────

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Debug,
        Message = "Retrieving result for task {TaskId} from DTS via WaitForInstanceCompletionAsync")]
    public static partial void RetrievingResultFromDts(
        ILogger logger,
        string taskId);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Debug,
        Message = "Retrieved result for task {TaskId} from DTS (status: {RuntimeStatus})")]
    public static partial void ResultRetrievedFromDts(
        ILogger logger,
        string taskId,
        string runtimeStatus);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Warning,
        Message = "Orchestration {TaskId} completed with status {RuntimeStatus} but produced no output")]
    public static partial void OrchestrationCompletedWithoutOutput(
        ILogger logger,
        string taskId,
        string runtimeStatus);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Warning,
        Message = "Result retrieval for task {TaskId} was cancelled (likely TTL expiration or client disconnect)")]
    public static partial void ResultRetrievalCancelled(
        ILogger logger,
        string taskId);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Warning,
        Message = "Failed to retrieve result from DTS for task {TaskId}, falling back to cached result. " +
                  "Verify the DTS endpoint is reachable.")]
    public static partial void ResultRetrievalFailed(
        ILogger logger,
        Exception exception,
        string taskId);

    // ── ListTasksAsync ───────────────────────────────────────────────

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Warning,
        Message = "Failed to query DTS for task list (cursor: {Cursor}, session: {SessionId}). " +
                  "Falling back to in-memory cache ({CachedCount} tasks). " +
                  "Verify the DTS endpoint is reachable and the task hub name is correct.")]
    public static partial void ListTasksQueryFailed(
        ILogger logger,
        Exception exception,
        string cursor,
        string sessionId,
        int cachedCount);

    // ── CancelTaskAsync ──────────────────────────────────────────────

    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Debug,
        Message = "Task {TaskId} is already in terminal state {Status}, skipping cancellation")]
    public static partial void CancelSkippedAlreadyTerminal(
        ILogger logger,
        string taskId,
        McpTaskStatus status);

    [LoggerMessage(
        EventId = 13,
        Level = LogLevel.Information,
        Message = "Terminated orchestration {InstanceId} via MCP task cancellation")]
    public static partial void OrchestrationTerminated(
        ILogger logger,
        string instanceId);

    [LoggerMessage(
        EventId = 14,
        Level = LogLevel.Warning,
        Message = "Failed to terminate orchestration {InstanceId} during task cancellation. " +
                  "The orchestration may not exist in DTS yet or the endpoint may be unreachable.")]
    public static partial void OrchestrationTerminateFailed(
        ILogger logger,
        Exception exception,
        string instanceId);
}