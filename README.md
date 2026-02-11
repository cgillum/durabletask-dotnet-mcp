# Durable Task MCP Integration

A prototype implementation of the [MCP Task specification][mcp-tasks] using the [Durable Task SDK
for .NET][dt-sdk] with the [Durable Task Scheduler (DTS)][dts] as the backend.

[mcp-tasks]: https://modelcontextprotocol.io/specification/draft/basic/utilities/tasks
[dt-sdk]: https://github.com/microsoft/durabletask-dotnet
[dts]: https://learn.microsoft.com/en-us/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler

## Overview

This project bridges MCP Tasks and Durable Task orchestrations, providing MCP server developers with
a production-ready task backend that offers:

- **Reliability** — Tasks survive server restarts. Orchestrations are durably stored in DTS.
- **Observability** — Built-in DTS Dashboard shows task execution history, timelines, and failure
  details.
- **Scalability** — DTS is a managed service that scales independently of your MCP server.
- **Rich execution models** — Simple activity-based tools AND complex multi-step orchestrations.

## Architecture

```text
MCP Client  ──────►  MCP Server (ASP.NET Core / stdio)
                         │
                    IMcpTaskStore
                         │
                    DurableTaskMcpTaskStore
                         │
                    ┌────┴────┐
                    │   DTS   │  (Emulator or Azure)
                    └─────────┘
```

## Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) (optional, for the DTS emulator container)

### 1. Start the DTS Emulator

**Option A — Docker:**

```bash
docker run -d -p 8080:8080 -p 8082:8082 \
  mcr.microsoft.com/dts/dts-emulator:latest
```

```powershell
docker run -d -p 8080:8080 -p 8082:8082 `
  mcr.microsoft.com/dts/dts-emulator:latest
```

**Option B — Standalone binary:**

Download the emulator from the [DTS emulator releases
page](https://github.com/microsoft/durabletask-scheduler/releases) and run it directly.

The emulator exposes a single task hub named `default` on port 8080, and a dashboard on port 8082.

### 2. Register the Task Store

DI registration uses `IMcpServerBuilder` (chained off `AddMcpServer()`):

```csharp
builder.Services.AddMcpServer(options => { ... })
    .AddDurableTaskMcpTaskStore()
    .WithHttpTransport()
    .WithToolsFromAssembly();
```

See `samples/StreamableHttpServer/Program.cs` for the full setup, including Durable Task
client/worker registration.

### 3. Run the Streamable HTTP Sample

```bash
cd samples/StreamableHttpServer
dotnet run
```

```powershell
cd samples\StreamableHttpServer
dotnet run
```

The MCP server starts on `http://localhost:5000`. Connect any MCP client to this endpoint.

### 4. Run the Stdio Sample

```bash
cd samples/StdioServer
dotnet run
```

```powershell
cd samples\StdioServer
dotnet run
```

## Project Structure

```text
├── docs/
│   ├── PRD.md              # Product Requirements Document
│   ├── design.md           # Technical Design Specification
│   └── spec-feedback.md    # MCP Task Spec feedback
├── src/
│   └── Microsoft.DurableTask.Mcp/
│       ├── DurableTaskMcpTaskStore.cs     # IMcpTaskStore impl
│       ├── DurableTaskMcpOptions.cs       # Configuration
│       ├── ServiceCollectionExtensions.cs # DI helpers
│       └── StatusMapping.cs              # Status conversion
├── tests/
│   └── Microsoft.DurableTask.Mcp.Tests/  # Unit tests
├── samples/
│   ├── StreamableHttpServer/             # ASP.NET Core
│   │   └── Tools/
│   │       ├── ProcessDataTool.cs        # Wrapper orch.
│   │       ├── RunPipelineTool.cs        # Multi-step orch.
│   │       └── ApprovalWorkflowTool.cs   # Human-in-the-loop
│   └── StdioServer/                      # Console + stdio
│       └── Tools/
│           └── SimpleProcessDataTool.cs
└── DurableTaskMcp.slnx
```

## Demo Scenarios

### 1. Simple Long-Running Tool (`process_data`)

A tool that processes N data items with simulated delay. Uses a wrapper orchestration
(`ProcessDataOrchestrator`) that calls a single activity. The tool handler catches
`OperationCanceledException` to propagate TTL-based cancellation to DTS.

```json
{
  "method": "tools/call",
  "params": {
    "name": "process_data",
    "arguments": { "itemCount": 10, "delayPerItemSeconds": 3 },
    "task": { "ttl": 300000 }
  }
}
```

### 2. Multi-Step Pipeline (`run_pipeline`)

A tool that orchestrates three stages: validation → processing → notification.

```json
{
  "method": "tools/call",
  "params": {
    "name": "run_pipeline",
    "arguments": {
      "dataDescription": "Q1 sales data",
      "itemCount": 5,
      "notifyEmail": "manager@example.com"
    },
    "task": {}
  }
}
```

### 3. Human-in-the-Loop (`approval_workflow`)

A tool that requires human approval. The task transitions to `input_required` status when waiting
for a decision.

```json
{
  "method": "tools/call",
  "params": {
    "name": "approval_workflow",
    "arguments": { "requestDescription": "Server upgrade", "amount": 5000 },
    "task": {}
  }
}
```

Then submit the approval via a separate tool call:

```json
{
  "method": "tools/call",
  "params": {
    "name": "submit_approval",
    "arguments": {
      "workflowId": "<taskId from above>",
      "approved": true,
      "comment": "Looks good"
    }
  }
}
```

### 4. Task Cancellation

Cancel a running task, which terminates the underlying orchestration.

```json
{ "method": "tasks/cancel", "params": { "taskId": "<taskId>" } }
```

## Configuration

### DTS Emulator (Local Development)

```json
{
  "DurableTask": {
    "ConnectionString": "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None"
  }
}
```

### Azure DTS (Production)

```json
{
  "DurableTask": {
    "ConnectionString": "Endpoint=https://myscheduler.westus2.durabletask.io;TaskHub=default;Authentication=DefaultAzure"
  }
}
```

## Key Design Decisions

| Decision | Rationale |
| --- | --- |
| MCP Task ID = Orchestration Instance ID | 1:1 mapping, no lookup table needed |
| `IMcpTaskStore` is the integration point | MCP SDK's designed extensibility point |
| DI via `IMcpServerBuilder` | Chained off `AddMcpServer()`, not `IServiceCollection` directly |
| `input_required` maps to `WaitForExternalEvent` | Natural fit: orchestration suspends until input arrives |
| `GetTaskResultAsync` reads from DTS | `WaitForInstanceCompletionAsync` — survives restarts |
| `ListTasksAsync` queries DTS | `GetAllInstancesAsync` with pagination, in-memory fallback |
| TTL propagation via catch block | `OperationCanceledException` triggers `TerminateInstanceAsync` |
| Custom status carries progress info | `tasks/get` returns real-time progress from orchestration |
| Backend status query on `tasks/get` | Live orchestration status from DTS, not just cached state |

## Spec Feedback

See [docs/spec-feedback.md](docs/spec-feedback.md) for detailed feedback on the MCP Task
specification discovered during implementation.

## License

MIT
