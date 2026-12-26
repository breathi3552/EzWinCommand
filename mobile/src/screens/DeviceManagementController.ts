import type { DeviceDto } from "../api/protocol";
import type { ConnectionRepository } from "../state/connectionRepository";

export type DeviceManagementListener = () => void;

export class DeviceManagementController {
  public pairedDevices: DeviceDto[] = [];
  public isLoading = false;
  public errorMessage: string | null = null;
  private request = 0;
  private listeners = new Set<DeviceManagementListener>();

  constructor(private readonly connectionRepo: ConnectionRepository) {}

  public subscribe(listener: DeviceManagementListener): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  private notify(): void {
    for (const listener of this.listeners) listener();
  }

  public leave(): void {
    this.request++;
    this.pairedDevices = [];
    this.isLoading = false;
    this.errorMessage = null;
  }

  private async run(action: () => Promise<DeviceDto[] | undefined>, problem: string): Promise<boolean> {
    if (this.isLoading) return false;
    const request = ++this.request;
    const session = this.connectionRepo.getState().session;
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();
    try {
      const pairedDevices = await action();
      if (this.request !== request) return false;
      if (this.connectionRepo.getState().session?.serverId !== session?.serverId) return false;
      if (pairedDevices) this.pairedDevices = pairedDevices;
      return true;
    } catch (error) {
      if (this.request === request) this.errorMessage = error instanceof Error ? error.message : problem;
      return false;
    } finally {
      if (this.request === request) {
        this.isLoading = false;
        this.notify();
      }
    }
  }

  public loadDevices(): Promise<boolean> {
    return this.run(() => this.connectionRepo.getDevices(), "加载已配对设备失败");
  }

  public renameDevice(deviceId: string, newName: string): Promise<boolean> {
    const trimmed = newName.trim();
    if (!trimmed) {
      this.errorMessage = "配对名称不能为空";
      this.notify();
      return Promise.resolve(false);
    }
    return this.run(async () => {
      const device = await this.connectionRepo.renameDevice(deviceId, trimmed);
      return this.pairedDevices.map((original) => original.deviceId === deviceId ? device : original);
    }, "重命名配对失败");
  }

  public revokeDeviceAuthorization(deviceId: string): Promise<boolean> {
    return this.run(async () => {
      await this.connectionRepo.revokeDeviceAuthorization(deviceId);
      return this.pairedDevices.filter((device) => device.deviceId !== deviceId);
    }, "撤销授权失败");
  }
}
