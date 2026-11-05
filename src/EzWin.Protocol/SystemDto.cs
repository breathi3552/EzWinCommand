using System.Text.Json.Serialization;

namespace EzWin.Protocol;

public class StartupStatusDto
{
    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; }

    [JsonPropertyName("executablePath")]
    public string? ExecutablePath { get; set; }
}

public class StartupUpdateRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
}

public class FirewallStatusDto
{
    [JsonPropertyName("tcpRuleConfigured")]
    public bool TcpRuleConfigured { get; set; }

    [JsonPropertyName("mdnsRuleConfigured")]
    public bool MdnsRuleConfigured { get; set; }

    [JsonPropertyName("port")]
    public int Port { get; set; } = 8080;
}

public class FirewallConfigureRequest
{
    [JsonPropertyName("port")]
    public int? Port { get; set; }

    [JsonPropertyName("configureTcp")]
    public bool ConfigureTcp { get; set; } = true;

    [JsonPropertyName("configureMdns")]
    public bool ConfigureMdns { get; set; } = true;
}

public class FirewallRuleResultDto
{
    [JsonPropertyName("ruleName")]
    public string RuleName { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("requiresElevation")]
    public bool RequiresElevation { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public class FirewallConfigureResponse
{
    [JsonPropertyName("results")]
    public List<FirewallRuleResultDto> Results { get; set; } = new();

    [JsonPropertyName("allSucceeded")]
    public bool AllSucceeded { get; set; }
}

public class HostRestartRequest
{
    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("delayMs")]
    public int? DelayMs { get; set; }
}

public class HostRestartResponse
{
    [JsonPropertyName("scheduled")]
    public bool Scheduled { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("restartCount")]
    public int RestartCount { get; set; }
}

public class HostRestartStatusResponse
{
    [JsonPropertyName("isRestartScheduled")]
    public bool IsRestartScheduled { get; set; }

    [JsonPropertyName("lastRestartReason")]
    public string? LastRestartReason { get; set; }

    [JsonPropertyName("restartCount")]
    public int RestartCount { get; set; }
}

