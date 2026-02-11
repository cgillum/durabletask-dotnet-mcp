// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for registering the Durable Task-backed MCP task store.
/// </summary>
public static class DurableTaskMcpServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="DurableTaskMcpTaskStore"/> as the <see cref="IMcpTaskStore"/> implementation.
    /// </summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <param name="configure">Optional callback to configure <see cref="DurableTaskMcpOptions"/>.</param>
    /// <returns>The builder for chaining.</returns>
    /// <remarks>
    /// This method requires that a <see cref="DurableTaskClient"/> is already registered in the
    /// service collection (e.g., via <c>AddDurableTaskClient().UseDurableTaskScheduler()</c>).
    /// </remarks>
    public static IMcpServerBuilder AddDurableTaskMcpTaskStore(
        this IMcpServerBuilder builder,
        Action<DurableTaskMcpOptions>? configure = null)
    {
        if (configure is not null)
        {
            builder.Services.Configure(configure);
        }

        // Register the DurableTaskMcpTaskStore as a singleton.
        // We intentionally don't depend on IOptions<McpServerOptions> to avoid circular dependencies.
        builder.Services.TryAddSingleton<DurableTaskMcpTaskStore>(sp =>
        {
            DurableTaskClient client = sp.GetRequiredService<DurableTaskClient>();
            IOptions<DurableTaskMcpOptions>? options = sp.GetService<IOptions<DurableTaskMcpOptions>>();
            Microsoft.Extensions.Logging.ILogger<DurableTaskMcpTaskStore>? logger = sp.GetService<Microsoft.Extensions.Logging.ILogger<DurableTaskMcpTaskStore>>();
            return new DurableTaskMcpTaskStore(client, options, logger);
        });

        builder.Services.TryAddSingleton<IMcpTaskStore>(sp => sp.GetRequiredService<DurableTaskMcpTaskStore>());

        // Wire the task store into McpServerOptions so the MCP SDK recognizes task support.
        // We use IPostConfigureOptions to avoid circular dependency with IOptions<McpServerOptions>.
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<McpServerOptions>, PostConfigureMcpServerTaskStore>());

        return builder;
    }

    /// <summary>
    /// Post-configures <see cref="McpServerOptions"/> to set the <see cref="McpServerOptions.TaskStore"/>
    /// from the DI-registered <see cref="DurableTaskMcpTaskStore"/> when one is not already set.
    /// </summary>
    sealed class PostConfigureMcpServerTaskStore(DurableTaskMcpTaskStore taskStore)
        : IPostConfigureOptions<McpServerOptions>
    {
        public void PostConfigure(string? name, McpServerOptions options)
        {
            options.TaskStore ??= taskStore;
        }
    }
}