// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Non-generic registry for wrapper orchestrator configurations, keyed by the
/// wrapper's task name. Shared across all closed generic instantiations of
/// <see cref="McpToolWrapperOrchestrator{TInput, TOutput}"/>.
/// </summary>
static class McpToolWrapperRegistry
{
    /// <summary>
    /// Configuration entries keyed by the wrapper orchestrator's task name.
    /// </summary>
    internal static ConcurrentDictionary<string, WrapperConfig> Configs { get; } = new();
}

/// <summary>
/// Internal wrapper orchestrator that bridges MCP protocol concerns with
/// user-authored orchestrations or activities. Each
/// <see cref="DurableTaskMcpServiceCollectionExtensions.WithDurableTaskTool{T}"/>
/// registration creates a wrapper configured to dispatch to the appropriate
/// inner type.
/// </summary>
/// <remarks>
/// For <b>orchestrator</b> tools the inner orchestrator is instantiated
/// directly and its <c>RunAsync</c> is invoked within the wrapper's
/// <see cref="TaskOrchestrationContext"/>. This ensures that calls to
/// <see cref="McpOrchestrationExtensions.SetMcpStatus"/> and
/// <see cref="McpOrchestrationExtensions.WaitForMcpInputAsync{T}"/> set
/// custom status on the wrapper orchestration — the one whose instance ID
/// matches the MCP task ID — so the status is visible to the MCP task
/// store.  For <b>activity</b> tools the wrapper calls the activity via
/// <see cref="TaskOrchestrationContext.CallActivityAsync{TResult}"/>.
/// </remarks>
/// <typeparam name="TInput">The user-facing input type.</typeparam>
/// <typeparam name="TOutput">The orchestration output type.</typeparam>
sealed class McpToolWrapperOrchestrator<TInput, TOutput>
    : TaskOrchestrator<McpOrchestrationInput, TOutput>
{
    /// <inheritdoc/>
    public override async Task<TOutput> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        if (!McpToolWrapperRegistry.Configs.TryGetValue(
            context.Name, out WrapperConfig? config))
        {
            throw new InvalidOperationException(
                $"No wrapper configuration found for orchestrator " +
                $"'{context.Name}'.");
        }

        TInput input = mcpInput.GetArguments<TInput>()!;

        if (config.IsActivity)
        {
            return await context.CallActivityAsync<TOutput>(
                config.InnerName, input);
        }
        else
        {
            // Run the user's orchestrator directly within this context so
            // custom status (SetMcpStatus / WaitForMcpInputAsync) propagates
            // to the wrapper orchestration visible to the MCP task store.
            TaskOrchestrator<TInput, TOutput> inner =
                (TaskOrchestrator<TInput, TOutput>)Activator.CreateInstance(
                    config.InnerType!)!;
            return await inner.RunAsync(context, input);
        }
    }
}

/// <summary>
/// Configuration for a wrapper orchestrator instance.
/// </summary>
/// <param name="InnerName">
/// The task name of the inner orchestrator or activity.
/// </param>
/// <param name="IsActivity">
/// <see langword="true"/> if the inner type is an activity;
/// <see langword="false"/> if it is an orchestrator.
/// </param>
/// <param name="InnerType">
/// The CLR type of the inner orchestrator. <see langword="null"/> when
/// <paramref name="IsActivity"/> is <see langword="true"/> (activities are
/// dispatched by name via <see cref="TaskOrchestrationContext.CallActivityAsync{TResult}"/>).
/// </param>
sealed record WrapperConfig(string InnerName, bool IsActivity, Type? InnerType = null);