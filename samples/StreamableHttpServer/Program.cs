// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Mcp;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using StreamableHttpServer.Tools;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Connection string: "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None" for emulator
// or "Endpoint=https://<scheduler>.westus2.durabletask.io;Authentication=DefaultAzure" for Azure DTS
string connectionString = builder.Configuration["DurableTask:ConnectionString"]
    ?? "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None";

// Register Durable Task client (for managing orchestrations)
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(connectionString));

// Register Durable Task worker (for executing orchestrations and activities)
builder.Services.AddDurableTaskWorker(b =>
{
    b.UseDurableTaskScheduler(connectionString);
    b.AddTasks(tasks =>
    {
        tasks.AddOrchestrator<ProcessDataOrchestrator>();
        tasks.AddOrchestrator<RunPipelineOrchestrator>();
        tasks.AddOrchestrator<ApprovalWorkflowOrchestrator>();
        tasks.AddActivity<ProcessDataActivity>();
        tasks.AddActivity<ValidateInputActivity>();
        tasks.AddActivity<ProcessItemsActivity>();
        tasks.AddActivity<SendNotificationActivity>();
    });
});

// Register the Durable Task-backed MCP task store
// Register MCP server with Streamable HTTP transport
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new()
    {
        Name = "DurableTask MCP Server",
        Version = "0.1.0",
    };
    options.SendTaskStatusNotifications = true;

    // Disable request scoping so that tool classes resolved via DI survive
    // beyond the initial HTTP request. This is required for task-backed
    // (long-running) tool execution, where the tool runs in a background task
    // after the HTTP response has already been sent.
    options.ScopeRequests = false;
})
.AddDurableTaskMcpTaskStore()
.WithHttpTransport()
.WithToolsFromAssembly();

WebApplication app = builder.Build();

app.MapMcp();

app.Run();