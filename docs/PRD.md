# Product Requirements Document: MCP Tasks + Durable Task SDK Integration

**Version:** 0.1 (Prototype) **Date:** February 2026 **Author:** Generated via Copilot CLI, with
engineering input

---

## 1. Problem Statement

The [MCP Task specification][mcp-tasks] defines a protocol-level mechanism for long-running, durable
operations in MCP servers. Tasks are state machines that allow clients to submit work, poll for
status, retrieve results, and cancel operations—all via standardized JSON-RPC methods (`tasks/get`,
`tasks/result`, `tasks/list`, `tasks/cancel`).

However, building a robust, production-grade implementation of MCP Tasks requires:

- **Durable state management** — Tasks must survive server restarts and failures.
- **Reliable execution** — Long-running operations must complete even if the server process crashes.
- **Observability** — Operators need visibility into task status, execution history, and failures.
- **Scalability** — The backend must handle concurrent task executions efficiently.

The [Durable Task SDK for .NET][dt-sdk] with the [Durable Task Scheduler (DTS)][dts] backend
provides all of these capabilities as a managed service. This prototype demonstrates how to bridge
MCP Tasks to Durable Task orchestrations, giving MCP server developers a production-ready task
backend with built-in reliability, observability, and scalability.

[mcp-tasks]: https://modelcontextprotocol.io/specification/draft/basic/utilities/tasks
[dt-sdk]: https://github.com/microsoft/durabletask-dotnet
[dts]: https://learn.microsoft.com/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler

## 2. Goals

### Primary Goals

1. **Implement `IMcpTaskStore`** using the Durable Task SDK, mapping MCP task lifecycle to
   orchestration instances.
2. **DTS is the source of truth for all task state.** Task metadata (TTL, poll interval, session
   ID, and tool arguments) is stored in the DTS orchestration input. The task store queries DTS
   directly for status, results, and input—never relying on in-memory caches for durable state.
   This ensures that **all tasks automatically resume after an MCP server restart** without
   losing state.
3. **Support two developer patterns** for implementing task-backed tools:
   - **Simple (Activity-based):** A tool's work is a single function. The library wraps it in an
     auto-generated orchestration.
   - **Advanced (Orchestration-based):** A tool's work is a full durable orchestration with multiple
     steps, retries, fan-out/fan-in, etc.
4. **Demonstrate DTS value proposition:** Reliability, observability (DTS Dashboard), and managed
   infrastructure.
5. **Create a reusable library** (`Microsoft.DurableTask.Mcp`) that any MCP server developer can
   reference.
6. **Provide sample applications** demonstrating both Streamable HTTP and stdio transports.

### Secondary Goals

1. Capture **spec feedback and limitations** discovered during implementation for the MCP Task
   specification authors.
2. Support **human-in-the-loop** scenarios via MCP's `input_required` status mapped to Durable Task
   `WaitForExternalEvent`.
3. Support both the **DTS emulator** (Docker, local dev) and **Azure DTS** (production) via
   connection string configuration.

### Non-Goals (for this prototype)

- Production-quality error handling and edge cases.
- Full multi-tenant/multi-session isolation.
- Client-side task support (only server-side `tools/call` tasks).
- Performance benchmarking or load testing.

## 3. User Scenarios

### Scenario 1: Simple Long-Running Tool (Activity-Based)

A developer wants to expose a tool called `process_data` that performs CPU-intensive or I/O-heavy
work. The tool runs for 30+ seconds and should not block the MCP request/response cycle.

The task store automatically schedules the orchestration when the tool is invoked as a task, using
the `MapToolToOrchestration()` mapping configured at startup. The tool handler simply waits for the
orchestration to complete.

**Developer experience — startup registration:**

```csharp
builder.Services.AddMcpServer(options =>
{
    options.ScopeRequests = false; // Required for task-backed tools
})
.AddDurableTaskMcpTaskStore(taskOptions =>
{
    taskOptions.MapToolToOrchestration("process_data",
        nameof(ProcessDataOrchestrator));
})
.WithHttpTransport()
.WithToolsFromAssembly();
```

**Developer experience — tool handler:**

```csharp
public class ProcessDataTool(DurableTaskClient client)
{
    [McpServerTool(Name = "process_data")]
    [Description("Process a batch of data items.")]
    public async Task<string> ProcessDataAsync(
        int itemCount = 10,
        CancellationToken cancellationToken = default)
    {
        // The store already scheduled the orchestration
        // in CreateTaskAsync. Just wait for it.
        string instanceId = McpTaskContext.CurrentTaskId
            ?? Guid.NewGuid().ToString();

        try
        {
            var result =
                await client.WaitForInstanceCompletionAsync(
                    instanceId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);
            return result.ReadOutputAs<string>()
                ?? "Processing completed.";
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(instanceId,
                "Cancelled (TTL expired or client request)");
            throw;
        }
    }
}
```

**Developer experience — orchestration + activity:**

Orchestrations receive `McpOrchestrationInput` (which wraps the tool arguments plus MCP metadata
like TTL, poll interval, and session ID) and use `GetArguments<T>()` to deserialize the typed input.

