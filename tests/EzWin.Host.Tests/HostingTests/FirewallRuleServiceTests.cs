using EzWin.Host.Hosting;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class FirewallRuleServiceTests
{
    private class FakeProcessRunner : IProcessRunner
    {
        public List<string> ExecutedCommands { get; } = new();
        public Func<string, ProcessRunResult> Handler { get; set; } = _ => new ProcessRunResult(0, "Ok", string.Empty);

        public Task<ProcessRunResult> RunAsync(string fileName, string arguments, CancellationToken ct = default)
        {
            var fullCommand = $"{fileName} {arguments}";
            ExecutedCommands.Add(fullCommand);
            return Task.FromResult(Handler(fullCommand));
        }
    }

    [Fact]
    public void BuildAddTcpRuleCommand_ContainsRequiredNetshArguments()
    {
        var runner = new FakeProcessRunner();
        var service = new FirewallRuleService(runner);

        var cmd = service.BuildAddTcpRuleCommand(8080);

        Assert.Contains("advfirewall firewall", cmd);
        Assert.Contains("protocol=TCP", cmd);
        Assert.Contains("localport=8080", cmd);
        Assert.Contains("profile=private", cmd);
        Assert.Contains("remoteip=localsubnet", cmd);
    }

    [Fact]
    public void BuildAddMdnsRuleCommand_ContainsRequiredUdp5353Arguments()
    {
        var runner = new FakeProcessRunner();
        var service = new FirewallRuleService(runner);

        var cmd = service.BuildAddMdnsRuleCommand();

        Assert.Contains("advfirewall firewall", cmd);
        Assert.Contains("protocol=UDP", cmd);
        Assert.Contains("localport=5353", cmd);
        Assert.Contains("profile=private", cmd);
        Assert.Contains("remoteip=localsubnet", cmd);
    }

    [Fact]
    public async Task ConfigureRulesAsync_ReportsSuccess_WhenNetshSucceeds()
    {
        var runner = new FakeProcessRunner();
        var service = new FirewallRuleService(runner);

        var response = await service.ConfigureRulesAsync(new FirewallConfigureRequest
        {
            Port = 8080,
            ConfigureTcp = true,
            ConfigureMdns = true
        });

        Assert.True(response.AllSucceeded);
        Assert.Equal(2, response.Results.Count);
        Assert.All(response.Results, r => Assert.True(r.Success));
        Assert.All(response.Results, r => Assert.False(r.RequiresElevation));
    }

    [Fact]
    public async Task ConfigureRulesAsync_DetectsElevationRequirement_WhenNetshFailsWithElevationError()
    {
        var runner = new FakeProcessRunner
        {
            Handler = cmd => new ProcessRunResult(1, string.Empty, "The requested operation requires elevation (Run as administrator).")
        };
        var service = new FirewallRuleService(runner);

        var response = await service.ConfigureRulesAsync(new FirewallConfigureRequest
        {
            Port = 8080,
            ConfigureTcp = true,
            ConfigureMdns = false
        });

        Assert.False(response.AllSucceeded);
        Assert.Single(response.Results);
        var res = response.Results[0];
        Assert.False(res.Success);
        Assert.True(res.RequiresElevation);
        Assert.Contains("elevation", res.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetStatusAsync_ChecksRulesCorrectly()
    {
        var runner = new FakeProcessRunner
        {
            Handler = cmd =>
            {
                if (cmd.Contains("localport=8080") || cmd.Contains("EzWinCommand Web Port"))
                {
                    return new ProcessRunResult(0, "Rule Name: EzWinCommand Web Port\nEnabled: Yes", string.Empty);
                }
                return new ProcessRunResult(1, string.Empty, "No rules match the specified criteria.");
            }
        };
        var service = new FirewallRuleService(runner);

        var status = await service.GetStatusAsync(8080);

        Assert.True(status.TcpRuleConfigured);
        Assert.False(status.MdnsRuleConfigured);
        Assert.Equal(8080, status.Port);
    }
}
