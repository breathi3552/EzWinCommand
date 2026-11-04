namespace EzWin.Host.Auth;

public class AuthOptions
{
    public const string SectionName = "Auth";

    public string? StateDirectory { get; set; }
    public string ServerIdentityFileName { get; set; } = "server_identity.json";
    public string PairedDevicesFileName { get; set; } = "paired_devices.json";
    public int PairingTimeoutSeconds { get; set; } = 300;
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutSeconds { get; set; } = 30;
}
