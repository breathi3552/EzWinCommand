import { describe, it, expect, vi } from "vitest";
import {
  ConnectionRepository,
  MdnsDiscoveryClient,
  SessionStore,
  InMemorySecureKeyValueStore,
  ConnectionController,
  DeviceManagementController,
} from "../src/index";
import type {
  CatalogResponse,
  DeviceListResponse,
  PairingCompleteResponse,
  PairingRequestResponse,
  ServerIdentityResponse,
  StateSnapshotResponse,
} from "../src/api/protocol";

describe("End-to-End User Journey Integration (Discovery -> Pairing -> Sync -> Rename -> Revoke)", () => {
  it("executes the complete mobile client lifecycle", async () => {
    const secureStore = new InMemorySecureKeyValueStore();
    const sessionStore = new SessionStore(secureStore);

    let activeRevision = 100;
    let sseCallback: ((event: any) => void) | null = null;
    let sseClosed = false;

    const mockSseClient = {
      connect: (url: string, headers: Record<string, string>, onEvent: any) => {
        sseCallback = onEvent;
        sseClosed = false;
        return {
          close: () => {
            sseClosed = true;
          },
        };
      },
    };

    let deviceList = [
      {
        deviceId: "dev-mobile-1",
        deviceName: "My Pixel",
        createdAt: "2025-01-01T00:00:00Z",
        lastSeenAt: "2025-01-01T00:00:00Z",
        isCurrent: true,
      },
      {
        deviceId: "dev-pc-loopback",
        deviceName: "WinUI Desktop",
        createdAt: "2025-01-01T00:00:00Z",
        lastSeenAt: "2025-01-01T00:00:00Z",
        isCurrent: false,
      },
    ];

    const mockFetch = vi.fn().mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      const method = init?.method || "GET";

      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              serverId: "srv-alpha",
              displayName: "Host Desktop",
              protocolVersion: "v3",
              port: 8080,
            } as ServerIdentityResponse),
        };
      }

      if (u.includes("/api/v3/pairing/request")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              pairingId: "pair-777",
              deviceName: "My Pixel",
              status: "Pending",
              expiresAt: new Date(Date.now() + 60000).toISOString(),
            } as PairingRequestResponse),
        };
      }

      if (u.includes("/api/v3/pairing/complete")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              deviceId: "dev-mobile-1",
              deviceKey: "secret-key-mobile-1",
              serverId: "srv-alpha",
              protocolVersion: "v3",
            } as PairingCompleteResponse),
        };
      }

      if (u.includes("/api/v3/catalog")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              plugins: [
                {
                  id: "ezwin.audio-device",
                  name: "Audio Device",
                  version: "1.0.0",
                  commands: [],
                },
              ],
            } as CatalogResponse),
        };
      }

      if (u.includes("/api/v3/state")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              revision: activeRevision,
              states: {
                "ezwin.audio-device": { masterVolume: 75 },
              },
            } as StateSnapshotResponse),
        };
      }

      if (u.includes("/api/v3/devices") && method === "GET") {
        return {
          ok: true,
          status: 200,
          json: async () => ({ devices: deviceList } as DeviceListResponse),
        };
      }

      if (u.includes("/api/v3/devices/dev-mobile-1") && method === "PUT") {
        const body = JSON.parse(init?.body as string);
        deviceList[0].deviceName = body.deviceName;
        return {
          ok: true,
          status: 200,
          json: async () => deviceList[0],
        };
      }

      if (u.includes("/api/v3/devices/dev-mobile-1") && method === "DELETE") {
        deviceList = deviceList.filter((d) => d.deviceId !== "dev-mobile-1");
        return {
          ok: true,
          status: 200,
          json: async () => ({ success: true }),
        };
      }

      return { ok: false, status: 404, json: async () => ({}) };
    });

    let serviceFoundCb: any;
    const mockScannerAdapter = {
      startScan: (onFound: any) => {
        serviceFoundCb = onFound;
        return () => {};
      },
    };

    const discoveryClient = new MdnsDiscoveryClient({
      scannerAdapter: mockScannerAdapter,
      fetchFn: mockFetch as any,
    });

    const connectionRepo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    // Step 1: App launch -> no saved session -> idle
    await connectionRepo.restoreActiveSession();
    expect(connectionRepo.getState().status).toBe("idle");

    const connController = new ConnectionController({
      connectionRepo,
      discoveryClient,
      sessionStore,
    });
    await connController.init();

    // Step 2: mDNS discovery finds PC
    connController.startDiscovery();
    await serviceFoundCb({
      name: "Host Desktop",
      host: "192.168.1.55",
      port: 8080,
    });

    expect(connController.discoveredServers).toHaveLength(1);
    expect(connController.discoveredServers[0].serverId).toBe("srv-alpha");

    // Step 3: Initiate Pairing with discovered PC
    await connController.startPairing(connController.discoveredServers[0].hostUrl);
    expect(connController.isPairingDialogVisible).toBe(true);
    expect(connectionRepo.getState().status).toBe("pairing");

    // Step 4: Submit 4-digit PIN code
    connController.setPairingCode("1357");
    await connController.confirmPairing();

    // Connected state
    expect(connectionRepo.getState().status).toBe("connected");
    expect(connectionRepo.getState().session?.deviceKey).toBe("secret-key-mobile-1");
    expect(connectionRepo.getState().states["ezwin.audio-device"].masterVolume).toBe(75);
    expect(sseClosed).toBe(false);

    // Step 5: SSE live event updates
    // Monotonic test: newer revision 101 updates state
    sseCallback!({
      event: "state_changed",
      data: JSON.stringify({
        revision: 101,
        pluginId: "ezwin.audio-device",
        state: { masterVolume: 80 },
      }),
    });
    expect(connectionRepo.getState().revision).toBe(101);
    expect(connectionRepo.getState().states["ezwin.audio-device"].masterVolume).toBe(80);

    // Stale revision 100 dropped
    sseCallback!({
      event: "state_changed",
      data: JSON.stringify({
        revision: 100,
        pluginId: "ezwin.audio-device",
        state: { masterVolume: 10 },
      }),
    });
    expect(connectionRepo.getState().revision).toBe(101);
    expect(connectionRepo.getState().states["ezwin.audio-device"].masterVolume).toBe(80);

    // Step 6: App backgrounded -> closes SSE
    await connectionRepo.setBackgrounded(true);
    expect(sseClosed).toBe(true);

    // Step 7: App resumed -> restores state and reopens SSE
    activeRevision = 102;
    await connectionRepo.setBackgrounded(false);
    expect(connectionRepo.getState().status).toBe("connected");
    expect(sseClosed).toBe(false);

    // Step 8: Device management: list & rename device
    const devController = new DeviceManagementController(connectionRepo);
    await devController.loadDevices();
    expect(devController.devices).toHaveLength(2);
    expect(devController.devices[0].isCurrent).toBe(true);

    await devController.renameDevice("dev-mobile-1", "Renamed Pixel");
    expect(devController.devices[0].deviceName).toBe("Renamed Pixel");

    // Step 9: Self-revocation -> clean local session, close SSE, return to idle
    await devController.revokeDevice("dev-mobile-1");
    expect(connectionRepo.getState().status).toBe("idle");
    expect(connectionRepo.getState().session).toBeNull();
    expect(sseClosed).toBe(true);

    const activeSessionAfter = await sessionStore.getActiveSession();
    expect(activeSessionAfter).toBeNull();
  });
});
