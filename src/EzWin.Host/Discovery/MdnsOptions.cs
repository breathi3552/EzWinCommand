namespace EzWin.Host.Discovery;

public class MdnsOptions
{
    public const string SectionName = "Mdns";

    public bool Enabled { get; set; } = true;
    internal string ListenHost { get; set; } = "0.0.0.0";
    public string ServiceType { get; set; } = "_ezwincommand._tcp.local.";
    public int Port { get; set; } = 8080;
    public int IntervalSeconds { get; set; } = 30;
}
