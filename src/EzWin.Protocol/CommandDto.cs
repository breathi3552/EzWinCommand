using System.Text.Json.Serialization;

namespace EzWin.Protocol;

public class CommandExecutionResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("data")]
    public object? Data { get; set; }

    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    public static CommandExecutionResponse Ok(object? data = null, string? message = null) =>
        new() { Success = true, Data = data, Message = message };

    public static CommandExecutionResponse Fail(string message, string? errorCode = null, object? data = null) =>
        new() { Success = false, Message = message, ErrorCode = errorCode, Data = data };
}
