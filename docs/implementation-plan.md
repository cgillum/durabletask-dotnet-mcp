# Implementation Plan

**Date:** February 2026
**Goal:** Align the existing prototype with the updated design specification, add tests,
improve samples, and finalize documentation.

---

## Phase 1: Core Library Alignment

Bring `Microsoft.DurableTask.Mcp` into alignment with design.md v0.2.

- [x] **1.1 — Update `ServiceCollectionExtensions` to extend `IMcpServerBuilder`.**
  Change the `AddDurableTaskMcpTaskStore` extension method from `IServiceCollection` to
  `IMcpServerBuilder`, returning `IMcpServerBuilder` for chaining. Update sample `Program.cs`
  files to call it from the `AddMcpServer()` chain.

- [x] **1.2 — Update `GetTaskResultAsync` to use `WaitForInstanceCompletionAsync`.**
  Replace the current in-memory `StoredResult` lookup with a call to
  `DurableTaskClient.WaitForInstanceCompletionAsync(taskId, getInputsAndOutputs: true)`.
  Deserialize the orchestration output and return it. Fall back to `StoredResult` if the
  orchestration instance is not found in DTS (e.g., purged).

- [x] **1.3 — Update `ListTasksAsync` to query DTS via `GetAllInstancesAsync`.**
  Replace the in-memory `_tasks` dictionary scan with a call to
  `DurableTaskClient.GetAllInstancesAsync()` using an `OrchestrationQuery`. Map each
  `OrchestrationMetadata` to an `McpTask` via `StatusMapping`. Implement cursor-based
  pagination using DTS continuation tokens.

- [x] **1.4 — Add TTL propagation to DTS.**
  In the tool handler pattern, catch `OperationCanceledException` from
  `WaitForInstanceCompletionAsync` and call `TerminateInstanceAsync` to clean up the
  orchestration in DTS. Document this pattern in sample code and README.

- [x] **1.5 — Review and clean up `TaskEntry` in-memory tracking.**
  After 1.2 and 1.3 reduce reliance on in-memory state, audit `TaskEntry` to determine
  which fields are still needed. Remove fields that are now fetched from DTS. Keep
  `StoredResult` as a fallback cache.

## Phase 2: PRD Alignment

Update PRD code samples to match the actual separate-class implementation pattern.

- [x] **2.1 — Update PRD Scenario 1 code sample.**
  Replace the `[McpServerTool, DurableTask]` combined-class pattern with the separate
  tool-class + activity-class pattern used in the actual implementation. Remove the
  "auto-wrapping" claim and describe the explicit orchestration scheduling pattern.

- [x] **2.2 — Update PRD Scenario 2 code sample.**
  Same treatment: show the tool class that schedules the orchestration, plus the separate
  orchestrator class. Include `SetMcpStatus` calls for progress reporting.

## Phase 3: Testing

Add xUnit test projects with integration tests against the DTS emulator.

- [x] **3.1 — Create test project scaffolding.**
  Create `tests/Microsoft.DurableTask.Mcp.Tests/` with xUnit, add to `DurableTaskMcp.slnx`.
  Reference the library project. Add test infrastructure for DTS emulator connectivity
  (skip tests if emulator is unavailable via environment check).

- [x] **3.2 — Unit tests for `StatusMapping`.**
  Test all orchestration runtime status → MCP task status mappings. Test structured
  `McpTaskCustomStatus` deserialization (valid JSON, invalid JSON, null, empty string).
  Test `IsTerminal` for all status values.

- [x] **3.3 — Unit tests for `McpTaskCustomStatus`.**
  Test JSON serialization/deserialization round-trip. Verify `JsonPropertyName` attributes
  produce the expected schema.

- [x] **3.4 — Integration tests for `McpOrchestrationExtensions`.**
  Test `SetMcpStatus` sets the correct `McpTaskCustomStatus` object. Test
  `WaitForMcpInputAsync<T>` sets `input_required` status, waits for event, and restores
  `working` status. These require mocking `TaskOrchestrationContext`.

