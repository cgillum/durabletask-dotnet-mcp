// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net.Http;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Shared xUnit fixture that manages a <see cref="DurableTaskClient"/> and
/// <c>DurableTaskWorker</c> connected to the local DTS emulator.
/// </summary>
/// <remarks>
/// <para>
/// The fixture registers a simple <c>TestOrchestration</c> and <c>TestActivity</c>
/// for use by integration tests. The worker connects to the DTS emulator using the
/// Azure Managed (<c>UseDurableTaskScheduler</c>) connection string, which includes
/// the task hub name required by the emulator.
/// </para>
/// <para>
/// Emulator availability is checked once (lazily) via an HTTP probe to the
/// emulator endpoint. Tests that depend on the emulator should use the
/// <see cref="SkipIfNoEmulatorAttribute"/> to skip gracefully when the emulator
/// is not running.
/// </para>
/// </remarks>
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
            .ConfigureLogging(logging =>
            {
                // Keep DTS worker noise (e.g. transient "work item not found") at Error
                // level so it doesn't clutter test output, but allow our own test code
                // to log at Information level for diagnostics.
                logging.SetMinimumLevel(LogLevel.Warning);
                logging.AddFilter("Microsoft.DurableTask", LogLevel.Error);
            })
            .ConfigureServices(services =>
            {
                services.AddDurableTaskWorker(workerBuilder =>
                {
                    workerBuilder.UseDurableTaskScheduler(connectionString);
                    workerBuilder.AddTasks(registry =>
                    {
                        registry.AddOrchestratorFunc("TestOrchestration", async context =>
                        {
                            context.SetMcpStatus("Starting test orchestration");
                            string result = await context.CallActivityAsync<string>("TestActivity", "hello");
                            context.SetMcpStatus("Completed activity", progress: 1.0);
                            return result;
                        });

                        // Long-running orchestration for cancellation tests.
                        // Uses a durable timer so it stays in Running state long
                        // enough to be reliably terminated.
                        registry.AddOrchestratorFunc<string>("SlowOrchestration", async context =>
                        {
                            context.SetMcpStatus("Waiting...");
                            await context.CreateTimer(TimeSpan.FromMinutes(10), CancellationToken.None);
                            return "done";
                        });

                        registry.AddActivityFunc("TestActivity", (TaskActivityContext context, string input) =>
                        {
                            return Task.FromResult($"Processed: {input}");
                        });
                    });
                });

                services.AddDurableTaskClient(clientBuilder =>
                {
                    clientBuilder.UseDurableTaskScheduler(connectionString);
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