# MCP Task Specification Feedback

Observations and feedback from implementing the MCP Task specification using the Durable Task SDK.
This document captures areas where the spec could be improved or clarified, and limitations
discovered during implementation.

Items are categorized as **Spec** (MCP Task specification issues), **SDK** (MCP C# SDK
implementation issues), or **Both**.

**Spec version:** Draft
(<https://modelcontextprotocol.io/specification/draft/basic/utilities/tasks>) **Implementation
date:** February 2026

---

## 1. `StoreTaskResultAsync` Coupling Assumption (Both)

**Issue:** The `IMcpTaskStore` interface assumes the store itself is responsible for storing the
task result. The MCP SDK calls `StoreTaskResultAsync()` with the serialized result after the tool
handler completes.

**Problem for external backends:** When using an external execution engine like the Durable Task
Framework, the result is inherently stored by the execution engine (as the orchestration output).
The task store implementation becomes a thin proxy that must also maintain its own copy of the
result for `GetTaskResultAsync()`.

**Suggestion:** Consider adding an option for stores to signal that results are managed externally.
Alternatively, allow `GetTaskResultAsync()` to fetch results from the underlying execution engine
directly, with `StoreTaskResultAsync()` being optional.

## 2. Task ID Generation vs. External System IDs (SDK)

**Issue:** The MCP SDK generates the task ID via the task store's `CreateTaskAsync()` method. For
external backends, it would be natural to use the execution engine's native instance ID as the task
ID.

**Current workaround:** We use the store-generated task ID as the orchestration instance ID, which
works well since Durable Task accepts arbitrary string instance IDs.

**Observation:** This works in practice. The UUID v7 generation in the reference implementation is
fine for DTS compatibility.

## 3. `tasks/result` Blocking Semantics and Resource Concerns (Spec)

**Issue:** The spec requires `tasks/result` to block until the task reaches a terminal status. The
MCP SDK implements this as a polling loop with `Task.Delay` intervals.

**Concern:** For very long-running tasks (hours or days), this creates a long-lived HTTP connection
or blocked request. Clients must manage reconnection and retries.

**Suggestion:** Consider:

- A timeout parameter on `tasks/result` that returns the current status if the timeout is exceeded
- A streaming variant of `tasks/result` that uses SSE (Server-Sent Events) for real-time updates
- Documenting recommended patterns for long-running tasks (e.g., "use `tasks/get` polling for tasks
  > N minutes")

## 4. `input_required` Status — Convention vs. Contract (Both)

**Issue:** The `input_required` status is a first-class MCP task status, but for Durable Task
integration, it maps to a custom orchestration status convention (custom status string
"input_required").

**Gap:** There's no structured contract for *what* input is required. The spec says the receiver
should send a request (e.g., elicitation) with `io.modelcontextprotocol/related-task` metadata, but
the mechanism for associating specific input needs with specific external events is not formalized.

**Suggestion:** Consider adding an optional `inputSchema` or `inputHint` field to the task data when
status is `input_required`, so clients know what input to provide without needing a separate
elicitation roundtrip.

## 5. Cancellation vs. Termination Semantics (Spec)

**Issue:** The MCP spec says `tasks/cancel` should "attempt to stop the task execution." In Durable
Task terms, this maps to `TerminateInstanceAsync`, which is an immediate, non-graceful termination.

**Gap:** There's no distinction between graceful cancellation (let the task finish its current step)
and immediate termination. Durable Task supports both patterns:

- `CancellationToken` for cooperative cancellation
- `TerminateInstanceAsync` for immediate termination

**Suggestion:** Consider adding an optional `force` parameter to `tasks/cancel`:

- `force: false` (default): Request cooperative cancellation
- `force: true`: Immediate termination

## 6. TTL and Autopurge Alignment (Both)

**Observation:** The MCP TTL concept aligns well with the Durable Task Scheduler's autopurge
retention policies. However, TTL is per-task in MCP but per-task-hub in DTS autopurge.

**Implication:** The MCP task store can track TTL locally, but actual cleanup depends on the DTS
autopurge policy. For true per-task TTL enforcement, the store would need a background cleanup timer
(as the `InMemoryMcpTaskStore` does).

## 7. Tool-Level Task Support Configuration (Spec)

**Observation:** The `execution.taskSupport` field on tools (`forbidden`, `optional`, `required`) is
well-designed and maps cleanly to our implementation. Tools that should always be durable use
`required`, while tools that can work either way use `optional`.

**Suggestion:** Consider adding a `"preferred"` option that hints to clients that task mode is
preferred but not required. This would be useful for tools that benefit from durability but can
function synchronously for simple cases.

## 8. Progress Reporting Mechanism (Spec)

**Observation:** The spec mentions that task-augmented requests support progress notifications via
the standard progress mechanism. This works well with Durable Task's custom status feature, which
allows orchestrations to report intermediate progress.

**Implementation:** We map orchestration custom status to MCP status messages in `tasks/get`
responses. This provides real-time progress like "Step 2/3: Processing 5 items" to MCP clients.

## 9. Multi-Session Task Isolation (Spec)

**Gap:** The `sessionId` parameter on task store methods enables session-based isolation, but the
spec doesn't clearly define session semantics for tasks. Questions:

- Should tasks be visible only to the session that created them?
- Should tasks survive session disconnection?
- How do tasks interact with session resumption?

For durable backends like DTS, tasks naturally survive session disconnection since they're stored in
the scheduler. This is a strength of the Durable Task integration.

## 10. Observability Integration (Spec)

**Value-add:** The Durable Task Scheduler provides a built-in dashboard for monitoring orchestration
instances. When MCP tasks map to orchestrations, operators get free observability:

- Task execution history and timelines
- Sub-task (activity) execution details
- Failure details with stack traces
- Ability to restart or terminate tasks from the dashboard

This is a significant value proposition for MCP Task implementations and should be highlighted in
the spec as a benefit of durable backend integrations.

## 11. `TaskExecutionContext` Accessibility (SDK)

**Issue:** The MCP C# SDK's `TaskExecutionContext` class (which provides the current task ID via
`TaskExecutionContext.Current?.TaskId`) is marked `internal`. Tool handlers in external assemblies
cannot access the task ID through the official API.

**Impact:** Implementing any task store that uses the task ID as a correlation handle to an external
execution engine (e.g., mapping task ID to orchestration instance ID) requires a workaround. In our
implementation, we created a `McpTaskContext` helper that uses reflection to access the internal
`TaskExecutionContext`.

**Suggestion:** Make `TaskExecutionContext` public (or at minimum expose a `public static string?
CurrentTaskId` accessor) so that tool handlers can correlate MCP tasks with external execution
backends without reflection.

## 12. `UpdateTaskStatusAsync` Dual-Status Tracking (Both)

**Issue:** The MCP SDK calls `UpdateTaskStatusAsync` internally during elicitation flows — for
example, transitioning a task to `input_required` before sending an elicitation request and back to
`working` after the response is received. This is implemented in the SDK's
`SendRequestWithinTaskAsync` method.

**Problem for durable backends:** When using an external execution engine like the Durable Task
Framework, the orchestration manages its own status through framework-specific mechanisms (e.g.,
`SetCustomStatus` via `McpOrchestrationExtensions`). The store's `GetTaskAsync` reads this status
directly from DTS. This creates a dual-status tracking problem:

- The MCP SDK writes status via `UpdateTaskStatusAsync` (in-memory).
- The orchestration writes status via `SetCustomStatus` (in DTS).
- `GetTaskAsync` must reconcile these two sources.

**Current workaround:** For our Durable Task integration, the orchestration uses
`WaitForMcpInputAsync<T>()` to set `input_required` status via custom status, and `GetTaskAsync`
reads this from DTS. The SDK's `UpdateTaskStatusAsync` calls update the in-memory entry but are
effectively overwritten on the next `GetTaskAsync` call that queries DTS.

**Suggestion:** Consider making `UpdateTaskStatusAsync` optional for stores that delegate status
management to an external execution engine. Alternatively, provide a way for the store to signal
that status is managed externally, so the SDK skips its internal `UpdateTaskStatusAsync` calls
during elicitation flows.

## 13. TTL Cancellation Does Not Propagate to External Backends (Both)

**Issue:** When a task's TTL expires, the MCP SDK cancels the `CancellationToken` passed to the tool
handler via its internal `McpTaskCancellationTokenProvider`. However, this only cancels the
in-process tool handler — any external backend work (e.g., a Durable Task orchestration running in
DTS) continues executing independently.

**Problem:** Tool handlers that schedule work in an external execution engine must explicitly catch
`OperationCanceledException` and terminate the external work. If the tool handler process crashes or
restarts before the catch block runs, the orchestration becomes orphaned and continues consuming
resources.

**Current workaround:** Tool handlers wrap `WaitForInstanceCompletionAsync` in a `try/catch` for
`OperationCanceledException` and call `TerminateInstanceAsync` to clean up the orchestration. This
is fragile because it depends on the tool handler process staying alive long enough to execute the
catch block.

**Suggestion:** Consider providing a store-level TTL expiration callback (e.g.,
`OnTaskTtlExpiredAsync(taskId)`) that the SDK invokes when the TTL fires. This would let the task
store handle backend cleanup directly, without depending on the tool handler's `CancellationToken`
propagation.

## 14. `ScopeRequests` Incompatible with Task-Backed Execution (SDK)

**Issue:** When `McpServerOptions.ScopeRequests` is `true` (the default), the MCP SDK creates a
scoped DI container for each request. For task-backed tool execution, the SDK returns the task
reference immediately and runs the tool in a background `Task.Run`. By the time the tool executes,
the scoped DI container has been disposed, causing `ObjectDisposedException` when the tool resolves
services like `DurableTaskClient`.

**Affected transports:** Both Streamable HTTP and stdio. For HTTP, the scope is tied to the HTTP
request lifetime. For stdio, the scope is tied to the JSON-RPC message processing.

**Current workaround:** Set `options.ScopeRequests = false` in the server configuration. This is
required for any server that uses task-backed (long-running) tool execution.

**Suggestion:** The SDK should automatically use a non-scoped (or long-lived) service provider for
task-backed tool execution, regardless of the `ScopeRequests` setting. The scoping should apply to
the synchronous request handling, not to the background task execution.

## 15. `GetTaskResultAsync` Return Type Not Documented (SDK)

**Issue:** The `IMcpTaskStore.GetTaskResultAsync` method returns `Task<JsonElement>`, but the
expected shape of the `JsonElement` is not documented. The MCP SDK's internal implementation
(in `ExecuteToolAsTaskAsync`) stores a serialized `CallToolResult` object (with `content` array
and `isError` flag). However, for external backends, the natural result is the execution engine's
raw output (e.g., a serialized string or JSON object).

**Problem:** Returning a raw value (e.g., a JSON string) instead of a `CallToolResult` object
causes the MCP Inspector to fail with a Zod validation error: `"expected": "object"` at the
`result` path.

**Current workaround:** Our `GetTaskResultAsync` wraps the DTS orchestration output in a
`CallToolResult`-shaped JSON object (`{"content":[{"type":"text","text":"..."}]}`).

**Suggestion:** Document the expected return format of `GetTaskResultAsync` in the interface
contract. Alternatively, have the SDK wrap the result automatically if it's not already a
`CallToolResult` object.

## 16. Task Metadata Not Durable Across Server Restarts (Both)

**Issue:** The `IMcpTaskStore` interface stores task metadata (TTL, PollInterval, SessionId) in the
store implementation. For in-memory stores, this metadata is lost when the server restarts. However,
for durable backends like DTS, the orchestration instances persist across restarts.

**Problem:** After a server restart, `ListTasksAsync` returns orchestration instances from DTS but
without TTL or PollInterval metadata. The `CreateTaskAsync` call that originally set these values
happened in a previous server lifetime. This creates inconsistency: tasks are visible but lack
metadata that clients may depend on.

**Our solution:** We store all MCP metadata (TTL, PollInterval, SessionId, tool arguments) in the
DTS orchestration input as `McpOrchestrationInput`. The task store reads this metadata back from
the orchestration's `SerializedInput` on every `GetTaskAsync`/`ListTasksAsync` call, making the
store truly stateless and restart-safe.

**Suggestion:** Consider adding guidance for `IMcpTaskStore` implementers that task metadata should
be durably persisted alongside the execution state, not cached in-memory. The interface could
document this expectation or provide a built-in mechanism for metadata persistence.
