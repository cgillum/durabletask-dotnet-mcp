// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Configuration options for the Durable Task-backed MCP task store.
/// </summary>
public class DurableTaskMcpOptions
{
    /// <summary>
    /// Default TTL for tasks when not specified by the client. Null means unlimited.
    /// </summary>
    public TimeSpan? DefaultTtl { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Maximum TTL allowed. If a task requests a longer TTL, it will be capped to this value.
    /// </summary>
    public TimeSpan? MaxTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Suggested polling interval returned to MCP clients.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Number of tasks per page in list operations.
    /// </summary>
    public int PageSize { get; set; } = 100;

    /// <summary>
    /// Whether to query the Durable Task backend for real-time orchestration status
    /// on <c>tasks/get</c> calls. When false, only locally-tracked status is returned.
    /// </summary>
    public bool QueryBackendForStatus { get; set; } = true;
}