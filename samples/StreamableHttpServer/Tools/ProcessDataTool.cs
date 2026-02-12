// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using ModelContextProtocol.Server;

namespace StreamableHttpServer.Tools;

/// <summary>
/// A simple long-running tool backed by a single Durable Task activity.
/// The orchestration is scheduled by <see cref="DurableTaskMcpTaskStore"/> when the
/// tool is invoked as a task. The tool handler waits for the orchestration to complete
/// and returns the result.
/// </summary>
[McpServerToolType]
public class ProcessDataTool(DurableTaskClient client)
{
    [McpServerTool(
        Name = "process_data",
        Destructive = false,
        OpenWorld = false)]
    [Description("Process a batch of data items. This is a long-running operation that processes items one by one.")]
    public async Task<string> ProcessDataAsync(
        [Description("Number of items to process")] int itemCount = 10,
        [Description("Simulated delay per item in seconds")] int delayPerItemSeconds = 3,
        CancellationToken cancellationToken = default)
    {
        // The store already scheduled the orchestration in CreateTaskAsync.
        // Get the task/instance ID and wait for completion.
        string instanceId = McpTaskContext.CurrentTaskId ?? Guid.NewGuid().ToString();

        try
        {
            OrchestrationMetadata result = await client.WaitForInstanceCompletionAsync(
                instanceId,
                getInputsAndOutputs: true,
                cancellation: cancellationToken);

            if (result.RuntimeStatus == OrchestrationRuntimeStatus.Failed)
            {
                throw new Exception($"Processing failed: {result.FailureDetails?.ErrorMessage}");
            }

            return result.ReadOutputAs<string>() ?? "Processing completed.";
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(instanceId, "Cancelled (TTL expired or client request)");
            throw;
        }
    }
}

public record ProcessDataInput(int ItemCount, int DelayPerItemSeconds);

/// <summary>
/// Orchestration that processes data items. Receives <see cref="McpOrchestrationInput"/>
/// from the task store, extracts the tool arguments, and calls the activity.
/// </summary>
[DurableTask(nameof(ProcessDataOrchestrator))]
public class ProcessDataOrchestrator : TaskOrchestrator<McpOrchestrationInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        ProcessDataInput input = mcpInput.GetArguments<ProcessDataInput>()
            ?? new ProcessDataInput(10, 3);
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(nameof(ProcessDataActivity), input);
    }
}

/// <summary>
/// Activity that performs the actual data processing work.
/// This runs as a durable activity within an orchestration.
/// </summary>
[DurableTask(nameof(ProcessDataActivity))]
public class ProcessDataActivity : TaskActivity<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(TaskActivityContext context, ProcessDataInput input)
    {
        // Simulate processing items one by one
        for (int i = 1; i <= input.ItemCount; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(input.DelayPerItemSeconds));
        }

        return $"Successfully processed {input.ItemCount} items (took ~{input.ItemCount * input.DelayPerItemSeconds}s).";
    }
}