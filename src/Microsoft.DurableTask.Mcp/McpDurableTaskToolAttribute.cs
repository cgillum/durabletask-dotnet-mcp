// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Marks a <see cref="TaskOrchestrator{TInput, TOutput}"/> or
/// <see cref="TaskActivity{TInput, TOutput}"/> class for automatic registration
/// as an MCP tool via
/// <see cref="DurableTaskMcpServiceCollectionExtensions.WithDurableTaskTool{T}"/>.
/// </summary>
/// <remarks>
/// <para>
/// This attribute provides MCP tool metadata (name, title, annotations) at the
/// class level. It mirrors the properties of the MCP SDK's
/// <c>McpServerToolAttribute</c>, which targets methods rather than classes.
/// </para>
/// <para>
/// The <c>TaskSupport</c> property is intentionally omitted — tools registered
/// via <c>WithDurableTaskTool&lt;T&gt;()</c> always use
/// <c>ToolTaskSupport.Required</c>.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class)]
public sealed class McpDurableTaskToolAttribute : Attribute
{
    // Defaults based on the MCP spec
    const bool destructiveDefault = true;
    const bool idempotentDefault = false;
    const bool openWorldDefault = true;
    const bool readOnlyDefault = false;

    // Nullable backing fields so we can distinguish "not set" from "set to default"
    internal bool? destructive;
    internal bool? idempotent;
    internal bool? openWorld;
    internal bool? readOnly;

    /// <summary>
    /// Gets or sets the programmatic name of the tool.
    /// </summary>
    /// <remarks>
    /// If <see langword="null"/>, the name is derived from the class name.
    /// </remarks>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets a human-readable title for the tool.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the tool might perform
    /// destructive updates to its environment. Default is <see langword="true"/>.
    /// </summary>
    public bool Destructive
    {
        get => this.destructive ?? destructiveDefault;
        set => this.destructive = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether calling the tool repeatedly
    /// with the same arguments has no additional effect. Default is
    /// <see langword="false"/>.
    /// </summary>
    public bool Idempotent
    {
        get => this.idempotent ?? idempotentDefault;
        set => this.idempotent = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether this tool can interact with
    /// an open world of external entities. Default is <see langword="true"/>.
    /// </summary>
    public bool OpenWorld
    {
        get => this.openWorld ?? openWorldDefault;
        set => this.openWorld = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether this tool only performs read
    /// operations without changing state. Default is <see langword="false"/>.
    /// </summary>
    public bool ReadOnly
    {
        get => this.readOnly ?? readOnlyDefault;
        set => this.readOnly = value;
    }
}