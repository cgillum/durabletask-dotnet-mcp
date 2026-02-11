// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.DurableTask.Client;
using ModelContextProtocol.Protocol;

namespace Microsoft.DurableTask.Mcp.Tests;

public class StatusMappingTests
{
    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Pending, null, McpTaskStatus.Working)]
    [InlineData(OrchestrationRuntimeStatus.Running, null, McpTaskStatus.Working)]
    [InlineData(OrchestrationRuntimeStatus.Completed, null, McpTaskStatus.Completed)]
    [InlineData(OrchestrationRuntimeStatus.Failed, null, McpTaskStatus.Failed)]
    [InlineData(OrchestrationRuntimeStatus.Terminated, null, McpTaskStatus.Cancelled)]
    [InlineData(OrchestrationRuntimeStatus.Suspended, null, McpTaskStatus.Working)]
    public void ToMcpStatus_MapsRuntimeStatusCorrectly(
        OrchestrationRuntimeStatus runtimeStatus,
        string? customStatus,
        McpTaskStatus expectedStatus)
    {
        (McpTaskStatus status, string? message) = StatusMapping.ToMcpStatus(runtimeStatus, customStatus);

        Assert.Equal(expectedStatus, status);
        Assert.Null(message);
    }

    [Fact]
    public void ToMcpStatus_InputRequired_WhenCustomStatusIndicatesIt()
    {
        string customStatus = """{"mcpStatus":"input_required","message":"Approve this?"}""";

        (McpTaskStatus status, string? message) =
            StatusMapping.ToMcpStatus(OrchestrationRuntimeStatus.Running, customStatus);

        Assert.Equal(McpTaskStatus.InputRequired, status);
        Assert.Equal("Approve this?", message);
    }

    [Fact]
    public void ToMcpStatus_Working_WhenCustomStatusIsWorking()
    {
        string customStatus = """{"mcpStatus":"working","message":"Step 2/3","progress":0.33}""";

        (McpTaskStatus status, string? message) =
            StatusMapping.ToMcpStatus(OrchestrationRuntimeStatus.Running, customStatus);

        Assert.Equal(McpTaskStatus.Working, status);
        Assert.Equal("Step 2/3", message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("42")]
    [InlineData("null")]
    public void ToMcpStatus_GracefulFallback_WhenCustomStatusIsInvalid(string? customStatus)
    {
        (McpTaskStatus status, string? message) =
            StatusMapping.ToMcpStatus(OrchestrationRuntimeStatus.Running, customStatus);

        Assert.Equal(McpTaskStatus.Working, status);
        Assert.Null(message);
    }

    [Fact]
    public void ToMcpStatus_InputRequired_CaseInsensitive()
    {
        string customStatus = """{"mcpStatus":"INPUT_REQUIRED","message":"test"}""";

        (McpTaskStatus status, _) =
            StatusMapping.ToMcpStatus(OrchestrationRuntimeStatus.Running, customStatus);

        Assert.Equal(McpTaskStatus.InputRequired, status);
    }

    [Fact]
    public void ToMcpStatus_InputRequired_OnlyWhenRunning()
    {
        // input_required custom status should be ignored when orchestration is Completed
        string customStatus = """{"mcpStatus":"input_required","message":"test"}""";

        (McpTaskStatus status, _) =
            StatusMapping.ToMcpStatus(OrchestrationRuntimeStatus.Completed, customStatus);

        Assert.Equal(McpTaskStatus.Completed, status);
    }

    [Theory]
    [InlineData(McpTaskStatus.Completed, true)]
    [InlineData(McpTaskStatus.Failed, true)]
    [InlineData(McpTaskStatus.Cancelled, true)]
    [InlineData(McpTaskStatus.Working, false)]
    [InlineData(McpTaskStatus.InputRequired, false)]
    public void IsTerminal_ReturnsCorrectResult(McpTaskStatus status, bool expected)
    {
        Assert.Equal(expected, StatusMapping.IsTerminal(status));
    }
}