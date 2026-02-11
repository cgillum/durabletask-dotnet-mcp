// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Provides access to the current MCP task ID when executing within an MCP tool handler.
/// </summary>
/// <remarks>
/// This uses reflection to access the internal <c>TaskExecutionContext</c> class in the MCP SDK.
/// This is a workaround; ideally the MCP SDK would expose a public API for this.
/// </remarks>
public static class McpTaskContext
{
    static readonly PropertyInfo? currentProp;
    static readonly PropertyInfo? taskIdProp;

    static McpTaskContext()
    {
        Type? contextType = typeof(ModelContextProtocol.IMcpTaskStore).Assembly
            .GetType("ModelContextProtocol.Server.TaskExecutionContext");
        currentProp = contextType?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
        taskIdProp = contextType?.GetProperty("TaskId");
    }

    /// <summary>
    /// Gets the current MCP task ID, if executing within an MCP task context.
    /// Returns <see langword="null"/> if not in a task context.
    /// </summary>
    public static string? CurrentTaskId
    {
        get
        {
            object? context = currentProp?.GetValue(null);
            return context != null ? taskIdProp?.GetValue(context) as string : null;
        }
    }
}