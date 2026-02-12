// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Configuration options for the Durable Task-backed MCP task store.
/// </summary>
public class DurableTaskMcpOptions
{
    readonly Dictionary<string, string> toolOrchestrationMap = new(StringComparer.OrdinalIgnoreCase);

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
    /// Maps an MCP tool name to a Durable Task orchestration name. When a <c>tools/call</c>
    /// request arrives with <c>task</c> support, the store schedules the mapped orchestration
    /// in <see cref="DurableTaskMcpTaskStore.CreateTaskAsync"/>.
    /// </summary>
    /// <param name="toolName">The MCP tool name (e.g., <c>"process_data"</c>).</param>
    /// <param name="orchestrationName">
    /// The Durable Task orchestration name (e.g., <c>"ProcessDataOrchestrator"</c>).
    /// </param>
    public void MapToolToOrchestration(string toolName, string orchestrationName)
    {
        this.toolOrchestrationMap[toolName] = orchestrationName;
    }

    /// <summary>
    /// Gets the orchestration name mapped to the given tool name.
    /// </summary>
    internal bool TryGetOrchestration(string toolName, out string? orchestrationName)
    {
        return this.toolOrchestrationMap.TryGetValue(toolName, out orchestrationName);
    }
}