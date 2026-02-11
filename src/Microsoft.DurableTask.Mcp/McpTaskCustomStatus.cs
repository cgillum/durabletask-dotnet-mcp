// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Structured custom status schema for MCP-aware orchestrations. This type is
/// set via <see cref="McpOrchestrationExtensions.SetMcpStatus"/> and read by
/// <see cref="DurableTaskMcpTaskStore"/> when mapping orchestration state to
/// MCP task info.
/// </summary>
/// <remarks>
/// Only non-terminal statuses (<c>"working"</c>, <c>"input_required"</c>) are
/// represented here. Terminal states (<c>completed</c>, <c>failed</c>,
/// <c>cancelled</c>) are derived from the orchestration's runtime status.
/// </remarks>
public sealed class McpTaskCustomStatus
{
    /// <summary>
    /// MCP task status string. Expected values: <c>"working"</c> or
    /// <c>"input_required"</c>.
    /// </summary>
    [JsonPropertyName("mcpStatus")]
    public string McpStatus { get; set; } = "working";

    /// <summary>
    /// Human-readable status message visible to the MCP client.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>
    /// Optional progress indicator in the range 0.0–1.0.
    /// </summary>
    [JsonPropertyName("progress")]
    public double? Progress { get; set; }
}