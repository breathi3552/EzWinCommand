import type { DiscoveredServiceRaw, IMdnsScannerAdapter } from "./mdnsDiscoveryClient";

export interface NativeZeroconfLike {
  scan(type?: string, protocol?: string, domain?: string): void;
  stop(implType?: any): void;
  on(event: string, listener: (...args: any[]) => void): any;
  removeListener?(event: string, listener: (...args: any[]) => void): any;
  removeAllListeners?(event?: string): any;
}

export interface NativeMdnsAdapterOptions {
  serviceType?: string;
  protocol?: string;
  domain?: string;
  zeroconfFactory?: () => NativeZeroconfLike | null;
  onResolved?: (host: string, port: number) => void;
}

function defaultZeroconfFactory(): NativeZeroconfLike | null {
  try {
    // Dynamic load to support non-native and test environments gracefully
    // eslint-disable-next-line @typescript-eslint/no-var-requires
    const ZeroconfModule = require("react-native-zeroconf");
    const ZeroconfClass = ZeroconfModule.default || ZeroconfModule;
    return new ZeroconfClass();
  } catch {
    return null;
  }
}

export class NativeMdnsScannerAdapter implements IMdnsScannerAdapter {
  private readonly serviceType: string;
  private readonly protocol: string;
  private readonly domain: string;
  private readonly zeroconfFactory: () => NativeZeroconfLike | null;
  private readonly onResolvedCallback?: (host: string, port: number) => void;

  constructor(options?: NativeMdnsAdapterOptions) {
    this.serviceType = options?.serviceType ?? "ezwincommand";
    this.protocol = options?.protocol ?? "tcp";
    this.domain = options?.domain ?? "local.";
    this.zeroconfFactory = options?.zeroconfFactory ?? defaultZeroconfFactory;
    this.onResolvedCallback = options?.onResolved;
  }

  public startScan(onServiceFound: (service: DiscoveredServiceRaw) => void): () => void {
    let zeroconf: NativeZeroconfLike | null = null;
    try {
      zeroconf = this.zeroconfFactory();
    } catch {
      zeroconf = null;
    }

    if (!zeroconf) {
      // Gracefully degrade in non-native / test environments
      return () => {};
    }

    const resolvedHandler = (service: any) => {
      if (!service) return;

      const addresses: string[] = Array.isArray(service.addresses)
        ? service.addresses
        : Array.isArray(service.ipv4)
        ? service.ipv4
        : [];

      // Extract IPv4 address if available
      const ipv4 =
        (Array.isArray(service.ipv4) && service.ipv4[0]) ||
        addresses.find((addr: string) => /^\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}$/.test(addr));

      let host = ipv4 || service.host || "";
      if (typeof host === "string" && host.endsWith(".")) {
        host = host.slice(0, -1);
      }

      const port =
        typeof service.port === "number"
          ? service.port
          : parseInt(String(service.port), 10) || 8080;

      if (!host || port <= 0) {
        return;
      }

      try {
        this.onResolvedCallback?.(host, port);
      } catch {
        // Safe callback handling
      }

      onServiceFound({
        name: service.name || service.fullName || "EzWinCommand Host",
        host,
        port,
        addresses,
      });
    };

    const errorHandler = () => {
      // Safe error handling to prevent unhandled error event crashes
    };

    try {
      if (typeof zeroconf.on === "function") {
        zeroconf.on("resolved", resolvedHandler);
        zeroconf.on("error", errorHandler);
      }

      if (typeof zeroconf.scan === "function") {
        zeroconf.scan(this.serviceType, this.protocol, this.domain);
      }
    } catch {
      // Safe degradation if scan fails at runtime
    }

    return () => {
      try {
        if (typeof zeroconf?.stop === "function") {
          zeroconf.stop();
        }
      } catch {}

      try {
        if (typeof zeroconf?.removeAllListeners === "function") {
          zeroconf.removeAllListeners();
        } else if (typeof zeroconf?.removeListener === "function") {
          zeroconf.removeListener("resolved", resolvedHandler);
          zeroconf.removeListener("error", errorHandler);
        }
      } catch {}
    };
  }
}

export function createNativeMdnsScannerAdapter(
  options?: NativeMdnsAdapterOptions
): IMdnsScannerAdapter {
  return new NativeMdnsScannerAdapter(options);
}
