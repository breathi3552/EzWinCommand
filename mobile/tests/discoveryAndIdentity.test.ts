import { describe, it, expect, vi } from "vitest";
import {
  extractHostAddress,
  formatIPv6ForUrl,
  isLanIPv4,
  NativeMdnsScannerAdapter,
  sanitizeServiceTypeParams,
  type IMulticastLockBridge,
  type NativeZeroconfLike,
} from "../src/discovery/nativeMdnsAdapter";
import {
  MdnsDiscoveryClient,
  type DiscoveredServiceRaw,
  type IMdnsScannerAdapter,
} from "../src/discovery/mdnsDiscoveryClient";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { InMemorySecureKeyValueStore, SessionStore, type PairedSession } from "../src/storage/sessionStore";
import { EzWinApiClient } from "../src/api/ezwinApiClient";

describe("discoveryAndIdentity (MOB-01, MOB-02, NET-*)", () => {
  describe("NativeMdnsAdapter: Protocol sanitization and address parsing", () => {
    it("sanitizes service types by stripping leading/trailing underscores and dots", () => {
      const cases = [
        {
          rawType: "_ezwincommand",
          rawProtocol: "_tcp",
          rawDomain: "local.",
          expected: { serviceType: "ezwincommand", protocol: "tcp", domain: "local." },
        },
        {
          rawType: "__ezwincommand._tcp.local.",
          expected: { serviceType: "ezwincommand", protocol: "tcp", domain: "local." },
        },
        {
          rawType: "ezwincommand._tcp",
          expected: { serviceType: "ezwincommand", protocol: "tcp", domain: "local." },
        },
        {
          rawType: undefined,
          rawProtocol: undefined,
          rawDomain: undefined,
          expected: { serviceType: "ezwincommand", protocol: "tcp", domain: "local." },
        },
      ];

      for (const c of cases) {
        const result = sanitizeServiceTypeParams(c.rawType, c.rawProtocol, c.rawDomain);
        expect(result).toEqual(c.expected);
      }
    });

    it("evaluates LAN IPv4 addresses and excludes loopback, APIPA, and invalid octets", () => {
      expect(isLanIPv4("192.168.1.100")).toBe(true);
      expect(isLanIPv4("10.0.0.1")).toBe(true);
      expect(isLanIPv4("172.20.10.5")).toBe(true);

      // Exclusions
      expect(isLanIPv4("127.0.0.1")).toBe(false);
      expect(isLanIPv4("169.254.1.2")).toBe(false);
      expect(isLanIPv4("0.0.0.0")).toBe(false);
      expect(isLanIPv4("256.0.0.1")).toBe(false);
      expect(isLanIPv4("not-an-ip")).toBe(false);
    });

    it("formats IPv6 addresses safely for URL use by stripping scope/zone and wrapping in brackets", () => {
      expect(formatIPv6ForUrl("fe80::1%wlan0")).toBe("[fe80::1]");
      expect(formatIPv6ForUrl("2001:db8::1")).toBe("[2001:db8::1]");
      expect(formatIPv6ForUrl("[2001:db8::2]")).toBe("[2001:db8::2]");
    });

    it("extracts LAN IPv4 with higher priority over IPv6 when multiple addresses are present", () => {
      const multiAddressService = {
        name: "EzWin-Host",
        host: "EzWin-Host.local.",
        port: 8080,
        addresses: ["fe80::dead:beef%wlan0", "192.168.31.88", "169.254.20.10"],
      };

      const extracted = extractHostAddress(multiAddressService);
      expect(extracted).toBe("192.168.31.88");
    });

    it("pairs multicast lock acquisition and release during scan lifecycle", () => {
      let acquired = 0;
      let released = 0;

      const mockLock: IMulticastLockBridge = {
        acquire: () => {
          acquired++;
        },
        release: () => {
          released++;
        },
      };

      const mockZeroconf: NativeZeroconfLike = {
        scan: vi.fn(),
        stop: vi.fn(),
        on: vi.fn(),
        removeListener: vi.fn(),
      };

      const adapter = new NativeMdnsScannerAdapter({
        zeroconfFactory: () => mockZeroconf,
        multicastLockFactory: () => mockLock,
      });

      expect(acquired).toBe(0);
      expect(released).toBe(0);

      const stopScan = adapter.startScan(() => {});
      expect(acquired).toBe(1);
      expect(released).toBe(0);

      stopScan();
      expect(acquired).toBe(1);
      expect(released).toBe(1);
    });
  });

  describe("MdnsDiscoveryClient: Real-time service removal and scan invalidation", () => {
    it("removes service in real-time when onServiceRemoved event fires", async () => {
      let onFoundCallback: ((service: DiscoveredServiceRaw) => void) | null = null;
      let onRemovedCallback: ((nameOrId: string) => void) | null = null;

      const fakeAdapter: IMdnsScannerAdapter = {
        startScan(onFound, onRemoved) {
          onFoundCallback = onFound;
          onRemovedCallback = onRemoved ?? null;
          return () => {};
        },
      };

      const fakeFetch: typeof fetch = async (url) => {
        if (String(url).includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "server-uuid-1",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        return new Response(null, { status: 404 });
      };

      const client = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      client.startDiscovery();

      // Service found
      await onFoundCallback!({
        name: "EzWin-Desktop",
        host: "192.168.1.100",
        port: 8080,
      });

      expect(client.getDiscoveredServers()).toHaveLength(1);
      expect(client.getDiscoveredServers()[0].serverId).toBe("server-uuid-1");

      // Service removed
      onRemovedCallback!("server-uuid-1");
      expect(client.getDiscoveredServers()).toHaveLength(0);
    });

    it("discards late probe responses if discovery was stopped or restarted (NET-15)", async () => {
      let onFoundCallback: ((service: DiscoveredServiceRaw) => void) | null = null;

      const fakeAdapter: IMdnsScannerAdapter = {
        startScan(onFound) {
          onFoundCallback = onFound;
          return () => {};
        },
      };

      let resolveFetch: ((res: Response) => void) | null = null;
      const fakeFetch: typeof fetch = async () => {
        const { promise, resolve } = Promise.withResolvers<Response>();
        resolveFetch = resolve;
        return promise;
      };

      const client = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      client.startDiscovery();

      const probePromise = onFoundCallback!({
        name: "EzWin-Desktop",
        host: "192.168.1.100",
        port: 8080,
      });

      // User stops discovery before HTTP probe resolves
      client.stopDiscovery();
      resolveFetch!(
        new Response(
          JSON.stringify({
            serverId: "server-uuid-late",
            displayName: "Late-PC",
            protocolVersion: "v3",
          }),
          { status: 200, headers: { "Content-Type": "application/json" } }
        )
      );

      await probePromise;

      // Discarded because scanId is obsolete
      expect(client.getDiscoveredServers()).toHaveLength(0);
    });
  });

  describe("MOB-01: Identity probe verification and deduplication", () => {
    it("probes /api/v3/identity before accepting a candidate and rejects untrusted/failing hosts", async () => {
      let onFoundCallback: ((service: DiscoveredServiceRaw) => void) | null = null;

      const fakeAdapter: IMdnsScannerAdapter = {
        startScan(onFound) {
          onFoundCallback = onFound;
          return () => {};
        },
      };

      const fakeFetch: typeof fetch = async (url) => {
        const urlStr = String(url);
        if (urlStr.includes("192.168.1.101")) {
          // Healthy EzWinCommand host
          return new Response(
            JSON.stringify({
              serverId: "srv-verified-101",
              displayName: "LivingRoom-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        if (urlStr.includes("192.168.1.102")) {
          // Incompatible legacy v2 protocol host
          return new Response(
            JSON.stringify({
              serverId: "srv-legacy-102",
              displayName: "Old-PC",
              protocolVersion: "v2",
              port: 8080,
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        // Other candidate (e.g. random rogue port or network offline)
        return new Response("Not Found", { status: 404 });
      };

      const client = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      client.startDiscovery();

      // 1. Valid host
      await onFoundCallback!({
        name: "EzWin-LivingRoom",
        host: "192.168.1.101",
        port: 8080,
      });

      // 2. Legacy v2 host
      await onFoundCallback!({
        name: "EzWin-Old",
        host: "192.168.1.102",
        port: 8080,
      });

      // 3. Rogue service
      await onFoundCallback!({
        name: "EzWin-Rogue",
        host: "192.168.1.103",
        port: 8080,
      });

      const discovered = client.getDiscoveredServers();
      expect(discovered).toHaveLength(1);
      expect(discovered[0].serverId).toBe("srv-verified-101");
      expect(discovered[0].displayName).toBe("LivingRoom-PC");
      expect(discovered[0].hostUrl).toBe("http://192.168.1.101:8080");
    });

    it("deduplicates multiple broadcasts or interfaces resolving to the same serverId", async () => {
      let onFoundCallback: ((service: DiscoveredServiceRaw) => void) | null = null;

      const fakeAdapter: IMdnsScannerAdapter = {
        startScan(onFound) {
          onFoundCallback = onFound;
          return () => {};
        },
      };

      const fakeFetch: typeof fetch = async () => {
        return new Response(
          JSON.stringify({
            serverId: "same-server-uuid",
            displayName: "Desktop-Rig",
            protocolVersion: "v3",
            port: 8080,
          }),
          { status: 200, headers: { "Content-Type": "application/json" } }
        );
      };

      const client = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      client.startDiscovery();

      // First announcement via Ethernet
      await onFoundCallback!({
        name: "Desktop-Rig (Ethernet)",
        host: "192.168.1.120",
        port: 8080,
      });

      // Second announcement via Wi-Fi for the same PC
      await onFoundCallback!({
        name: "Desktop-Rig (Wi-Fi)",
        host: "192.168.1.121",
        port: 8080,
      });

      const list = client.getDiscoveredServers();
      expect(list).toHaveLength(1);
      expect(list[0].serverId).toBe("same-server-uuid");
      expect(list[0].displayName).toBe("Desktop-Rig");
    });
  });

  describe("MOB-02: Seamless address update on IP dynamic drift", () => {
    it("updates saved session address in storage and reconnects seamlessly when same serverId appears at new IP", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const initialSession: PairedSession = {
        serverId: "srv-drift-target",
        serverDisplayName: "Gaming-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-mobile-1",
        deviceKey: "sec-key-12345",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };

      await sessionStore.saveSession(initialSession);

      let onFoundCallback: ((service: DiscoveredServiceRaw) => void) | null = null;
      const fakeAdapter: IMdnsScannerAdapter = {
        startScan(onFound) {
          onFoundCallback = onFound;
          return () => {};
        },
      };

      // Mock fetch verifying same serverId at new IP 192.168.1.66:8080
      const fakeFetch: typeof fetch = async (url) => {
        const urlStr = String(url);
        if (urlStr.includes("192.168.1.66:8080/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-drift-target",
              displayName: "Gaming-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        if (urlStr.includes("192.168.1.66:8080/api/v3/catalog")) {
          return new Response(JSON.stringify({ plugins: [] }), { status: 200 });
        }
        if (urlStr.includes("192.168.1.66:8080/api/v3/state")) {
          return new Response(JSON.stringify({ revision: 5, states: {} }), { status: 200 });
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        discoveryClient,
        sseClient: {
          connect: () => ({ close: () => {} }),
        },
      });

      // Put repo in reconnecting state with old session
      await repo.connectWithSession(initialSession);
      expect(repo.getState().status).toBe("reconnecting");
      expect(repo.getState().session?.hostUrl).toBe("http://192.168.1.50:8080");

      discoveryClient.startDiscovery();

      const { promise: reconnectedPromise, resolve: resolveReconnected } =
        Promise.withResolvers<void>();

      const unsub = repo.subscribe((state) => {
        if (
          state.status === "connected" &&
          state.session?.hostUrl === "http://192.168.1.66:8080"
        ) {
          resolveReconnected();
        }
      });

      // mDNS discovers candidate at new DHCP IP 192.168.1.66:8080
      await onFoundCallback!({
        name: "Gaming-PC",
        host: "192.168.1.66",
        port: 8080,
      });

      await reconnectedPromise;
      unsub();

      // 1. Storage address updated
      const updatedInStore = await sessionStore.getSession("srv-drift-target");
      expect(updatedInStore?.hostUrl).toBe("http://192.168.1.66:8080");

      // 2. Repo state seamlessly reconnects to new IP
      expect(repo.getState().status).toBe("connected");
      expect(repo.getState().session?.hostUrl).toBe("http://192.168.1.66:8080");
      expect(repo.getState().revision).toBe(5);

      repo.destroy();
      discoveryClient.stopDiscovery();
    });
  });
});
