// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Mcp;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using StreamableHttpServer.Orchestrations;
using StreamableHttpServer.Tools;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Connection string: "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None" for emulator
// or "Endpoint=https://<scheduler>.westus2.durabletask.io;Authentication=DefaultAzure" for Azure DTS
string connectionString = builder.Configuration["DurableTask:ConnectionString"]
    ?? "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None";

// Register Durable Task client (for managing orchestrations)
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(connectionString));

// Register Durable Task worker (with the DTS backend)
builder.Services.AddDurableTaskWorker(b =>
{
    b.UseDurableTaskScheduler(connectionString);

    // Register all orchestrators and activities with the Durable Task worker.
    // WithDurableTaskTool() only registers the MCP tool — user types must
    // be registered here as usual.
    b.AddTasks(tasks =>
    {
        tasks.AddOrchestrator<ProcessDataOrchestrator>();
        tasks.AddOrchestrator<PurchaseOrderOrchestrator>();
        tasks.AddActivity<ProcessDataActivity>();
        tasks.AddActivity<ValidateOrderActivity>();
        tasks.AddActivity<ProcessItemsActivity>();
        tasks.AddActivity<SendNotificationActivity>();
    });
});

// Register MCP server with Durable Task-backed tools
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new()
    {
        Name = "DurableTask MCP Server",
        Version = "0.1.0",
    };
    options.SendTaskStatusNotifications = true;

    // Disable request scoping so that tool classes resolved via DI survive
    // beyond the initial request. This is required for task-backed
    // (long-running) tool execution, where the tool runs in a background task.
    options.ScopeRequests = false;
})
.AddDurableTaskMcpTaskStore()

// Register orchestrations as MCP tools (V2 simplified model)
.WithDurableTaskTool<ProcessDataOrchestrator>()
.WithDurableTaskTool<PurchaseOrderOrchestrator>()

// Regular tools (mixed model) — submit_approval is a simple stateless tool
.WithTools<ApprovalTools>()
.WithHttpTransport();

WebApplication app = builder.Build();

app.MapMcp();

app.Run();