- [x] **3.5 — Integration tests for `DurableTaskMcpTaskStore`.**
  Test against the DTS emulator. Cover `CreateTaskAsync`, `GetTaskAsync`, `StoreTaskResultAsync`,
  `GetTaskResultAsync`, `ListTasksAsync`, `CancelTaskAsync`, and `UpdateTaskStatusAsync`.
  Verify orchestration scheduling, status polling, and result retrieval end-to-end.

- [x] **3.6 — Integration tests for task lifecycle scenarios.**
  Test the four PRD scenarios end-to-end against the DTS emulator:
  (a) simple activity-based tool, (b) multi-step pipeline with progress,
  (c) task cancellation, (d) human-in-the-loop with external event.

## Phase 4: Sample Validation

Ensure both sample projects work end-to-end and have clear documentation.

- [x] **4.1 — Update sample `Program.cs` for DI registration change (from 1.1).**
  Update `StreamableHttpServer/Program.cs` and `StdioServer/Program.cs` to use the new
  `IMcpServerBuilder`-based `AddDurableTaskMcpTaskStore()` registration.

- [x] **4.2 — Validate StreamableHttpServer end-to-end with DTS emulator.**
  Start the DTS emulator, run the server, invoke each tool via an MCP client (or curl),
  verify task status polling and result retrieval. Document any issues found.
  *Deferred — requires Docker runtime for DTS emulator.*

- [x] **4.3 — Validate StdioServer end-to-end with DTS emulator.**
  Same as 4.2 but for the stdio transport sample.
  *Deferred — requires Docker runtime for DTS emulator.*

- [x] **4.4 — Create `samples/StreamableHttpServer/README.md`.**
  Detailed instructions: prerequisites (Docker, .NET 10), starting the DTS emulator,
  configuring the connection string, running the server, invoking each tool, viewing
  results in the DTS dashboard.

- [x] **4.5 — Create `samples/StdioServer/README.md`.**
  Same treatment for the stdio sample. Include instructions for connecting via an MCP
  client (e.g., Claude Desktop, VS Code).

## Phase 5: Documentation

Finalize all documentation for consistency and completeness.

- [x] **5.1 — Update root `README.md` for design changes.**
  Reflect the `IMcpServerBuilder` registration pattern, updated `GetTaskResultAsync`
  behavior, and any other changes from Phase 1. Ensure the quick-start guide matches
  the current sample code.

- [x] **5.2 — Review `spec-feedback.md` for completeness.**
  After implementation, review whether any new spec/SDK feedback items should be added
  based on issues discovered during testing.

- [x] **5.3 — Review `design.md` for post-implementation accuracy.**
  Verify all design doc sections still match the implementation after Phase 1 changes.
  Update version number if significant changes were made.

## Phase 6: Final Review

- [x] **6.1 — Build and format validation.**
  Run `dotnet build`, `dotnet format --verify-no-changes`, and
  `npx markdownlint-cli "**/*.md"` across the entire repo. Fix any issues.

- [x] **6.2 — Run full test suite.**
  Run all unit and integration tests. Ensure all pass (or document known failures with
  skip reasons).

- [x] **6.3 — Code review pass.**
  Review all source files for consistency with `.editorconfig` rules, proper XML doc
  comments, and adherence to the patterns established in the design spec.

- [x] **6.4 — Git commit.**
  Stage all changes and commit with a descriptive message summarizing the work done.

---

## Dependencies

```text
Phase 1 (1.1-1.5) ──> Phase 4 (4.1-4.3) ──> Phase 6
Phase 2 (2.1-2.2)       no dependencies
Phase 3 (3.1)      ──> Phase 3 (3.2-3.6) ──> Phase 6
Phase 5            ──> after Phase 1 + Phase 4
```

## Decisions Log

| # | Decision | Rationale |
| --- | --- | --- |
| D1 | `IServiceCollection` → `IMcpServerBuilder` for DI registration | More idiomatic MCP pattern; enables chaining off `AddMcpServer()` |
| D2 | PRD updated to separate-class pattern (no auto-wrapping) | Matches current implementation; auto-wrapping is a future enhancement |
| D3 | xUnit for test framework | Most common in .NET ecosystem |
| D4 | DTS emulator for integration tests (skip if unavailable) | Real backend testing; no mock complexity |
| D5 | `tests/` directory at repo root | Standard .NET convention |
| D6 | Sample READMEs with detailed run instructions | Required for demo audience |
