using System.IO;
using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Hosting;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.ViewModels;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

public class DesktopViewModelsTests
{
    private class FakeEzWinHostClient : IEzWinHostClient
    {
        public string BaseAddress { get; set; } = "http://127.0.0.1:8080";
        public bool EnableCalled { get; set; }
        public bool DisableCalled { get; set; }
        public bool UninstallCalled { get; set; }
        public bool UpdateConfigCalled { get; set; }
        public bool CancelPairingCalled { get; set; }
        public bool RenameDeviceCalled { get; set; }
        public bool RevokeDeviceCalled { get; set; }
        public bool SetStartupCalled { get; set; }
        public bool ConfigureFirewallCalled { get; set; }
        public bool RestartHostCalled { get; set; }
        public int GetAdminPluginsCallCount { get; set; }
        public int GetStateCallCount { get; set; }
        public int GetCatalogCallCount { get; set; }
        public bool StartEventStreamCalled { get; set; }
        public int StartEventStreamCallCount { get; set; }
        public Func<string, string, Task>? EventStreamCallback { get; set; }
        public Func<Func<string, string, Task>, CancellationToken, Task>? StartEventStreamHandler { get; set; }

        public PluginUninstallResponse UninstallResult { get; set; } = new() { PluginId = "test.plugin-a", Success = true, RestartRequired = false };
        public PluginImportResponse ImportResult { get; set; } = new() { PluginId = "imported.plugin", Success = true, RestartRequired = false };
        public HostRestartResponse RestartResult { get; set; } = new() { Scheduled = true, Reason = "test" };
        public HostRestartStatusResponse RestartStatusResult { get; set; } = new() { IsRestartScheduled = false };

        public ServerIdentityResponse IdentityResult { get; set; } = new()
        {
            ServerId = "server-1",
            DisplayName = "Test PC",
            ProtocolVersion = "v3"
        };

