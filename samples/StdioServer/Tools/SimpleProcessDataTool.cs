// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using ModelContextProtocol.Server;

namespace StdioServer.Tools;

/// <summary>
/// A simple long-running tool for the stdio transport sample.
/// Identical pattern to the Streamable HTTP sample's ProcessDataTool.
/// </summary>
[McpServerToolType]
public class SimpleProcessDataTool(DurableTaskClient client)
{
    [McpServerTool(
        Name = "process_data",
        Destructive = false,
        OpenWorld = false)]
    [Description("Process a batch of data items. This is a long-running operation.")]
    public async Task<string> ProcessDataAsync(
        [Description("Number of items to process")] int itemCount = 10,
        [Description("Simulated delay per item in seconds")] int delayPerItemSeconds = 2,
        CancellationToken cancellationToken = default)
    {
        string instanceId = McpTaskContext.CurrentTaskId ?? Guid.NewGuid().ToString();

        SimpleProcessDataInput input = new SimpleProcessDataInput(itemCount, delayPerItemSeconds);

        await client.ScheduleNewOrchestrationInstanceAsync(
            nameof(SimpleProcessDataOrchestrator),
            input,
            new StartOrchestrationOptions(instanceId),
            cancellationToken);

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

public record SimpleProcessDataInput(int ItemCount, int DelayPerItemSeconds);

/// <summary>
/// Simple wrapper orchestration that runs the <see cref="SimpleProcessDataActivity"/>.
/// </summary>
[DurableTask(nameof(SimpleProcessDataOrchestrator))]
public class SimpleProcessDataOrchestrator : TaskOrchestrator<SimpleProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        SimpleProcessDataInput input)
    {
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(nameof(SimpleProcessDataActivity), input);
    }
}

[DurableTask(nameof(SimpleProcessDataActivity))]
public class SimpleProcessDataActivity : TaskActivity<SimpleProcessDataInput, string>
{
    public override async Task<string> RunAsync(TaskActivityContext context, SimpleProcessDataInput input)
    {
        for (int i = 1; i <= input.ItemCount; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(input.DelayPerItemSeconds));
        }

        return $"Successfully processed {input.ItemCount} items.";
    }
}