// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Mcp;

namespace StdioServer.Orchestrations;

public record SimpleProcessDataInput(
    int ItemCount,
    int DelayPerItemSeconds);

/// <summary>
/// Simple orchestration that delegates to a single activity.
/// Registered as an MCP tool via <c>WithDurableTaskTool</c>.
/// </summary>
[DurableTask(nameof(SimpleProcessDataOrchestrator))]
[McpDurableTaskTool(
    Name = "process_data",
    Destructive = false,
    OpenWorld = false)]
[Description("Process a batch of data items. This is a long-running operation.")]
public class SimpleProcessDataOrchestrator
    : TaskOrchestrator<SimpleProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        SimpleProcessDataInput input)
    {
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(nameof(SimpleProcessDataActivity), input);
    }
}

/// <summary>
/// Activity that performs the actual data processing work.
/// </summary>
[DurableTask(nameof(SimpleProcessDataActivity))]
public class SimpleProcessDataActivity
    : TaskActivity<SimpleProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskActivityContext context,
        SimpleProcessDataInput input)
    {
        for (int i = 1; i <= input.ItemCount; i++)
        {
            await Task.Delay(
                TimeSpan.FromSeconds(input.DelayPerItemSeconds));
        }

        return $"Successfully processed {input.ItemCount} items.";
    }
}