import type { DiscoveredServiceRaw, IMdnsScannerAdapter } from "./mdnsDiscoveryClient";

export interface NativeZeroconfLike {
  scan(type?: string, protocol?: string, domain?: string): void;
  stop(implType?: unknown): void;
  on(event: string, listener: (...args: unknown[]) => void): unknown;
  removeListener?(event: string, listener: (...args: unknown[]) => void): unknown;
  removeAllListeners?(event?: string): unknown;
  removeDeviceListeners?(): void;
}

export interface NativeMdnsAdapterOptions {
  serviceType?: string;
  protocol?: string;
  domain?: string;
  zeroconfFactory?: () => NativeZeroconfLike | null;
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

function sanitizeServiceTypeParams(
  rawType?: string,
  rawProtocol?: string,
  rawDomain?: string
): { serviceType: string; protocol: string; domain: string } {
  let type = (rawType ?? "ezwincommand").trim();
  let proto = (rawProtocol ?? "tcp").trim();
  let dom = (rawDomain ?? "local.").trim();

  // If full DNS-SD type passed, e.g. "_ezwincommand._tcp.local." or "_ezwincommand._tcp"
  if (type.includes(".")) {
    const parts = type.split(".").filter(Boolean);
    if (parts.length >= 2) {
      type = parts[0];
      proto = parts[1];
      if (parts.length >= 3) {
        dom = parts.slice(2).join(".") + ".";
      }
    }
  }

  // Strip leading/trailing underscores and dots to prevent "__ezwincommand._tcp." in Android NsdServiceImpl
  type = type.replace(/^_+/, "").replace(/[._]+$/, "");
  proto = proto.replace(/^_+/, "").replace(/[._]+$/, "");
  dom = dom.replace(/^\.+/, "");
  if (!dom.endsWith(".")) {
    dom = `${dom}.`;
  }

  return {
    serviceType: type || "ezwincommand",
    protocol: proto || "tcp",
    domain: dom || "local.",
  };
}

function isLanIPv4(ip: string): boolean {
  if (typeof ip !== "string") return false;
  const trimmed = ip.trim();
  const match = trimmed.match(/^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/);
  if (!match) return false;
  for (let i = 1; i <= 4; i++) {
    const octet = parseInt(match[i], 10);
    if (octet < 0 || octet > 255) return false;
  }
  // Exclude loopback (127.*), APIPA (169.254.*), and unspecified (0.0.0.0)
  if (trimmed.startsWith("127.") || trimmed.startsWith("169.254.") || trimmed === "0.0.0.0") {
    return false;
  }
  return true;
}

function formatIPv6ForUrl(ip: string): string {
  // Strip scope/zone index (e.g. fe80::1%wlan0 -> fe80::1)
  const clean = ip.split("%")[0].trim();
  if (clean.startsWith("[") && clean.endsWith("]")) {
    return clean;
  }
  return `[${clean}]`;
}

export interface RawZeroconfService {
  name?: string;
  fullName?: string;
  host?: string;
  port?: number | string;
  addresses?: string[];
  ipv4?: string[];
  txt?: Record<string, unknown> | Array<unknown>;
  txtRecords?: Record<string, unknown> | Array<unknown>;
  records?: Record<string, unknown> | Array<unknown>;
}

function extractHostAddress(service: unknown): string {
  if (!service || typeof service !== "object") return "";
  const s = service as RawZeroconfService;
  const addresses: string[] = Array.isArray(s.addresses)
    ? s.addresses
    : Array.isArray(s.ipv4)
    ? s.ipv4
    : [];

  // 1. service.ipv4 if available and valid LAN IPv4
  if (Array.isArray(s.ipv4)) {
    const valid = s.ipv4.find((ip: unknown) => typeof ip === "string" && isLanIPv4(ip));
    if (valid) return valid.trim();
  }

  // 2. addresses array for valid LAN IPv4
  const validAddrIpv4 = addresses.find((addr: unknown) => typeof addr === "string" && isLanIPv4(addr));
  if (validAddrIpv4) return validAddrIpv4.trim();

  // 3. service.host if it is an IPv4
  if (typeof s.host === "string" && isLanIPv4(s.host)) {
    return s.host.trim();
  }

  // 4. service.host if it is a hostname (e.g. host.local)
  if (typeof s.host === "string" && s.host.trim().length > 0) {
    let rawHost = s.host.trim();
    if (rawHost.endsWith(".")) {
      rawHost = rawHost.slice(0, -1);
    }
    if (rawHost.includes(":")) {
      return formatIPv6ForUrl(rawHost);
    }
    return rawHost;
  }

  // 5. Fallback to IPv6 in addresses
  const ipv6 = addresses.find((addr: unknown) => typeof addr === "string" && addr.includes(":"));
  if (ipv6) {
    return formatIPv6ForUrl(ipv6);
  }

  return "";
}

export class NativeMdnsScannerAdapter implements IMdnsScannerAdapter {
  private readonly serviceType: string;
  private readonly protocol: string;
  private readonly domain: string;
  private readonly zeroconfFactory: () => NativeZeroconfLike | null;

