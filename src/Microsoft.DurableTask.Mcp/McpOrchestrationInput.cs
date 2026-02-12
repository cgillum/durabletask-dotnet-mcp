// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.DurableTask.Mcp;

/// <summary>
/// Wrapper input for orchestrations scheduled by <see cref="DurableTaskMcpTaskStore"/>.
/// Contains the original tool arguments plus MCP task metadata so that all state
/// is durably stored in the orchestration input.
/// </summary>
public sealed class McpOrchestrationInput
{
    static readonly JsonSerializerOptions caseInsensitiveOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// The tool arguments as a raw JSON string. Orchestrations can deserialize
    /// this to a typed object via <see cref="GetArguments{T}"/>.
    /// </summary>
    [JsonPropertyName("arguments")]
    public string? ArgumentsJson { get; set; }

    /// <summary>
    /// The time-to-live for this task, in milliseconds. Null means unlimited.
    /// </summary>
    [JsonPropertyName("ttl")]
    public long? TimeToLiveMs { get; set; }

    /// <summary>
    /// The suggested poll interval for this task, in milliseconds.
    /// </summary>
    [JsonPropertyName("pollInterval")]
    public long? PollIntervalMs { get; set; }

    /// <summary>
    /// The MCP session ID that created this task.
    /// </summary>
    [JsonPropertyName("sessionId")]
    public string? SessionId { get; set; }

    /// <summary>
    /// Deserializes the tool arguments to the specified type.
    /// </summary>
    /// <typeparam name="T">The type to deserialize the arguments to.</typeparam>
    /// <returns>The deserialized arguments, or the default value if arguments are null.</returns>
    public T? GetArguments<T>()
    {
        if (this.ArgumentsJson is null)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(this.ArgumentsJson, caseInsensitiveOptions);
    }

    /// <summary>
    /// Gets the <see cref="TimeToLiveMs"/> as a <see cref="TimeSpan"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? TimeToLive => this.TimeToLiveMs.HasValue
        ? TimeSpan.FromMilliseconds(this.TimeToLiveMs.Value)
        : null;

    /// <summary>
    /// Gets the <see cref="PollIntervalMs"/> as a <see cref="TimeSpan"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? PollInterval => this.PollIntervalMs.HasValue
        ? TimeSpan.FromMilliseconds(this.PollIntervalMs.Value)
        : null;
}