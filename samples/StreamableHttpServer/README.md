# StreamableHttpServer Sample

An MCP server using Streamable HTTP transport, backed by [Durable Task Scheduler (DTS)][dts] for
reliable, long-running tool execution. It exposes several tools that demonstrate different
orchestration patterns.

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

## Running the Server

Build and run the server:

```bash
dotnet build
./bin/Debug/net10.0/StreamableHttpServer.exe
```

The MCP server starts on `http://localhost:5000` by default. You should see log output indicating
the Durable Task worker has connected:

```text
info: Microsoft.DurableTask.Worker.Grpc[1]
      Durable Task gRPC worker starting and connecting to localhost:8080.
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://localhost:5000
```

## Testing with MCP Inspector

The [MCP Inspector][inspector] is the recommended way to test this sample. It provides an
interactive UI for connecting to MCP servers, browsing tools, and invoking them.

[inspector]: https://modelcontextprotocol.io/docs/tools/inspector

### Step 1 — Launch the Inspector

In a separate terminal, run:

```bash
npx @modelcontextprotocol/inspector
```

This opens the Inspector UI at <http://localhost:6274>.

### Step 2 — Connect to the MCP server

1. Set **Transport Type** to **Streamable HTTP**.
2. Set **URL** to `http://localhost:5000`.
3. Click **Connect**.

You should see "Connected" with the server name "DurableTask MCP Server" displayed below.

![MCP Inspector connected to the server](../../docs/images/inspector-tools-list.png)

### Step 3 — List and inspect tools

Click **List Tools** to see all available tools. You should see four tools: `process_data`,
`run_pipeline`, `approval_workflow`, and `submit_approval`. Click any tool to see its parameters
and description.

### Step 4 — Run a tool as a task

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
- **Server Notifications** — shows `notifications/tasks/status` messages as the task progresses.

### Step 5 — Observe the orchestration in DTS Dashboard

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

The server reads its DTS connection string from `appsettings.json` or the
`DurableTask__ConnectionString` environment variable.

Default value (targets the local emulator):

```text
Endpoint=http://localhost:8080;TaskHub=default;Authentication=None
```

To override via environment variable:

```bash
export DurableTask__ConnectionString="Endpoint=https://..."
```

```powershell
$env:DurableTask__ConnectionString = "Endpoint=https://..."
```

## Available Tools

### `process_data` — Simple Activity

Processes a batch of data items with a simulated delay per item. Backed by a single durable
activity, this demonstrates the simplest integration pattern.

| Parameter            | Type  | Default | Description                   |
| -------------------- | ----- | ------- | ----------------------------- |
| `itemCount`          | `int` | `10`    | Number of items to process    |
| `delayPerItemSeconds`| `int` | `3`     | Simulated delay per item (s)  |

### `run_pipeline` — Multi-Step Orchestration

Runs a three-stage pipeline (validation → processing → notification) and reports step-by-step
progress to MCP clients.

| Parameter         | Type     | Default              | Description            |
| ----------------- | -------- | -------------------- | ---------------------- |
| `dataDescription` | `string` | —                    | Data to process        |
| `itemCount`       | `int`    | `5`                  | Batch size             |
| `notifyEmail`     | `string` | `user@example.com`   | Notification recipient |

### `approval_workflow` + `submit_approval` — Human-in-the-Loop

Starts an approval workflow that pauses and transitions to the MCP `input_required` status until a
human submits a decision via the companion `submit_approval` tool.

To test this scenario:

1. Select `approval_workflow`, check **Run as task**, and click **Run Tool**.
2. The task transitions to `input_required` status — you'll see a status message like "Approve
   or reject: ...".
3. Select the `submit_approval` tool, enter the `workflowId` (the task ID from step 1), set
   `approved` to `true`, and click **Run Tool**.
4. The approval workflow resumes and completes.
