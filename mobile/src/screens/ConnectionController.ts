import { ApiError } from "../api/ezwinApiClient";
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
  public manualHost = "";
  public pairingRequestId: string | null = null;
  public deviceName = resolveDefaultDeviceName();
  public pairingCode = "";
  public isPairingDialogVisible = false;
  public isScanning = false;
  public errorMessage: string | null = null;
  public discoveryMessage: string | null = null;
  public isLoading = false;
  public isSubmittingCode = false;
  public pairingExpired = false;
  public isPairingLocked = false;
  private pairingPhase: ConnectionState["pairingPhase"] = null;
  private pairingTarget: { host: string; serverId?: string } | null = null;
  private lastSubmittedCode = "";
  private listeners = new Set<ConnectionControllerListener>();
  private unsubs: Array<() => void> = [];
  private expiryTimer?: ReturnType<typeof setTimeout>;
  private unlockTimer?: ReturnType<typeof setTimeout>;
  private lifecycle = 0;
  private targetSelection = 0;
  private sessionsRequest = 0;
  private nameWrite = Promise.resolve();

  constructor(options: ConnectionControllerOptions) {
    this.connectionRepo = options.connectionRepo;
    this.discoveryClient = options.discoveryClient;
    this.sessionStore = options.sessionStore;
  }

  public get canRetrySaving(): boolean {
    return this.pairingPhase === "save";
  }

  public get canEnterPairingCode(): boolean {
    return this.pairingPhase === "code" && !this.isSubmittingCode && !this.isPairingLocked && !this.pairingExpired;
  }

  public subscribe(listener: ConnectionControllerListener): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  private notify(): void {
    for (const listener of this.listeners) listener();
  }

  public async init(): Promise<void> {
    if (this.unsubs.length) return;
    const lifecycle = ++this.lifecycle;
    let previousStatus = this.connectionRepo.getState().status;
    this.isScanning = this.discoveryClient.isDiscovering();
    this.discoveredServers = this.discoveryClient.getDiscoveredServers();
    this.unsubs.push(
      this.discoveryClient.onServersChanged((servers) => {
        this.discoveredServers = servers;
        this.notify();
        void this.refreshSavedSessions();
      }),
      this.discoveryClient.onScanChanged((scanning, error) => {
        this.isScanning = scanning;
        this.discoveryMessage = error;
        this.notify();
      }),
      this.connectionRepo.subscribe((state) => {
        this.errorMessage = state.errorMessage;
        this.isLoading = state.status === "connecting";
        this.isPairingDialogVisible = state.status === "pairing";
        if (this.pairingPhase !== state.pairingPhase) {
          this.pairingPhase = state.pairingPhase;
          if (state.pairingPhase !== "code") this.resetPairingInput();
        }
        if (state.status !== previousStatus) {
          previousStatus = state.status;
          if (state.status === "idle" || state.status === "connected" || state.status === "terminated") {
            void this.refreshSavedSessions();
          }
        }
        this.notify();
      }),
    );
    const currentName = this.deviceName;
    const savedName = await this.sessionStore.getCustomDeviceName().catch(() => null);
    if (this.lifecycle === lifecycle && this.deviceName === currentName && savedName) {
      this.deviceName = sanitizeDeviceNameUpdate(currentName, savedName);
      this.notify();
    }
    if (lifecycle === this.lifecycle) await this.refreshSavedSessions();
  }

  public destroy(): void {
    this.lifecycle++;
    this.targetSelection++;
    for (const unsub of this.unsubs) unsub();
    this.unsubs.length = 0;
    this.discoveryClient.stopDiscovery();
    this.isSubmittingCode = false;
    this.pairingPhase = null;
    this.resetPairingInput();
  }

  public async refreshSavedSessions(): Promise<void> {
    const lifecycle = this.lifecycle;
    const request = ++this.sessionsRequest;
    try {
      const sessions = await this.sessionStore.getSessions();
      if (lifecycle !== this.lifecycle || request !== this.sessionsRequest) return;
      this.savedSessions = sessions;
    } catch {
      if (lifecycle !== this.lifecycle || request !== this.sessionsRequest) return;
      this.errorMessage = "无法读取已保存的电脑。请重新打开应用后重试。";
    }
    this.notify();
  }

  public setManualHost(host: string): void {
    this.manualHost = host;
    this.notify();
  }

  public setDeviceName(name: string): void {
    const sanitized = sanitizeDeviceNameUpdate(this.deviceName, name);
    if (sanitized === this.deviceName) return;
    this.deviceName = sanitized;
    const lifecycle = this.lifecycle;
    this.nameWrite = this.nameWrite.then(() => this.sessionStore.saveCustomDeviceName(sanitized)).catch((error) => {
      if (lifecycle !== this.lifecycle || this.deviceName !== sanitized) return;
      this.errorMessage = `无法保存配对名称：${String(error)}`;
      this.notify();
    });
    this.notify();
  }

  public setPairingCode(code: string): void {
    if (!this.canEnterPairingCode) return;
    this.pairingCode = code.replace(/[^0-9]/g, "").slice(0, 4);
    if (this.pairingCode.length < 4) this.lastSubmittedCode = "";
    this.notify();
    if (this.pairingCode.length === 4 && this.pairingCode !== this.lastSubmittedCode) {
      void this.confirmPairing();
    }
  }

  public startDiscovery(): void {
    this.discoveryClient.startDiscovery();
  }

  public stopDiscovery(): void {
    this.discoveryClient.stopDiscovery();
  }

  public async startPairing(host = this.manualHost, expectedServerId?: string): Promise<void> {
    if (this.isSubmittingCode) return;
    if (!host.trim()) {
      this.errorMessage = "请输入电脑地址";
      this.notify();
      return;
    }
    const selection = ++this.targetSelection;
    this.resetPairingInput();
    this.pairingTarget = { host, serverId: expectedServerId };
    try {
      const request = await this.connectionRepo.initiatePairing(host, this.deviceName, expectedServerId);
      if (!request || selection !== this.targetSelection || this.pairingPhase !== "code") return;
      this.pairingRequestId = request.pairingId;
      this.expiryTimer = setTimeout(() => {
        if (selection !== this.targetSelection) return;
        this.pairingExpired = true;
        this.notify();
      }, Math.max(0, Date.parse(request.expiresAt) - Date.now()));
      this.notify();
    } catch {
      // The repository reports network and identity failures on the connection screen.
    }
  }

  public async handleSelectDiscoveredServer(server: DiscoveredServer): Promise<void> {
    await this.startPairing(server.hostUrl, server.serverId);
  }

  public async retryPairingRequest(): Promise<void> {
    const target = this.pairingTarget;
    if (this.pairingPhase === "code" && this.pairingExpired && target) {
      await this.startPairing(target.host, target.serverId);
    }
  }

  public async confirmPairing(): Promise<void> {
    if (!this.canEnterPairingCode || this.pairingCode.length !== 4) return;

    const code = this.pairingCode;
    this.lastSubmittedCode = code;
    const selection = this.targetSelection;
    await this.runPairingAction(async () => {
      try {
        await this.connectionRepo.submitPairingCode(code);
      } catch (error) {
        if (selection !== this.targetSelection || !(error instanceof ApiError) || error.status !== 429) return;
        const body = error.errorBody as { lockedUntil?: string } | undefined;
        const until = Date.parse(body?.lockedUntil ?? "");
        const waitMs = Number.isFinite(until) ? Math.max(0, until - Date.now()) : 30000;
        this.isPairingLocked = true;
        this.errorMessage = `错误次数过多，配对已被锁定，请在 ${Math.ceil(waitMs / 1000)} 秒后重试。`;
        this.unlockTimer = setTimeout(() => {
          this.isPairingLocked = false;
          this.pairingCode = "";
          this.lastSubmittedCode = "";
          this.errorMessage = null;
          this.notify();
        }, waitMs);
      }
    });
  }

  public async retrySave(): Promise<void> {
    if (!this.canRetrySaving || this.isSubmittingCode) return;
    await this.runPairingAction(() => this.connectionRepo.retrySave());
  }

  private async runPairingAction(action: () => Promise<void>): Promise<void> {
    const selection = this.targetSelection;
    this.isSubmittingCode = true;
    this.errorMessage = null;
    this.notify();
    try {
      await action();
    } catch {
      // The repository publishes save errors without returning to the code phase.
    } finally {
      if (selection === this.targetSelection) {
        this.isSubmittingCode = false;
        this.notify();
      }
    }
  }

  public leavePairingFlow(): void {
    if (this.isSubmittingCode) return;
    this.targetSelection++;
    this.pairingTarget = null;
    this.resetPairingInput();
    this.connectionRepo.leavePairingFlow();
  }

  private resetPairingInput(): void {
    clearTimeout(this.expiryTimer);
    clearTimeout(this.unlockTimer);
    this.isPairingLocked = false;
    this.pairingExpired = false;
    this.pairingRequestId = null;
    this.pairingCode = "";
    this.lastSubmittedCode = "";
  }

  public async connectSavedSession(session: PairedSession): Promise<void> {
    if (this.isSubmittingCode) return;
    await this.connectionRepo.connectWithSession(session, true);
  }

  public async deleteSavedSession(serverId: string): Promise<void> {
    const lifecycle = this.lifecycle;
    if (this.connectionRepo.getState().session?.serverId === serverId) this.connectionRepo.disconnect();
    try {
      await this.sessionStore.removeSession(serverId);
      if (lifecycle === this.lifecycle) await this.refreshSavedSessions();
    } catch (error) {
      if (lifecycle !== this.lifecycle) return;
      this.errorMessage = `无法忘记电脑：${String(error)}`;
      this.notify();
    }
  }
}
