// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Mcp;

namespace StreamableHttpServer.Orchestrations;

public record ProcessDataInput(int ItemCount, int DelayPerItemSeconds);

/// <summary>
/// A simple orchestration that delegates to a single activity.
/// Registered as an MCP tool via <c>WithDurableTaskTool</c>.
/// </summary>
[DurableTask(nameof(ProcessDataOrchestrator))]
[McpDurableTaskTool(
    Name = "process_data",
    Destructive = false,
    OpenWorld = false)]
[Description(
    "Process a batch of data items. This is a long-running " +
    "operation that processes items one by one.")]
public class ProcessDataOrchestrator : TaskOrchestrator<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        ProcessDataInput input)
    {
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(
            nameof(ProcessDataActivity),
            input);
    }
}

/// <summary>
/// Activity that performs the actual data processing work.
/// </summary>
[DurableTask(nameof(ProcessDataActivity))]
public class ProcessDataActivity : TaskActivity<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskActivityContext context,
        ProcessDataInput input)
    {
        for (int i = 1; i <= input.ItemCount; i++)
        {
            await Task.Delay(
                TimeSpan.FromSeconds(input.DelayPerItemSeconds));
        }

        int totalSeconds = input.ItemCount * input.DelayPerItemSeconds;
        return $"Successfully processed {input.ItemCount} items " +
            $"(took ~{totalSeconds}s).";
    }
}