```csharp
[DurableTask(nameof(ProcessDataOrchestrator))]
public class ProcessDataOrchestrator
    : TaskOrchestrator<McpOrchestrationInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        var input = mcpInput.GetArguments<ProcessDataInput>()
            ?? new ProcessDataInput(10);
        context.SetMcpStatus(
            $"Processing {input.ItemCount} items...");
        return await context.CallActivityAsync<string>(
            nameof(ProcessDataActivity), input);
    }
}

[DurableTask(nameof(ProcessDataActivity))]
public class ProcessDataActivity
    : TaskActivity<ProcessDataInput, string>
{
    public override async Task<string> RunAsync(
        TaskActivityContext context, ProcessDataInput input)
    {
        await Task.Delay(
            TimeSpan.FromSeconds(input.ItemCount * 3));
        return $"Processed {input.ItemCount} items.";
    }
}
```

### Scenario 2: Multi-Step Pipeline Tool (Orchestration-Based)

A developer wants to expose a tool called `run_pipeline` that orchestrates multiple steps:
validation, processing, and notification.

**Developer experience — tool handler:**

```csharp
public class RunPipelineTool(DurableTaskClient client)
{
    [McpServerTool(Name = "run_pipeline")]
    [Description("Run a multi-step data pipeline.")]
    public async Task<string> RunPipelineAsync(
        string dataDescription,
        int itemCount = 5,
        CancellationToken cancellationToken = default)
    {
        // Store already scheduled the orchestration
        string instanceId = McpTaskContext.CurrentTaskId
            ?? Guid.NewGuid().ToString();

        try
        {
            var result =
                await client.WaitForInstanceCompletionAsync(
                    instanceId,
                    getInputsAndOutputs: true,
                    cancellation: cancellationToken);
            return result.ReadOutputAs<string>()
                ?? "Pipeline completed.";
        }
        catch (OperationCanceledException)
        {
            await client.TerminateInstanceAsync(instanceId,
                "Cancelled (TTL expired or client request)");
            throw;
        }
    }
}
```

**Developer experience — orchestration:**

```csharp
[DurableTask(nameof(RunPipelineOrchestrator))]
public class RunPipelineOrchestrator
    : TaskOrchestrator<McpOrchestrationInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        var input = mcpInput.GetArguments<PipelineInput>()
            ?? new PipelineInput("unknown", 5, null);

        context.SetMcpStatus("Step 1/3: Validating",
            progress: 0.0);
        await context.CallActivityAsync(
            "ValidateInput", input);

        context.SetMcpStatus("Step 2/3: Processing",
            progress: 0.33);
        int count = await context.CallActivityAsync<int>(
            "ProcessItems", input.ItemCount);

        context.SetMcpStatus("Step 3/3: Notifying",
            progress: 0.66);
        await context.CallActivityAsync(
            "SendNotification", count);

        return $"Pipeline completed: processed {count}"
            + " items.";
    }
}
```

### Scenario 3: Task Cancellation

A client starts a long-running task, then sends `tasks/cancel`. The MCP server terminates the
underlying Durable Task orchestration, and the task transitions to `cancelled` status.

### Scenario 4: Human-in-the-Loop (Approval Workflow)

An orchestration reaches a point where it needs human approval. It sets its custom status to
`"input_required"` and suspends on an external event. The MCP task store maps this to the MCP
`input_required` status, signaling to the client that input is needed. The client gathers the
decision (e.g., via elicitation) and invokes a second tool that raises the external event, resuming
the orchestration.

**Developer experience — orchestration:**

```csharp
[McpServerTool(Name = "approval_workflow"), DurableTask]
public class ApprovalOrchestrator
    : TaskOrchestrator<McpOrchestrationInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context,
        McpOrchestrationInput mcpInput)
    {
        var input = mcpInput.GetArguments<ApprovalInput>()
            ?? new ApprovalInput("unknown", 0);

        // Do pre-approval work
        await context.CallActivityAsync(
            "ValidateRequest", input);

        // Suspend and signal the MCP client for human input.
        // Status automatically transitions:
        //   input_required → (client provides input) → working
        var decision = await context
            .WaitForMcpInputAsync<ApprovalDecision>(
                $"Approve or reject: '{input.Description}'"
                + $" for ${input.Amount}");

        // Resume after input is received
        context.SetMcpStatus("Processing decision.");
        if (decision.Approved)
        {
            await context.CallActivityAsync(
                "FulfillRequest", input);
            return "Request approved and fulfilled.";
        }

        return "Request was rejected.";
    }
}
```

**Developer experience — companion tool to submit the decision:**

```csharp
public class SubmitApprovalTool(DurableTaskClient client)
{
    [McpServerTool(Name = "submit_approval")]
    [Description("Submit an approval decision.")]
    public async Task<string> SubmitAsync(
        string workflowId,
        bool approved,
        string? comment = null)
    {
        // Raise the well-known mcp:input event
        await client.RaiseEventAsync(
            workflowId,
            McpOrchestrationExtensions.McpInputEventName,
            new ApprovalDecision(approved, comment));

        return approved ? "Approved." : "Rejected.";
    }
}
```

