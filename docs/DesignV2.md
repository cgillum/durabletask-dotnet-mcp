# Design V2: Simplified Programming Model for Durable Task MCP Tools

**Version:** 0.3 (Prototype) **Date:** February 2026

---

## 1. Motivation

The V1 programming model (see [DesignV1.md](DesignV1.md)) requires developers to write **three
separate artifacts** for each MCP tool backed by a durable task:

1. A **tool handler class** (e.g., `ProcessDataTool`) containing ~50 lines of boilerplate for
   `WaitForInstanceCompletionAsync`, `McpTaskContext.CurrentTaskId`, cancellation handling, etc.
2. An **orchestrator** that takes `McpOrchestrationInput`, manually calls `GetArguments<T>()`,
   and dispatches to activities.
3. A **`MapToolToOrchestration()` call** in `Program.cs` to wire the tool name to the
   orchestrator name.

This is verbose, error-prone, and obscures the developer's intent. The tool handler classes
are 95% boilerplate that is identical across all tools.

## 2. Goal

Allow developers to register a `TaskOrchestrator<TInput, TOutput>` or
`TaskActivity<TInput, TOutput>` directly as an MCP tool with a single line of code:

```csharp
builder.Services.AddMcpServer(...)
    .AddDurableTaskMcpTaskStore()
    .WithDurableTaskTool<ProcessDataActivity>()
    .WithDurableTaskTool<RunPipelineOrchestrator>()
    .WithDurableTaskTool<ApprovalWorkflowOrchestrator>()
    .WithTools<ApprovalTools>()  // regular tools (mixed model)
    .WithHttpTransport();
```

The framework handles all boilerplate internally: JSON schema generation, tool protocol
metadata, wrapper orchestrator, DT worker registration, and tool-to-orchestration mapping.

## 3. New Components

### 3.1 `McpDurableTaskToolAttribute`

A class-level attribute for decorating orchestrators and activities with MCP tool metadata.
The MCP SDK's `[McpServerTool]` targets methods only, so this attribute provides an idiomatic
way to annotate class-level durable task types.

```csharp
[AttributeUsage(AttributeTargets.Class)]
public sealed class McpDurableTaskToolAttribute : Attribute
{
    public string? Name { get; set; }
    public string? Title { get; set; }
    public bool Destructive { get; set; }
    public bool Idempotent { get; set; }
    public bool OpenWorld { get; set; }
    public bool ReadOnly { get; set; }
}
```

The `TaskSupport` property is intentionally omitted — tools registered via
`WithDurableTaskTool<T>()` always use `ToolTaskSupport.Required`.

**Usage:**

```csharp
[McpDurableTaskTool(Name = "process_data", Destructive = false, OpenWorld = false)]
[Description("Process a batch of data items.")]
public class ProcessDataOrchestrator : TaskOrchestrator<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context, ProcessDataInput input)
    {
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(
            nameof(ProcessDataActivity), input);
    }
}
```

### 3.2 `DurableTaskMcpServerTool` (internal)

A custom `McpServerTool` subclass that the framework creates for each
`WithDurableTaskTool<T>()` registration. Responsibilities:

- **`ProtocolTool`**: Returns a `Tool` with `InputSchema` generated from `TInput` via
  `AIJsonUtilities.CreateJsonSchema()`, `Name`/`Description` from attributes, and
  `Execution.TaskSupport = Required`.
- **`InvokeAsync`**: Retrieves the current task ID via `McpTaskContext.CurrentTaskId`,
  waits for orchestration completion via `WaitForInstanceCompletionAsync`, and returns
  the result. Handles cancellation by terminating the orchestration.

```csharp
internal sealed class DurableTaskMcpServerTool(
    Tool protocolTool,
    DurableTaskClient client) : McpServerTool
{
    public override Tool ProtocolTool => protocolTool;

    public override async ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken)
    {
        string instanceId = McpTaskContext.CurrentTaskId
            ?? throw new InvalidOperationException("No task context.");

        try
        {
            OrchestrationMetadata result =
                await client.WaitForInstanceCompletionAsync(
                    instanceId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);

            return result.RuntimeStatus == OrchestrationRuntimeStatus.Failed
                ? throw new Exception(result.FailureDetails?.ErrorMessage)
                : new CallToolResult { Content = [new() { Text = result.ReadOutputAs<string>() }] };
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(instanceId, "Cancelled");
            throw;
        }
    }
}
```

