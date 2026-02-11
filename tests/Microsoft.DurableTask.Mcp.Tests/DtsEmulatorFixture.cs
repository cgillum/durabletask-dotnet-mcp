// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net.Http;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.Grpc;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.Grpc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Shared xUnit fixture that manages a DurableTaskClient and DurableTaskWorker
/// connected to the local DTS emulator at http://localhost:8080.
/// </summary>
public sealed class DtsEmulatorFixture : IAsyncLifetime
{
    const string emulatorEndpoint = "http://localhost:8080";
    const string connectionString = "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None";

    static readonly Lazy<bool> emulatorAvailable = new(CheckEmulatorAvailability);

    IHost? host;

    /// <summary>
    /// Gets a value indicating whether the DTS emulator is reachable at the expected endpoint.
    /// </summary>
    public static bool IsAvailable => emulatorAvailable.Value;

    /// <summary>
    /// Gets the <see cref="DurableTaskClient"/> connected to the emulator.
    /// </summary>
    public DurableTaskClient Client { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (!IsAvailable)
        {
            return;
        }

        IHostBuilder builder = Host.CreateDefaultBuilder()
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .ConfigureServices(services =>
            {
                services.AddDurableTaskWorker(workerBuilder =>
                {
                    workerBuilder.UseGrpc(emulatorEndpoint);
                    workerBuilder.AddTasks(registry =>
                    {
                        registry.AddOrchestratorFunc("TestOrchestration", async context =>
                        {
                            context.SetMcpStatus("Starting test orchestration");
                            string result = await context.CallActivityAsync<string>("TestActivity", "hello");
                            context.SetMcpStatus("Completed activity", progress: 1.0);
                            return result;
                        });

                        registry.AddActivityFunc("TestActivity", (TaskActivityContext context, string input) =>
                        {
                            return Task.FromResult($"Processed: {input}");
                        });
                    });
                });

                services.AddDurableTaskClient(clientBuilder =>
                {
                    clientBuilder.UseGrpc(emulatorEndpoint);
                });
            });

        this.host = builder.Build();
        await this.host.StartAsync();

        this.Client = this.host.Services.GetRequiredService<DurableTaskClient>();
    }

    /// <inheritdoc/>
    public async Task DisposeAsync()
    {
        if (this.host is not null)
        {
            await this.host.StopAsync();
            this.host.Dispose();
        }
    }

    static bool CheckEmulatorAvailability()
    {
        try
        {
            using HttpClient httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
            HttpResponseMessage response = httpClient.GetAsync(emulatorEndpoint).GetAwaiter().GetResult();
            return true;
        }
        catch
        {
            return false;
        }
    }
}