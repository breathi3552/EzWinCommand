import type { DeviceDto } from "../api/protocol";
import type { ConnectionRepository } from "../state/connectionRepository";

export type DeviceManagementListener = () => void;

export class DeviceManagementController {
  public devices: DeviceDto[] = [];
  public isLoading: boolean = false;
  public errorMessage: string | null = null;

  private listeners: Set<DeviceManagementListener> = new Set();

  constructor(private readonly connectionRepo: ConnectionRepository) {}

  public subscribe(listener: DeviceManagementListener): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private notify(): void {
    for (const listener of this.listeners) {
      listener();
    }
  }

  public async loadDevices(): Promise<void> {
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      this.devices = await this.connectionRepo.getDevices();
    } catch (err: unknown) {
      this.errorMessage =
        err instanceof Error ? err.message : "加载已配对设备失败";
      this.isLoading = false;
      this.notify();
    }
  }

  public async renameDevice(deviceId: string, newName: string): Promise<void> {
    const trimmed = newName.trim();
    if (!trimmed) {
      this.errorMessage = "设备名称不能为空";
      this.notify();
      return;
    }

    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.renameDevice(deviceId, trimmed);
      await this.loadDevices();
    } catch (err: unknown) {
      this.errorMessage =
        err instanceof Error ? err.message : "重命名设备失败";
      this.notify();
    }
  }

  public async revokeDevice(deviceId: string): Promise<void> {
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.revokeDevice(deviceId);
      // If we revoked another device, refresh list. If self-revoked, connection state will be idle.
      if (this.connectionRepo.getState().status === "connected") {
        await this.loadDevices();
      }
    } catch (err: unknown) {
      this.errorMessage =
        err instanceof Error ? err.message : "移除设备授权失败";
      this.notify();
    }
  }
}
