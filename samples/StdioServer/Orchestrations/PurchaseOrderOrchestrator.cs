// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Mcp;
using Microsoft.Extensions.Logging;

namespace StdioServer.Orchestrations;

public record PurchaseOrderInput(
    string Description,
    int ItemCount,
    decimal Amount,
    string? NotifyEmail);

public record ApprovalDecision(bool Approved, string Comment);

/// <summary>
/// Combined orchestration that runs a multi-step purchase order pipeline
/// with an optional human approval step. Orders exceeding $1,000 pause
/// and transition to the MCP <c>input_required</c> status until a human
/// submits a decision via the <c>submit_approval</c> tool.
/// </summary>
[DurableTask(nameof(PurchaseOrderOrchestrator))]
[McpDurableTaskTool(
    Name = "purchase_order",
    Destructive = false,
    OpenWorld = false)]
[Description(
    "Submit a purchase order for processing. Orders over $1,000 " +
    "require human approval before processing can begin.")]
public class PurchaseOrderOrchestrator
    : TaskOrchestrator<PurchaseOrderInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        PurchaseOrderInput input)
    {
        ILogger logger = context.CreateReplaySafeLogger<PurchaseOrderOrchestrator>();

        // Step 1: Validate the order
        context.SetMcpStatus("Validating order...");
        logger.LogInformation("Validating order: {Description}", input.Description);
        bool isValid = await context.CallActivityAsync<bool>(
            nameof(ValidateOrderActivity),
            input.Description);

        if (!isValid)
        {
            return $"Order rejected: invalid description '{input.Description}'.";
        }

        // Step 2: Conditional approval for high-value orders
        if (input.Amount > 1000)
        {
            logger.LogInformation(
                "Order amount ${Amount} exceeds $1,000 — approval required.",
                input.Amount);

            ApprovalDecision decision =
                await context.WaitForMcpInputAsync<ApprovalDecision>(
                    $"Approve purchase order '{input.Description}' for " +
                    $"${input.Amount}? (exceeds $1,000 threshold)");

            if (!decision.Approved)
            {
                logger.LogInformation("Order rejected: {Comment}", decision.Comment);
                return $"Purchase order '{input.Description}' for " +
                    $"${input.Amount} was REJECTED. Reason: {decision.Comment}";
            }

            logger.LogInformation("Order approved: {Comment}", decision.Comment);
            context.SetMcpStatus("Approved — processing order...");
        }

        // Step 3: Process items
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        logger.LogInformation("Processing {Count} items...", input.ItemCount);
        int processedCount = await context.CallActivityAsync<int>(
            nameof(ProcessItemsActivity),
            input.ItemCount);

        // Step 4: Send notification
        string email = input.NotifyEmail ?? "user@example.com";
        context.SetMcpStatus("Sending notification...");
        logger.LogInformation("Sending notification to {Email}...", email);
        await context.CallActivityAsync(
            nameof(SendNotificationActivity),
            $"Order '{input.Description}': {processedCount} items processed, " +
            $"${input.Amount} charged. Notifying {email}.");

        context.SetMcpStatus("Completed");
        return $"Purchase order '{input.Description}' completed: " +
            $"{processedCount}/{input.ItemCount} items processed, " +
            $"${input.Amount} charged. Notification sent to {email}.";
    }
}

[DurableTask(nameof(ValidateOrderActivity))]
public class ValidateOrderActivity : TaskActivity<string, bool>
{
    public override async Task<bool> RunAsync(
        TaskActivityContext context,
        string description)
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        return !string.IsNullOrWhiteSpace(description);
    }
}

[DurableTask(nameof(ProcessItemsActivity))]
public class ProcessItemsActivity : TaskActivity<int, int>
{
    public override async Task<int> RunAsync(
        TaskActivityContext context,
        int itemCount)
    {
        // Simulate processing each item
        await Task.Delay(TimeSpan.FromSeconds(itemCount));
        return itemCount;
    }
}

[DurableTask(nameof(SendNotificationActivity))]
public class SendNotificationActivity : TaskActivity<string, object?>
{
    public override async Task<object?> RunAsync(
        TaskActivityContext context,
        string message)
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        return null;
    }
}