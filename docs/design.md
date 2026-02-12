# Design Specification: MCP Tasks + Durable Task SDK Integration

**Version:** 0.2 (Prototype) **Date:** February 2026

---

## 1. Overview

This document describes the technical design for `Microsoft.DurableTask.Mcp`, a library that
implements the MCP `IMcpTaskStore` interface using the Durable Task SDK. The library maps MCP task
lifecycle operations to Durable Task orchestration instances, enabling MCP server developers to
build reliable, observable, long-running tools backed by the Durable Task Scheduler (DTS).

## 2. Component Design

### 2.1 Library Structure (`Microsoft.DurableTask.Mcp`)

```text
src/Microsoft.DurableTask.Mcp/
    DurableTaskMcpTaskStore.cs
    DurableTaskMcpOptions.cs
    McpOrchestrationExtensions.cs
    McpTaskContext.cs
    McpTaskCustomStatus.cs
    ServiceCollectionExtensions.cs
    StatusMapping.cs
```

### 2.2 `DurableTaskMcpTaskStore` — Core Implementation

This is the central class implementing `IMcpTaskStore`. It uses `DurableTaskClient` for
orchestration management and coordination.

```csharp
public class DurableTaskMcpTaskStore : IMcpTaskStore
{
    readonly DurableTaskClient client;
    readonly DurableTaskMcpOptions options;

    // IMcpTaskStore method implementations...
}
```

#### Method Mapping

| IMcpTaskStore Method | Durable Task Operation |
| --- | --- |
| `CreateTaskAsync` | Generates a UUID v7 task ID and caches task metadata (TTL, request info, session) in memory. Returns an `McpTask` with `Working` status. Does **not** schedule an orchestration — the MCP SDK invokes the tool handler separately in a background `Task.Run()`. |
| `GetTaskAsync` | Queries orchestration metadata via `GetInstanceAsync` and maps `OrchestrationRuntimeStatus` + `McpTaskCustomStatus` to `McpTaskStatus`. Falls back to cached metadata if the backend is unreachable. When no in-memory entry exists (e.g., after server restart), builds the response from DTS metadata with configured defaults for TTL and PollInterval. |
| `StoreTaskResultAsync` | Called by the MCP SDK after the tool handler completes. Stores the serialized `CallToolResult` in the task entry and sets the terminal status (`Completed` or `Failed`). |
| `GetTaskResultAsync` | Retrieves the orchestration output via `WaitForInstanceCompletionAsync(getInputsAndOutputs: true)` and wraps it in a `CallToolResult`-shaped JSON object. The MCP SDK only calls this after polling `GetTaskAsync` until a terminal status is reached. |
| `UpdateTaskStatusAsync` | Updates the in-memory task entry status. Called by the MCP SDK during elicitation flows to transition between `input_required` and `working`. See [spec-feedback.md](spec-feedback.md) item #12 for discussion of dual-status tracking. |
| `ListTasksAsync` | Queries orchestration instances via `GetAllInstancesAsync` with pagination. Enriches with cached TTL/PollInterval when available, otherwise uses configured defaults. Filters by session ID when provided. |
| `CancelTaskAsync` | Terminates the orchestration via `TerminateInstanceAsync` and updates the task status to `cancelled`. Works even without an in-memory entry (queries DTS directly). |

### 2.3 Status Mapping

Orchestration custom status is stored as a structured `McpTaskCustomStatus` JSON object (set via
`SetMcpStatus` or `WaitForMcpInputAsync`). The `StatusMapping` class deserializes this and reads the
`mcpStatus` field.

```csharp
static class StatusMapping
{
    public static (McpTaskStatus Status, string? Message) ToMcpStatus(
        OrchestrationRuntimeStatus runtimeStatus,
        string? serializedCustomStatus)
    {
        McpTaskCustomStatus? cs = TryDeserialize(
            serializedCustomStatus);

        McpTaskStatus status = runtimeStatus switch
        {
            Pending => McpTaskStatus.Working,
            Running when cs?.McpStatus == "input_required"
                => McpTaskStatus.InputRequired,
            Running => McpTaskStatus.Working,
            Completed => McpTaskStatus.Completed,
            Failed    => McpTaskStatus.Failed,
            Terminated => McpTaskStatus.Cancelled,
            Suspended => McpTaskStatus.Working,
            _ => McpTaskStatus.Working,
        };

        return (status, cs?.Message);
    }
}
```

**`McpTaskCustomStatus` schema** (stored as orchestration custom status):

