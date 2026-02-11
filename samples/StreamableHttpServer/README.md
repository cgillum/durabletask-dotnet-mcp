# StreamableHttpServer Sample

An MCP server using Streamable HTTP transport, backed by [Durable Task Scheduler (DTS)][dts] for
reliable, long-running tool execution. It exposes several tools that demonstrate different
orchestration patterns.

[dts]: https://learn.microsoft.com/azure/azure-functions/durable/durable-task-scheduler/durable-task-scheduler

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) (optional, for the DTS emulator container)

## Starting the DTS Emulator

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

The emulator provides:

- **gRPC endpoint** on port `8080` (used by the MCP server)
- **Dashboard** at <http://localhost:8082> for viewing orchestration history, timelines, and
  failure details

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

## Running the Server

From this directory:

```bash
dotnet run
```

```powershell
dotnet run
```

The MCP server starts on `http://localhost:5000` by default. The MCP endpoint is at the root path
(`/`).

## Available Tools

### `process_data` — Simple Activity

Processes a batch of data items with a simulated delay per item. Backed by a single durable
activity, this demonstrates the simplest integration pattern.

| Parameter            | Type  | Default | Description                   |
| -------------------- | ----- | ------- | ----------------------------- |
| `itemCount`          | `int` | `10`    | Number of items to process    |
| `delayPerItemSeconds`| `int` | `3`     | Simulated delay per item (s)  |

Example request:

```json
{
"method": "tools/call", "params": { "name": "process_data", "arguments": { "itemCount": 5,
  "delayPerItemSeconds": 2 } } }
```

### `run_pipeline` — Multi-Step Orchestration

Runs a three-stage pipeline (validation → processing → notification) and reports step-by-step
progress to MCP clients.

| Parameter         | Type     | Default              | Description            |
| ----------------- | -------- | -------------------- | ---------------------- |
| `dataDescription` | `string` | —                    | Data to process        |
| `itemCount`       | `int`    | `5`                  | Batch size             |
| `notifyEmail`     | `string` | `user@example.com`   | Notification recipient |

Example request:

```json
{
"method": "tools/call", "params": { "name": "run_pipeline", "arguments": { "dataDescription": "Q1
  sales data", "itemCount": 5, "notifyEmail": "manager@example.com" } } }
```

### `approval_workflow` + `submit_approval` — Human-in-the-Loop

Starts an approval workflow that pauses and transitions to the MCP `input_required` status until a
human submits a decision via the companion `submit_approval` tool.

Start the workflow:

```json
{
"method": "tools/call", "params": { "name": "approval_workflow", "arguments": {
  "requestDescription": "Server upgrade", "amount": 5000 } } }
```

Then approve or reject:

```json
{
"method": "tools/call", "params": { "name": "submit_approval", "arguments": { "workflowId": "<taskId
  from above>", "approved": true, "comment": "Looks good" } } }
```

## Viewing Orchestration History

Open the DTS Dashboard at <http://localhost:8082> to inspect running and completed orchestrations.
The dashboard shows execution timelines, input/output data, and failure details for every
orchestration triggered by the MCP tools.
