// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Mcp;
using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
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
    /// Registers a <see cref="TaskOrchestrator{TInput, TOutput}"/> or
    /// <see cref="TaskActivity{TInput, TOutput}"/> as an MCP tool backed by
    /// the Durable Task Scheduler.
    /// </summary>
    /// <typeparam name="T">
    /// The orchestrator or activity type. Must derive from
    /// <see cref="TaskOrchestrator{TInput, TOutput}"/> or
    /// <see cref="TaskActivity{TInput, TOutput}"/>.
    /// </typeparam>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The builder for chaining.</returns>
    /// <remarks>
    /// <para>
    /// This method generates an MCP tool from the type metadata and registers
    /// an internal wrapper orchestrator that handles MCP protocol details.
    /// The user's orchestrator runs directly within the wrapper's context;
    /// the user's activity runs as a direct activity call from the wrapper.
    /// </para>
    /// <para>
    /// This method does <strong>not</strong> register
    /// <typeparamref name="T"/> with the Durable Task worker. The caller
    /// must register all orchestrators and activities via
    /// <c>AddDurableTaskWorker</c> / <c>AddTasks</c> as usual. This makes
    /// it easy to add an MCP head to an existing Durable Task application.
    /// </para>
    /// <para>
    /// Use <see cref="McpDurableTaskToolAttribute"/> and
    /// <see cref="DescriptionAttribute"/> on the class to provide tool
    /// metadata (name, description, annotations).
    /// </para>
    /// </remarks>
    [Experimental("MCPEXP0001")]
    public static IMcpServerBuilder WithDurableTaskTool<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
        this IMcpServerBuilder builder)
        where T : class
    {
        Type type = typeof(T);

        // 1. Detect orchestrator vs activity
        bool isOrchestrator = typeof(ITaskOrchestrator).IsAssignableFrom(type);
        bool isActivity = typeof(ITaskActivity).IsAssignableFrom(type);
        if (!isOrchestrator && !isActivity)
        {
            throw new ArgumentException(
                $"Type '{type.Name}' must derive from TaskOrchestrator<TInput, TOutput> " +
                $"or TaskActivity<TInput, TOutput>.",
                nameof(T));
        }

        // 2. Extract TInput and TOutput from the generic base type
        (Type inputType, Type outputType) = ExtractGenericArgs(type, isOrchestrator);

        // 3. Read attributes
        McpDurableTaskToolAttribute? attr = Attribute.GetCustomAttribute(
            type, typeof(McpDurableTaskToolAttribute)) as McpDurableTaskToolAttribute;
        DescriptionAttribute? descAttr = Attribute.GetCustomAttribute(
            type, typeof(DescriptionAttribute)) as DescriptionAttribute;

        string toolName = attr?.Name ?? ToSnakeCase(type.Name);
        string? description = descAttr?.Description;

        // 4. Generate JSON schema from TInput
        JsonElement schema = AIJsonUtilities.CreateJsonSchema(inputType);

        // 5. Build the Tool protocol object
        Tool protocolTool = new()
        {
            Name = toolName,
            Title = attr?.Title,
            Description = description,
            InputSchema = schema,
            Annotations = BuildAnnotations(attr),
            Execution = new ToolExecution
            {
                TaskSupport = ToolTaskSupport.Required,
            },
        };

        // 6. Register DurableTaskMcpServerTool via DI factory (needs DurableTaskClient)
        builder.Services.AddSingleton<McpServerTool>(sp =>
        {
            DurableTaskClient client = sp.GetRequiredService<DurableTaskClient>();
            return new DurableTaskMcpServerTool(protocolTool, client);
        });

        // 7. Determine inner and wrapper task names
        string innerName = GetInnerTaskName(type);
        string wrapperName = $"__mcp_{toolName}";

        // 8. Register wrapper configuration
        McpToolWrapperRegistry.Configs[wrapperName] = new WrapperConfig(
            innerName, isActivity, isOrchestrator ? type : null);

        // 9. Register the wrapper orchestrator with the DT worker. The user's
        //    orchestrator/activity types are NOT registered here — that is the
        //    caller's responsibility via AddDurableTaskWorker / AddTasks.
        Type wrapperType = typeof(McpToolWrapperOrchestrator<,>)
            .MakeGenericType(inputType, outputType);

        IDurableTaskWorkerBuilder workerBuilder =
            builder.Services.AddDurableTaskWorker();
        workerBuilder.AddTasks(tasks =>
        {
            tasks.AddOrchestrator(new TaskName(wrapperName), wrapperType);
        });

        // 10. Map tool name → wrapper orchestrator name
        builder.Services.Configure<DurableTaskMcpOptions>(options =>
        {
            options.MapToolToOrchestration(toolName, wrapperName);
        });

        return builder;
    }

    static (Type InputType, Type OutputType) ExtractGenericArgs(
        Type type,
        bool isOrchestrator)
    {
        Type targetGeneric = isOrchestrator
            ? typeof(TaskOrchestrator<,>)
            : typeof(TaskActivity<,>);

        Type? current = type;
        while (current is not null)
        {
            if (current.IsGenericType &&
                current.GetGenericTypeDefinition() == targetGeneric)
            {
                Type[] args = current.GetGenericArguments();
                return (args[0], args[1]);
            }

            current = current.BaseType;
        }

        throw new ArgumentException(
            $"Cannot infer TInput/TOutput from '{type.Name}'. " +
            $"Ensure it derives from TaskOrchestrator<TInput, TOutput> " +
            $"or TaskActivity<TInput, TOutput>.");
    }

    static ToolAnnotations? BuildAnnotations(McpDurableTaskToolAttribute? attr)
    {
        if (attr is null)
        {
            return null;
        }

        // Only include annotations if at least one property was explicitly set
        if (attr.destructive is null && attr.idempotent is null &&
            attr.openWorld is null && attr.readOnly is null)
        {
            return null;
        }

        return new ToolAnnotations
        {
            DestructiveHint = attr.destructive,
            IdempotentHint = attr.idempotent,
            OpenWorldHint = attr.openWorld,
            ReadOnlyHint = attr.readOnly,
        };
    }

    static string GetInnerTaskName(Type type)
    {
        DurableTaskAttribute? attr = Attribute.GetCustomAttribute(
            type, typeof(DurableTaskAttribute)) as DurableTaskAttribute;
        return attr?.Name.Name is not null and not ""
            ? attr.Name.Name
            : type.Name;
    }

    static string ToSnakeCase(string name)
    {
        // Remove common suffixes
        string[] suffixes = ["Orchestrator", "Activity"];
        foreach (string suffix in suffixes)
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal) &&
                name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        // PascalCase → snake_case
        StringBuilder sb = new();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c))
            {
                if (sb.Length > 0)
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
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