import { describe, it, expect, vi, beforeEach } from "vitest";
import { ConnectionController } from "../src/screens/ConnectionController";
import { DeviceManagementController } from "../src/screens/DeviceManagementController";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { MdnsDiscoveryClient } from "../src/discovery/mdnsDiscoveryClient";
import { SessionStore, InMemorySecureKeyValueStore, type PairedSession } from "../src/storage/sessionStore";
import { ConnectionScreen } from "../src/screens/ConnectionScreen";
import { DeviceManagementScreen } from "../src/screens/DeviceManagementScreen";
import type { DeviceDto, ServerIdentityResponse, PairingRequestResponse, PairingCompleteResponse } from "../src/api/protocol";

describe("ConnectionScreen Controller & Workflow (APP-01~06, PAIR-04, DEV-12)", () => {
  let sessionStore: SessionStore;
  let connectionRepo: ConnectionRepository;
  let discoveryClient: MdnsDiscoveryClient;
  let mockFetch: ReturnType<typeof vi.fn>;

  const sampleSession: PairedSession = {
    serverId: "srv-001",
    serverDisplayName: "Gaming Desktop",
    hostUrl: "http://192.168.1.100:8080",
    deviceId: "dev-phone-1",
    deviceKey: "key-123",
    pairedAt: "2025-01-01T00:00:00Z",
    lastConnectedAt: "2025-01-01T00:00:00Z",
  };

  beforeEach(() => {
    sessionStore = new SessionStore(new InMemorySecureKeyValueStore());
    mockFetch = vi.fn().mockImplementation(async (url: string) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            serverId: "srv-001",
            displayName: "Gaming Desktop",
            protocolVersion: "v3",
          } as ServerIdentityResponse),
        };
      }
      if (u.includes("/api/v3/pairing/request")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            pairingId: "p-1",
            deviceName: "My Phone",
            status: "Pending",
            expiresAt: new Date().toISOString(),
          } as PairingRequestResponse),
        };
      }
      if (u.includes("/api/v3/pairing/complete")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            deviceId: "dev-phone-1",
            deviceKey: "key-abc",
            serverId: "srv-001",
            protocolVersion: "v3",
          } as PairingCompleteResponse),
        };
      }
      if (u.includes("/api/v3/catalog")) {
        return { ok: true, status: 200, json: async () => ({ plugins: [] }) };
      }
      if (u.includes("/api/v3/state")) {
        return { ok: true, status: 200, json: async () => ({ revision: 1, states: {} }) };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const mockAdapter = {
      startScan: (onFound: any) => () => {},
    };

    discoveryClient = new MdnsDiscoveryClient({
      scannerAdapter: mockAdapter,
      fetchFn: mockFetch as any,
    });

    connectionRepo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: {
        connect: () => ({ close: vi.fn() }),
      },
    });
  });

  it("loads saved sessions and initiates manual pairing", async () => {
    await sessionStore.saveSession(sampleSession);

    const controller = new ConnectionController({
      connectionRepo,
      discoveryClient,
      sessionStore,
    });

    await controller.init();

    // Saved sessions loaded
    expect(controller.savedSessions).toHaveLength(1);
    expect(controller.savedSessions[0].serverId).toBe("srv-001");

    // Initiate manual pairing
    controller.setManualHost("192.168.1.100:8080");
    controller.setDeviceName("My Phone");

    await controller.startPairing();
    expect(controller.isPairingDialogVisible).toBe(true);
    expect(connectionRepo.getState().status).toBe("pairing");

    // Submit pairing code
    controller.setPairingCode("9876");
    await controller.confirmPairing();

    expect(controller.isPairingDialogVisible).toBe(false);
    expect(connectionRepo.getState().status).toBe("connected");
  });

  it("allows switching to an already saved computer session", async () => {
    await sessionStore.saveSession(sampleSession);

    const controller = new ConnectionController({
      connectionRepo,
      discoveryClient,
      sessionStore,
    });

    await controller.init();
    await controller.connectSavedSession(sampleSession);

    expect(connectionRepo.getState().status).toBe("connected");
    expect(connectionRepo.getState().session?.serverId).toBe("srv-001");
  });
});

