using System.Text.Json;
using EzWin.Protocol;

namespace EzWin.Host.Storage;

internal static class HostConfigFile
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // 插件启停和监听设置共用 host.json，必须对整个读、改、替换过程加锁。
    public static void Update(string path, Action<HostConfigDto> update)
    {
        lock (Gate)
        {
            var config = File.Exists(path)
                ? JsonSerializer.Deserialize<HostConfigDto>(File.ReadAllText(path)) ?? throw new JsonException("主机配置为空。")
                : new HostConfigDto();
            update(config);
            AtomicFileWriter.WriteAllText(path, JsonSerializer.Serialize(config, Options));
        }
    }
}
