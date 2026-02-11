// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using ModelContextProtocol.Server;

namespace StreamableHttpServer.Tools;

/// <summary>
/// A multi-step pipeline tool backed by a full Durable Task orchestration.
/// Demonstrates the advanced pattern: the orchestration coordinates multiple
/// activities (validation → processing → notification) in sequence and
/// uses <see cref="McpOrchestrationExtensions.SetMcpStatus"/> to report
/// progress to MCP clients.
/// </summary>
[McpServerToolType]
public class RunPipelineTool(DurableTaskClient client)
{
    [McpServerTool(
        Name = "run_pipeline",
        Destructive = false,
        OpenWorld = false)]
    [Description(
        "Run a multi-step data processing pipeline with validation, " +
        "processing, and notification stages.")]
    public async Task<string> RunPipelineAsync(
        [Description("Description of the data to process")]
        string dataDescription,
        [Description("Number of items in the batch")]
        int itemCount = 5,
        [Description("Email address to notify on completion")]
        string? notifyEmail = null,
        CancellationToken cancellationToken = default)
    {
        string instanceId =
            McpTaskContext.CurrentTaskId ?? Guid.NewGuid().ToString();

        PipelineInput input = new(
            dataDescription, itemCount, notifyEmail ?? "user@example.com");

        await client.ScheduleNewOrchestrationInstanceAsync(
            nameof(RunPipelineOrchestrator),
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
                    $"Pipeline failed: {result.FailureDetails?.ErrorMessage}");
            }

            return result.ReadOutputAs<string>() ?? "Pipeline completed.";
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(
                instanceId, "Cancelled (TTL expired or client request)");
            throw;
        }
    }
}

public record PipelineInput(
    string DataDescription,
    int ItemCount,
    string NotifyEmail);

/// <summary>
/// Multi-step orchestration that coordinates validation, processing,
/// and notification. Uses <see cref="McpOrchestrationExtensions"/> to
/// report step-by-step progress to MCP clients.
/// </summary>
[DurableTask(nameof(RunPipelineOrchestrator))]
public class RunPipelineOrchestrator
    : TaskOrchestrator<PipelineInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        PipelineInput input)
    {
        ILogger logger = context
            .CreateReplaySafeLogger<RunPipelineOrchestrator>();

        // Step 1: Validate input
        context.SetMcpStatus("Step 1/3: Validating input", progress: 0.0);
        logger.LogInformation("Step 1/3: Validating input...");
        bool isValid = await context.CallActivityAsync<bool>(
            nameof(ValidateInputActivity), input.DataDescription);

        if (!isValid)
        {
            return $"Pipeline aborted: invalid input data " +
                $"'{input.DataDescription}'.";
        }

        // Step 2: Process items
        context.SetMcpStatus(
            $"Step 2/3: Processing {input.ItemCount} items",
            progress: 0.33);
        logger.LogInformation(
            "Step 2/3: Processing {Count} items...", input.ItemCount);
        int processedCount = await context.CallActivityAsync<int>(
            nameof(ProcessItemsActivity), input.ItemCount);

        // Step 3: Send notification
        context.SetMcpStatus(
            "Step 3/3: Sending notification",
            progress: 0.66);
        logger.LogInformation(
            "Step 3/3: Sending notification to {Email}...",
            input.NotifyEmail);
        await context.CallActivityAsync(
            nameof(SendNotificationActivity),
            $"Pipeline complete: processed {processedCount} items " +
            $"for '{input.DataDescription}'. " +
            $"Notifying {input.NotifyEmail}.");

        context.SetMcpStatus("Completed", progress: 1.0);
        return $"Pipeline completed successfully: validated, " +
            $"processed {processedCount}/{input.ItemCount} items, " +
            $"and notified {input.NotifyEmail}.";
    }
}

[DurableTask(nameof(ValidateInputActivity))]
public class ValidateInputActivity : TaskActivity<string, bool>
{
    public override async Task<bool> RunAsync(
        TaskActivityContext context,
        string dataDescription)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        return !string.IsNullOrWhiteSpace(dataDescription);
    }
}

[DurableTask(nameof(ProcessItemsActivity))]
public class ProcessItemsActivity : TaskActivity<int, int>
{
    public override async Task<int> RunAsync(
        TaskActivityContext context,
        int itemCount)
    {
        await Task.Delay(TimeSpan.FromSeconds(itemCount * 2));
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