### 3.3 `McpToolWrapperOrchestrator<TInput, TOutput>` (internal)

An internal wrapper orchestrator that bridges MCP protocol concerns with user-authored
orchestrations or activities. Each `WithDurableTaskTool<T>()` registration creates a wrapper
configured to dispatch to the appropriate inner type.

```text
MCP SDK → CreateTaskAsync → schedules wrapper orchestrator
                                    ↓
                        McpToolWrapperOrchestrator
                        (McpOrchestrationInput → TInput)
                                    ↓
                    ┌───────────────┴───────────────┐
                    │                               │
            Sub-orchestrator                   Activity call
            (user's orchestrator)          (user's activity)
```

**Configuration**: Uses a static `ConcurrentDictionary` keyed by the wrapper's task name to
store the inner task name and dispatch mode (sub-orchestrator vs. activity).

```csharp
internal sealed class McpToolWrapperOrchestrator<TInput, TOutput>
    : TaskOrchestrator<McpOrchestrationInput, TOutput>
{
    internal static readonly ConcurrentDictionary<string, WrapperConfig> Configs = new();

    public override async Task<TOutput> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        var config = Configs[context.Name];
        TInput input = mcpInput.GetArguments<TInput>()!;

        if (config.IsActivity)
            return await context.CallActivityAsync<TOutput>(config.InnerName, input);
        else
            return await context.CallSubOrchestratorAsync<TOutput>(config.InnerName, input);
    }
}

internal record WrapperConfig(string InnerName, bool IsActivity);
```

### 3.4 `WithDurableTaskTool<T>()` Extension Method

The main entry point. Performs the following at registration time:

1. **Detects orchestrator vs. activity** by checking `ITaskOrchestrator` or `ITaskActivity`.
2. **Extracts `TInput` and `TOutput`** from the type hierarchy
   (`TaskOrchestrator<TInput, TOutput>` or `TaskActivity<TInput, TOutput>`).
3. **Reads metadata** from `[McpDurableTaskTool]` and `[Description]` attributes on the class.
4. **Generates JSON schema** from `TInput` using `AIJsonUtilities.CreateJsonSchema()`.
5. **Creates and registers** a `DurableTaskMcpServerTool` instance via `WithTools()`.
6. **Registers the wrapper orchestrator** and the user's type with the DT worker via
   `AddDurableTaskWorker()`.
7. **Maps tool name → wrapper orchestrator name** via `MapToolToOrchestration()`.

## 4. Architecture Diagram

```text
┌─────────────────────────────────────────────────────┐
│  MCP Client (e.g., MCP Inspector)                   │
└────────────────────┬────────────────────────────────┘
                     │ tools/call (with task support)
                     ▼
┌─────────────────────────────────────────────────────┐
│  MCP SDK (McpServerImpl)                            │
│  1. CreateTaskAsync → DurableTaskMcpTaskStore       │
│  2. Task.Run → DurableTaskMcpServerTool.InvokeAsync │
│  3. StoreTaskResultAsync                            │
└────────────────────┬────────────────────────────────┘
                     │
    ┌────────────────┴────────────────┐
    ▼                                 ▼
┌─────────────────┐     ┌─────────────────────────┐
│ CreateTaskAsync │     │ InvokeAsync             │
│ Schedules       │     │ WaitForInstance         │
│ wrapper orch    │     │ CompletionAsync         │
└────────┬────────┘     └─────────────────────────┘
         │
         ▼
┌─────────────────────────────────────────────────────┐
│  McpToolWrapperOrchestrator<TInput, TOutput>        │
│  - Receives McpOrchestrationInput                   │
│  - Extracts TInput via GetArguments<T>()            │
│  - Dispatches to sub-orchestrator or activity       │
└────────────────────┬────────────────────────────────┘
                     │
    ┌────────────────┴────────────────┐
    ▼                                 ▼
┌───────────────────┐    ┌───────────────────────────┐
│ User Orchestrator │    │ User Activity             │
│ (sub-orch call)   │    │ (activity call)           │
│ Pure business     │    │ Pure business logic       │
│ logic with TInput │    │ with TInput               │
└───────────────────┘    └───────────────────────────┘
```

## 5. Developer Experience Comparison

### Before (V1)