```json
{
  "mcpStatus": "working",
  "message": "Step 2/3: Processing 5 items",
  "progress": 0.33
}
```

### 2.4 Orchestration Extension Methods

The library provides extension methods on `TaskOrchestrationContext` that give orchestration authors
clean SDK gestures for MCP status management:

```csharp
public static class McpOrchestrationExtensions
{
    public const string McpInputEventName = "mcp:input";

    // Sets a "working" status with message + optional progress
    public static void SetMcpStatus(
        this TaskOrchestrationContext context,
        string message,
        double? progress = null);

    // Sets "input_required", waits for event, auto-restores to "working"
    public static Task<T> WaitForMcpInputAsync<T>(
        this TaskOrchestrationContext context,
        string message);
}
```

These methods set a structured `McpTaskCustomStatus` object as the orchestration's custom status,
which `StatusMapping` reads when mapping to MCP task state.

### 2.5 Human-in-the-Loop Design

The `input_required` status maps to Durable Task's `WaitForExternalEvent` pattern, wrapped by
`WaitForMcpInputAsync<T>`:

```text
1. Orchestration calls context.WaitForMcpInputAsync<T>(message) -> sets custom status to {
   mcpStatus: "input_required" } -> calls context.WaitForExternalEvent<T>("mcp:input")
2. DurableTaskMcpTaskStore.GetTaskAsync() reads custom status -> deserializes McpTaskCustomStatus
   -> returns McpTaskStatus.InputRequired + message
3. MCP client detects input_required, sends elicitation request
4. MCP server receives response, raises "mcp:input" external event
5. Orchestration receives event, WaitForMcpInputAsync returns -> automatically restores custom
   status to "working"
6. Orchestration continues execution
```

**External Event Name:** `mcp:input` (well-known constant)

### 2.6 DI Registration

```csharp
public static class ServiceCollectionExtensions
{
    public static IMcpServerBuilder AddDurableTaskMcpTaskStore(
        this IMcpServerBuilder builder,
        Action<DurableTaskMcpOptions>? configure = null)
    {
        if (configure is not null)
        {
            builder.Services.Configure(configure);
        }

        // Register the concrete store as a singleton
        builder.Services.TryAddSingleton<DurableTaskMcpTaskStore>();
        builder.Services.TryAddSingleton<IMcpTaskStore>(
            sp => sp.GetRequiredService<DurableTaskMcpTaskStore>());

        // Wire the store into McpServerOptions via IPostConfigureOptions
        // to avoid circular dependency with IOptions<McpServerOptions>
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IPostConfigureOptions<McpServerOptions>,
                PostConfigureMcpServerTaskStore>());

        return builder;
    }
}
```

### 2.7 Configuration

```csharp
public class DurableTaskMcpOptions
{
    public TimeSpan? DefaultTtl { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan? MaxTtl { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);
    public int PageSize { get; set; } = 100;
}
```

## 3. Request Flow

### 3.1 Task-Augmented `tools/call`

```text
Client             MCP Server              TaskStore                DTS
  |                    |                        |                      |
  |-tools/call(task)-->|                        |                      |
  |                    |-CreateTaskAsync()------>|                      |
  |                    |<--McpTask{working}-----|                      |
  |<-CreateTaskResult--|                        |                      |
  |                    |                        |                      |
  |    SDK runs tool handler in background      |                      |
  |                    |-ScheduleNewOrchestrationAsync()-------------->|
  |                    |-WaitForInstanceCompletionAsync()------------->|
  |                    |                        |                      |
  |-tasks/get(taskId)->|                        |                      |
  |                    |-GetTaskAsync()--------->|                      |
  |                    |                        |-GetInstanceAsync()--->|
  |                    |                        |<--metadata{Running}--|
  |                    |<--McpTask{working}-----|                      |
  |<-McpTask{working}--|                        |                      |
  |                    |                        |                      |
  |                    |  (orchestration completes)                    |
  |                    |<---------------------completion output--------|
  |                    |-StoreTaskResultAsync()->|                      |
  |                    |                        |                      |
  |-tasks/result------>|                        |                      |
  |                    |-GetTaskResultAsync()--->|                      |
  |                    |                        |-WaitForCompletion()-->|
  |                    |                        |<--output-------------|
  |                    |<--CallToolResult-------|                      |
  |<-CallToolResult----|                        |                      |
```

### 3.2 Task Cancellation

