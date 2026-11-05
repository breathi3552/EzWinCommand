using System.Diagnostics;
using System.Net.Http.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class HostRealProcessPortBindingTests
{
    [Fact]
    public async Task RealHostProcess_BindsToPort8080_AndReturnsIdentity()
    {
        var dotnetPath = ResolveDotnetPath();
        var hostAssembly = typeof(Program).Assembly.Location;
        var tempDataDir = Path.Combine(Path.GetTempPath(), "EzWin_Test_Host_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDataDir);

        var psi = new ProcessStartInfo(dotnetPath, $"\"{hostAssembly}\" --Plugins:DataDirectory=\"{tempDataDir}\" --Hosting:SingleInstance=false --Hosting:EnableNativeTray=false")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        Assert.NotNull(process);

        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            ServerIdentityResponse? identity = null;
            var deadline = DateTime.UtcNow.AddSeconds(10);

            while (DateTime.UtcNow < deadline)
            {
                if (process.HasExited)
                {
                    var stderr = await process.StandardError.ReadToEndAsync();
                    var stdout = await process.StandardOutput.ReadToEndAsync();
                    throw new InvalidOperationException($"Host process exited prematurely with code {process.ExitCode}.\nStdout: {stdout}\nStderr: {stderr}");
                }

                try
                {
                    var response = await httpClient.GetAsync("http://127.0.0.1:8080/api/v3/identity");
                    if (response.IsSuccessStatusCode)
                    {
                        identity = await response.Content.ReadFromJsonAsync<ServerIdentityResponse>();
                        if (identity != null) break;
                    }
                }
                catch
                {
                    await Task.Delay(200);
                }
            }

            Assert.NotNull(identity);
            Assert.Equal(8080, identity.Port);
            Assert.False(string.IsNullOrWhiteSpace(identity.ServerId));
            Assert.NotNull(identity.Addresses);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }

            try
            {
                if (Directory.Exists(tempDataDir))
                {
                    Directory.Delete(tempDataDir, recursive: true);
                }
            }
            catch
            {
                // Best effort cleanup
            }
        }
    }

    private static string ResolveDotnetPath()
    {
        var userDotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "dotnet.exe");
        if (File.Exists(userDotnet)) return userDotnet;

        var progDotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (File.Exists(progDotnet)) return progDotnet;

        return "dotnet";
    }
}
