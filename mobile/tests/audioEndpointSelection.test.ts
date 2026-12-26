import { describe, expect, it, vi } from "vitest";
import type { CatalogResponse } from "../src/api/protocol";
import { DeclarativeUiEngine, SelectElementModel } from "../src/renderer/declarativeUiEngine";
import { ControlDashboardController } from "../src/screens/ControlDashboardController";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { SessionStore, type PairedSession } from "../src/storage/sessionStore";
import { InMemorySecureKeyValueStore } from "./memorySecureStore";

const session: PairedSession = {
  serverId: "office-host", serverDisplayName: "Office PC", hostUrl: "http://192.168.1.50:8080",
  deviceId: "phone", deviceKey: "fixture-token", pairedAt: "", lastConnectedAt: "",
};

describe("Host-declared audio controls", () => {
  it.each([
    { direction: "input", old: "desktop-mic", next: "headset-mic", label: "Headset microphone" },
    { direction: "output", old: "speakers", next: "headphones", label: "Headphones" },
  ])("keeps the confirmed $direction selected until an authoritative update", async (device) => {
    // Network fixture: representative v3 declaration, not a copy of an installed plugin.
    const pluginId = "example.sound";
    const action = `set_default_${device.direction}`;
    const catalog: CatalogResponse = { plugins: [{
      id: pluginId, name: "External sound controls", version: "1", commands: [],
      ui: { root: {
        type: "Select", field: "endpointId", value: "$state.current", optionsBinding: "$state.endpoints",
        command: action,
      } },
    }] };
    const endpoints = [{ id: device.old, name: "Desktop" }, { id: device.next, name: device.label }];
    const snapshot = { revision: 4, states: { [pluginId]: { current: device.old, endpoints } } };
    const requests: unknown[] = [];
    let result = { success: false, message: "音频设备不可用" };
    const showError: string[] = [];
    let stream!: ReadableStreamDefaultController<Uint8Array>;
    const body = new ReadableStream<Uint8Array>({ start(controller) { stream = controller; } });
    const repo = new ConnectionRepository({
      sessionStore: new SessionStore(new InMemorySecureKeyValueStore()),
      fetchFn: async (url, init) => {
        const { pathname } = new URL(String(url));
        switch (pathname) {
          case "/api/v3/identity": return Response.json({ serverId: session.serverId, displayName: "Office PC", protocolVersion: "v3" });
          case "/api/v3/catalog": return Response.json(catalog);
          case "/api/v3/state": return Response.json(snapshot);
          case "/api/v3/events": return new Response(body);
          default:
            requests.push({ path: pathname, method: init?.method,
              authorization: new Headers(init?.headers).get("Authorization"), body: init?.body && JSON.parse(String(init.body)) });
            return Response.json(result);
        }
      },
    });
    const dashboard = new ControlDashboardController(repo);
    vi.useFakeTimers();
    try {
      await repo.connectWithSession(session);
      const descriptor = dashboard.plugins[0];
      const select = new DeclarativeUiEngine().buildElement(
        descriptor.ui!.root!, descriptor.id, dashboard.states[descriptor.id],
        dashboard.executeCommand.bind(dashboard), dashboard.hostUrl, (message) => showError.push(message),
      ) as SelectElementModel;
      const unsubscribe = dashboard.subscribe(() => {
        select.updateState(dashboard.states[descriptor.id]);
      });
      try {
        expect(select.options).toContainEqual({ value: device.next, label: device.label });
        expect(select.selectedValue).toBe(device.old);
        const denied = select.select(device.next);
        expect(select.selectedValue).toBe(device.old);
        await denied;
        expect(showError).toEqual(["音频设备不可用"]);
        expect(select.selectedValue).toBe(device.old);
        result = { success: true, message: "" };
        await select.select(device.next);
        const command = {
          path: `/api/v3/commands/example.sound/set_default_${device.direction}`, method: "POST",
          authorization: "Bearer fixture-token", body: { endpointId: device.next },
        };
        expect(requests).toEqual([command, command]);
        expect(select.selectedValue).toBe(device.old);
        const event = { revision: 5, pluginId, state: { current: device.next, endpoints } };
        stream.enqueue(new TextEncoder().encode(`event: state_changed\ndata: ${JSON.stringify(event)}\n\n`));
        await vi.advanceTimersByTimeAsync(0);
        expect(select.selectedValue).toBe(device.next);
      } finally {
        unsubscribe();
      }
    } finally {
      dashboard.destroy();
      repo.destroy();
      stream.close();
      vi.useRealTimers();
    }
  });
});
