import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  ConnectionRepository,
  type ConnectionState,
  type ISseClient,
  type ISseConnection,
  type SseEventHandler,
  type SseErrorHandler,
} from "../src/state/connectionRepository";
import {
  SessionStore,
  InMemorySecureKeyValueStore,
  type PairedSession,
} from "../src/storage/sessionStore";
import type {
  ServerIdentityResponse,
  CatalogResponse,
  StateSnapshotResponse,
  PairingRequestResponse,
  PairingCompleteResponse,
  DeviceListResponse,
} from "../src/api/protocol";

describe("Connection & State Sync State Machine (NET-13, PAIR-04, APP-15, DEV-12, DEV-13, DEV-15)", () => {
  let sessionStore: SessionStore;
  let mockFetch: ReturnType<typeof vi.fn>;
  let mockSseClient: ISseClient;
  let sseEventHandler: SseEventHandler;
  let sseErrorHandler: SseErrorHandler;
  let sseCloseMock: ReturnType<typeof vi.fn>;

  const sampleSession: PairedSession = {
    serverId: "srv-001",
    serverDisplayName: "Gaming Desktop",
    hostUrl: "http://192.168.1.100:8080",
    deviceId: "dev-phone-1",
    deviceKey: "secret-key-123",
    pairedAt: "2025-01-01T00:00:00Z",
    lastConnectedAt: "2025-01-01T00:00:00Z",
  };

  const sampleCatalog: CatalogResponse = {
    plugins: [
      {
        id: "ezwin.media-playback",
        name: "Media Playback",
        version: "1.0.0",
        commands: [
          {
            id: "play-pause",
            title: "Play / Pause",
            timeoutSeconds: 30,
            allowConcurrent: false,
          },
        ],
      },
    ],
  };

  const sampleSnapshot: StateSnapshotResponse = {
    revision: 10,
    states: {
      "ezwin.media-playback": { isPlaying: false, title: "Song A" },
    },
  };

  beforeEach(() => {
    sessionStore = new SessionStore(new InMemorySecureKeyValueStore());

    sseCloseMock = vi.fn();
    mockSseClient = {
      connect: (url, headers, onEvent, onError) => {
        sseEventHandler = onEvent;
        sseErrorHandler = onError;
        return { close: sseCloseMock };
      },
    };

    mockFetch = vi.fn().mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              serverId: "srv-001",
              displayName: "Gaming Desktop",
              protocolVersion: "v3",
              port: 8080,
            } as ServerIdentityResponse),
        };
      }
      if (u.includes("/api/v3/catalog")) {
        return {
          ok: true,
          status: 200,
          json: async () => sampleCatalog,
        };
      }
      if (u.includes("/api/v3/state")) {
        return {
          ok: true,
          status: 200,
          json: async () => sampleSnapshot,
        };
      }
      if (u.includes("/api/v3/devices")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              devices: [
                {
                  deviceId: "dev-phone-1",
                  deviceName: "Pixel 8",
                  createdAt: "2025-01-01T00:00:00Z",
                  lastSeenAt: "2025-01-01T00:00:00Z",
                  isCurrent: true,
                },
                {
                  deviceId: "dev-other-2",
                  deviceName: "Living Room Tablet",
                  createdAt: "2025-01-01T00:00:00Z",
                  lastSeenAt: "2025-01-01T00:00:00Z",
                  isCurrent: false,
                },
              ],
            } as DeviceListResponse),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });
  });

  it("restores active session on startup and enters connected state (NET-13)", async () => {
    await sessionStore.saveSession(sampleSession);

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo.restoreActiveSession();

    const state = repo.getState();
    expect(state.status).toBe("connected");
    expect(state.session?.serverId).toBe("srv-001");
    expect(state.catalog?.plugins).toHaveLength(1);
    expect(state.revision).toBe(10);
    expect(state.states["ezwin.media-playback"].isPlaying).toBe(false);
  });

  it("handles 4-digit pairing flow and saves credentials upon success (PAIR-04, PAIR-12)", async () => {
    mockFetch.mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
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
          json: async () =>
            ({
              pairingId: "pair-req-123",
              deviceName: "Pixel 8",
              status: "Pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            } as PairingRequestResponse),
        };
      }
      if (u.includes("/api/v3/pairing/complete")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              deviceId: "dev-phone-1",
              deviceKey: "new-secret-device-key",
              serverId: "srv-001",
              protocolVersion: "v3",
            } as PairingCompleteResponse),
        };
      }
      if (u.includes("/api/v3/catalog")) {
        return { ok: true, status: 200, json: async () => sampleCatalog };
      }
      if (u.includes("/api/v3/state")) {
        return { ok: true, status: 200, json: async () => sampleSnapshot };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    // Step 1: Initiate pairing
    await repo.initiatePairing("192.168.1.100", "Pixel 8");
    expect(repo.getState().status).toBe("pairing");

    // Invalid non-4-digit code rejected
    await expect(repo.submitPairingCode("12")).rejects.toThrow(/4 digits/i);
    await expect(repo.submitPairingCode("abcd")).rejects.toThrow(/4 digits/i);

    // Step 2: Submit valid 4-digit ASCII code
    await repo.submitPairingCode("4589");
    expect(repo.getState().status).toBe("connected");

    // Verify session stored in secure storage
    const active = await sessionStore.getActiveSession();
    expect(active?.deviceKey).toBe("new-secret-device-key");
  });

  it("enforces monotonic revision to discard stale state events (MEDIA-11)", async () => {
    await sessionStore.saveSession(sampleSession);

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo.restoreActiveSession();
    expect(repo.getState().revision).toBe(10);

    // Newer event (revision 11) is applied
    sseEventHandler({
      event: "state_changed",
      data: JSON.stringify({
        revision: 11,
        pluginId: "ezwin.media-playback",
        state: { isPlaying: true, title: "Song B" },
      }),
    });

    expect(repo.getState().revision).toBe(11);
    expect(repo.getState().states["ezwin.media-playback"].isPlaying).toBe(true);

    // Stale out-of-order event (revision 10) is DISCARDED
    sseEventHandler({
      event: "state_changed",
      data: JSON.stringify({
        revision: 10,
        pluginId: "ezwin.media-playback",
        state: { isPlaying: false, title: "Stale Song" },
      }),
    });

    // Revision and state remain at 11
    expect(repo.getState().revision).toBe(11);
    expect(repo.getState().states["ezwin.media-playback"].title).toBe("Song B");
  });

  it("refreshes catalog when catalog_changed event arrives", async () => {
    await sessionStore.saveSession(sampleSession);

    const updatedCatalog: CatalogResponse = {
      plugins: [
        ...sampleCatalog.plugins,
        {
          id: "ezwin.oled-screen-saver",
          name: "OLED Screen Saver",
          version: "1.0.0",
          commands: [],
        },
      ],
    };

    let catalogCallCount = 0;
    mockFetch.mockImplementation(async (url: string) => {
      const u = url.toString();
      if (u.includes("/api/v3/catalog")) {
        catalogCallCount++;
        return {
          ok: true,
          status: 200,
          json: async () => (catalogCallCount === 1 ? sampleCatalog : updatedCatalog),
        };
      }
      if (u.includes("/api/v3/state")) {
        return { ok: true, status: 200, json: async () => sampleSnapshot };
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
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo.restoreActiveSession();
    expect(repo.getState().catalog?.plugins).toHaveLength(1);

    // Fire catalog_changed SSE
    await sseEventHandler({
      event: "catalog_changed",
      data: JSON.stringify({ timestamp: Date.now() }),
    });

    expect(repo.getState().catalog?.plugins).toHaveLength(2);
  });

  it("handles app background/foreground lifecycle: closes SSE when backgrounded, restores on foreground (APP-15)", async () => {
    await sessionStore.saveSession(sampleSession);

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo.restoreActiveSession();
    expect(repo.getState().status).toBe("connected");

    // Background app
    repo.setBackgrounded(true);
    expect(repo.getState().isBackgrounded).toBe(true);
    expect(sseCloseMock).toHaveBeenCalledTimes(1);

    // Foreground app
    await repo.setBackgrounded(false);
    expect(repo.getState().isBackgrounded).toBe(false);
    expect(repo.getState().status).toBe("connected");
  });

  it("re-checks identity on 401/403: clears session ONLY if same server confirmed revoked (DEV-12, DEV-13)", async () => {
    await sessionStore.saveSession(sampleSession);

    // Case 1: Server is online, identity matches, but returns 401 on protected route -> REVOKED! (DEV-12)
    mockFetch.mockImplementation(async (url: string) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            serverId: "srv-001", // SAME serverId
            displayName: "Gaming Desktop",
            protocolVersion: "v3",
          }),
        };
      }
      if (u.includes("/api/v3/state")) {
        return {
          ok: false,
          status: 401,
          statusText: "Unauthorized",
          json: async () => ({ message: "Unauthorized" }),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const repo1 = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo1.restoreActiveSession();
    expect(repo1.getState().status).toBe("terminated");

    // Local session must be cleared because server revoked credentials
    const remainingSession = await sessionStore.getSession("srv-001");
    expect(remainingSession).toBeNull();

    // Case 2: Server returns 401, but /api/v3/identity fails (network down or different server) -> RETAIN session! (DEV-13)
    await sessionStore.saveSession(sampleSession);

    mockFetch.mockImplementation(async (url: string) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        // Identity request fails due to network outage
        throw new Error("Network timeout");
      }
      if (u.includes("/api/v3/state")) {
        return {
          ok: false,
          status: 401,
          statusText: "Unauthorized",
          json: async () => ({ message: "Unauthorized" }),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const repo2 = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo2.restoreActiveSession();

    // Session MUST be preserved! (DEV-13)
    const preservedSession = await sessionStore.getSession("srv-001");
    expect(preservedSession).not.toBeNull();
    expect(repo2.getState().status).not.toBe("terminated");
  });

  it("co-ordinates self-revocation to clean local session without spurious SSE error alerts (DEV-05, DEV-15)", async () => {
    await sessionStore.saveSession(sampleSession);

    let deletedDeviceId: string | null = null;
    mockFetch.mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.includes("/api/v3/devices/dev-phone-1") && init?.method === "DELETE") {
        deletedDeviceId = "dev-phone-1";
        return { ok: true, status: 200, json: async () => ({ success: true }) };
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
        return { ok: true, status: 200, json: async () => sampleCatalog };
      }
      if (u.includes("/api/v3/state")) {
        return { ok: true, status: 200, json: async () => sampleSnapshot };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const repo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: mockSseClient,
    });

    await repo.restoreActiveSession();
    expect(repo.getState().status).toBe("connected");

    // Self-revocation
    await repo.revokeDevice("dev-phone-1");

    expect(deletedDeviceId).toBe("dev-phone-1");
    expect(sseCloseMock).toHaveBeenCalled();

    // Local session cleared
    const session = await sessionStore.getSession("srv-001");
    expect(session).toBeNull();

    // Status returns to idle with no spurious error
    expect(repo.getState().status).toBe("idle");
    expect(repo.getState().errorMessage).toBeNull();
  });
});
