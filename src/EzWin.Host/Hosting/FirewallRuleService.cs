using System.Diagnostics;
using EzWin.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EzWin.Host.Hosting;

public record ProcessRunResult(int ExitCode, string StandardOutput, string StandardError);

public interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(string fileName, string arguments, CancellationToken ct = default);
}

public class DefaultProcessRunner : IProcessRunner
{
    public async Task<ProcessRunResult> RunAsync(string fileName, string arguments, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        await process.WaitForExitAsync(ct);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return new ProcessRunResult(process.ExitCode, stdout, stderr);
    }
}

public interface IFirewallRuleService
{
    Task<FirewallStatusDto> GetStatusAsync(int? port = null, CancellationToken ct = default);
    Task<FirewallConfigureResponse> ConfigureRulesAsync(FirewallConfigureRequest request, CancellationToken ct = default);
    string BuildAddTcpRuleCommand(int port);
    string BuildAddMdnsRuleCommand();
}

public class FirewallRuleService : IFirewallRuleService
{
    public const string DefaultTcpRulePrefix = "EzWinCommand Host (TCP";
    public const string MdnsRuleName = "EzWinCommand mDNS (UDP 5353)";

    private readonly IProcessRunner _runner;
    private readonly ILogger<FirewallRuleService> _logger;

    public FirewallRuleService(IProcessRunner? runner = null, ILogger<FirewallRuleService>? logger = null)
    {
        _runner = runner ?? new DefaultProcessRunner();
        _logger = logger ?? NullLogger<FirewallRuleService>.Instance;
    }

    public string BuildAddTcpRuleCommand(int port)
    {
        var ruleName = $"{DefaultTcpRulePrefix} {port})";
        return $"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port} profile=private remoteip=localsubnet";
    }

    public string BuildAddMdnsRuleCommand()
    {
        return $"advfirewall firewall add rule name=\"{MdnsRuleName}\" dir=in action=allow protocol=UDP localport=5353 profile=private remoteip=localsubnet";
    }

    public async Task<FirewallStatusDto> GetStatusAsync(int? port = null, CancellationToken ct = default)
    {
        var targetPort = port ?? 8080;
        var tcpRuleName = $"{DefaultTcpRulePrefix} {targetPort})";

        var tcpExists = await CheckRuleExistsAsync(tcpRuleName, ct);
        if (!tcpExists)
        {
            // Also check alternate / legacy names
            tcpExists = await CheckRuleExistsAsync($"EzWinCommand-HTTP-TCP-{targetPort}", ct) ||
                        await CheckRuleExistsAsync("EzWinCommand Web Port", ct) ||
                        await CheckRuleExistsAsync("EzWinCommand HTTP", ct);
        }
        var mdnsExists = await CheckRuleExistsAsync(MdnsRuleName, ct);
        if (!mdnsExists)
        {
            mdnsExists = await CheckRuleExistsAsync("EzWinCommand-mDNS-UDP-5353", ct);
        }

        return new FirewallStatusDto
        {
            TcpRuleConfigured = tcpExists,
            MdnsRuleConfigured = mdnsExists,
            Port = targetPort
        };
    }

    public async Task<FirewallConfigureResponse> ConfigureRulesAsync(FirewallConfigureRequest request, CancellationToken ct = default)
    {
        var results = new List<FirewallRuleResultDto>();
        var targetPort = request.Port ?? 8080;

        if (request.ConfigureTcp)
        {
            var ruleName = $"{DefaultTcpRulePrefix} {targetPort})";
            // Delete old rule first if exists (silent)
            await _runner.RunAsync("netsh", $"advfirewall firewall delete rule name=\"{ruleName}\"", ct);

            var addArgs = BuildAddTcpRuleCommand(targetPort);
            var runResult = await _runner.RunAsync("netsh", addArgs, ct);
            results.Add(ParseResult(ruleName, runResult));
        }

        if (request.ConfigureMdns)
        {
            // Delete old rule first
            await _runner.RunAsync("netsh", $"advfirewall firewall delete rule name=\"{MdnsRuleName}\"", ct);

            var addArgs = BuildAddMdnsRuleCommand();
            var runResult = await _runner.RunAsync("netsh", addArgs, ct);
            results.Add(ParseResult(MdnsRuleName, runResult));
        }

        return new FirewallConfigureResponse
        {
            Results = results,
            AllSucceeded = results.All(r => r.Success)
        };
    }

    private async Task<bool> CheckRuleExistsAsync(string ruleName, CancellationToken ct)
    {
        try
        {
            var result = await _runner.RunAsync("netsh", $"advfirewall firewall show rule name=\"{ruleName}\"", ct);
            if (result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                return result.StandardOutput.Contains(ruleName, StringComparison.OrdinalIgnoreCase) ||
                       result.StandardOutput.Contains("Rule Name", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static FirewallRuleResultDto ParseResult(string ruleName, ProcessRunResult runResult)
    {
        if (runResult.ExitCode == 0)
        {
            return new FirewallRuleResultDto
            {
                RuleName = ruleName,
                Success = true,
                RequiresElevation = false,
                Message = "防火墙规则配置成功。"
            };
        }

        var combinedOutput = $"{runResult.StandardOutput} {runResult.StandardError}".Trim();
        var requiresElevation = combinedOutput.Contains("elevation", StringComparison.OrdinalIgnoreCase) ||
                                combinedOutput.Contains("administrator", StringComparison.OrdinalIgnoreCase) ||
                                combinedOutput.Contains("提升", StringComparison.OrdinalIgnoreCase) ||
                                combinedOutput.Contains("管理员", StringComparison.OrdinalIgnoreCase);

        return new FirewallRuleResultDto
        {
            RuleName = ruleName,
            Success = false,
            RequiresElevation = requiresElevation,
            Message = string.IsNullOrWhiteSpace(combinedOutput)
                ? $"netsh exited with code {runResult.ExitCode}"
                : combinedOutput
        };
    }
}