describe("DeviceManagementScreen Controller (DEV-01, DEV-03, DEV-04, DEV-05, DEV-15)", () => {
  let sessionStore: SessionStore;
  let connectionRepo: ConnectionRepository;
  let mockFetch: ReturnType<typeof vi.fn>;

  const currentDevice: DeviceDto = {
    deviceId: "dev-phone-1",
    deviceName: "My Phone",
    createdAt: "2025-01-01T00:00:00Z",
    lastSeenAt: "2025-01-01T00:00:00Z",
    isCurrent: true,
  };

  const otherDevice: DeviceDto = {
    deviceId: "dev-tablet-2",
    deviceName: "Living Room Tablet",
    createdAt: "2025-01-01T00:00:00Z",
    lastSeenAt: "2025-01-01T00:00:00Z",
    isCurrent: false,
  };

  beforeEach(async () => {
    sessionStore = new SessionStore(new InMemorySecureKeyValueStore());
    await sessionStore.saveSession({
      serverId: "srv-001",
      serverDisplayName: "Gaming Desktop",
      hostUrl: "http://192.168.1.100:8080",
      deviceId: "dev-phone-1",
      deviceKey: "key-123",
      pairedAt: "2025-01-01T00:00:00Z",
      lastConnectedAt: "2025-01-01T00:00:00Z",
    });

    mockFetch = vi.fn().mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.includes("/api/v3/devices") && init?.method === "PUT") {
        return {
          ok: true,
          status: 200,
          json: async () => ({ ...currentDevice, deviceName: "Renamed Phone" }),
        };
      }
      if (u.includes("/api/v3/devices") && init?.method === "DELETE") {
        return { ok: true, status: 200, json: async () => ({ success: true }) };
      }
      if (u.includes("/api/v3/devices")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ devices: [currentDevice, otherDevice] }),
        };
      }
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            serverId: "srv-001",
            displayName: "Desktop",
            protocolVersion: "v3",
          }),
        };
      }
      if (u.includes("/api/v3/catalog")) {
        return { ok: true, status: 200, json: async () => ({ plugins: [] }) };
      }
      if (u.includes("/api/v3/state")) {
        return { ok: true, status: 200, json: async () => ({ revision: 1, states: {} }) };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    connectionRepo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: { connect: () => ({ close: vi.fn() }) },
    });

    await connectionRepo.restoreActiveSession();
  });

  it("fetches devices list and distinguishes current device (DEV-01, DEV-02)", async () => {
    const controller = new DeviceManagementController(connectionRepo);
    await controller.loadDevices();

    expect(controller.devices).toHaveLength(2);
    expect(controller.devices[0].isCurrent).toBe(true);
    expect(controller.devices[1].isCurrent).toBe(false);
  });

  it("renames a device (DEV-03)", async () => {
    const controller = new DeviceManagementController(connectionRepo);
    await controller.loadDevices();

    await controller.renameDevice("dev-phone-1", "Renamed Phone");
    expect(mockFetch).toHaveBeenCalledWith(
      expect.stringContaining("/api/v3/devices/dev-phone-1"),
      expect.objectContaining({ method: "PUT" })
    );
  });

  it("handles self-revocation and returns to idle without error (DEV-05, DEV-15)", async () => {
    const controller = new DeviceManagementController(connectionRepo);
    await controller.loadDevices();

    // Revoke self
    await controller.revokeDevice("dev-phone-1");

    expect(connectionRepo.getState().status).toBe("idle");
    const active = await sessionStore.getActiveSession();
    expect(active).toBeNull();
  });

  it("exports valid React component elements for views", () => {
    expect(typeof ConnectionScreen).toBe("function");
    expect(typeof DeviceManagementScreen).toBe("function");
  });
});
