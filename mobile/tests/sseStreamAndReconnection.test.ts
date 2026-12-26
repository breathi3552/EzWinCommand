import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from "vitest";
import { XhrSseClient, type SseEvent } from "../src/api/sseClient";
import { ControlDashboardController } from "../src/screens/ControlDashboardController";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { SessionStore, type PairedSession } from "../src/storage/sessionStore";
import { InMemorySecureKeyValueStore } from "./memorySecureStore";

// Simulates React Native's cumulative XHR responseText, not the client's SSE parser.
const streams: NativeStream[] = [];
class NativeStream {
  url = "";
  status = 200;
  statusText = "";
  readyState = 0;
  responseText = "";
  headers = new Headers();
  onreadystatechange: (() => void) | null = null;
  onprogress: (() => void) | null = null;
  onerror: (() => void) | null = null;
  aborted = false;

  open(_method: string, url: string) { this.url = url; }
  setRequestHeader(name: string, value: string) { this.headers.set(name, value); }
  send() { streams.push(this); }
  abort() { this.aborted = true; }

  chunk(text: string) {
    this.responseText += text;
    this.readyState = 3;
    this.onprogress?.();
    this.onreadystatechange?.();
  }

  end(status = 200) {
    this.status = status;
    this.readyState = 4;
    this.onreadystatechange?.();
  }

  event(kind: string, payload: unknown) {
    this.chunk(`event: ${kind}\ndata: ${JSON.stringify(payload)}\n\n`);
  }

  volume(revision: number, volume: number) {
    this.event("state_changed", { revision, pluginId: "sound", state: { volume } });
  }
}

const pc: PairedSession = {
  serverId: "office", serverDisplayName: "Office PC", hostUrl: "http://192.168.1.50:8080",
  deviceId: "phone", deviceKey: "fixture-token", pairedAt: "", lastConnectedAt: "",
};
const other: PairedSession = {
  ...pc, serverId: "studio", serverDisplayName: "Studio PC", hostUrl: "http://192.168.1.51:8080",
};
const snapshot = (revision: number, volume: number) => ({ revision, states: { sound: { volume } } });
const identity = (session: PairedSession) => Response.json({
  serverId: session.serverId, displayName: session.serverDisplayName, protocolVersion: "v3",
});

type HttpReply = (url: URL, init: RequestInit | undefined) => Response | Promise<Response> | undefined;
function control(reply?: HttpReply) {
  const store = new SessionStore(new InMemorySecureKeyValueStore());
  const repo = new ConnectionRepository({
    sessionStore: store,
    fetchFn: async (input, init) => {
      const url = new URL(String(input));
      const override = reply?.(url, init);
      if (override !== undefined) return override;
      const host = url.origin === other.hostUrl ? other : pc;
      switch (url.pathname) {
        case "/api/v3/identity": return identity(host);
        case "/api/v3/state": return Response.json(host === pc ? snapshot(4, 35) : snapshot(8, 70));
        case "/api/v3/catalog": return Response.json({ plugins: [] });
        default: throw new Error(`Unexpected request: ${url}`);
      }
    },
  });
  const dashboard = new ControlDashboardController(repo);
  onTestFinished(() => { dashboard.destroy(); repo.destroy(); });
  return { store, repo, dashboard };
}

beforeEach(() => {
  streams.length = 0;
  vi.stubGlobal("XMLHttpRequest", NativeStream);
  vi.useFakeTimers();
});