This pattern is powerful because the orchestration consumes **zero compute resources** while waiting
for the external event. The Durable Task Scheduler durably persists the suspended state, so the
orchestration survives server restarts and can wait for hours or days.

## 4. Architecture Overview

```text
┌─────────────────────────────────────────────────┐
│                  MCP Client                     │
│  (Claude, VS Code, custom client)               │
└──────────┬──────────────────────────────────────┘
           │  tools/call (with task), tasks/get,
           │  tasks/result, tasks/cancel, tasks/list
           ▼
┌─────────────────────────────────────────────────┐
│        MCP Server (ASP.NET Core or stdio)       │
│  ┌───────────────────────────────────────────┐  │
│  │  ModelContextProtocol SDK                 │  │
│  │  (handles protocol, calls IMcpTaskStore)  │  │
│  └──────────────────┬────────────────────────┘  │
│                     │                           │
│  ┌──────────────────▼────────────────────────┐  │
│  │  DurableTaskMcpTaskStore : IMcpTaskStore  │  │
│  │  (Microsoft.DurableTask.Mcp library)      │  │
│  │  - Maps MCP tasks ↔ orchestration inst.   │  │
│  │  - Queries orch. status for tasks/get     │  │
│  │  - Retrieves orch. output for tasks/result│  │
│  │  - Terminates orch. for tasks/cancel      │  │
│  └──────────────────┬────────────────────────┘  │
│                     │                           │
│  ┌──────────────────▼────────────────────────┐  │
│  │  Durable Task Worker                      │  │
│  │  (runs orchestrations + activities)       │  │
│  └──────────────────┬────────────────────────┘  │
└─────────────────────┼───────────────────────────┘
                      │  gRPC
                      ▼
┌─────────────────────────────────────────────────┐
│  Durable Task Scheduler (DTS)                   │
│  - Emulator (Docker, local dev)                 │
│  - Azure managed service (production)           │
│  - Dashboard for observability                  │
│  - Durable state management                     │
│  - Automatic retries and fault tolerance        │
└─────────────────────────────────────────────────┘
```

## 5. Key Design Decisions

| # | Decision | Rationale |
| --- | --- | --- |
| D1 | MCP Task ID = Durable Task Instance ID | 1:1 mapping simplifies implementation; DTS already generates unique IDs. Alternatively, the MCP task ID can be used as the orchestration instance ID. |
| D2 | `IMcpTaskStore` is the integration point | The MCP SDK is designed for this extensibility pattern. Avoids forking the SDK. |
| D3 | Activity-based tools get auto-wrapped orchestrations | Developers shouldn't need to write orchestration boilerplate for simple tools. |
| D4 | `input_required` maps to `WaitForExternalEvent` | Natural fit: orchestration suspends until input arrives, consuming no resources. |
| D5 | Orchestration `CustomStatus` carries MCP `statusMessage` | Allows orchestrations to report progress back to MCP clients via `tasks/get`. |
| D6 | Both transports supported (Streamable HTTP + stdio) | Demonstrates flexibility; stdio is important for local MCP tool development. |
| D7 | NuGet packages for all dependencies | Standalone POC, no local repo dependencies. |
| D8 | .NET 10 (LTS) target framework | Latest LTS release. |

## 6. Status Mapping

| MCP Task Status | Durable Task Status | Notes |
| --- | --- | --- |
| `working` | `Pending` or `Running` | Initial state after orchestration is scheduled |
| `input_required` | `Running` + custom status | Orchestration is running but waiting for external event; custom status indicates `input_required` |
| `completed` | `Completed` | Orchestration finished successfully |
| `failed` | `Failed` | Orchestration threw an unhandled exception |
| `cancelled` | `Terminated` | Orchestration was terminated via `TerminateInstanceAsync` |

## 7. Deliverables

1. **`Microsoft.DurableTask.Mcp`** — Class library (NuGet package)
   - `DurableTaskMcpTaskStore : IMcpTaskStore`
   - DI extension methods (`AddDurableTaskMcpTaskStore()`)
   - Status mapping utilities
   - Tool registration helpers

2. **`samples/StreamableHttpServer`** — ASP.NET Core MCP server sample
   - Streamable HTTP transport
   - All four tool scenarios

3. **`samples/StdioServer`** — Console MCP server sample
   - Stdio transport
   - Simpler tool scenarios

4. **`docs/`** — Documentation
   - PRD (this document)
   - Design specification
   - Spec feedback/limitations

## 8. Success Criteria

1. A client can invoke an MCP tool, receive a task ID, poll for status, and retrieve results.
2. Tasks survive server restarts — all state is stored durably in DTS orchestration input. An MCP
   server restart does not lose task state, status, or results.
3. Task cancellation terminates the underlying orchestration.
4. The DTS Dashboard shows orchestration instances corresponding to MCP tasks.
5. Human-in-the-loop scenario works end-to-end with `input_required` status.
6. Both Streamable HTTP and stdio transports work with the library.

## 9. Open Questions & Spec Feedback

See [spec-feedback.md](spec-feedback.md) for detailed observations discovered during
implementation, covering both MCP Task specification issues and MCP C# SDK implementation issues.
