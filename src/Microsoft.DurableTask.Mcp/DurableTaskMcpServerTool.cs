// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;
using Microsoft.DurableTask.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// A custom <see cref="McpServerTool"/> subclass that represents a Durable Task
/// orchestration or activity registered as an MCP tool. Created automatically by
/// <see cref="DurableTaskMcpServiceCollectionExtensions.WithDurableTaskTool{T}"/>.
/// </summary>
/// <remarks>
/// The <see cref="InvokeAsync"/> implementation waits for the underlying
/// orchestration to complete and returns the result. The orchestration itself
/// is scheduled by <see cref="DurableTaskMcpTaskStore.CreateTaskAsync"/>.
/// </remarks>
sealed class DurableTaskMcpServerTool : McpServerTool
{
    readonly Tool protocolTool;
    readonly DurableTaskClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="DurableTaskMcpServerTool"/> class.
    /// </summary>
    /// <param name="protocolTool">The MCP tool protocol metadata.</param>
    /// <param name="client">The Durable Task client for orchestration management.</param>
    internal DurableTaskMcpServerTool(Tool protocolTool, DurableTaskClient client)
    {
        this.protocolTool = protocolTool;
        this.client = client;
    }

    /// <inheritdoc/>
    public override Tool ProtocolTool => this.protocolTool;

    /// <inheritdoc/>
    public override IReadOnlyList<object> Metadata => [];

    /// <summary>
    /// Waits for the orchestration (already scheduled by
    /// <see cref="DurableTaskMcpTaskStore.CreateTaskAsync"/>) to complete and
    /// returns its output as a <see cref="CallToolResult"/>.
    /// </summary>
    [Experimental("MCPEXP0001")]
    public override async ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        string instanceId = McpTaskContext.CurrentTaskId
            ?? throw new InvalidOperationException(
                "No MCP task context available. This tool must be invoked " +
                "as a task (with task augmentation enabled).");

        try
        {
            OrchestrationMetadata result = await this.client
                .WaitForInstanceCompletionAsync(
                    instanceId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);

            if (result.RuntimeStatus == OrchestrationRuntimeStatus.Failed)
            {
                string message = result.FailureDetails?.ErrorMessage
                    ?? "Orchestration failed with no error details.";
                throw new InvalidOperationException(message);
            }

            string output = result.ReadOutputAs<string>()
                ?? "Completed with no output.";

            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = output }],
            };
        }
        catch (OperationCanceledException)
        {
            // Do NOT terminate the orchestration here. The MCP SDK may cancel
            // the tool execution when the task transitions to input_required
            // or when polling takes over. The orchestration should continue
            // running in DTS so it can resume when input arrives.
            throw;
        }
    }
}