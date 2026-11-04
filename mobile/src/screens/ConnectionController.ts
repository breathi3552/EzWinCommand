import type { DiscoveredServer, MdnsDiscoveryClient } from "../discovery/mdnsDiscoveryClient";
import type { ConnectionRepository, ConnectionState } from "../state/connectionRepository";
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
  public deviceName: string = "Android Phone";
  public pairingCode: string = "";
  public isPairingDialogVisible: boolean = false;
  public isScanning: boolean = false;
  public errorMessage: string | null = null;
  public isLoading: boolean = false;

  private listeners: Set<ConnectionControllerListener> = new Set();
  private unsubs: Array<() => void> = [];

  constructor(options: ConnectionControllerOptions) {
    this.connectionRepo = options.connectionRepo;
    this.discoveryClient = options.discoveryClient;
    this.sessionStore = options.sessionStore;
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

    const unsubDiscovery = this.discoveryClient.onServersChanged((servers) => {
      this.discoveredServers = servers;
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
    this.deviceName = name;
    this.notify();
  }

  public setPairingCode(code: string): void {
    this.pairingCode = code;
    this.notify();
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
      this.errorMessage = "Please enter a host address";
      this.notify();
      return;
    }

    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.initiatePairing(host, this.deviceName || "Android Phone");
      this.isPairingDialogVisible = true;
    } catch (err: any) {
      this.errorMessage = err.message || "Failed to initiate pairing";
    } finally {
      this.isLoading = false;
      this.notify();
    }
  }

  public async confirmPairing(): Promise<void> {
    if (!this.pairingCode || !/^\d{4}$/.test(this.pairingCode.trim())) {
      this.errorMessage = "Pairing code must be 4 digits";
      this.notify();
      return;
    }

    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.submitPairingCode(this.pairingCode.trim());
      this.isPairingDialogVisible = false;
      this.pairingCode = "";
      await this.refreshSavedSessions();
    } catch (err: any) {
      this.errorMessage = err.message || "Pairing failed";
    } finally {
      this.isLoading = false;
      this.notify();
    }
  }

  public cancelPairing(): void {
    this.connectionRepo.cancelPairing();
    this.isPairingDialogVisible = false;
    this.pairingCode = "";
    this.errorMessage = null;
    this.notify();
  }

  public async connectSavedSession(session: PairedSession): Promise<void> {
    this.isLoading = true;
    this.errorMessage = null;
    this.notify();

    try {
      await this.connectionRepo.connectWithSession(session);
    } catch (err: any) {
      this.errorMessage = err.message || "Failed to connect to saved computer";
    } finally {
      this.isLoading = false;
      this.notify();
    }
  }

  public async deleteSavedSession(serverId: string): Promise<void> {
    await this.sessionStore.removeSession(serverId);
    await this.refreshSavedSessions();
  }
}
