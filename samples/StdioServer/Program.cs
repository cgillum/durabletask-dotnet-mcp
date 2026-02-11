// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Mcp;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StdioServer.Tools;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// Redirect console logging to stderr so stdout is clean for MCP stdio protocol
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

string connectionString = builder.Configuration["DurableTask:ConnectionString"]
    ?? "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None";

// Register Durable Task client and worker
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(connectionString));
builder.Services.AddDurableTaskWorker(b =>
{
    b.UseDurableTaskScheduler(connectionString);
    b.AddTasks(tasks =>
    {
        tasks.AddOrchestrator<SimpleProcessDataOrchestrator>();
        tasks.AddActivity<SimpleProcessDataActivity>();
    });
});

// Register the Durable Task-backed MCP task store
// Register MCP server with stdio transport
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new()
    {
        Name = "DurableTask MCP Server (stdio)",
        Version = "0.1.0",
    };
    options.SendTaskStatusNotifications = true;
})
.AddDurableTaskMcpTaskStore()
.WithStdioServerTransport()
.WithToolsFromAssembly();

IHost host = builder.Build();
await host.RunAsync();