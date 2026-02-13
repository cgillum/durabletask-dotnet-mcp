# Durable Task MCP Integration

A prototype implementation of the [MCP Task specification][mcp-tasks] using the
[Durable Task SDK for .NET][dt-sdk] with the [Durable Task Scheduler (DTS)][dts] as the backend.

[mcp-tasks]: https://modelcontextprotocol.io/specification/draft/basic/utilities/tasks
[dt-sdk]: https://github.com/microsoft/durabletask-dotnet
[dts]: https://learn.microsoft.com/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler

## Overview

This project bridges [MCP Tasks][mcp-tasks] and [Durable Task][dt-sdk] orchestrations, enabling
MCP server developers to build reliable, observable, long-running tools backed by the Durable Task
Scheduler. An MCP tool is mapped to a Durable Task orchestration or activity, and the framework
handles all protocol details automatically.

### Why Durable Task?

- **Reliability** — Task state is durably persisted in DTS. Orchestrations automatically resume
  after server restarts without losing progress.
- **Observability** — The built-in [DTS Dashboard][dts-dashboard] provides real-time visibility
  into task execution history, timelines, inputs/outputs, and failure details.
- **Scalability** — DTS is a managed service that scales independently of the MCP server.
- **Rich execution models** — Simple single-activity tools and complex multi-step orchestrations
  with human-in-the-loop approval, all using the same programming model.

[dts-dashboard]: https://learn.microsoft.com/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler-dashboard

## How It Works

```text
MCP Client ──► MCP Server (.NET)
                    │
               IMcpTaskStore
                    │
              DurableTaskMcpTaskStore ◄── maps MCP lifecycle to orchestrations
                    │
               DurableTaskClient
                    │
              ┌─────┴──────┐
              │    DTS     │  (Emulator or Azure)
              └────────────┘
```

Each MCP tool registered via `WithDurableTaskTool<T>()` gets an internal **wrapper orchestrator**
that handles MCP protocol concerns (TTL, status reporting, elicitation). The user's orchestrator
or activity runs inside this wrapper, so developers write plain Durable Task code with no MCP
boilerplate.

### Concept Mapping

| MCP Task Concept    | Durable Task Concept                 |
| ------------------- | ------------------------------------ |
| Task ID             | Orchestration Instance ID            |
| Task Lifecycle      | Orchestration Lifecycle              |
| `working`           | `Pending` or `Running`               |
| `input_required`    | `Running` + custom status            |
| `completed`         | `Completed`                          |
| `failed`            | `Failed`                             |
| `cancelled`         | `Terminated`                         |
| Task Status Message | Custom Status                        |
| Elicitation         | `WaitForExternalEvent` + custom status |
| TTL                 | Durable Timer logic                  |
| List Tasks          | List Orchestrations                  |
| Cancel Task         | Terminate Orchestration              |

## Programming Model

Register orchestrations and activities as MCP tools with a single line of code per tool:

```csharp
// Program.cs
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(connectionString));

builder.Services.AddDurableTaskWorker(b =>
{
    b.UseDurableTaskScheduler(connectionString);
    b.AddTasks(tasks =>
    {
        tasks.AddOrchestrator<PurchaseOrderOrchestrator>();
        tasks.AddActivity<ValidateOrderActivity>();
        tasks.AddActivity<ProcessItemsActivity>();
    });
});

builder.Services.AddMcpServer(options => { /* ... */ })
    .AddDurableTaskMcpTaskStore()
    .WithDurableTaskTool<PurchaseOrderOrchestrator>()  // registers as MCP tool
    .WithTools<ApprovalTools>()                         // regular tools work too
    .WithHttpTransport();
```

Orchestrators use standard Durable Task APIs plus MCP extension methods for status and
elicitation:

```csharp
[McpDurableTaskTool(Name = "purchase_order")]
[Description("Submit a purchase order. Orders over $1,000 require approval.")]
public class PurchaseOrderOrchestrator : TaskOrchestrator<PurchaseOrderInput, string>
{
    public override async Task<string> RunAsync(
        TaskOrchestrationContext context, PurchaseOrderInput input)
    {
        context.SetMcpStatus("Validating order...");
        await context.CallActivityAsync<bool>(nameof(ValidateOrderActivity), input);

        if (input.Amount > 1000)
        {
            // Pauses the task and sets status to "input_required"
            var decision = await context.WaitForMcpInputAsync<ApprovalDecision>(
                $"Approve order for ${input.Amount}?");
            if (!decision.Approved)
                return "Order rejected.";
        }

        context.SetMcpStatus("Processing items...");
        await context.CallActivityAsync<int>(nameof(ProcessItemsActivity), input.ItemCount);
        return "Order completed.";
    }
}
```

## Samples

Both samples expose the same two tools (`process_data` and `purchase_order`) and demonstrate the
full MCP Task lifecycle, including human-in-the-loop approval. Each sample README includes
step-by-step instructions for testing with the [MCP Inspector][inspector].

[inspector]: https://modelcontextprotocol.io/docs/tools/inspector

| Sample | Transport | Description |
| --- | --- | --- |
| [StreamableHttpServer](samples/StreamableHttpServer/) | Streamable HTTP | ASP.NET Core MCP server on `http://localhost:5000` |
| [StdioServer](samples/StdioServer/) | stdio | Console app launched as a child process by the MCP client |

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) (for the DTS emulator)
- [Node.js](https://nodejs.org/) (for the MCP Inspector)

### Quick Start

```bash
# 1. Start the DTS emulator
docker run -d -p 8080:8080 -p 8082:8082 mcr.microsoft.com/dts/dts-emulator:latest

# 2. Run a sample
dotnet run --project samples/StreamableHttpServer
```

Then follow the sample's README for testing instructions.

## Configuration

The DTS connection string is read from `DurableTask:ConnectionString` in configuration
(`appsettings.json` or environment variable `DurableTask__ConnectionString`).

| Environment | Connection String |
| --- | --- |
| Local emulator | `Endpoint=http://localhost:8080;TaskHub=default;Authentication=None` |
| Azure DTS | `Endpoint=https://<name>.westus2.durabletask.io;TaskHub=default;Authentication=DefaultAzure` |

## Project Structure

```text
├── src/Microsoft.DurableTask.Mcp/     # Core library (NuGet package)
│   ├── DurableTaskMcpTaskStore.cs     # IMcpTaskStore implementation
│   ├── DurableTaskMcpServerTool.cs    # Custom McpServerTool
│   ├── McpToolWrapperOrchestrator.cs  # Internal wrapper orchestrator
│   ├── McpDurableTaskToolAttribute.cs # [McpDurableTaskTool] attribute
│   ├── McpOrchestrationExtensions.cs  # SetMcpStatus / WaitForMcpInputAsync
│   ├── ServiceCollectionExtensions.cs # DI registration
│   └── StatusMapping.cs              # Orchestration → MCP status mapping
├── samples/
│   ├── StreamableHttpServer/          # Streamable HTTP sample
│   └── StdioServer/                   # stdio sample
├── tests/
│   └── Microsoft.DurableTask.Mcp.Tests/
└── docs/
    ├── PRD.md                         # Product Requirements Document
    ├── design.md                      # Technical Design (V1)
    ├── DesignV2.md                    # Simplified Programming Model (V2)
    └── spec-feedback.md               # MCP Task Spec feedback
```

## Documentation

| Document | Description |
| --- | --- |
| [PRD](docs/PRD.md) | Product requirements, scenarios, and success criteria |
| [Design V1](docs/design.md) | Original technical design for the `IMcpTaskStore` integration |
| [Design V2](docs/DesignV2.md) | Simplified `WithDurableTaskTool<T>()` programming model |
| [Spec Feedback](docs/spec-feedback.md) | Observations and feedback on the MCP Task specification |

## License

MIT