afterEach(() => {
  vi.clearAllTimers();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("SSE transport", () => {
  it("assembles split frames with mixed delimiters, preserving data and ignoring heartbeats", () => {
    const events: SseEvent[] = [];
    const fail = vi.fn();
    const connection = new XhrSseClient().connect(`${pc.hostUrl}/api/v3/events`, {}, (event) => {
      events.push(event);
    }, fail);
    onTestFinished(() => connection.close());
    const [wire] = streams;
    wire.chunk(": heartbeat\r\n\r\nid: 19\r\nevent: status\r\ndata:  start");
    wire.chunk(" of line\r");
    expect(events).toEqual([]);
    wire.chunk("\ndata:second line\n\ndata:next\r\r");
    expect(events).toEqual([
      { id: "19", event: "status", data: " start of line\nsecond line" }, { data: "next" },
    ]);
    wire.end();
    expect(fail.mock.calls).toEqual([[expect.any(Error)]]);
  });

  it("resumes a long-running native stream from the last delivered event without a disconnect", () => {
    const events: SseEvent[] = [];
    const fail = vi.fn();
    const connection = new XhrSseClient().connect(`${pc.hostUrl}/api/v3/events?since=4`,
      { Authorization: "Bearer fixture-token" }, (event) => { events.push(event); }, fail);
    onTestFinished(() => connection.close());
    streams[0].chunk("id: 5\ndata:before\n\n");
    streams[0].chunk(`: ${"x".repeat(512 * 1024)}\n\n`);
    expect(streams[0].aborted).toBe(true);
    const [, replacement] = streams;
    expect(replacement?.url).toBe(`${pc.hostUrl}/api/v3/events?since=5`);
    expect(replacement.headers.get("Last-Event-ID")).toBe("5");
    expect(replacement.headers.get("Authorization")).toBe("Bearer fixture-token");
    replacement.chunk("id: 6\ndata:after\n\n");
    expect(events).toEqual([{ id: "5", data: "before" }, { id: "6", data: "after" }]);
    expect(fail.mock.calls).toEqual([]);
  });
});

describe("remote control session recovery", () => {
  it("backs off after a dropped stream, retains its last state and starts a fresh revision baseline on recovery", async () => {
    vi.setSystemTime(0);
    const retries: number[] = [];
    let offline = false;
    let current = snapshot(4, 35);
    const { repo, dashboard } = control(({ pathname }) => {
      if (pathname === "/api/v3/identity" && offline) {
        retries.push(Date.now());
        throw new Error("OFFLINE");
      }
      if (pathname === "/api/v3/state") return Response.json(current);
    });
    await repo.connectWithSession(pc);
    streams[0].volume(5, 50);
    offline = true;
    streams[0].end();
    expect(dashboard).toMatchObject({ status: "reconnecting", ...snapshot(5, 50) });
    for (let i = 0; i < 6; i++) await vi.advanceTimersToNextTimerAsync();
    expect(retries).toHaveLength(6);
    const delays = retries.map((time, i) => time - (retries[i - 1] ?? 0));
    expect(delays[0]).toBeGreaterThan(0);
    expect(delays[1]).toBeGreaterThan(delays[0]);
    expect(delays.slice(1).every((delay, i) => delay >= delays[i])).toBe(true);
    expect(delays[5]).toBe(delays[4]);
    expect(dashboard).toMatchObject(snapshot(5, 50));

    offline = false;
    current = snapshot(12, 60);
    await vi.advanceTimersToNextTimerAsync();
    expect(dashboard).toMatchObject({ status: "connected", ...snapshot(12, 60) });
    streams[1].volume(5, 15);
    expect(dashboard).toMatchObject(snapshot(12, 60));
    streams[1].volume(13, 70);
    expect(dashboard).toMatchObject(snapshot(13, 70));

    current = snapshot(16, 75);
    streams[1].volume(16, 25);
    await vi.advanceTimersByTimeAsync(0);
    expect(dashboard).toMatchObject(snapshot(16, 75));

    streams[2].end();
    await vi.advanceTimersByTimeAsync(delays[0] - 1);
    expect(streams).toHaveLength(3);
    await vi.advanceTimersByTimeAsync(1);
    expect(dashboard.status).toBe("connected");
    expect(streams).toHaveLength(4);
  });

  it("keeps a newer stream baseline when a pre-restart refresh response arrives last", async () => {
    const oldSnapshot = Promise.withResolvers<Response>();
    let refreshing = false;
    const { repo, dashboard } = control(({ pathname }) =>
      refreshing && pathname === "/api/v3/state" ? oldSnapshot.promise : undefined,
    );
    await repo.connectWithSession(pc);
    refreshing = true;
    const refresh = dashboard.refreshAll();
    expect(dashboard.isRefreshing).toBe(true);
    streams[0].event("state.snapshot", snapshot(1, 55));
    expect(dashboard).toMatchObject(snapshot(1, 55));
    streams[0].volume(2, 80);
    oldSnapshot.resolve(Response.json(snapshot(21, 15)));
    await refresh;
    expect(dashboard).toMatchObject({ isRefreshing: false, ...snapshot(2, 80) });
  });

  it("retains the last state on a failed manual refresh and lets the user try again", async () => {
    let reply = Response.json(snapshot(4, 35));
    const { repo, dashboard } = control(({ pathname }) => pathname === "/api/v3/state" ? reply : undefined);
    await repo.connectWithSession(pc);
    reply = Response.json({ message: "服务暂时不可用" }, { status: 503 });
    await dashboard.refreshAll();
    expect(dashboard).toMatchObject({ isRefreshing: false, errorMessage: expect.any(String), ...snapshot(4, 35) });

    reply = Response.json(snapshot(6, 55));
    await dashboard.refreshAll();
    expect(dashboard).toMatchObject({ isRefreshing: false, errorMessage: null, ...snapshot(6, 55) });
  });

  it("never sends old PC credentials after an identity probe outlives a switch", async () => {
    const delayed = Promise.withResolvers<Response>();
    const oldRequests: string[] = [];
    const { repo, dashboard, store } = control((url) => {
      if (url.origin !== pc.hostUrl) return;
      if (url.pathname === "/api/v3/identity") return delayed.promise;
      oldRequests.push(url.pathname);
    });
    const connecting = repo.connectWithSession(pc);
    await repo.connectWithSession(other);
    delayed.resolve(identity(pc));
    await connecting;
    expect(dashboard).toMatchObject({ serverDisplayName: "Studio PC", ...snapshot(8, 70) });
    expect((await store.getActiveSession())?.serverId).toBe("studio");
    expect(oldRequests).toEqual([]);
  });

  it("closes stale streams across background, PC switch and manual exit", async () => {
    const { repo, dashboard, store } = control();
    await repo.connectWithSession(pc);
    streams[0].volume(5, 50);
    await repo.setBackgrounded(true);
    expect(streams[0].aborted).toBe(true);
    streams[0].volume(6, 30);
    await vi.advanceTimersByTimeAsync(15000);
    expect(streams).toHaveLength(1);
    expect(dashboard).toMatchObject(snapshot(5, 50));
    await repo.setBackgrounded(false);
    expect(dashboard).toMatchObject({ status: "connected", ...snapshot(4, 35) });
    streams[1].volume(5, 55);
    expect(dashboard).toMatchObject(snapshot(5, 55));
    await repo.connectWithSession(other);
    expect(streams[1].aborted).toBe(true);
    streams[1].volume(9, 10);
    expect(dashboard).toMatchObject({ serverDisplayName: "Studio PC", ...snapshot(8, 70) });
    streams[2].volume(9, 75);
    expect(dashboard).toMatchObject({ serverDisplayName: "Studio PC", ...snapshot(9, 75) });

    dashboard.disconnect();
    expect(streams[2].aborted).toBe(true);
    streams[2].end();
    await vi.advanceTimersByTimeAsync(15000);
    await repo.restoreActiveSession();
    expect(dashboard.status).toBe("idle");
    expect(streams).toHaveLength(3);
    expect((await store.getSession("studio"))?.deviceId).toBe(pc.deviceId);
  });
});

describe("authorization loss", () => {
  it.each([
    { probe: "same PC", status: 401, retained: false },
    { probe: "different PC", status: 403, retained: true },
    { probe: "unreachable PC", status: 401, retained: true },
  ])("rechecks identity after a denied stream: $probe", async ({ probe, status, retained }) => {
    const probes: Array<string | null> = [];
    let denied = false;
    const { repo, dashboard, store } = control(({ pathname }, init) => {
      if (!denied || pathname !== "/api/v3/identity") return;
      probes.push(new Headers(init?.headers).get("Authorization"));
      if (probe === "different PC") return identity(other);
      if (probe === "unreachable PC") throw new Error("OFFLINE");
      return identity(pc);
    });
    await repo.connectWithSession(pc);
    denied = true;
    streams[0].end(status);
    await vi.advanceTimersByTimeAsync(0);
    expect(probes).toEqual([null]);
    expect(streams[0].aborted).toBe(true);
    expect(dashboard.status).toBe(retained ? "reconnecting" : "terminated");
    expect(dashboard.errorMessage).toMatch(retained ? /已保留原配对/ : /访问授权已被电脑端移除/);
    expect((await store.getSession(pc.serverId))?.deviceId ?? null).toBe(retained ? pc.deviceId : null);
  });

  it("terminates this device, not another device, and prevents commands or reconnect until exit", async () => {
    const requests: string[] = [];
    const { repo, dashboard, store } = control(({ pathname }) => {
      if (pathname === "/api/v3/commands/sound/refresh") {
        requests.push(pathname);
        return Response.json({ success: true });
      }
    });
    await repo.connectWithSession(pc);
    streams[0].event("device.revoked", { deviceId: "tablet" });
    await vi.advanceTimersByTimeAsync(0);
    await expect(dashboard.executeCommand("sound", "refresh")).resolves.toEqual({ success: true });
    streams[0].event("device.revoked", { deviceId: pc.deviceId });
    await vi.advanceTimersByTimeAsync(0);
    expect(dashboard).toMatchObject({ status: "terminated", serverDisplayName: "Office PC", states: {} });
    expect(await store.getSession("office")).toBeNull();
    expect(streams[0].aborted).toBe(true);
    await expect(dashboard.executeCommand("sound", "refresh")).rejects.toThrow();
    await vi.advanceTimersByTimeAsync(30000);
    expect(requests).toEqual(["/api/v3/commands/sound/refresh"]);
    expect(streams).toHaveLength(1);
    dashboard.handleAcknowledgeTerminated();
    expect(dashboard.status).toBe("idle");
  });

  it("manages other devices with this phone's authorization and only clears the pair on self-revocation", async () => {
    const requests: unknown[] = [];
    const { repo, dashboard, store } = control(({ pathname }, init) => {
      if (!pathname.startsWith("/api/v3/devices/")) return;
      requests.push([pathname, init?.method, new Headers(init?.headers).get("Authorization"), init?.body]);
      return init?.method === "DELETE" ? new Response(null, { status: 204 }) : Response.json({ deviceId: "tablet", deviceName: "Office tablet" });
    });
    await repo.connectWithSession(pc);
    await repo.renameDevice("tablet", "Office tablet");
    await repo.revokeDevice("tablet");
    expect(dashboard.status).toBe("connected");
    expect((await store.getActiveSession())?.deviceId).toBe(pc.deviceId);
    await repo.revokeDevice(pc.deviceId);
    expect(dashboard.status).toBe("idle");
    expect(await store.getSession("office")).toBeNull();
    expect(requests).toEqual([
      ["/api/v3/devices/tablet", "PUT", "Bearer fixture-token", '{"deviceName":"Office tablet"}'],
      ["/api/v3/devices/tablet", "DELETE", "Bearer fixture-token", undefined],
      ["/api/v3/devices/phone", "DELETE", "Bearer fixture-token", undefined],
    ]);
  });
});
