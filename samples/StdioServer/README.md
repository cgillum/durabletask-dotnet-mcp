# StdioServer Sample

An MCP server using stdio transport, backed by [Durable Task Scheduler (DTS)][dts] for reliable,
long-running tool execution. It exposes a single `process_data` tool that demonstrates the
simplest integration pattern.

[dts]: https://learn.microsoft.com/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) (for the DTS emulator)
- [Node.js](https://nodejs.org/) (for the MCP Inspector)

## Starting the DTS Emulator

```bash
docker run -d -p 8080:8080 -p 8082:8082 mcr.microsoft.com/dts/dts-emulator:latest
```

The emulator provides:

- **gRPC endpoint** on port `8080` (used by the MCP server)
- **Dashboard** at <http://localhost:8082> for viewing orchestration history, timelines, and
  failure details

## Testing with MCP Inspector

The [MCP Inspector][inspector] is the recommended way to test this sample. For stdio servers, the
Inspector launches the server process directly and communicates over stdin/stdout.

[inspector]: https://modelcontextprotocol.io/docs/tools/inspector

### Step 1 — Launch the Inspector with the server

From the repository root, build the server and then launch the Inspector with the compiled
executable:

```bash
dotnet build samples/StdioServer
npx @modelcontextprotocol/inspector samples/StdioServer/bin/Debug/net10.0/StdioServer.exe
```

This starts the Inspector UI at <http://localhost:6274> and launches the stdio server as a child
process.

### Step 2 — Connect and list tools

1. The Inspector should show the **STDIO** transport pre-configured with the server command.
2. Click **Connect** — you should see "Connected" with server name "DurableTask MCP Server
   (stdio)".
3. Click **List Tools** — you should see the `process_data` tool.

### Step 3 — Run a tool as a task

1. Select the **process_data** tool.
2. Set `itemCount` to `3` and `delayPerItemSeconds` to `1`.
3. Check the **Run as task** checkbox. This tells the Inspector to include a `task` parameter in
   the request, enabling the MCP Task protocol.
4. Click **Run Tool**.

![Configuring a tool with "Run as task" enabled](../../docs/images/inspector-tool-config.png)

The Inspector sends a `tools/call` request with a `task` parameter. The server immediately returns
a task reference and begins executing the orchestration in the background. The Inspector
automatically polls for status updates.

![Task running with status updates](../../docs/images/inspector-task-running.png)

**What to look for:**

- **"Tool Result: Task Running"** — the task was accepted and is executing in DTS.
- **Status message** — shows real-time progress from the orchestration (e.g., "Processing 3
  items...").
- **History panel** — shows the MCP protocol messages: `tools/call`, `tasks/get`, `tasks/list`.

### Step 4 — Observe the orchestration in DTS Dashboard

Open <http://localhost:8082> in your browser to see the DTS Dashboard. Navigate to the `default`
task hub to view orchestration instances. Each tool invocation creates an orchestration that you
can inspect.

The orchestration list shows the status, name, and duration of each instance. Notice that the
Orchestration ID matches the MCP task ID — this is the 1:1 mapping between MCP tasks and Durable
Task orchestrations.

![DTS Dashboard showing orchestration list](../../docs/images/dts-dashboard-list.png)

Click an orchestration to see the detail view with the execution timeline. The timeline shows the
orchestrator and each activity it called, with their start times and durations. You can also click
**View State** to inspect the orchestration's input, output, and custom status.

![DTS Dashboard showing orchestration detail with timeline](../../docs/images/dts-dashboard-detail.png)

## Configuration

The server reads its DTS connection string from the `DurableTask__ConnectionString` environment
variable. The default value targets the local emulator:

```text
Endpoint=http://localhost:8080;TaskHub=default;Authentication=None
```

To override:

```bash
export DurableTask__ConnectionString="Endpoint=https://..."
```

```powershell
$env:DurableTask__ConnectionString = "Endpoint=https://..."
```

## Available Tools

### `process_data`

Processes a batch of data items with a simulated delay per item. Backed by a single durable
activity, this demonstrates the simplest integration pattern.

| Parameter            | Type  | Default | Description                   |
| -------------------- | ----- | ------- | ----------------------------- |
| `itemCount`          | `int` | `10`    | Number of items to process    |
| `delayPerItemSeconds`| `int` | `2`     | Simulated delay per item (s)  |

## Logging

All console logging is redirected to **stderr** so that stdout remains clean for the MCP protocol.
This is required because the stdio transport uses stdout exclusively for JSON-RPC messages.
