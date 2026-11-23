import type { DiscoveredServer, MdnsDiscoveryClient } from "../discovery/mdnsDiscoveryClient";
import type { ConnectionRepository, ConnectionState } from "../state/connectionRepository";
import { resolveDefaultDeviceName, sanitizeDeviceNameUpdate } from "../storage/deviceNameResolver";
import type { PairedSession, SessionStore } from "../storage/sessionStore";
export interface ConnectionControllerOptions {
  connectionRepo: ConnectionRepository;
  discoveryClient: MdnsDiscoveryClient;
  sessionStore: SessionStore;
}

export type ConnectionControllerListener = () => void;

export class ConnectionController {
  public readonly connectionRepo: ConnectionRepository;
  public readonly discoveryClient: MdnsDiscoveryClient;
  public readonly sessionStore: SessionStore;

  public savedSessions: PairedSession[] = [];
  public discoveredServers: DiscoveredServer[] = [];
  public manualHost: string = "";
  public deviceName: string;
  public pairingCode: string = "";
  public isPairingDialogVisible: boolean = false;
  public isScanning: boolean = false;
  public errorMessage: string | null = null;
  public isLoading: boolean = false;
  public isSubmittingCode: boolean = false;
  private lastSubmittedCode: string = "";
  private listeners: Set<ConnectionControllerListener> = new Set();
  private unsubs: Array<() => void> = [];

  constructor(options: ConnectionControllerOptions) {
    this.connectionRepo = options.connectionRepo;
    this.discoveryClient = options.discoveryClient;
    this.sessionStore = options.sessionStore;
    this.deviceName = resolveDefaultDeviceName();
  }

  public subscribe(listener: ConnectionControllerListener): () => void {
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

  public async init(): Promise<void> {
    await this.refreshSavedSessions();

    const savedCustomName = await this.sessionStore.getCustomDeviceName();
    if (savedCustomName) {
      this.deviceName = savedCustomName;
      this.notify();
    }

    const unsubDiscovery = this.discoveryClient.onServersChanged(async (servers) => {
      this.discoveredServers = servers;

      // DHCP IP auto-migration (NET-14)
      for (const srv of servers) {
        const saved = await this.sessionStore.getSession(srv.serverId);
        if (saved && saved.hostUrl !== srv.hostUrl) {
          await this.sessionStore.updateSessionHost(srv.serverId, srv.hostUrl);
          await this.refreshSavedSessions();

          const currentState = this.connectionRepo.getState();
          if (
            currentState.session?.serverId === srv.serverId &&
            (currentState.status === "reconnecting" || currentState.status === "connecting")
          ) {
            const updatedSession = { ...currentState.session, hostUrl: srv.hostUrl };
            await this.connectionRepo.connectWithSession(updatedSession);
          }
        }
      }

      this.notify();
    });
    this.unsubs.push(unsubDiscovery);

    const unsubState = this.connectionRepo.subscribe((state: ConnectionState) => {
      this.errorMessage = state.errorMessage;
      this.isLoading = state.status === "connecting";
      this.isPairingDialogVisible = state.status === "pairing";
      this.notify();
    });
    this.unsubs.push(unsubState);
  }

  public destroy(): void {
    for (const unsub of this.unsubs) {
      unsub();
    }
    this.unsubs = [];
    this.discoveryClient.stopDiscovery();
  }

  public async refreshSavedSessions(): Promise<void> {
    this.savedSessions = await this.sessionStore.getSessions();
    this.notify();
  }

  public setManualHost(host: string): void {
    this.manualHost = host;
    this.notify();
  }

  public setDeviceName(name: string): void {
    const sanitized = sanitizeDeviceNameUpdate(this.deviceName, name);
    if (sanitized !== this.deviceName) {
      this.deviceName = sanitized;
      this.sessionStore.saveCustomDeviceName(sanitized).catch(() => {});
      this.notify();
    }
  }

  public setPairingCode(code: string): void {
    const digits = code.replace(/\D/g, "").slice(0, 4);
    this.pairingCode = digits;
    if (digits.length < 4) {
      this.lastSubmittedCode = "";
    }
    this.notify();

    // Auto-submit once when 4th digit is entered (APP-04)
    if (digits.length === 4 && !this.isSubmittingCode && digits !== this.lastSubmittedCode) {
      this.lastSubmittedCode = digits;
      this.confirmPairing();
    }
  }

  public startDiscovery(): void {
    this.isScanning = true;
    this.discoveryClient.startDiscovery();
    this.notify();
  }

  public stopDiscovery(): void {
    this.isScanning = false;
    this.discoveryClient.stopDiscovery();
    this.notify();
  }

  public async startPairing(targetHost?: string): Promise<void> {
    const host = targetHost || this.manualHost;
    if (!host) {
      this.errorMessage = "请输入电脑地址";
      this.notify();
      return;
    }

    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.initiatePairing(host, this.deviceName || "Android 设备");
      this.isPairingDialogVisible = true;
    } catch (err: unknown) {
      this.errorMessage = err instanceof Error ? err.message : "发起配对失败";
    } finally {
      this.isLoading = false;
      this.notify();
    }
  }

  /**
   * Handles selecting a discovered server from the list.
   * If already paired, directly connects; otherwise initiates pairing (NET-12).
   */
  public async handleSelectDiscoveredServer(srv: DiscoveredServer): Promise<void> {
    const existing = await this.sessionStore.getSession(srv.serverId);
    if (existing) {
      if (existing.hostUrl !== srv.hostUrl) {
        await this.sessionStore.updateSessionHost(srv.serverId, srv.hostUrl);
        existing.hostUrl = srv.hostUrl;
      }
      await this.connectSavedSession(existing);
    } else {
      await this.startPairing(srv.hostUrl);
    }
  }

  public async confirmPairing(): Promise<void> {
    if (!this.pairingCode || !/^\d{4}$/.test(this.pairingCode.trim())) {
      this.errorMessage = "配对码必须为 4 位数字";
      this.notify();
      return;
    }

    this.isSubmittingCode = true;
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.submitPairingCode(this.pairingCode.trim());
      this.isPairingDialogVisible = false;
      this.pairingCode = "";
      this.lastSubmittedCode = "";
      await this.refreshSavedSessions();
    } catch (err: unknown) {
      if (err instanceof Error && (err.message.includes("429") || err.message.includes("locked") || err.message.includes("锁定"))) {
        this.errorMessage = "错误次数过多，配对已被锁定，请稍后重试";
      } else {
        this.errorMessage = err instanceof Error ? err.message : "配对失败，请重试";
      }
    } finally {
      this.isSubmittingCode = false;
      this.isLoading = false;
      this.notify();
    }
  }
  public cancelPairing(): void {
    this.connectionRepo.cancelPairing();
    this.isPairingDialogVisible = false;
    this.pairingCode = "";
    this.lastSubmittedCode = "";
    this.errorMessage = null;
    this.notify();
  }

  public async connectSavedSession(session: PairedSession): Promise<void> {
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      const freshSession = await this.sessionStore.getSession(session.serverId);
      await this.connectionRepo.connectWithSession(freshSession ?? session);
    } catch (err: unknown) {
      this.errorMessage = err instanceof Error ? err.message : "连接已保存电脑失败";
      this.isLoading = false;
      this.notify();
    }
  }

  public async deleteSavedSession(serverId: string): Promise<void> {
    await this.sessionStore.removeSession(serverId);
    await this.refreshSavedSessions();
  }
}
