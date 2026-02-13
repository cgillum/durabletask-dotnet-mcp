# StdioServer Sample

An MCP server using stdio transport, backed by [Durable Task Scheduler (DTS)][dts] for reliable,
long-running tool execution. It exposes the same two tools as the StreamableHttpServer sample
— `process_data` and `purchase_order` — demonstrating that the same orchestration patterns work
across different MCP transports.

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
3. Click **List Tools** — you should see three tools: `process_data`, `purchase_order`, and
   `submit_approval`.

### Step 3 — Run `process_data` as a task

1. Select the **process_data** tool.
2. Set `itemCount` to `3` and `delayPerItemSeconds` to `1`.
3. Check the **Run as task** checkbox. This tells the Inspector to include a `task` parameter in
   the request, enabling the MCP Task protocol.
4. Click **Run Tool**.

The Inspector sends a `tools/call` request with a `task` parameter. The server immediately returns
a task reference and begins executing the orchestration in the background. The Inspector
automatically polls for status updates.

**What to look for:**

- **"Tool Result: Task Running"** — the task was accepted and is executing in DTS.
- **Status message** — shows real-time progress from the orchestration (e.g., "Processing 3
  items...").
- **History panel** — shows the MCP protocol messages: `tools/call`, `tasks/get`, `tasks/list`.

### Step 4 — Run `purchase_order` (low value, no approval)

1. Select the **purchase_order** tool.
2. Set `description` to `"Office supplies"`, `itemCount` to `3`, `amount` to `500`.
3. Check **Run as task** and click **Run Tool**.
4. The order processes automatically (validation → processing → notification) because the amount
   is below $1,000.

### Step 5 — Run `purchase_order` (high value, requires approval)

1. Select the **purchase_order** tool.
2. Set `description` to `"Server hardware"`, `itemCount` to `5`, `amount` to `2500`.
3. Check **Run as task** and click **Run Tool**.
4. The task transitions to `input_required` status — you'll see a status message like "Approve
   purchase order 'Server hardware' for $2500? (exceeds $1,000 threshold). Polling...".
5. **Open a second Inspector tab.** While a task is polling, the Inspector disables the **Run
   Tool** button in the current tab. Open a new browser tab at the same Inspector URL, set the
   transport to **STDIO** with the same server command, and click **Connect**.
6. In the second tab, click **List Tools**, select `submit_approval`, enter the `workflowId` (the
   task ID from step 4), check the `approved` checkbox, and click **Run Tool**.
7. Switch back to the original tab — the purchase order should resume and complete with a result
   like "Purchase order 'Server hardware' completed: 5/5 items processed, $2500 charged."

### Step 6 — Observe the orchestration in DTS Dashboard

Open <http://localhost:8082> in your browser to see the DTS Dashboard. Navigate to the `default`
task hub to view orchestration instances. Each tool invocation creates an orchestration that you
can inspect.

The orchestration list shows the status, name, and duration of each instance. Notice that the
Orchestration ID matches the MCP task ID — this is the 1:1 mapping between MCP tasks and Durable
Task orchestrations.

Click an orchestration to see the detail view with the execution timeline. The timeline shows the
orchestrator and each activity it called, with their start times and durations. You can also click
**View State** to inspect the orchestration's input, output, and custom status.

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

### `purchase_order`

Submits a purchase order that goes through validation, processing, and notification stages. Orders
exceeding $1,000 pause for human approval — the task transitions to `input_required` and waits
for a decision via the `submit_approval` tool.

| Parameter     | Type      | Default            | Description                          |
| ------------- | --------- | ------------------ | ------------------------------------ |
| `description` | `string`  | —                  | Description of the purchase order    |
| `itemCount`   | `int`     | —                  | Number of items to order             |
| `amount`      | `decimal` | —                  | Order amount (approval if > $1,000)  |
| `notifyEmail` | `string?` | `user@example.com` | Notification recipient               |

### `submit_approval`

Submits an approval or rejection decision for a purchase order that is waiting for human approval.
This is a regular (non-durable) tool that raises an event on the waiting orchestration.

| Parameter    | Type     | Default | Description                              |
| ------------ | -------- | ------- | ---------------------------------------- |
| `workflowId` | `string` | —      | The task/instance ID of the purchase order |
| `approved`   | `bool`   | —      | Whether to approve or reject             |
| `comment`    | `string?`| —      | Optional comment for the decision        |

## Logging

All console logging is redirected to **stderr** so that stdout remains clean for the MCP protocol.
This is required because the stdio transport uses stdout exclusively for JSON-RPC messages.
