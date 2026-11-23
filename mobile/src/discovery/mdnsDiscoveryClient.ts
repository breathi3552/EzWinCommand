import {
  EzWinApiClient,
  normalizeHostUrl,
  validateLanAddress,
} from "../api/ezwinApiClient";

export interface DiscoveredServiceRaw {
  name: string;
  host: string;
  port: number;
  addresses?: string[];
  serverId?: string;
  serverName?: string;
  apiVersion?: string;
  txt?: Record<string, string>;
}

export interface IMdnsScannerAdapter {
  startScan(
    onServiceFound: (service: DiscoveredServiceRaw) => void,
    onServiceRemoved?: (serviceNameOrId: string) => void
  ): () => void;
}

export interface DiscoveredServer {
  serverId: string;
  displayName: string;
  protocolVersion: string;
  hostUrl: string;
  port: number;
}

export interface MdnsDiscoveryClientOptions {
  scannerAdapter: IMdnsScannerAdapter;
  fetchFn?: typeof fetch;
}

export type ServersChangedListener = (servers: DiscoveredServer[]) => void;

export class MdnsDiscoveryClient {
  private readonly adapter: IMdnsScannerAdapter;
  private readonly fetchFn?: typeof fetch;
  private stopScanHandle: (() => void) | null = null;
  private currentScanId = 0;
  private discoveredServers: Map<string, DiscoveredServer> = new Map();
  private listeners: Set<ServersChangedListener> = new Set();

  constructor(options: MdnsDiscoveryClientOptions) {
    this.adapter = options.scannerAdapter;
    this.fetchFn = options.fetchFn;
  }

  public isDiscovering(): boolean {
    return this.stopScanHandle !== null;
  }

  public getDiscoveredServers(): DiscoveredServer[] {
    return Array.from(this.discoveredServers.values());
  }

  public onServersChanged(listener: ServersChangedListener): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private notifyListeners(): void {
    const list = this.getDiscoveredServers();
    for (const listener of this.listeners) {
      listener(list);
    }
  }

  public startDiscovery(): void {
    this.stopDiscovery();
    this.discoveredServers.clear();
    this.notifyListeners();

    const scanId = ++this.currentScanId;

    const stop = this.adapter.startScan(
      async (service: DiscoveredServiceRaw) => {
        // If scan has ended or been superseded, discard immediately (NET-15)
        if (this.currentScanId !== scanId || !this.isDiscovering()) {
          return;
        }

        await this.handleServiceFound(scanId, service);
      },
      (serviceNameOrId: string) => {
        if (this.currentScanId !== scanId || !this.isDiscovering()) {
          return;
        }

        this.handleServiceRemoved(serviceNameOrId);
      }
    );

    this.stopScanHandle = stop;
  }

  public stopDiscovery(): void {
    // Invalidate any in-flight probes
    this.currentScanId++;
    if (this.stopScanHandle) {
      try {
        this.stopScanHandle();
      } catch {
        // ignore errors during cleanup
      }
      this.stopScanHandle = null;
    }
  }

  private async handleServiceFound(
    scanId: number,
    service: DiscoveredServiceRaw
  ): Promise<void> {
    const host = service.host;
    const port = service.port || 8080;
    const rawUrl = `http://${host}:${port}`;

    // 1. LAN security check (NET-10)
    if (!validateLanAddress(rawUrl)) {
      return;
    }

    const hostUrl = normalizeHostUrl(rawUrl);

    try {
      // 2. HTTP identity verification (NET-08, NET-11)
      const probeClient = new EzWinApiClient({
        baseUrl: hostUrl,
        fetchFn: this.fetchFn,
      });

      const identity = await probeClient.getIdentity();

      // 3. Scan generation check after async HTTP probe (NET-15)
      if (this.currentScanId !== scanId || !this.isDiscovering()) {
        return;
      }

      const discoveredServer: DiscoveredServer = {
        serverId: identity.serverId,
        displayName: identity.displayName || service.name,
        protocolVersion: identity.protocolVersion,
        hostUrl,
        port,
      };

      this.discoveredServers.set(identity.serverId, discoveredServer);
      this.notifyListeners();
    } catch {
      // Identity probe failed or protocol version mismatch; ignore this candidate
    }
  }
  private handleServiceRemoved(serviceNameOrId: string): void {
    if (!serviceNameOrId) return;
    const target = serviceNameOrId.trim().toLowerCase();
    let removedAny = false;

    for (const [id, server] of this.discoveredServers.entries()) {
      const serverId = id.toLowerCase();
      const displayName = (server.displayName || "").toLowerCase();
      if (
        serverId === target ||
        displayName === target ||
        target.includes(serverId) ||
        target.includes(displayName)
      ) {
        this.discoveredServers.delete(id);
        removedAny = true;
      }
    }

    if (removedAny) {
      this.notifyListeners();
    }
  }
}