```text
Client             MCP Server              TaskStore                DTS
  |                    |                        |                      |
  |-tasks/cancel------>|                        |                      |
  |                    |-CancelTaskAsync()------>|                      |
  |                    |                        |-TerminateInstance()-->|
  |                    |                        |<--success------------|
  |                    |<--McpTask{cancelled}---|                      |
  |<-McpTask{cancel}---|                        |                      |
```

## 4. Project Structure

```text
durabletask-dotnet-mcp/
    docs/
    src/Microsoft.DurableTask.Mcp/
    tests/Microsoft.DurableTask.Mcp.Tests/
    samples/StreamableHttpServer/
    samples/StdioServer/
    DurableTaskMcp.slnx
    README.md
```

## 5. NuGet Dependencies

| Package | Purpose |
| --- | --- |
| `ModelContextProtocol` | MCP server DI extensions (`AddMcpServer`, `IMcpServerBuilder`) and core interfaces (`IMcpTaskStore`) |
| `ModelContextProtocol.AspNetCore` | Streamable HTTP transport support |
| `Microsoft.DurableTask.Client.Grpc` | Durable Task client for orchestration management |
| `Microsoft.DurableTask.Worker.Grpc` | Durable Task worker for orchestrations/activities |
| `Microsoft.DurableTask.Client.AzureManaged` | DTS connection support (emulator + Azure) |
| `Microsoft.DurableTask.Worker.AzureManaged` | DTS worker configuration |

## 6. Key Challenges & Design Decisions

### 6.1 Task ID = Orchestration Instance ID

**Approach:** The MCP task ID (generated by the store in `CreateTaskAsync`) is used directly as the
Durable Task orchestration instance ID. The tool handler passes the task ID (obtained via
`McpTaskContext.CurrentTaskId`) as the instance ID when scheduling the orchestration. This provides
a direct 1:1 mapping with no lookup table required.

This works because the MCP C# SDK generates UUID v7 task IDs and DTS accepts arbitrary string
instance IDs. Other MCP SDK implementations may generate task IDs differently; see
[spec-feedback.md](spec-feedback.md) item #2 for details.

### 6.2 `StoreTaskResultAsync` and Background Task Execution

**Challenge:** The `IMcpTaskStore.StoreTaskResultAsync` method assumes the store is responsible for
holding the task result. However, with Durable Task, the result is inherently stored as the
orchestration output in DTS.

**MCP SDK behavior:** The SDK's `ExecuteToolAsTaskAsync` method works as follows:

1. SDK calls `CreateTaskAsync()` and returns `CreateTaskResult` to the client immediately.
2. SDK invokes `tool.InvokeAsync()` in a background `Task.Run()`.
3. When the tool handler returns, SDK serializes the result and calls `StoreTaskResultAsync()`.
4. Client polls `tasks/get` which calls `GetTaskAsync()`.
5. Client calls `tasks/result` which polls `GetTaskAsync()` until terminal, then calls
   `GetTaskResultAsync()`.

**Approach:** The tool handler schedules a Durable Task orchestration and awaits
`WaitForInstanceCompletionAsync`. Because the tool handler runs inside the SDK's `Task.Run()`, this
`await` does not block any request thread. When the orchestration completes, the tool handler
returns the result, and the SDK stores it via `StoreTaskResultAsync`.

Meanwhile, `GetTaskAsync` queries DTS directly for real-time orchestration status, so clients see
live progress even before the tool handler returns.

For `GetTaskResultAsync`, the store calls `WaitForInstanceCompletionAsync` to retrieve the output
from DTS and wraps it in a `CallToolResult`-shaped JSON object (with a `content` array). This
wrapping is required because the MCP SDK expects `tasks/result` to return the same structure as a
synchronous tool call result. Reading from DTS is more robust than relying on the in-memory stored
result because it survives server restarts.

### 6.3 `GetTaskResultAsync` Blocking Behavior

**Challenge:** Per the MCP spec, `tasks/result` blocks until the task reaches a terminal status. The
MCP SDK implements this by polling `GetTaskAsync` in a loop with `Task.Delay` intervals, then
calling `GetTaskResultAsync`.

**Approach:** `GetTaskResultAsync` uses `WaitForInstanceCompletionAsync` to wait for the
orchestration to finish. Since the SDK only calls this after confirming the task is terminal, the
wait should return immediately. The explicit `WaitForInstanceCompletionAsync` call provides
resilience in case of race conditions between status checks and result retrieval.

### 6.4 Orchestration Registration

