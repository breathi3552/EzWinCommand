import { ApiError, EzWinApiClient, normalizeHostUrl } from "../api/ezwinApiClient";

export interface DiscoveredServiceRaw {
  name: string;
  serviceKey?: string;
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
    onServiceRemoved?: (serviceNameOrId: string) => void,
    onError?: (message: string) => void,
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

type Probe = {
  service: DiscoveredServiceRaw;
  resolve: () => void;
  abort: AbortController;
};

type Scan = {
  stop?: () => void;
  timeout?: ReturnType<typeof setTimeout>;
  queue: Array<[string, Probe]>;
  probes: Map<string, Probe>;
  running: number;
  warning?: string;
};

const SCAN_DURATION_MS = 8000;
const MAX_CONCURRENT_PROBES = 3;

export class MdnsDiscoveryClient {
  private scan: Scan | null = null;
  private candidates = new Map<string, DiscoveredServer>();
  private listeners = new Set<ServersChangedListener>();
  private verifiedListeners = new Set<(server: DiscoveredServer) => void>();
  private scanListeners = new Set<(scanning: boolean, error: string | null) => void>();

  constructor(private readonly options: MdnsDiscoveryClientOptions) {}

  public isDiscovering(): boolean {
    return this.scan !== null;
  }

  public getDiscoveredServers(): DiscoveredServer[] {
    return Array.from(new Map([...this.candidates.values()].map((s) => [s.serverId, s])).values());
  }

  public onServersChanged(listener: ServersChangedListener): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  public onServerVerified(listener: (server: DiscoveredServer) => void): () => void {
    this.verifiedListeners.add(listener);
    return () => { this.verifiedListeners.delete(listener); };
  }

  public onScanChanged(listener: (scanning: boolean, error: string | null) => void): () => void {
    this.scanListeners.add(listener);
    return () => { this.scanListeners.delete(listener); };
  }

  private notifyListeners(): void {
    const list = this.getDiscoveredServers();
    for (const listener of this.listeners) listener(list);
  }

  public startDiscovery(): void {
    this.stopDiscovery();
    this.candidates.clear();
    const scan: Scan = { queue: [], probes: new Map(), running: 0 };
    this.scan = scan;
    this.notifyListeners();
    for (const listener of this.scanListeners) listener(true, null);
    scan.timeout = setTimeout(() => this.stopDiscovery(), SCAN_DURATION_MS);
    const stop = this.options.scannerAdapter.startScan(
      (service) => {
        if (this.scan !== scan) return;
        const key = (service.serviceKey || service.name).toLowerCase();
        return new Promise<void>((resolve) => {
          const previous = scan.probes.get(key);
          previous?.abort.abort();
          previous?.resolve();
          const probe = { service, resolve, abort: new AbortController() };
          scan.probes.set(key, probe);
          scan.queue.push([key, probe]);
          this.drain(scan);
        });
      },
      (serviceName) => {
        if (this.scan !== scan) return;
        const key = serviceName.toLowerCase();
        const probe = scan.probes.get(key);
        probe?.abort.abort();
        probe?.resolve();
        scan.probes.delete(key);
        if (this.candidates.delete(key)) this.notifyListeners();
      },
      (error) => { if (this.scan === scan) this.stopDiscovery(error); },
    );
    if (this.scan === scan) scan.stop = stop;
    else stop();
  }

  public stopDiscovery(error: string | null = null): void {
    const scan = this.scan;
    if (!scan) return;
    this.scan = null;
    clearTimeout(scan.timeout);
    scan.stop?.();
    for (const probe of scan.probes.values()) {
      probe.abort.abort();
      probe.resolve();
    }
    scan.queue.length = 0;
    for (const listener of this.scanListeners) listener(false, error ?? scan.warning ?? null);
  }

  private drain(scan: Scan): void {
    while (this.scan === scan && scan.running < MAX_CONCURRENT_PROBES && scan.queue.length) {
      const [key, probe] = scan.queue.shift()!;
      if (probe.abort.signal.aborted) continue;
      scan.running++;
      void this.verify(scan, key, probe).finally(() => {
        if (scan.probes.get(key) === probe) scan.probes.delete(key);
        scan.running--;
        probe.resolve();
        this.drain(scan);
      });
    }
  }

  private async verify(scan: Scan, key: string, { service, abort }: Probe): Promise<void> {
    try {
      const hostUrl = normalizeHostUrl(`http://${service.host}:${service.port || 8080}`);
      const identity = await new EzWinApiClient({
        baseUrl: hostUrl, fetchFn: this.options.fetchFn, signal: abort.signal,
      }).getIdentity();
      if (this.scan !== scan || abort.signal.aborted) return;
      const server: DiscoveredServer = {
        serverId: identity.serverId,
        displayName: identity.displayName || service.name,
        protocolVersion: identity.protocolVersion,
        hostUrl,
        port: service.port || 8080,
      };
      const previous = this.candidates.get(key);
      if (previous?.hostUrl === server.hostUrl && previous.serverId === server.serverId &&
          previous.displayName === server.displayName) return;
      this.candidates.set(key, server);
      for (const listener of this.verifiedListeners) listener(server);
      this.notifyListeners();
    } catch (error) {
      if (this.scan === scan && !abort.signal.aborted && error instanceof ApiError && error.status === 426) {
        scan.warning = "发现协议版本不兼容的电脑，请更新电脑端或手机端。";
        for (const listener of this.scanListeners) listener(true, scan.warning);
      }
    }
  }
}
