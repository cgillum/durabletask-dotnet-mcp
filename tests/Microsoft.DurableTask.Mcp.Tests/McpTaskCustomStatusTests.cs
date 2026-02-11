// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;

namespace Microsoft.DurableTask.Mcp.Tests;

public class McpTaskCustomStatusTests
{
    [Fact]
    public void Serialization_ProducesExpectedJson()
    {
        McpTaskCustomStatus status = new()
        {
            McpStatus = "working",
            Message = "Step 2/3: Processing",
            Progress = 0.33,
        };

        string json = JsonSerializer.Serialize(status);

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        Assert.Equal("working", root.GetProperty("mcpStatus").GetString());
        Assert.Equal("Step 2/3: Processing", root.GetProperty("message").GetString());
        Assert.Equal(0.33, root.GetProperty("progress").GetDouble(), precision: 2);
    }

    [Fact]
    public void Deserialization_RoundTrips()
    {
        McpTaskCustomStatus original = new()
        {
            McpStatus = "input_required",
            Message = "Approve this?",
            Progress = null,
        };

        string json = JsonSerializer.Serialize(original);
        McpTaskCustomStatus? deserialized = JsonSerializer.Deserialize<McpTaskCustomStatus>(json);

        Assert.NotNull(deserialized);
        Assert.Equal(original.McpStatus, deserialized.McpStatus);
        Assert.Equal(original.Message, deserialized.Message);
        Assert.Null(deserialized.Progress);
    }

    [Fact]
    public void Defaults_AreCorrect()
    {
        McpTaskCustomStatus status = new();

        Assert.Equal("working", status.McpStatus);
        Assert.Null(status.Message);
        Assert.Null(status.Progress);
    }

    [Fact]
    public void Deserialization_HandlesMinimalJson()
    {
        string json = """{"mcpStatus":"working"}""";

        McpTaskCustomStatus? status = JsonSerializer.Deserialize<McpTaskCustomStatus>(json);

        Assert.NotNull(status);
        Assert.Equal("working", status.McpStatus);
        Assert.Null(status.Message);
        Assert.Null(status.Progress);
    }
}