  constructor(options?: NativeMdnsAdapterOptions) {
    const sanitized = sanitizeServiceTypeParams(
      options?.serviceType,
      options?.protocol,
      options?.domain
    );
    this.serviceType = sanitized.serviceType;
    this.protocol = sanitized.protocol;
    this.domain = sanitized.domain;
    this.zeroconfFactory = options?.zeroconfFactory ?? defaultZeroconfFactory;
  }
  public startScan(
    onServiceFound: (service: DiscoveredServiceRaw) => void,
    onServiceRemoved?: (serviceNameOrId: string) => void,
    onError?: (message: string) => void,
  ): () => void {
    let zeroconf: NativeZeroconfLike | null = null;
    try {
      zeroconf = this.zeroconfFactory();
    } catch {
      zeroconf = null;
    }

    if (!zeroconf) {
      // Native NSD owns the multicast lock and releases it when stopped.
      onError?.("此版本不支持自动发现，请使用 Android 安装版，或手动输入电脑地址。");
      return () => {};
    }
    const resolvedHandler = (service: unknown) => {
      if (!service || typeof service !== "object") return;
      const s = service as RawZeroconfService;

      const addresses: string[] = Array.isArray(s.addresses)
        ? s.addresses
        : Array.isArray(s.ipv4)
        ? s.ipv4
        : [];

      const host = extractHostAddress(s);

      // Parse TXT records with case-insensitive normalization (server_id, server_name, api_version, port)
      const txt = this.parseTxtRecord(s);
      const txtPort = txt["port"] ? parseInt(txt["port"], 10) : undefined;

      let port = 0;
      if (typeof s.port === "number") {
        port = s.port;
      } else if (s.port !== undefined && s.port !== null) {
        port = parseInt(String(s.port), 10);
      }
      if (port <= 0 && txtPort && txtPort > 0) {
        port = txtPort;
      }

      if (!host || !Number.isInteger(port) || port < 1 || port > 65535) {
        return;
      }

      const serverName = txt["server_name"] || txt["servername"];
      const serverId = txt["server_id"] || txt["serverid"];
      const apiVersion = txt["api_version"] || txt["apiversion"];

      const payload: DiscoveredServiceRaw = {
        name: serverName || s.name || s.fullName || "EzWinCommand Host",
        serviceKey: s.name,
        host,
        port,
        addresses,
      };
      if (serverId) payload.serverId = serverId;
      if (serverName) payload.serverName = serverName;
      if (apiVersion) payload.apiVersion = apiVersion;
      if (Object.keys(txt).length > 0) payload.txt = txt;

      onServiceFound(payload);
    };

    const removeHandler = (serviceName: unknown) => {
      if (serviceName && typeof onServiceRemoved === "function") {
        try {
          onServiceRemoved(String(serviceName));
        } catch {}
      }
    };

    const errorHandler = (error: unknown) => {
      // A single failed resolve must not discard the rest of the scan.
      if (error && typeof error === "object" && "serviceName" in error) return;
      onError?.("局域网扫描失败，请检查 Wi-Fi 或手动输入电脑地址。");
    };

    try {
      if (typeof zeroconf.on === "function") {
        zeroconf.on("resolved", resolvedHandler);
        zeroconf.on("remove", removeHandler);
        zeroconf.on("error", errorHandler);
      }

      if (typeof zeroconf.scan === "function") {
        zeroconf.scan(this.serviceType, this.protocol, this.domain);
      }
    } catch {
      onError?.("局域网扫描无法启动，请手动输入电脑地址。");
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
          zeroconf.removeListener("remove", removeHandler);
          zeroconf.removeListener("error", errorHandler);
        }
        zeroconf.removeDeviceListeners?.();
      } catch {}
    };
  }

  private parseTxtRecord(service: unknown): Record<string, string> {
    const result: Record<string, string> = {};
    if (!service || typeof service !== "object") return result;
    const s = service as RawZeroconfService;
    const raw = s.txt ?? s.txtRecords ?? s.records;
    if (Array.isArray(raw)) {
      for (const item of raw) {
        if (typeof item === "string") {
          const eq = item.indexOf("=");
          if (eq > 0) {
            const key = item.slice(0, eq).toLowerCase().trim();
            const val = item.slice(eq + 1).trim();
            result[key] = val;
          }
        } else if (item && typeof item === "object") {
          for (const [k, v] of Object.entries(item as Record<string, unknown>)) {
            result[k.toLowerCase().trim()] = String(v ?? "").trim();
          }
        }
      }
    } else if (raw && typeof raw === "object") {
      for (const [key, val] of Object.entries(raw as Record<string, unknown>)) {
        result[key.toLowerCase().trim()] = String(val ?? "").trim();
      }
    }
    return result;
  }
}

export function createNativeMdnsScannerAdapter(
  options?: NativeMdnsAdapterOptions
): IMdnsScannerAdapter {
  return new NativeMdnsScannerAdapter(options);
}
