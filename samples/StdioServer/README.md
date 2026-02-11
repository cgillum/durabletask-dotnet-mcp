# StdioServer Sample

An MCP server using stdio transport, backed by [Durable Task Scheduler (DTS)][dts] for reliable,
long-running tool execution. It can be connected to any MCP client that supports the stdio
transport, such as Claude Desktop or VS Code.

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
- **Dashboard** at <http://localhost:8082> for viewing orchestration history

## Running

From this directory:

```bash
dotnet run
```

```powershell
dotnet run
```

## Connecting to the Server

This server communicates over stdin/stdout using the MCP stdio transport. Any MCP client that
supports stdio can connect to it.

### Claude Desktop

Add the following to your Claude Desktop configuration file (`claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "durabletask": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "/path/to/samples/StdioServer"
      ]
    }
  }
}
```

Replace `/path/to/samples/StdioServer` with the absolute path to this directory.

### VS Code

Configure the server in your VS Code MCP settings using the same `dotnet run --project <path>`
command.

## Available Tools

### `process_data`

Processes a batch of data items with a simulated delay per item. Backed by a single durable
activity.

| Parameter            | Type  | Default | Description                   |
| -------------------- | ----- | ------- | ----------------------------- |
| `itemCount`          | `int` | `10`    | Number of items to process    |
| `delayPerItemSeconds`| `int` | `2`     | Simulated delay per item (s)  |

## Logging

All console logging is redirected to **stderr** so that stdout remains clean for the MCP protocol.
This is required because the stdio transport uses stdout exclusively for JSON-RPC messages.
