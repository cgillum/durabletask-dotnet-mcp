// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Microsoft.DurableTask.Client;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Maps between Durable Task orchestration state and MCP task status,
/// reading the structured <see cref="McpTaskCustomStatus"/> when present.
/// </summary>
static class StatusMapping
{
    /// <summary>
    /// Converts an orchestration's runtime status and custom status into an
    /// MCP task status plus optional message.
    /// </summary>
    /// <param name="runtimeStatus">The orchestration runtime status.</param>
    /// <param name="serializedCustomStatus">
    /// The raw JSON custom status string from the orchestration metadata. If
    /// this deserializes to <see cref="McpTaskCustomStatus"/>, the
    /// <c>mcpStatus</c> and <c>message</c> fields are used.
    /// </param>
    /// <returns>The mapped MCP task status and optional status message.</returns>
    public static (McpTaskStatus Status, string? Message) ToMcpStatus(
        OrchestrationRuntimeStatus runtimeStatus,
        string? serializedCustomStatus)
    {
        McpTaskCustomStatus? customStatus = TryDeserializeCustomStatus(
            serializedCustomStatus);

        McpTaskStatus status = runtimeStatus switch
        {
            OrchestrationRuntimeStatus.Pending => McpTaskStatus.Working,
            OrchestrationRuntimeStatus.Running when IsInputRequired(customStatus)
                => McpTaskStatus.InputRequired,
            OrchestrationRuntimeStatus.Running => McpTaskStatus.Working,
            OrchestrationRuntimeStatus.Completed => McpTaskStatus.Completed,
            OrchestrationRuntimeStatus.Failed => McpTaskStatus.Failed,
            OrchestrationRuntimeStatus.Terminated => McpTaskStatus.Cancelled,
            OrchestrationRuntimeStatus.Suspended => McpTaskStatus.Working,
            _ => McpTaskStatus.Working,
        };

        return (status, customStatus?.Message);
    }

    /// <summary>
    /// Determines whether an MCP task status is terminal (completed, failed,
    /// or cancelled).
    /// </summary>
    public static bool IsTerminal(McpTaskStatus status) =>
        status is McpTaskStatus.Completed
            or McpTaskStatus.Failed
            or McpTaskStatus.Cancelled;

    static bool IsInputRequired(McpTaskCustomStatus? customStatus) =>
        customStatus is not null
        && string.Equals(
            customStatus.McpStatus,
            "input_required",
            StringComparison.OrdinalIgnoreCase);

    static McpTaskCustomStatus? TryDeserializeCustomStatus(
        string? serializedCustomStatus)
    {
        if (string.IsNullOrEmpty(serializedCustomStatus))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<McpTaskCustomStatus>(
                serializedCustomStatus);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}