        public CatalogResponse CatalogResult { get; set; } = new()
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "test.plugin-a",
                    Name = "Test Plugin A",
                    Version = "1.0.0"
                }
            }
        };

        public StateSnapshotResponse StateResult { get; set; } = new()
        {
            Revision = 1,
            States = new Dictionary<string, object>
            {
                ["test.plugin-a"] = JsonSerializer.SerializeToElement(new { status = "active" })
            }
        };

        public AdminPluginListResponse AdminPluginsResult { get; set; } = new()
        {
            Plugins = new List<AdminPluginItemDto>
            {
                new() { Id = "test.plugin-a", Name = "Plugin A", IsEnabled = true, Status = "Ready" }
            }
        };

        public AdminPairingListResponse PairingRequestsResult { get; set; } = new()
        {
            Requests = new List<AdminPairingRequestDto>
            {
                new()
                {
                    PairingId = "pair-1",
                    Code = "4321",
                    DeviceName = "Pixel 8",
                    Status = "Pending",
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5)
                }
            }
        };

        public DeviceListResponse DevicesResult { get; set; } = new()
        {
            Devices = new List<DeviceDto>
            {
                new() { DeviceId = "dev-1", DeviceName = "Living Room Phone", CreatedAt = DateTimeOffset.UtcNow }
            }
        };

        public StartupStatusDto StartupResult { get; set; } = new() { IsEnabled = false };
        public FirewallStatusDto FirewallResult { get; set; } = new() { TcpRuleConfigured = false, MdnsRuleConfigured = false, Port = 8080 };
        public CommandResult ExecuteCommandResult { get; set; } = CommandResult.Ok();
        public Exception? ExecuteCommandException { get; set; }
        public Func<string, string, object?, Task<CommandResult>>? ExecuteCommandCallback { get; set; }

        public Task<ServerIdentityResponse> GetIdentityAsync(CancellationToken ct = default) => Task.FromResult(IdentityResult);

        public virtual Task<CatalogResponse> GetCatalogAsync(CancellationToken ct = default)
        {
            GetCatalogCallCount++;
            return Task.FromResult(CatalogResult);
        }

        public Task<StateSnapshotResponse> GetStateAsync(CancellationToken ct = default)
        {
            GetStateCallCount++;
            return Task.FromResult(StateResult);
        }

        public Task<CommandResult> ExecuteCommandAsync(string pluginId, string commandId, object? args = null, CancellationToken ct = default)
        {
            if (ExecuteCommandException != null)
            {
                throw ExecuteCommandException;
            }
            if (ExecuteCommandCallback != null)
            {
                return ExecuteCommandCallback(pluginId, commandId, args);
            }
            return Task.FromResult(ExecuteCommandResult);
        }

        public Task<AdminPluginListResponse> GetAdminPluginsAsync(CancellationToken ct = default)
        {
            GetAdminPluginsCallCount++;
            return Task.FromResult(AdminPluginsResult);
        }

        public Task<PluginLifecycleResponse> EnablePluginAsync(string pluginId, CancellationToken ct = default)
        {
            EnableCalled = true;
            return Task.FromResult(new PluginLifecycleResponse { PluginId = pluginId, IsEnabled = true, Status = "Ready" });
        }

        public Task<PluginLifecycleResponse> DisablePluginAsync(string pluginId, CancellationToken ct = default)
        {
            DisableCalled = true;
            return Task.FromResult(new PluginLifecycleResponse { PluginId = pluginId, IsEnabled = false, Status = "Disabled" });
        }

        public Task<PluginUninstallResponse> UninstallPluginAsync(string pluginId, CancellationToken ct = default)
        {
            UninstallCalled = true;
            return Task.FromResult(UninstallResult);
        }

        public Task<string> GetPluginConfigJsonAsync(string pluginId, CancellationToken ct = default) => Task.FromResult("{\"test\": 123}");

        public Task<bool> UpdatePluginConfigAsync(string pluginId, string configJson, CancellationToken ct = default)
        {
            UpdateConfigCalled = true;
            return Task.FromResult(true);
        }

        public Task<PluginImportResponse> ImportPluginAsync(Stream packageStream, string fileName = "plugin.ezplugin", CancellationToken ct = default)
            => Task.FromResult(ImportResult);

        public Task<AdminPairingListResponse> GetPairingRequestsAsync(CancellationToken ct = default) => Task.FromResult(PairingRequestsResult);

        public Task<bool> CancelPairingRequestAsync(string pairingId, CancellationToken ct = default)
        {
            CancelPairingCalled = true;
            return Task.FromResult(true);
        }

        public Task<DeviceListResponse> GetDevicesAsync(CancellationToken ct = default) => Task.FromResult(DevicesResult);

        public Task<DeviceDto> UpdateDeviceNameAsync(string deviceId, string deviceName, CancellationToken ct = default)
        {
            RenameDeviceCalled = true;
            return Task.FromResult(new DeviceDto { DeviceId = deviceId, DeviceName = deviceName });
        }

        public Task<bool> RevokeDeviceAsync(string deviceId, CancellationToken ct = default)
        {
            RevokeDeviceCalled = true;
            return Task.FromResult(true);
        }

        public Task<StartupStatusDto> GetStartupStatusAsync(CancellationToken ct = default) => Task.FromResult(StartupResult);

        public Task<StartupStatusDto> SetStartupStatusAsync(bool enabled, CancellationToken ct = default)
        {
            SetStartupCalled = true;
            StartupResult = new StartupStatusDto { IsEnabled = enabled };
            return Task.FromResult(StartupResult);
        }

        public Task<FirewallStatusDto> GetFirewallStatusAsync(int? port = null, CancellationToken ct = default) => Task.FromResult(FirewallResult);

        public Task<FirewallConfigureResponse> ConfigureFirewallAsync(FirewallConfigureRequest request, CancellationToken ct = default)
        {
            ConfigureFirewallCalled = true;
            return Task.FromResult(new FirewallConfigureResponse
            {
                AllSucceeded = true,
                Results = new List<FirewallRuleResultDto>
                {
                    new() { RuleName = "TCP", Success = true }
                }
            });
        }

        public Task<HostRestartResponse> RestartHostAsync(string? reason = null, CancellationToken ct = default)
        {
            RestartHostCalled = true;
            return Task.FromResult(RestartResult);
        }

        public Task<HostRestartStatusResponse> GetRestartStatusAsync(CancellationToken ct = default)
            => Task.FromResult(RestartStatusResult);

        public Task StartEventStreamAsync(Func<string, string, Task> onEventReceived, CancellationToken ct = default)
        {
            StartEventStreamCalled = true;
            StartEventStreamCallCount++;
            EventStreamCallback = onEventReceived;
            if (StartEventStreamHandler != null)
            {
                return StartEventStreamHandler(onEventReceived, ct);
            }
            var tcs = new TaskCompletionSource();
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }
    }

    private class FakeFileSystemLauncher : IFileSystemLauncher
    {
        public bool OpenDirectoryCalled { get; private set; }

        public bool OpenDirectory(string directoryPath)
        {
            OpenDirectoryCalled = true;
            return true;
        }
    }

    [Fact]
    public async Task ControlDashboardViewModel_LoadsCatalogAndState_BuildsCards()
    {
        var client = new FakeEzWinHostClient();
        var vm = new ControlDashboardViewModel(client);

        await vm.InitializeAsync();

        Assert.Single(vm.Cards);
        Assert.Equal("test.plugin-a", vm.Cards[0].PluginId);
        Assert.Equal("Test Plugin A", vm.Cards[0].PluginName);
    }

    [Fact]
    public async Task ControlDashboardViewModel_WithUiRoot_BuildsUiModelAndHandlesVisualElement()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "test.plugin-with-ui",
                        Name = "Plugin With UI",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "Main Section",
                                Collapsible = true,
                                Children = new List<UiNode>
                                {
                                    new TextNode { Value = "Sample text" }
                                }
                            }
                        }
                    }
                }
            }
        };

        var vm = new ControlDashboardViewModel(client);
        await vm.InitializeAsync();

        Assert.Single(vm.Cards);
        var card = vm.Cards[0];
        Assert.Equal("test.plugin-with-ui", card.PluginId);
        Assert.NotNull(card.UiModel);
        Assert.IsType<SectionElementModel>(card.UiModel);
        var section = (SectionElementModel)card.UiModel;
        Assert.True(section.Collapsible);
        Assert.Equal("Main Section", section.Title);
        Assert.Null(card.VisualElement);
    }

    [Fact]
    public async Task ControlDashboardViewModel_ResolvesCoverHashToAbsoluteUrl_OnInitAndStateUpdate()
    {
        var client = new FakeEzWinHostClient
        {
            BaseAddress = "http://127.0.0.1:8080",
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.media-playback",
                        Name = "媒体播放",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new ColumnNode
                            {
                                Children = new List<UiNode>
                                {
                                    new RowNode
                                    {
                                        Children = new List<UiNode>
                                        {
                                            new ImageNode
                                            {
                                                Source = "$state.coverHash",
                                                Icon = "music",
                                                Size = "md"
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            StateResult = new StateSnapshotResponse
            {
                Revision = 1,
                States = new Dictionary<string, object>
                {
                    ["ezwin.media-playback"] = JsonSerializer.SerializeToElement(new
                    {
                        coverHash = "abc123hash"
                    })
                }
            }
        };

        var vm = new ControlDashboardViewModel(client);
        await vm.InitializeAsync();

        Assert.Single(vm.Cards);
        var card = vm.Cards[0];
        Assert.NotNull(card.UiModel);

        var col = Assert.IsType<ColumnElementModel>(card.UiModel);
        var img = col.FindDescendant<ImageElementModel>();
        Assert.NotNull(img);

        // 1) Verify init resolves to absolute URI
        Assert.Equal("http://127.0.0.1:8080/api/v3/resources/abc123hash", img.ResolvedSource);
        Assert.True(img.HasValidImageUri);

        // 2) Verify update with new coverHash
        vm.OnStateUpdated("ezwin.media-playback", JsonSerializer.SerializeToElement(new
        {
            coverHash = "xyz789hash"
        }));
        Assert.Equal("http://127.0.0.1:8080/api/v3/resources/xyz789hash", img.ResolvedSource);
        Assert.True(img.HasValidImageUri);

        // 3) Verify fallback when coverHash becomes null
        vm.OnStateUpdated("ezwin.media-playback", JsonSerializer.SerializeToElement(new
        {
            coverHash = (string?)null
        }));
        Assert.Null(img.ResolvedSource);
        Assert.False(img.HasValidImageUri);
        Assert.Equal("🎵", img.PlaceholderSymbol);
    }

    [Fact]
    public async Task ControlDashboardViewModel_ExecuteCommandFailure_SetsHasErrorAndLastErrorMessage()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.application-launcher",
                        Name = "应用启动器",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "App Launcher",
                                Children = new List<UiNode>
                                {
                                    new ButtonNode
                                    {
                                        Id = "btn-launch",
                                        Label = "Launch",
                                        Command = "launch",
                                        Args = new { app = "steam" }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            ExecuteCommandResult = CommandResult.Fail("Steam 未安装", "ENTRY_NOT_FOUND")
        };

        var vm = new ControlDashboardViewModel(client);
        await vm.InitializeAsync();

        Assert.False(vm.HasError);
        Assert.Null(vm.LastErrorMessage);

        var card = vm.Cards[0];
        var section = Assert.IsType<SectionElementModel>(card.UiModel);
        var button = Assert.IsType<ButtonElementModel>(section.Children[0]);

        // Act: Execute failing command
        await button.ExecuteAsync();

        // Assert: HasError is true and LastErrorMessage contains details
        Assert.True(vm.HasError);
        Assert.NotNull(vm.LastErrorMessage);
        Assert.Contains("应用启动器", vm.LastErrorMessage);
        Assert.Contains("launch", vm.LastErrorMessage);
        Assert.Contains("Steam 未安装", vm.LastErrorMessage);

        // Act: Dismiss error
        vm.DismissError();
        Assert.False(vm.HasError);
        Assert.Null(vm.LastErrorMessage);

        // Track PropertyChanged notifications
        var changedProps = new List<string>();
        vm.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName!);

        // Set failure again to test automatic clearing on subsequent success
        client.ExecuteCommandResult = CommandResult.Fail("Steam 未安装", "ENTRY_NOT_FOUND");
        await button.ExecuteAsync();
        Assert.True(vm.HasError);
        Assert.Contains(nameof(vm.LastErrorMessage), changedProps);
        Assert.Contains(nameof(vm.HasError), changedProps);

        // Act: Next command succeeds, previous error is automatically cleared
        changedProps.Clear();
        client.ExecuteCommandResult = CommandResult.Ok();
        await button.ExecuteAsync();
        Assert.False(vm.HasError);
        Assert.Null(vm.LastErrorMessage);
        Assert.Contains(nameof(vm.LastErrorMessage), changedProps);
        Assert.Contains(nameof(vm.HasError), changedProps);
    }

    [Fact]
    public async Task ControlDashboardViewModel_ExecuteCommandException_SetsHasErrorAndCapturesException()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.application-launcher",
                        Name = "应用启动器",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "App Launcher",
                                Children = new List<UiNode>
                                {
                                    new ButtonNode
                                    {
                                        Id = "btn-launch",
                                        Label = "Launch",
                                        Command = "launch"
                                    }
                                }
                            }
                        }
                    }
                }
            },
            ExecuteCommandException = new HttpRequestException("Network failure to host")
        };

        var vm = new ControlDashboardViewModel(client);
        await vm.InitializeAsync();

        var card = vm.Cards[0];
        var section = Assert.IsType<SectionElementModel>(card.UiModel);
        var button = Assert.IsType<ButtonElementModel>(section.Children[0]);

        // Act: Execute throwing command
        await button.ExecuteAsync();

        // Assert: HasError is true and LastErrorMessage captures exception
        Assert.True(vm.HasError);
        Assert.NotNull(vm.LastErrorMessage);
        Assert.Contains("应用启动器", vm.LastErrorMessage);
        Assert.Contains("launch", vm.LastErrorMessage);
        Assert.Contains("Network failure to host", vm.LastErrorMessage);
        Assert.Contains("请求异常", vm.LastErrorMessage);
    }

    [Fact]
    public async Task PluginManagementViewModel_Operations_WorkAsExpected()
    {
        var client = new FakeEzWinHostClient();
        var fsLauncher = new FakeFileSystemLauncher();
        var vm = new PluginManagementViewModel(client, fsLauncher);

        await vm.InitializeAsync();

        Assert.Single(vm.Plugins);
        Assert.Equal("test.plugin-a", vm.Plugins[0].Id);

        // Toggle disable
        await vm.TogglePluginEnableAsync("test.plugin-a", false);
        Assert.True(client.DisableCalled);

        // Toggle enable
        await vm.TogglePluginEnableAsync("test.plugin-a", true);
        Assert.True(client.EnableCalled);

        // Open directory
        vm.OpenPluginsDirectory();
        Assert.True(fsLauncher.OpenDirectoryCalled);

        // Config edit
        await vm.LoadPluginConfigAsync("test.plugin-a");
        Assert.Equal("{\"test\": 123}", vm.CurrentConfigJson);

        await vm.SavePluginConfigAsync("test.plugin-a", "{\"test\": 456}");
        Assert.True(client.UpdateConfigCalled);

        // Uninstall
        await vm.UninstallPluginAsync("test.plugin-a");
        Assert.True(client.UninstallCalled);
    }

    [Fact]
    public async Task DevicePairingViewModel_DisplaysActivePairingCode_AndManagesDevices()
    {
        var client = new FakeEzWinHostClient();
        var vm = new DevicePairingViewModel(client);

        await vm.InitializeAsync();

        Assert.Equal("4321", vm.CurrentPairingCode);
        Assert.Equal("Pixel 8", vm.CurrentPairingDeviceName);
        Assert.Single(vm.PairedDevices);
        Assert.Equal("Living Room Phone", vm.PairedDevices[0].DeviceName);

        // Rename
        await vm.RenameDeviceAsync("dev-1", "Master Bedroom Phone");
        Assert.True(client.RenameDeviceCalled);

        // Revoke
        await vm.RevokeDeviceAsync("dev-1");
        Assert.True(client.RevokeDeviceCalled);

        // Cancel active pairing
        await vm.CancelActivePairingAsync();
        Assert.True(client.CancelPairingCalled);
    }

    [Fact]
    public async Task DevicePairingViewModel_InitializeAsync_FetchesIdentityAndPopulatesLanConnectionUrls()
    {
        var client = new FakeEzWinHostClient
        {
            IdentityResult = new ServerIdentityResponse
            {
                ServerId = "server-pc-1",
                DisplayName = "Gaming-Rig",
                Port = 8080,
                Addresses = new List<string> { "192.168.31.87", "10.0.0.12" }
            }
        };

        var vm = new DevicePairingViewModel(client);
        await vm.InitializeAsync();

        Assert.Equal("Gaming-Rig", vm.ServerDisplayName);
        Assert.Equal(8080, vm.ServerPort);
        Assert.Equal(2, vm.LanConnectionUrls.Count);
        Assert.Contains("http://192.168.31.87:8080", vm.LanConnectionUrls);
        Assert.Contains("http://10.0.0.12:8080", vm.LanConnectionUrls);

        // Fallback test when Addresses is empty
        client.IdentityResult = new ServerIdentityResponse
        {
            ServerId = "server-pc-2",
            DisplayName = "Minimal-Rig",
            Port = 9090,
            Addresses = new List<string>()
        };

        await vm.InitializeAsync();
        Assert.Equal("Minimal-Rig", vm.ServerDisplayName);
        Assert.Equal(9090, vm.ServerPort);
        Assert.Single(vm.LanConnectionUrls);
        Assert.Equal("http://127.0.0.1:9090", vm.LanConnectionUrls[0]);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEventAsync_PairingCodeGenerated_UpdatesPairingImmediately()
    {
        var client = new FakeEzWinHostClient();
        using var mainVm = new MainWindowViewModel(client);
        await mainVm.InitializeAsync();

        // Initially no active pairing
        mainVm.Pairing.CurrentPairingCode = null;

        var futureExpiry = DateTimeOffset.UtcNow.AddSeconds(120);
        var payload = JsonSerializer.Serialize(new
        {
            pairingId = "pair-sse-1",
            code = "9527",
            deviceName = "Pixel 8 Pro",
            expiresAt = futureExpiry
        });

        await mainVm.ProcessSseEventAsync("pairing.code_generated", payload);

        Assert.Equal("9527", mainVm.Pairing.CurrentPairingCode);
        Assert.Equal("Pixel 8 Pro", mainVm.Pairing.CurrentPairingDeviceName);
        Assert.Equal("pair-sse-1", mainVm.Pairing.CurrentPairingId);
        Assert.True(mainVm.Pairing.RemainingSeconds > 0 && mainVm.Pairing.RemainingSeconds <= 120);

        // Test fallback to GetPairingRequestsAsync when payload is empty or incomplete
        client.PairingRequestsResult = new AdminPairingListResponse
        {
            Requests = new List<AdminPairingRequestDto>
            {
                new()
                {
                    PairingId = "fallback-pair-2",
                    Code = "1314",
                    DeviceName = "iPad Mini",
                    Status = "Pending",
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3)
                }
            }
        };

        await mainVm.ProcessSseEventAsync("pairing.code_generated", "{}");

        Assert.Equal("1314", mainVm.Pairing.CurrentPairingCode);
        Assert.Equal("iPad Mini", mainVm.Pairing.CurrentPairingDeviceName);
        Assert.Equal("fallback-pair-2", mainVm.Pairing.CurrentPairingId);
        Assert.True(mainVm.Pairing.RemainingSeconds > 0);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEventAsync_PairingSucceededAndDeviceRevoked_ClearsPairingAndRefreshesDevices()
    {
        var client = new FakeEzWinHostClient();
        using var mainVm = new MainWindowViewModel(client);
        await mainVm.InitializeAsync();

        // 1. Setup active pairing
        var payload = JsonSerializer.Serialize(new
        {
            pairingId = "pair-succ-1",
            code = "1234",
            deviceName = "Android Phone",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(5)
        });
        await mainVm.ProcessSseEventAsync("pairing.code_generated", payload);
        Assert.Equal("1234", mainVm.Pairing.CurrentPairingCode);

        // Update mock devices that will be returned upon refresh
        client.DevicesResult = new DeviceListResponse
        {
            Devices = new List<DeviceDto>
            {
                new() { DeviceId = "dev-new", DeviceName = "Android Phone", CreatedAt = DateTimeOffset.UtcNow }
            }
        };

        // 2. pairing.succeeded event
        await mainVm.ProcessSseEventAsync("pairing.succeeded", "{}");

        Assert.Null(mainVm.Pairing.CurrentPairingCode);
        Assert.Null(mainVm.Pairing.CurrentPairingId);
        Assert.Equal(0, mainVm.Pairing.RemainingSeconds);
        Assert.Equal("Device paired successfully.", mainVm.Pairing.StatusMessage);
        Assert.Single(mainVm.Pairing.PairedDevices);
        Assert.Equal("dev-new", mainVm.Pairing.PairedDevices[0].DeviceId);

        // 3. device.revoked event
        client.DevicesResult = new DeviceListResponse { Devices = new List<DeviceDto>() }; // No devices after revocation
        await mainVm.ProcessSseEventAsync("device.revoked", "{\"deviceId\":\"dev-new\"}");

        Assert.Empty(mainVm.Pairing.PairedDevices);

        // 4. pairing.locked and pairing.expired events clear active pairing
        await mainVm.ProcessSseEventAsync("pairing.code_generated", payload);
        Assert.Equal("1234", mainVm.Pairing.CurrentPairingCode);

        await mainVm.ProcessSseEventAsync("pairing.locked", "{\"message\":\"Too many attempts\"}");
        Assert.Null(mainVm.Pairing.CurrentPairingCode);
        Assert.Contains("Too many attempts", mainVm.Pairing.StatusMessage);

        await mainVm.ProcessSseEventAsync("pairing.code_generated", payload);
        Assert.Equal("1234", mainVm.Pairing.CurrentPairingCode);

        await mainVm.ProcessSseEventAsync("pairing.expired", "{}");
        Assert.Null(mainVm.Pairing.CurrentPairingCode);
        Assert.Equal("Pairing request expired.", mainVm.Pairing.StatusMessage);
    }

    [Fact]
    public async Task SystemSettingsViewModel_ControlsStartupAndFirewall()
    {
        var client = new FakeEzWinHostClient();
        var vm = new SystemSettingsViewModel(client);

        await vm.InitializeAsync();

        Assert.False(vm.IsStartupEnabled);
        Assert.False(vm.TcpFirewallConfigured);

        await vm.SetStartupAsync(true);
        Assert.True(client.SetStartupCalled);
        Assert.True(vm.IsStartupEnabled);

        await vm.ConfigureFirewallAsync();
        Assert.True(client.ConfigureFirewallCalled);
    }

    [Fact]
    public async Task PluginManagementViewModel_WhenRestartRequiredOnImport_WaitsForRestartAndRefreshes()
    {
        var client = new FakeEzWinHostClient();
        client.ImportResult = new PluginImportResponse
        {
            PluginId = "test.plugin-b",
            Success = true,
            RestartRequired = true,
            Message = "Plugin update staged. Host restart is required to apply."
        };

        var waitCalled = false;
        var vm = new PluginManagementViewModel(
            client,
            waitForHostRestartAsync: ct =>
            {
                waitCalled = true;
                return Task.FromResult(true);
            });

        using var ms = new MemoryStream(new byte[] { 1, 2, 3 });
        var success = await vm.ImportPluginAsync(ms, "test.plugin-b.ezplugin");

        Assert.True(success);
        Assert.True(waitCalled);
        Assert.True(client.GetAdminPluginsCallCount >= 1);
        Assert.Contains("updated and host restarted", vm.StatusMessage);
    }

    [Fact]
    public async Task PluginManagementViewModel_WhenRestartRequiredOnUninstall_WaitsForRestartAndRefreshes()
    {
        var client = new FakeEzWinHostClient();
        client.UninstallResult = new PluginUninstallResponse
        {
            PluginId = "test.plugin-a",
            Success = true,
            RestartRequired = true,
            Message = "Plugin marked for uninstall. Host restart is required to physically remove files."
        };

        var waitCalled = false;
        var vm = new PluginManagementViewModel(
            client,
            waitForHostRestartAsync: ct =>
            {
                waitCalled = true;
                return Task.FromResult(true);
            });

        await vm.UninstallPluginAsync("test.plugin-a");

        Assert.True(waitCalled);
        Assert.True(client.GetAdminPluginsCallCount >= 1);
        Assert.Contains("uninstalled and host restarted", vm.StatusMessage);
    }

    [Fact]
    public async Task PluginManagementViewModel_WhenSupervisorProvided_WaitsForHostRunningOnRestartRequired()
    {
        var client = new FakeEzWinHostClient();
        client.UninstallResult = new PluginUninstallResponse
        {
            PluginId = "test.plugin-a",
            Success = true,
            RestartRequired = true
        };

        var probeCalled = false;
        var mockProbe = new MockProbe(() => probeCalled = true);
        var supervisor = new HostProcessSupervisor(probe: mockProbe);

        var vm = new PluginManagementViewModel(client, supervisor: supervisor);

        await vm.UninstallPluginAsync("test.plugin-a");

        Assert.True(probeCalled);
        Assert.True(client.GetAdminPluginsCallCount >= 1);
    }

    [Fact]
    public async Task MainWindowViewModel_InitializeAsync_WhenSuccessful_ProbesHostAndSetsConnectedStatus()
    {
        var client = new FakeEzWinHostClient();
        var probeCalled = false;
        var mockProbe = new MockProbe(() => probeCalled = true);
        var supervisor = new HostProcessSupervisor(probe: mockProbe);

        var vm = new MainWindowViewModel(client, supervisor);

        Assert.False(vm.IsConnected);
        Assert.False(vm.IsConnecting);

        await vm.InitializeAsync();

        Assert.True(probeCalled);
        Assert.True(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.Contains("Connected", vm.ConnectionStatusText);
        Assert.Contains("127.0.0.1:8080", vm.ConnectionStatusText);
    }

    [Fact]
    public async Task MainWindowViewModel_InitializeAsync_WhenSupervisorFails_SetsOfflineStatusWithoutThrowing()
    {
        var client = new FakeEzWinHostClient();
        var supervisor = new HostProcessSupervisor(
            probe: new ThrowingProbe(new HttpRequestException("Connection refused")),
            starter: new FakeHostStarter(started: false));

        var vm = new MainWindowViewModel(client, supervisor);

        // Must not throw
        await vm.InitializeAsync();

        Assert.False(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.Contains("Offline", vm.ConnectionStatusText);
        Assert.Contains("Connection refused", vm.ConnectionStatusText);
    }

    [Fact]
    public async Task MainWindowViewModel_InitializeAsync_WhenClientFailsWithoutSupervisor_SetsOfflineStatus()
    {
        var client = new FailingEzWinHostClient(new HttpRequestException("Host unreachable"));
        var vm = new MainWindowViewModel(client);

        await vm.InitializeAsync();

        Assert.False(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.Contains("Offline", vm.ConnectionStatusText);
        Assert.Contains("Host unreachable", vm.ConnectionStatusText);
    }

    [Fact]
    public async Task MainWindowViewModel_ReconnectAsync_WhenRecovered_RestoresConnection()
    {
        var client = new FakeEzWinHostClient();
        var isOnline = false;
        var probe = new DynamicProbe(() => isOnline);
        var supervisor = new HostProcessSupervisor(
            probe: probe,
            starter: new FakeHostStarter(started: false),
            pollInterval: TimeSpan.FromMilliseconds(5),
            defaultTimeout: TimeSpan.FromMilliseconds(30));

        var vm = new MainWindowViewModel(client, supervisor);

        // 1st attempt: fails because isOnline is false
        await vm.InitializeAsync();
        Assert.False(vm.IsConnected);
        Assert.Contains("Offline", vm.ConnectionStatusText);

        // Host becomes online
        isOnline = true;

        // 2nd attempt: reconnect
        await vm.ReconnectAsync();
        Assert.True(vm.IsConnected);
        Assert.False(vm.IsConnecting);
        Assert.Contains("Connected", vm.ConnectionStatusText);
    }

    [Fact]
    public async Task MainWindowViewModel_InitializeAsync_StartsSseEventStreamSubscription()
    {
        var client = new FakeEzWinHostClient();
        using var vm = new MainWindowViewModel(client);

        await vm.InitializeAsync();

        Assert.True(client.StartEventStreamCalled);
        Assert.NotNull(client.EventStreamCallback);
        Assert.NotNull(vm.SseTask);
        Assert.False(vm.SseTask.IsCompleted);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEvent_SequentialStateChanged_UpdatesDashboardUiModelAndIncrementsRevision()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.media-playback",
                        Name = "媒体播放",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "Now Playing",
                                Children = new List<UiNode>
                                {
                                    new TextNode { Id = "txt-title", Value = "$state.title" }
                                }
                            }
                        }
                    }
                }
            },
            StateResult = new StateSnapshotResponse
            {
                Revision = 1,
                States = new Dictionary<string, object>
                {
                    ["ezwin.media-playback"] = JsonSerializer.SerializeToElement(new { title = "Initial Track" })
                }
            }
        };

        using var vm = new MainWindowViewModel(client);
        await vm.InitializeAsync();

        Assert.Equal(1, vm.Dashboard.LastRevision);
        var card = vm.Dashboard.Cards[0];
        var section = Assert.IsType<SectionElementModel>(card.UiModel);
        var textModel = Assert.IsType<TextElementModel>(section.Children[0]);
        Assert.Equal("Initial Track", textModel.ResolvedText);

        // Act: Push sequential state.changed event (revision = 2) via callback
        var eventJson = JsonSerializer.Serialize(new
        {
            pluginId = "ezwin.media-playback",
            revision = 2L,
            state = new { title = "Updated Track Title" }
        });
        await client.EventStreamCallback!("state.changed", eventJson);

        // Assert: LastRevision incremented, UiModel updated
        Assert.Equal(2, vm.Dashboard.LastRevision);
        Assert.Equal("Updated Track Title", textModel.ResolvedText);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEvent_SkippedRevision_TriggersStateSnapshotCompensation()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.media-playback",
                        Name = "媒体播放",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "Now Playing",
                                Children = new List<UiNode>
                                {
                                    new TextNode { Id = "txt-title", Value = "$state.title" }
                                }
                            }
                        }
                    }
                }
            },
            StateResult = new StateSnapshotResponse
            {
                Revision = 1,
                States = new Dictionary<string, object>
                {
                    ["ezwin.media-playback"] = JsonSerializer.SerializeToElement(new { title = "Track 1" })
                }
            }
        };

        using var vm = new MainWindowViewModel(client);
        await vm.InitializeAsync();

        Assert.Equal(1, vm.Dashboard.LastRevision);
        var initialGetStateCalls = client.GetStateCallCount;

        // Prepare compensated state snapshot from server with revision = 5
        client.StateResult = new StateSnapshotResponse
        {
            Revision = 5,
            States = new Dictionary<string, object>
            {
                ["ezwin.media-playback"] = JsonSerializer.SerializeToElement(new { title = "Compensated Track 5" })
            }
        };

        // Act: Push skipped revision (revision = 5, when LastRevision = 1)
        var skippedEventJson = JsonSerializer.Serialize(new
        {
            pluginId = "ezwin.media-playback",
            revision = 5L,
            state = new { title = "Track 5 via Event" }
        });
        await vm.ProcessSseEventAsync("state.changed", skippedEventJson);

        // Assert: GetStateAsync was called for full snapshot compensation
        Assert.True(client.GetStateCallCount > initialGetStateCalls);
        Assert.Equal(5, vm.Dashboard.LastRevision);
        var card = vm.Dashboard.Cards[0];
        var section = Assert.IsType<SectionElementModel>(card.UiModel);
        var textModel = Assert.IsType<TextElementModel>(section.Children[0]);
        Assert.Equal("Compensated Track 5", textModel.ResolvedText);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEvent_StaleOrDuplicateRevision_IsIgnored()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new()
                    {
                        Id = "ezwin.media-playback",
                        Name = "媒体播放",
                        Version = "1.0.0",
                        Ui = new UiDescriptor
                        {
                            Root = new SectionNode
                            {
                                Title = "Now Playing",
                                Children = new List<UiNode>
                                {
                                    new TextNode { Id = "txt-title", Value = "$state.title" }
                                }
                            }
                        }
                    }
                }
            },
            StateResult = new StateSnapshotResponse
            {
                Revision = 3,
                States = new Dictionary<string, object>
                {
                    ["ezwin.media-playback"] = JsonSerializer.SerializeToElement(new { title = "Track 3" })
                }
            }
        };

        using var vm = new MainWindowViewModel(client);
        await vm.InitializeAsync();

        Assert.Equal(3, vm.Dashboard.LastRevision);
        var getStateCalls = client.GetStateCallCount;

        // Act: Push stale revision = 2
        var staleEventJson = JsonSerializer.Serialize(new
        {
            pluginId = "ezwin.media-playback",
            revision = 2L,
            state = new { title = "Stale Track 2" }
        });
        await vm.ProcessSseEventAsync("state.changed", staleEventJson);

        // Assert: Ignored, no compensation, no update
        Assert.Equal(3, vm.Dashboard.LastRevision);
        Assert.Equal(getStateCalls, client.GetStateCallCount);
        var card = vm.Dashboard.Cards[0];
        var section = Assert.IsType<SectionElementModel>(card.UiModel);
        var textModel = Assert.IsType<TextElementModel>(section.Children[0]);
        Assert.Equal("Track 3", textModel.ResolvedText);
    }

    [Fact]
    public async Task MainWindowViewModel_ProcessSseEvent_CatalogChanged_RefreshesDashboardAndPlugins()
    {
        var client = new FakeEzWinHostClient
        {
            CatalogResult = new CatalogResponse
            {
                Plugins = new List<PluginCatalogItemDto>
                {
                    new() { Id = "test.plugin-1", Name = "Plugin 1", Version = "1.0.0" }
                }
            },
            AdminPluginsResult = new AdminPluginListResponse
            {
                Plugins = new List<AdminPluginItemDto>
                {
                    new() { Id = "test.plugin-1", Name = "Plugin 1", IsEnabled = true, Status = "Ready" }
                }
            }
        };

        using var vm = new MainWindowViewModel(client);
        await vm.InitializeAsync();
        await vm.Plugins.InitializeAsync(); // ensure plugins loaded

        Assert.Single(vm.Dashboard.Cards);
        Assert.Single(vm.Plugins.Plugins);

        // Update server responses to have 2 plugins
        client.CatalogResult = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new() { Id = "test.plugin-1", Name = "Plugin 1", Version = "1.0.0" },
                new() { Id = "test.plugin-2", Name = "Plugin 2", Version = "2.0.0" }
            }
        };
        client.AdminPluginsResult = new AdminPluginListResponse
        {
            Plugins = new List<AdminPluginItemDto>
            {
                new() { Id = "test.plugin-1", Name = "Plugin 1", IsEnabled = true, Status = "Ready" },
                new() { Id = "test.plugin-2", Name = "Plugin 2", IsEnabled = true, Status = "Ready" }
            }
        };

        // Act: Push catalog.changed event
        await vm.ProcessSseEventAsync("catalog.changed", "{}");

        // Assert: Both Dashboard and Plugins reloaded
        Assert.Equal(2, vm.Dashboard.Cards.Count);
        Assert.Equal(2, vm.Plugins.Plugins.Count);
    }

    [Fact]
    public async Task MainWindowViewModel_SseStreamDisconnect_AutomaticallyReconnectsAndRefreshesSnapshot()
    {
        var firstStreamTcs = new TaskCompletionSource();
        var secondStreamStartedTcs = new TaskCompletionSource();
        var callCount = 0;

        var client = new FakeEzWinHostClient
        {
            StateResult = new StateSnapshotResponse
            {
                Revision = 1,
                States = new Dictionary<string, object>()
            },
            StartEventStreamHandler = (callback, ct) =>
            {
                var currentCall = Interlocked.Increment(ref callCount);
                if (currentCall == 1)
                {
                    // First call: disconnect by throwing
                    return Task.FromException(new IOException("SSE stream broke unexpectedly"));
                }
                else
                {
                    // Second call: mark reconnected and await cancellation
                    secondStreamStartedTcs.TrySetResult();
                    var tcs = new TaskCompletionSource();
                    ct.Register(() => tcs.TrySetCanceled(ct));
                    return tcs.Task;
                }
            }
        };

        using var vm = new MainWindowViewModel(client)
        {
            ReconnectDelay = TimeSpan.FromMilliseconds(5)
        };

        var initialGetStateCalls = client.GetStateCallCount;
        await vm.InitializeAsync();

        // Wait for second stream to connect after automatic reconnect
        var completed = await Task.WhenAny(secondStreamStartedTcs.Task, Task.Delay(2000));
        Assert.Same(secondStreamStartedTcs.Task, completed);

        // Assert: RefreshStateSnapshotAsync was called on reconnect (GetStateCallCount increased)
        Assert.True(client.GetStateCallCount > initialGetStateCalls);
        Assert.True(client.StartEventStreamCallCount >= 2);
    }

    [Fact]
    public void PluginManagementViewModel_ApplyDefaultConfigTemplate_GeneratesValidIndentedJson_ForLauncherAndEsports()
    {
        var client = new FakeEzWinHostClient();
        var vm = new PluginManagementViewModel(client);

        // 1. Application launcher
        vm.SelectedPlugin = new AdminPluginItemDto { Id = "ezwin.application-launcher", Name = "App Launcher" };
        vm.ApplyDefaultConfigTemplate();

        Assert.Equal("Default configuration template applied. Click Save to persist.", vm.StatusMessage);
        Assert.NotNull(vm.CurrentConfigJson);
        using (var doc = JsonDocument.Parse(vm.CurrentConfigJson))
        {
            var root = doc.RootElement;
            Assert.True(root.TryGetProperty("entries", out var entries));
            Assert.Equal(3, entries.GetArrayLength());
            Assert.Equal("notepad", entries[0].GetProperty("id").GetString());
            Assert.Equal("calc", entries[1].GetProperty("id").GetString());
            Assert.Equal("steam", entries[2].GetProperty("id").GetString());
        }

        // 2. Esports mode
        vm.SelectedPlugin = new AdminPluginItemDto { Id = "ezwin.esports-mode", Name = "Esports Mode" };
        vm.ApplyDefaultConfigTemplate();

        Assert.Equal("Default configuration template applied. Click Save to persist.", vm.StatusMessage);
        Assert.NotNull(vm.CurrentConfigJson);
        using (var doc = JsonDocument.Parse(vm.CurrentConfigJson))
        {
            var root = doc.RootElement;
            Assert.Equal(50, root.GetProperty("targetVolume").GetInt32());
            Assert.True(root.GetProperty("enableOledProtection").GetBoolean());
            Assert.Equal("steam", root.GetProperty("steamEntryId").GetString());
            Assert.True(root.TryGetProperty("audioOutputEndpointId", out _));
        }

        // 3. Other plugin generates valid fallback template
        vm.SelectedPlugin = new AdminPluginItemDto { Id = "test.custom-plugin", Name = "Custom" };
        vm.ApplyDefaultConfigTemplate();

        Assert.Equal("Default configuration template applied. Click Save to persist.", vm.StatusMessage);
        using (var doc = JsonDocument.Parse(vm.CurrentConfigJson))
        {
            Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        }
    }

    [Fact]
    public async Task PluginManagementViewModel_SavePluginConfigAsync_InvalidJson_BlockedAndShowsStatusMessage()
    {
        var client = new FakeEzWinHostClient();
        var vm = new PluginManagementViewModel(client);

        var result = await vm.SavePluginConfigAsync("ezwin.application-launcher", "{ invalid json");

        Assert.False(result);
        Assert.False(client.UpdateConfigCalled);
        Assert.NotNull(vm.StatusMessage);
        Assert.Contains("Invalid JSON", vm.StatusMessage);
    }

    private class FailingEzWinHostClient : FakeEzWinHostClient
    {
        private readonly Exception _exception;

        public FailingEzWinHostClient(Exception exception)
        {
            _exception = exception;
        }

        public override Task<CatalogResponse> GetCatalogAsync(CancellationToken ct = default)
            => Task.FromException<CatalogResponse>(_exception);
    }

    private class ThrowingProbe : IHostProbe
    {
        private readonly Exception _exception;

        public ThrowingProbe(Exception exception)
        {
            _exception = exception;
        }

        public Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default)
        {
            throw _exception;
        }
    }

    private class DynamicProbe : IHostProbe
    {
        private readonly Func<bool> _isOnline;

        public DynamicProbe(Func<bool> isOnline)
        {
            _isOnline = isOnline;
        }

        public Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default)
        {
            return Task.FromResult(_isOnline());
        }
    }

    private class FakeHostStarter : IHostProcessStarter
    {
        private readonly bool _started;

        public FakeHostStarter(bool started)
        {
            _started = started;
        }

        public bool StartHostProcess(string? customHostPath = null) => _started;
    }

    private class MockProbe : IHostProbe
    {
        private readonly Action _onProbe;

        public MockProbe(Action onProbe)
        {
            _onProbe = onProbe;
        }

        public Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default)
        {
            _onProbe();
            return Task.FromResult(true);
        }
    }
}

