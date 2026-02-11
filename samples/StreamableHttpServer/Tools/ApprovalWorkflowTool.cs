// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using ModelContextProtocol.Server;

namespace StreamableHttpServer.Tools;

/// <summary>
/// A human-in-the-loop approval workflow tool that demonstrates the MCP
/// <c>input_required</c> status. The orchestration pauses at an approval
/// gate using <see cref="McpOrchestrationExtensions.WaitForMcpInputAsync{T}"/>,
/// which automatically sets the correct MCP status.
/// </summary>
[McpServerToolType]
public class ApprovalWorkflowTool(DurableTaskClient client)
{
    [McpServerTool(
        Name = "approval_workflow",
        Destructive = false,
        OpenWorld = false)]
    [Description(
        "Start an approval workflow that requires human approval before " +
        "proceeding. The task transitions to 'input_required' when " +
        "approval is needed.")]
    public async Task<string> RunApprovalWorkflowAsync(
        [Description("Description of what needs approval")]
        string requestDescription,
        [Description("Requested amount for approval")]
        decimal amount = 1000,
        CancellationToken cancellationToken = default)
    {
        string instanceId =
            McpTaskContext.CurrentTaskId ?? Guid.NewGuid().ToString();

        ApprovalInput input = new(requestDescription, amount);

        await client.ScheduleNewOrchestrationInstanceAsync(
            nameof(ApprovalWorkflowOrchestrator),
            input,
            new StartOrchestrationOptions(instanceId),
            cancellationToken);

        try
        {
            OrchestrationMetadata result =
                await client.WaitForInstanceCompletionAsync(
                    instanceId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);

            if (result.RuntimeStatus == OrchestrationRuntimeStatus.Failed)
            {
                throw new Exception(
                    $"Approval workflow failed: " +
                    $"{result.FailureDetails?.ErrorMessage}");
            }

            return result.ReadOutputAs<string>()
                ?? "Approval workflow completed.";
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(
                instanceId, "Cancelled (TTL expired or client request)");
            throw;
        }
    }

    /// <summary>
    /// Tool for submitting an approval decision to a waiting workflow.
    /// Raises the well-known <c>mcp:input</c> external event that the
    /// orchestration is waiting on.
    /// </summary>
    [McpServerTool(
        Name = "submit_approval",
        Destructive = false,
        OpenWorld = false)]
    [Description("Submit an approval decision for a pending workflow.")]
    public async Task<string> SubmitApprovalAsync(
        [Description("The task/instance ID of the approval workflow")]
        string workflowId,
        [Description("Whether to approve (true) or reject (false)")]
        bool approved,
        [Description("Optional comment for the decision")]
        string? comment = null)
    {
        ApprovalDecision decision = new(
            approved, comment ?? string.Empty);

        await client.RaiseEventAsync(
            workflowId,
            McpOrchestrationExtensions.McpInputEventName,
            decision);

        return approved
            ? $"Approval submitted for workflow {workflowId}."
            : $"Rejection submitted for workflow {workflowId}.";
    }
}

public record ApprovalInput(string Description, decimal Amount);

public record ApprovalDecision(bool Approved, string Comment);

/// <summary>
/// Orchestration that demonstrates human-in-the-loop with the MCP
/// <c>input_required</c> status. Uses the
/// <see cref="McpOrchestrationExtensions"/> helpers to manage status.
/// </summary>
[DurableTask(nameof(ApprovalWorkflowOrchestrator))]
public class ApprovalWorkflowOrchestrator
    : TaskOrchestrator<ApprovalInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        ApprovalInput input)
    {
        ILogger logger = context.CreateReplaySafeLogger<
            ApprovalWorkflowOrchestrator>();

        logger.LogInformation(
            "Approval request: {Description}, Amount: {Amount}",
            input.Description,
            input.Amount);

        context.SetMcpStatus(
            $"Waiting for approval: '{input.Description}' " +
            $"(${input.Amount})");

        // Suspend until MCP client provides input. The task status
        // automatically transitions to input_required → working.
        ApprovalDecision decision = await context
            .WaitForMcpInputAsync<ApprovalDecision>(
                $"Approve or reject: '{input.Description}' " +
                $"for ${input.Amount}");

        if (decision.Approved)
        {
            logger.LogInformation(
                "Request approved: {Comment}", decision.Comment);
            context.SetMcpStatus("Approved — processing.");
            return $"Request '{input.Description}' for " +
                $"${input.Amount} was APPROVED. " +
                $"Comment: {decision.Comment}";
        }
        else
        {
            logger.LogInformation(
                "Request rejected: {Comment}", decision.Comment);
            context.SetMcpStatus("Rejected.");
            return $"Request '{input.Description}' for " +
                $"${input.Amount} was REJECTED. " +
                $"Reason: {decision.Comment}";
        }
    }
}