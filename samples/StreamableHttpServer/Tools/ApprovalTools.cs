// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using ModelContextProtocol.Server;
using StreamableHttpServer.Orchestrations;

namespace StreamableHttpServer.Tools;

/// <summary>
/// A regular (non-durable) MCP tool for submitting an approval decision
/// to a purchase order that is awaiting human approval. Demonstrates the
/// mixed model: this coexists with <c>WithDurableTaskTool</c>-registered
/// orchestrations.
/// </summary>
[McpServerToolType]
public class ApprovalTools(DurableTaskClient client)
{
    /// <summary>
    /// Submit an approval decision to a purchase order that is waiting
    /// for human approval. Raises the well-known <c>mcp:input</c>
    /// external event on the orchestration.
    /// </summary>
    [McpServerTool(
        Name = "submit_approval",
        Destructive = false,
        OpenWorld = false)]
    [Description(
        "Submit an approval decision for a purchase order " +
        "that is waiting for human approval.")]
    public async Task<string> SubmitApprovalAsync(
        [Description("The task/instance ID of the purchase order workflow")]
        string workflowId,
        [Description("Whether to approve (true) or reject (false)")]
        bool approved,
        [Description("Optional comment for the decision")]
        string? comment = null)
    {
        ApprovalDecision decision = new(approved, comment ?? string.Empty);

        await client.RaiseEventAsync(
            workflowId,
            McpOrchestrationExtensions.McpInputEventName,
            decision);

        return approved
            ? $"Approval submitted for workflow {workflowId}."
            : $"Rejection submitted for workflow {workflowId}.";
    }
}