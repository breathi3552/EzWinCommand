using System.Text;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using EzWin.Plugin.ApplicationLauncher;
using EzWin.Plugin.EsportsMode;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

/// <summary>
/// 契约测试集 4：插件管理与动态 ConfigSchema 表单契约 (D-002, S-002)
/// </summary>
public class PluginManagementAndConfigSchemaFormTests
{
    [Fact]
    public async Task BundledPlugin_ProhibitsUninstall_ExternalPluginAllowsUninstall()
    {
        // D-002 / S-002: 内置插件禁止卸载（双重保护拦截），外部第三方插件允许卸载
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.AdminPluginsResponse = new AdminPluginListResponse
        {
            Plugins = new List<AdminPluginItemDto>
            {
                new()
                {
                    Id = "ezwin.audio-device",
                    Name = "音频设备管理",
                    Version = "3.0.0",
                    IsBundled = true,
                    IsEnabled = true
                },
                new()
                {
                    Id = "community.third-party-weather",
                    Name = "第三方天气插件",
                    Version = "1.0.0",
                    IsBundled = false,
                    IsEnabled = true
                }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pluginVm = new PluginManagementViewModel(client);
        await pluginVm.InitializeAsync();
        Assert.Equal(2, pluginVm.Plugins.Count);

        // 尝试卸载内置官方插件 ezwin.audio-device
        await pluginVm.UninstallPluginAsync("ezwin.audio-device");

        // Assert: 拦截卸载，未向服务端发出 uninstall 请求，状态信息给出明确拒绝提示
        Assert.Contains("系统内置插件【ezwin.audio-device】不允许卸载", pluginVm.StatusMessage);
        Assert.DoesNotContain(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("ezwin.audio-device") && r.PathAndQuery.Contains("uninstall"));

        // 卸载外部插件 community.third-party-weather
        await pluginVm.UninstallPluginAsync("community.third-party-weather");

        // Assert: 成功分发卸载请求
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("community.third-party-weather") && r.PathAndQuery.Contains("uninstall"));
        Assert.Contains("已成功卸载", pluginVm.StatusMessage);
    }

    [Fact]
    public async Task TogglePluginEnable_DispatchesEnableDisable_UpdatesStatusFeedback()
    {
        // 启用 / 禁用插件切换与状态反馈
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.AdminPluginsResponse = new AdminPluginListResponse
        {
            Plugins = new List<AdminPluginItemDto>
            {
                new() { Id = "ezwin.media-playback", Name = "媒体播控", IsEnabled = true, Status = "Running" }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pluginVm = new PluginManagementViewModel(client);
        await pluginVm.InitializeAsync();

        // 禁用插件
        await pluginVm.TogglePluginEnableAsync("ezwin.media-playback", false);
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.EndsWith("ezwin.media-playback/disable", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("已禁用", pluginVm.StatusMessage);

        // 启用插件
        await pluginVm.TogglePluginEnableAsync("ezwin.media-playback", true);
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.EndsWith("ezwin.media-playback/enable", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("已启用", pluginVm.StatusMessage);
    }

    [Fact]
    public async Task ImportExternalPlugin_DispatchesStreamPackage_ReportsSuccess()
    {
        // 外部插件 .ezwin-plugin 导入分发
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var pluginVm = new PluginManagementViewModel(client);
        await pluginVm.InitializeAsync();

        var dummyZipBytes = Encoding.UTF8.GetBytes("PK\x03\x04DummyZipContent");
        using var stream = new MemoryStream(dummyZipBytes);

        var success = await pluginVm.ImportPluginAsync(stream, "custom-plugin.ezwin-plugin");
        Assert.True(success);
        Assert.Contains(fakeHandler.RecordedRequests, r => r.PathAndQuery.Contains("api/v3/admin/plugins/import"));
        Assert.Contains("导入成功", pluginVm.StatusMessage);
    }

    [Fact]
    public void OfficialPlugins_RealConfigSchemas_BuildsAccurateDynamicFormFields()
    {
        // 基于真实官方插件导出的 ConfigSchema 与标准配置规范动态构建配置表单，校验各类字段类型识别完整度
        var launcherPlugin = new ApplicationLauncherPlugin();
        var esportsPlugin = new EsportsModePlugin();

        var launcherSchema = launcherPlugin.Describe().ConfigSchema;
        var esportsSchema = esportsPlugin.Describe().ConfigSchema;

        // 1. 电竞模式插件真实导出的 ConfigSchema：字符串属性
        Assert.NotNull(esportsSchema);
        var esportsFields = ConfigSchemaFormBuilder.BuildForm(esportsSchema);
        Assert.NotEmpty(esportsFields);
        Assert.Contains(esportsFields, f => f.Key == "yyRoomId" && f is ConfigStringFieldViewModel);
        Assert.Contains(esportsFields, f => f.Key == "steamPath" && f is ConfigStringFieldViewModel);
        Assert.Contains(esportsFields, f => f.Key == "enterAudioDevice");
        Assert.Contains(esportsFields, f => f.Key == "exitAudioDevice");

        // 2. 应用启动器插件真实导出的 ConfigSchema：对象数组 entries 白名单与必填字段
        Assert.NotNull(launcherSchema);
        var launcherFields = ConfigSchemaFormBuilder.BuildForm(launcherSchema);
        var arrayField = launcherFields.OfType<ConfigObjectArrayFieldViewModel>().FirstOrDefault(f => f.Key == "entries");
        Assert.NotNull(arrayField);
        var sampleRow = arrayField!.CreateRow();
        Assert.Contains(sampleRow.Fields, f => f.Key == "id" && f.IsRequired);
        Assert.Contains(sampleRow.Fields, f => f.Key == "name" && f.IsRequired);
        Assert.Contains(sampleRow.Fields, f => f.Key == "executablePath");

        // 3. 完整覆盖布尔、带范围约束整数与枚举类型的官方配置 Schema
        var fullSchema = """
        {
            "type": "object",
            "properties": {
                "enableOledProtection": { "type": "boolean", "title": "启用护屏" },
                "idleTimeoutMinutes": { "type": "integer", "title": "空闲时间" },
                "targetVolume": { "type": "number", "title": "音量" },
                "audioRole": { "type": "string", "enum": ["Console", "Multimedia", "Communications"] }
            },
            "required": ["idleTimeoutMinutes"]
        }
        """;
        var formFields = ConfigSchemaFormBuilder.BuildForm(fullSchema);
        Assert.Equal(4, formFields.Count);

        var boolF = formFields.OfType<ConfigBooleanFieldViewModel>().First(f => f.Key == "enableOledProtection");
        Assert.Equal("启用护屏", boolF.Label);

        var intF = formFields.OfType<ConfigNumberFieldViewModel>().First(f => f.Key == "idleTimeoutMinutes");
        Assert.True(intF.IsInteger);
        Assert.True(intF.IsRequired);

        var enumF = formFields.OfType<ConfigEnumFieldViewModel>().First(f => f.Key == "audioRole");
        Assert.Equal(3, enumF.Options.Count);
    }
    [Fact]
    public void ApplicationLauncher_ObjectArrayWhitelist_AddEditRemove_RoundTripLosslessJson()
    {
        // S-002: 应用白名单对象数组增删改、无损序列化与往返保存
        var launcherPlugin = new ApplicationLauncherPlugin();
        var schema = launcherPlugin.Describe().ConfigSchema;
        Assert.NotNull(schema);

        var initialJson = """
        {
            "entries": [
                {
                    "id": "app-notepad",
                    "name": "记事本",
                    "executablePath": "notepad.exe",
                    "arguments": "",
                    "processName": "notepad"
                },
                {
                    "id": "app-calc",
                    "name": "计算器",
                    "executablePath": "calc.exe",
                    "arguments": "",
                    "processName": "CalculatorApp"
                }
            ]
        }
        """;

        var fields = ConfigSchemaFormBuilder.BuildForm(schema);
        ConfigSchemaFormBuilder.PopulateFormFromJson(fields, initialJson);

        var arrayField = fields.OfType<ConfigObjectArrayFieldViewModel>().First(f => f.Key == "entries");
        Assert.Equal(2, arrayField.Rows.Count);

        // 1. 修改第 0 行名称
        var row0 = arrayField.Rows[0];
        var nameField = row0.Fields.OfType<ConfigStringFieldViewModel>().First(f => f.Key == "name");
        nameField.Value = "Windows 经典记事本";

        // 2. 添加第 3 行：Steam 游戏启动条目
        var newRow = arrayField.CreateRow();
        newRow.Fields.OfType<ConfigStringFieldViewModel>().First(f => f.Key == "id").Value = "app-steam";
        newRow.Fields.OfType<ConfigStringFieldViewModel>().First(f => f.Key == "name").Value = "Steam 客户端";
        newRow.Fields.OfType<ConfigStringFieldViewModel>().First(f => f.Key == "executablePath").Value = "C:\\Program Files (x86)\\Steam\\steam.exe";
        arrayField.AddRow(newRow);
        Assert.Equal(3, arrayField.Rows.Count);

        // 3. 删除第 1 行（计算器）
        var row1 = arrayField.Rows[1];
        arrayField.RemoveRow(row1);
        Assert.Equal(2, arrayField.Rows.Count);

        // 4. 序列化为 JSON
        var serializedJson = ConfigSchemaFormBuilder.FormToJson(fields);
        Assert.Contains("Windows 经典记事本", serializedJson);
        Assert.Contains("app-steam", serializedJson);
        Assert.DoesNotContain("app-calc", serializedJson);

        // 5. 往返反序列化重建，校验字段保真度无损
        var reloadedFields = ConfigSchemaFormBuilder.BuildForm(schema);
        ConfigSchemaFormBuilder.PopulateFormFromJson(reloadedFields, serializedJson);
        var reloadedArray = reloadedFields.OfType<ConfigObjectArrayFieldViewModel>().First(f => f.Key == "entries");
        Assert.Equal(2, reloadedArray.Rows.Count);

        var reloadedNotepad = reloadedArray.Rows.First(r => r.Fields.Any(f => f.Key == "id" && f.GetValue()?.ToString() == "app-notepad"));
        var reloadedName = reloadedNotepad.Fields.First(f => f.Key == "name").GetValue()?.ToString();
        Assert.Equal("Windows 经典记事本", reloadedName);

        var reloadedSteam = reloadedArray.Rows.First(r => r.Fields.Any(f => f.Key == "id" && f.GetValue()?.ToString() == "app-steam"));
        var reloadedPath = reloadedSteam.Fields.First(f => f.Key == "executablePath").GetValue()?.ToString();
        Assert.Equal("C:\\Program Files (x86)\\Steam\\steam.exe", reloadedPath);
    }
}
