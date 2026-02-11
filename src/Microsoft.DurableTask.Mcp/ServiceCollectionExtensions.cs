// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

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

        builder.Services.TryAddSingleton<IMcpTaskStore>(sp =>
        {
            DurableTaskClient client = sp.GetRequiredService<DurableTaskClient>();
            IOptions<DurableTaskMcpOptions>? options = sp.GetService<IOptions<DurableTaskMcpOptions>>();
            Microsoft.Extensions.Logging.ILogger<DurableTaskMcpTaskStore>? logger = sp.GetService<Microsoft.Extensions.Logging.ILogger<DurableTaskMcpTaskStore>>();
            return new DurableTaskMcpTaskStore(client, options, logger);
        });

        return builder;
    }
}