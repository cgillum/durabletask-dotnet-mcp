// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using System.Text.Json;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.Grpc;
using Microsoft.DurableTask.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Microsoft.DurableTask.Mcp.Tests;

/// <summary>
/// Unit tests for <see cref="McpDurableTaskToolAttribute"/>,
/// <see cref="DurableTaskMcpServiceCollectionExtensions.WithDurableTaskTool{T}"/>,
/// and <see cref="McpToolWrapperOrchestrator{TInput, TOutput}"/>.
/// </summary>
public class WithDurableTaskToolTests
{
    // --- Test types ---

    public record TestInput(string Name, int Count);

    [DurableTask(nameof(TestOrchestrator))]
    [McpDurableTaskTool(
        Name = "test_tool",
        Destructive = false,
        OpenWorld = false)]
    [Description("A test orchestrator tool.")]
    public class TestOrchestrator : TaskOrchestrator<TestInput, string>
    {
        public override Task<string> RunAsync(
            TaskOrchestrationContext context, TestInput input)
        {
            return Task.FromResult($"Hello {input.Name}!");
        }
    }

    [DurableTask(nameof(TestActivity))]
    [McpDurableTaskTool(Name = "test_activity_tool")]
    [Description("A test activity tool.")]
    public class TestActivity : TaskActivity<TestInput, string>
    {
        public override Task<string> RunAsync(
            TaskActivityContext context, TestInput input)
        {
            return Task.FromResult($"Processed {input.Count} items.");
        }
    }

    [DurableTask(nameof(NoAttrOrchestrator))]
    public class NoAttrOrchestrator : TaskOrchestrator<TestInput, string>
    {
        public override Task<string> RunAsync(
            TaskOrchestrationContext context, TestInput input)
        {
            return Task.FromResult("done");
        }
    }

    public class NotADurableTask
    {
    }

    // --- Attribute tests ---

    [Fact]
    public void Attribute_DefaultValues()
    {
        McpDurableTaskToolAttribute attr = new();
        Assert.Null(attr.Name);
        Assert.Null(attr.Title);
        Assert.True(attr.Destructive);
        Assert.False(attr.Idempotent);
        Assert.True(attr.OpenWorld);
        Assert.False(attr.ReadOnly);
    }

    [Fact]
    public void Attribute_SetValues()
    {
        McpDurableTaskToolAttribute attr = new()
        {
            Name = "my_tool",
            Title = "My Tool",
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            ReadOnly = true,
        };

        Assert.Equal("my_tool", attr.Name);
        Assert.Equal("My Tool", attr.Title);
        Assert.False(attr.Destructive);
        Assert.True(attr.Idempotent);
        Assert.False(attr.OpenWorld);
        Assert.True(attr.ReadOnly);
    }

    [Fact]
    public void Attribute_OnClass_IsReadable()
    {
        McpDurableTaskToolAttribute? attr = Attribute.GetCustomAttribute(
            typeof(TestOrchestrator),
            typeof(McpDurableTaskToolAttribute)) as McpDurableTaskToolAttribute;

        Assert.NotNull(attr);
        Assert.Equal("test_tool", attr.Name);
        Assert.False(attr.Destructive);
        Assert.False(attr.OpenWorld);
    }

    // --- WithDurableTaskTool registration tests ---

    [Fact]
    public void WithDurableTaskTool_Orchestrator_RegistersMcpServerTool()
    {
        ServiceCollection services = new();
        services.AddLogging();

        // Add stub DT client/worker dependencies
        AddDurableTaskStubs(services);

        IMcpServerBuilder mcpBuilder = services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<TestOrchestrator>();

        // Verify McpServerTool was registered
        ServiceDescriptor? toolDescriptor = services.FirstOrDefault(
            sd => sd.ServiceType == typeof(McpServerTool));
        Assert.NotNull(toolDescriptor);
    }

    [Fact]
    public void WithDurableTaskTool_Activity_RegistersMcpServerTool()
    {
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<TestActivity>();

        ServiceDescriptor? toolDescriptor = services.FirstOrDefault(
            sd => sd.ServiceType == typeof(McpServerTool));
        Assert.NotNull(toolDescriptor);
    }

    [Fact]
    public void WithDurableTaskTool_NonDurableType_Throws()
    {
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        IMcpServerBuilder mcpBuilder = services.AddMcpServer()
            .AddDurableTaskMcpTaskStore();

        Assert.Throws<ArgumentException>(
            () => mcpBuilder.WithDurableTaskTool<NotADurableTask>());
    }

    [Fact]
    public void WithDurableTaskTool_NoAttribute_InfersSnakeCaseName()
    {
        // NoAttrOrchestrator has no [McpDurableTaskTool] → name
        // inferred as "no_attr" (with "Orchestrator" suffix stripped)
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<NoAttrOrchestrator>();

        // Check that the mapping was registered
        IServiceProvider sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<DurableTaskMcpOptions>>();
        Assert.True(options.Value.TryGetOrchestration(
            "no_attr", out string? orchestrationName));
        Assert.Equal("__mcp_no_attr", orchestrationName);
    }

    // --- Wrapper orchestrator config tests ---

    [Fact]
    public void WrapperConfig_IsRegistered()
    {
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<TestOrchestrator>();

        Assert.True(
            McpToolWrapperRegistry.Configs.ContainsKey("__mcp_test_tool"));

        WrapperConfig config =
            McpToolWrapperRegistry.Configs["__mcp_test_tool"];
        Assert.Equal("TestOrchestrator", config.InnerName);
        Assert.False(config.IsActivity);
        Assert.Equal(typeof(TestOrchestrator), config.InnerType);
    }

    [Fact]
    public void WrapperConfig_Activity_IsActivity()
    {
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<TestActivity>();

        Assert.True(
            McpToolWrapperRegistry.Configs.ContainsKey(
                "__mcp_test_activity_tool"));

        WrapperConfig config =
            McpToolWrapperRegistry.Configs["__mcp_test_activity_tool"];
        Assert.Equal("TestActivity", config.InnerName);
        Assert.True(config.IsActivity);
        Assert.Null(config.InnerType);
    }

    // --- Tool-to-orchestration mapping tests ---

    [Fact]
    public void WithDurableTaskTool_MapsToolToWrapperOrchestrator()
    {
        ServiceCollection services = new();
        services.AddLogging();
        AddDurableTaskStubs(services);

        services.AddMcpServer()
            .AddDurableTaskMcpTaskStore()
            .WithDurableTaskTool<TestOrchestrator>();

        IServiceProvider sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<DurableTaskMcpOptions>>();

        Assert.True(options.Value.TryGetOrchestration(
            "test_tool", out string? orchestrationName));
        Assert.Equal("__mcp_test_tool", orchestrationName);
    }

    static void AddDurableTaskStubs(ServiceCollection services)
    {
        // Minimal DT client registration (won't actually connect)
        services.AddDurableTaskClient(b =>
            b.UseGrpc("http://localhost:4001"));
    }
}