```csharp
// Program.cs — verbose wiring
builder.Services.AddDurableTaskWorker(b =>
{
    b.UseDurableTaskScheduler(connectionString);
    b.AddTasks(tasks =>
    {
        tasks.AddOrchestrator<ProcessDataOrchestrator>();
        tasks.AddActivity<ProcessDataActivity>();
    });
});
builder.Services.AddMcpServer(...)
    .AddDurableTaskMcpTaskStore(o =>
        o.MapToolToOrchestration("process_data", nameof(ProcessDataOrchestrator)))
    .WithToolsFromAssembly()
    .WithHttpTransport();

// ProcessDataTool.cs — 50+ lines of boilerplate
[McpServerToolType]
public class ProcessDataTool(DurableTaskClient client)
{
    [McpServerTool(Name = "process_data")]
    [Description("Process a batch of data items.")]
    public async Task<string> ProcessDataAsync(int itemCount, ...)
    {
        string instanceId = McpTaskContext.CurrentTaskId ?? Guid.NewGuid().ToString();
        try
        {
            var result = await client.WaitForInstanceCompletionAsync(instanceId, ...);
            // ... error handling ...
            return result.ReadOutputAs<string>();
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(instanceId, "Cancelled");
            throw;
        }
    }
}

// ProcessDataOrchestrator.cs — MCP-aware
public class ProcessDataOrchestrator : TaskOrchestrator<McpOrchestrationInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context, McpOrchestrationInput mcpInput)
    {
        ProcessDataInput input = mcpInput.GetArguments<ProcessDataInput>()!;
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(..., input);
    }
}
```

### After (V2)

```csharp
// Program.cs — clean one-liner per tool
builder.Services.AddDurableTaskWorker(b => b.UseDurableTaskScheduler(connectionString));
builder.Services.AddMcpServer(...)
    .AddDurableTaskMcpTaskStore()
    .WithDurableTaskTool<ProcessDataOrchestrator>()
    .WithHttpTransport();

// ProcessDataOrchestrator.cs — pure business logic, no MCP boilerplate
[McpDurableTaskTool(Name = "process_data", Destructive = false, OpenWorld = false)]
[Description("Process a batch of data items.")]
public class ProcessDataOrchestrator : TaskOrchestrator<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context, ProcessDataInput input)
    {
        context.SetMcpStatus($"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(..., input);
    }
}
```

## 6. Mixed Model

`WithDurableTaskTool<T>()` is fully additive with other tool registration methods. Developers
can mix durable task-backed tools with regular tools:

```csharp
builder.Services.AddMcpServer(...)
    .AddDurableTaskMcpTaskStore()
    .WithDurableTaskTool<ProcessDataOrchestrator>()  // durable task-backed
    .WithDurableTaskTool<ApprovalWorkflowOrchestrator>()
    .WithTools<ApprovalTools>()     // regular [McpServerTool] methods
    .WithHttpTransport();
```

The `submit_approval` tool (which raises an event to a waiting orchestration) is a good
example of a simple stateless tool that coexists with durable task-backed tools.

## 7. Key Design Decisions

| Decision | Rationale |
| --- | --- |
| Internal wrapper orchestrator | Users write plain `TaskOrchestrator<TInput, TOutput>` — no MCP awareness needed. The wrapper handles `McpOrchestrationInput`, TTL metadata, and dispatching. |
| `WithDurableTaskTool<T>()` naming | Follows MCP SDK's `With*` convention for `IMcpServerBuilder` methods. |
| Auto-registration with DT worker | Eliminates the need for separate `AddTasks()` calls for tool-registered types. |
| `[McpDurableTaskTool]` attribute | SDK's `[McpServerTool]` targets methods. We need a class-level attribute. Name clearly indicates it's for durable task tool classes. |
| `TaskSupport = Required` | Tools registered via this API are always long-running orchestrations. Clients should always invoke them as tasks. |
| No `McpOrchestrator` base class | Avoids coupling user code to MCP-specific types. Users can test orchestrators independently without any MCP infrastructure. |

## 8. Limitations and Future Work

- **`ScopeRequests = false`** is still required because `DurableTaskMcpServerTool.InvokeAsync`
  blocks inside the SDK's `Task.Run`.
- **`McpTaskContext.CurrentTaskId`** still uses a reflection hack to access the SDK's internal
  `TaskExecutionContext`. This should be resolved upstream (see `spec-feedback.md`).
