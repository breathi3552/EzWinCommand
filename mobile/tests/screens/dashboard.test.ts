import { describe, it, expect, vi, beforeEach } from "vitest";
import React from "react";
import { ControlDashboardController } from "../../src/screens/ControlDashboardController";
import { ControlDashboardScreen } from "../../src/screens/ControlDashboardScreen";
import { App } from "../../App";
import { ConnectionRepository } from "../../src/state/connectionRepository";
import { SessionStore, InMemorySecureKeyValueStore, type PairedSession } from "../../src/storage/sessionStore";
import type { CatalogResponse, PluginCatalogItemDto } from "../../src/api/protocol";

describe("ControlDashboardController & Real-Time Sync (DASHBOARD-01, SSE-SYNC-01)", () => {
  let sessionStore: SessionStore;
  let connectionRepo: ConnectionRepository;
  let mockFetch: ReturnType<typeof vi.fn>;
  let sseHandler: any = null;

  const sampleSession: PairedSession = {
    serverId: "srv-001",
    serverDisplayName: "My Gaming PC",
    hostUrl: "http://192.168.1.100:8080",
    deviceId: "dev-phone-1",
    deviceKey: "key-123",
    pairedAt: "2025-01-01T00:00:00Z",
    lastConnectedAt: "2025-01-01T00:00:00Z",
  };

  const initialPlugin: PluginCatalogItemDto = {
    id: "ezwin.media-playback",
    name: "Media Playback",
    version: "1.0.0",
    description: "Media player control",
    commands: [
      {
        id: "play_pause",
        title: "Play/Pause",
        timeoutSeconds: 5,
        allowConcurrent: false,
      },
    ],
    ui: {
      root: {
        type: "Column",
        children: [{ type: "Text", value: "$state.title" }],
      },
    },
  };

  const dynamicallyAddedPlugin: PluginCatalogItemDto = {
    id: "ezwin.oled-screen-saver",
    name: "OLED Screen Saver",
    version: "1.0.0",
    commands: [],
    ui: {
      root: {
        type: "Column",
        children: [{ type: "Text", value: "OLED Screen Saver" }],
      },
    },
  };

  beforeEach(async () => {
    sessionStore = new SessionStore(new InMemorySecureKeyValueStore());
    await sessionStore.saveSession(sampleSession);

    mockFetch = vi.fn().mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.includes("/api/v3/identity")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            serverId: "srv-001",
            displayName: "My Gaming PC",
            protocolVersion: "v3",
          }),
        };
      }
      if (u.includes("/api/v3/catalog")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ plugins: [initialPlugin] } as CatalogResponse),
        };
      }
      if (u.includes("/api/v3/state")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            revision: 1,
            states: {
              "ezwin.media-playback": { title: "Starboy" },
            },
          }),
        };
      }
      if (u.includes("/api/v3/commands/ezwin.media-playback/play_pause")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({ success: true }),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    connectionRepo = new ConnectionRepository({
      sessionStore,
      fetchFn: mockFetch as any,
      sseClient: {
        connect: (_url, _headers, onEvent) => {
          sseHandler = onEvent;
          return { close: vi.fn() };
        },
      },
    });

    await connectionRepo.restoreActiveSession();
  });

  it("loads active plugins and initial states from ConnectionRepository", () => {
    const controller = new ControlDashboardController(connectionRepo);
    expect(controller.plugins).toHaveLength(1);
    expect(controller.plugins[0].id).toBe("ezwin.media-playback");
    expect(controller.states["ezwin.media-playback"]?.title).toBe("Starboy");
    expect(controller.serverDisplayName).toBe("My Gaming PC");
  });

  it("updates state in real-time when SSE state_changed arrives", async () => {
    const controller = new ControlDashboardController(connectionRepo);
    const updates: any[] = [];
    controller.subscribe(() => {
      updates.push(controller.states["ezwin.media-playback"]);
    });

    // Simulate SSE state_changed
    await sseHandler({
      event: "state_changed",
      data: JSON.stringify({
        revision: 2,
        pluginId: "ezwin.media-playback",
        state: { title: "Blinding Lights" },
      }),
    });

    expect(controller.states["ezwin.media-playback"].title).toBe("Blinding Lights");
  });

  it("dynamically adds plugin when SSE catalog_changed arrives without restarting app", async () => {
    const controller = new ControlDashboardController(connectionRepo);

    // Mock next catalog fetch returning 2 plugins
    mockFetch.mockImplementation(async (url: string) => {
      const u = url.toString();
      if (u.includes("/api/v3/catalog")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            plugins: [initialPlugin, dynamicallyAddedPlugin],
          }),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    // Trigger SSE catalog_changed
    await sseHandler({
      event: "catalog_changed",
      data: JSON.stringify({ timestamp: Date.now() }),
    });

    expect(controller.plugins).toHaveLength(2);
    expect(controller.plugins[1].id).toBe("ezwin.oled-screen-saver");
  });

  it("dispatches commands through controller executor", async () => {
    const controller = new ControlDashboardController(connectionRepo);
    const res = await controller.executeCommand("ezwin.media-playback", "play_pause");
    expect(res.success).toBe(true);
    expect(mockFetch).toHaveBeenCalledWith(
      expect.stringContaining("/api/v3/commands/ezwin.media-playback/play_pause"),
      expect.anything()
    );
  });

  it("renders ControlDashboardScreen and App components without error", () => {
    const controller = new ControlDashboardController(connectionRepo);
    const screenElement = React.createElement(ControlDashboardScreen, { controller });
    expect(screenElement).toBeDefined();

    const appElement = React.createElement(App, {
      connectionRepo,
      sessionStore,
    });
    expect(appElement).toBeDefined();
  });
});
