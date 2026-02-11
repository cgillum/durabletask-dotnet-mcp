// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Extension methods on <see cref="TaskOrchestrationContext"/> that provide
/// clean SDK gestures for communicating MCP task status and requesting
/// client input from within an orchestration.
/// </summary>
public static class McpOrchestrationExtensions
{
    /// <summary>
    /// The well-known event name used for MCP client input delivery.
    /// </summary>
    public const string McpInputEventName = "mcp:input";

    /// <summary>
    /// Sets a <c>working</c> status message visible to the MCP client when
    /// polling for task status via <c>tasks/get</c>.
    /// </summary>
    /// <param name="context">The orchestration context.</param>
    /// <param name="message">A human-readable status message.</param>
    /// <param name="progress">
    /// Optional progress indicator in the range 0.0–1.0.
    /// </param>
    public static void SetMcpStatus(
        this TaskOrchestrationContext context,
        string message,
        double? progress = null)
    {
        context.SetCustomStatus(new McpTaskCustomStatus
        {
            McpStatus = "working",
            Message = message,
            Progress = progress,
        });
    }

    /// <summary>
    /// Signals that the orchestration needs input from the MCP client and
    /// suspends until that input is received. The task status is set to
    /// <c>input_required</c> while waiting and automatically restored to
    /// <c>working</c> once the input arrives.
    /// </summary>
    /// <typeparam name="T">The expected type of the input.</typeparam>
    /// <param name="context">The orchestration context.</param>
    /// <param name="message">
    /// A message describing what input is needed.
    /// </param>
    /// <returns>The input provided by the MCP client.</returns>
    public static async Task<T> WaitForMcpInputAsync<T>(
        this TaskOrchestrationContext context,
        string message)
    {
        context.SetCustomStatus(new McpTaskCustomStatus
        {
            McpStatus = "input_required",
            Message = message,
        });

        T result = await context.WaitForExternalEvent<T>(McpInputEventName);

        // Automatically restore status to "working" after input is received
        context.SetCustomStatus(new McpTaskCustomStatus
        {
            McpStatus = "working",
            Message = "Resuming after input received.",
        });

        return result;
    }
}