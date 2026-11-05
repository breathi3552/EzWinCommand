namespace EzWin.PluginAbstractions;

public class CommandResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public string? ErrorMessage => !Success ? Message : null;
    public object? Data { get; set; }
    public string? ErrorCode { get; set; }

    public static CommandResult Ok(object? data = null, string? message = null) =>
        new() { Success = true, Data = data, Message = message };

    public static CommandResult Fail(string message, string? errorCode = null, object? data = null) =>
        new() { Success = false, Message = message, ErrorCode = errorCode, Data = data };
}