**Challenge:** The Durable Task Worker needs orchestrations and activities registered at startup,
but MCP tools are defined at the server level.

**Approach:** Use the `AddDurableTaskWorker().AddTasks()` pattern to register orchestrations and
activities. Developers register their orchestrations and activities explicitly alongside their MCP
tool definitions. A future enhancement could scan for task-backed MCP tools and register their
orchestrations automatically.

## 7. Implementation Notes

### 7.1 TTL Management

MCP tasks have a TTL (time-to-live) after which they may be cancelled and eventually deleted. The
MCP SDK provides automatic TTL-based cancellation via its internal
`McpTaskCancellationTokenProvider`, which cancels the `CancellationToken` passed to the tool handler
when the TTL expires.

For Durable Task integration, the tool handler should propagate this cancellation to DTS by
terminating the orchestration when the cancellation token fires. Two approaches:

1. **Tool handler catch block:** Catch `OperationCanceledException` from
   `WaitForInstanceCompletionAsync` and call `TerminateInstanceAsync` to clean up the orchestration
   in DTS.
2. **Wrapper orchestration with durable timer:** A system-level wrapper orchestration starts a
   durable timer matching the TTL. If the timer fires before the user's orchestration completes, the
   wrapper terminates the child orchestration. This is more robust because it survives tool handler
   process restarts.

DTS autopurge retention policies provide additional cleanup for completed orchestration instances.

### 7.2 Poll Interval

The MCP `pollInterval` is a suggestion to clients returned in `tasks/get` responses. The store
returns a configurable default (e.g., 2 seconds) from `DurableTaskMcpOptions.PollInterval`.

A future enhancement could allow orchestrations to set a dynamic poll interval by adding a
`pollInterval` field to `McpTaskCustomStatus`. The `GetTaskAsync` implementation would read this
from the orchestration's custom status and include it in the returned `McpTask`. This would let
orchestrations suggest longer intervals during idle waits (e.g., `input_required`) and shorter
intervals during active processing.

### 7.3 Session Isolation

The `IMcpTaskStore` methods accept an optional `sessionId` for session-based task isolation. For
Durable Task integration, the session ID can be stored in the orchestration input (as a wrapper
around the user's input), enabling session-based filtering when querying orchestration instances.

For the prototype, session ID is tracked in the in-memory task cache. After a server restart, the
session association is lost and tasks from previous sessions become visible to all sessions. For
production use, the session ID should be embedded in the orchestration input so that `ListTasksAsync`
can filter at the DTS query level. See [spec-feedback.md](spec-feedback.md) item #16 for related
discussion.

## 8. Spec Feedback (Preliminary)

These observations are expanded during implementation. Full details are in
[spec-feedback.md](spec-feedback.md). Items are categorized as **Spec** (MCP Task specification
issues), **SDK** (MCP C# SDK implementation issues), or **Both**.

1. **`StoreTaskResultAsync` coupling** (Both) — The interface assumes the store holds the result,
   but for external backends the result is produced by the execution engine.
1. **Task ID generation** (SDK) — The store generates task IDs. For DTS integration, we use the
   store-generated ID as the orchestration instance ID, which works well.
1. **`tasks/result` blocking** (Spec) — Blocking until terminal status creates resource concerns
   for very long-running tasks.
1. **`input_required` convention** (Both) — Solved via `McpOrchestrationExtensions` which provide
   `SetMcpStatus()` and `WaitForMcpInputAsync<T>()` with a structured `McpTaskCustomStatus` JSON
   object, making the convention type-safe and automatic.
1. **`UpdateTaskStatusAsync` dual tracking** (Both) — The MCP SDK calls `UpdateTaskStatusAsync`
   during elicitation flows, but for durable backends the orchestration manages its own status via
   custom status. This creates a dual-status tracking problem. See
   [spec-feedback.md](spec-feedback.md) item #12.
1. **`ScopeRequests` + task-backed execution** (SDK) — Default DI scoping disposes the service
   provider before background task-backed tools execute. Requires `ScopeRequests = false`. See
   [spec-feedback.md](spec-feedback.md) item #14.
1. **`GetTaskResultAsync` return format** (SDK) — Must return a `CallToolResult`-shaped JSON object
   but the interface doesn't document this. See [spec-feedback.md](spec-feedback.md) item #15.
1. **Task metadata not durable** (Both) — TTL, PollInterval, and SessionId are lost on server
   restart. See [spec-feedback.md](spec-feedback.md) item #16.
