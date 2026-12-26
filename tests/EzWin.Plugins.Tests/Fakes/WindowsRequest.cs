using EzWin.Plugin.AudioDevice.Internal;

namespace EzWin.Plugins.Tests.Fakes;

internal abstract record WindowsRequest;
internal sealed record VolumeRequest(int Value) : WindowsRequest;
internal sealed record MuteRequest(bool Value) : WindowsRequest;
internal sealed record AudioEndpointRequest(string EndpointId, IReadOnlyList<AudioRole> Roles) : WindowsRequest;
internal sealed record LaunchRequest(string Path, string? Arguments) : WindowsRequest;
internal sealed record OpenUriRequest(string Uri) : WindowsRequest;
internal sealed record WaitForProcessRequest(string Process, TimeSpan Timeout) : WindowsRequest;
internal sealed record TerminateRequest(string Process) : WindowsRequest;
