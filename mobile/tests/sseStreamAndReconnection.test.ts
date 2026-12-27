import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from "vitest";
import { XhrSseClient, type SseEvent } from "../src/api/sseClient";
import type {
  ButtonElementModel, ColumnElementModel, InputElementModel, RowElementModel, SectionElementModel,
  SelectElementModel, SwitchElementModel, TextElementModel,
} from "../src/renderer/declarativeUiEngine";
import type { UiNode } from "../src/renderer/uiNodes";
import { ControlDashboardController } from "../src/screens/ControlDashboardController";
import { DeviceManagementController } from "../src/screens/DeviceManagementController";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { SessionStore, type PairedSession } from "../src/storage/sessionStore";
import { InMemorySecureKeyValueStore } from "./memorySecureStore";
import esports from "../../tests/contracts/ParameterlessCommand.json";
import form from "../../tests/contracts/FormCommand.json";
import change from "../../tests/contracts/StateChanged.json";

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
function control(reply?: HttpReply, secureStore = new InMemorySecureKeyValueStore()) {
  const store = new SessionStore(secureStore);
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
  const closeCards = dashboard.openCards();
  onTestFinished(() => { dashboard.destroy(); repo.destroy(); });
  return { store, repo, dashboard, closeCards };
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

it("WireContract_ParameterlessCommand executes esports without JSON null and displays Host state", async () => {
  const { plugin, initial, request, configured, running } = esports;
  const requests: unknown[] = [];
  const { repo, dashboard } = control(({ pathname }, init) => {
    if (pathname === "/api/v3/catalog") return Response.json({ plugins: [plugin] });
    if (pathname === "/api/v3/state") return Response.json({ revision: 4, states: { [plugin.id]: initial } });
    if (pathname !== request.path) return;
    requests.push({ path: pathname, method: init?.method, body: init?.body });
    return Response.json(configured);
  });
  await repo.connectWithSession(pc);
  const card = dashboard.cards[0].model as ColumnElementModel;
  const [actions, status] = card.children as [RowElementModel, TextElementModel];
  const [enter] = actions.children as [ButtonElementModel];

  expect(status.resolvedText).toBe(initial.statusText);
  const result = await enter.execute();
  expect(dashboard.errorMessage).toBeNull();
  expect(result).toMatchObject({ success: true });
  expect(requests).toEqual([{ ...request, body: undefined }]);
  expect(status.resolvedText).toBe(initial.statusText);
  streams[0].event(change.event, { revision: 5, pluginId: plugin.id, state: running });
  expect(status.resolvedText).toBe(running.statusText);
});

it("WireContract_FormCommand combines the input with the declared fixed count", async () => {
  const requests: unknown[] = [];
  const { repo, dashboard } = control(({ pathname }, init) => {
    if (pathname === "/api/v3/catalog") return Response.json({ plugins: [form.plugin] });
    if (pathname !== form.request.path) return;
    requests.push({ path: pathname, method: init?.method, body: JSON.parse(String(init?.body)) });
    return Response.json(form.response);
  });
  await repo.connectWithSession(pc);
  const [, input, send] = (dashboard.cards[0].model as SectionElementModel).children as
    [TextElementModel, InputElementModel, ButtonElementModel];
  input.currentText = form.input;
  expect(await send.execute()).toMatchObject(form.response);
  expect(requests).toEqual([form.request]);
});

it("WireContract_StateChanged updates the bound text from the Host event", async () => {
  const { repo, dashboard } = control(({ pathname }) => {
    if (pathname === "/api/v3/catalog") return Response.json({ plugins: [form.plugin] });
    if (pathname === "/api/v3/state") return Response.json({
      revision: 4, states: { [form.plugin.id]: { status: "ready" } },
    });
  });
  await repo.connectWithSession(pc);
  const text = (dashboard.cards[0].model as SectionElementModel).children[0] as TextElementModel;
  expect(text.resolvedText).toBe("ready");
  streams[0].event(change.event, change.data);
  expect(text.resolvedText).toBe("updated");
});

it("submits dashboard drafts with current Host defaults until the page closes", async () => {
  const id = "example.profile";
  const root: UiNode = { type: "Column", children: [
    { type: "Row", children: [
      { type: "Input", field: "note", defaultValue: "$state.note" },
      { type: "Input", field: "limit", inputType: "number", defaultValue: "$state.limit" },
      { type: "Select", field: "output", value: "$state.output", optionsBinding: "$state.devices" },
      { type: "Switch", field: "auto", value: "$state.auto" },
    ] },
    { type: "Button", command: "save" },
  ] };
  let name = "Profile";
  const devices = [{ id: "speaker", name: "Speakers" }, { id: "phones", name: "Headphones" }];
  const initial = { note: "PC default", limit: 0, output: "speaker", auto: true, devices };
  const requests: unknown[] = [];
  const { repo, dashboard, closeCards } = control(({ pathname }, init) => {
    if (pathname === "/api/v3/catalog") return Response.json({ plugins: [{ id, name, ui: { root } }] });
    if (pathname === "/api/v3/state") return Response.json({ revision: 4, states: { [id]: initial } });
    if (pathname !== `/api/v3/commands/${id}/save`) return;
    requests.push(JSON.parse(String(init?.body)));
    return Response.json({ success: false, message: "无法保存设置" });
  });
  await repo.connectWithSession(pc);
  const controls = () => {
    const [fields, save] = (dashboard.cards[0].model as ColumnElementModel)
      .children as [RowElementModel, ButtonElementModel];
    const [note, , output, auto] = fields.children as [InputElementModel, InputElementModel, SelectElementModel, SwitchElementModel];
    return { note, output, auto, save };
  };
  const { note, output, auto } = controls();
  note.currentText = "";
  await output.select("phones");
  await auto.toggle(false);
  expect(requests).toEqual([]);

  streams[0].event("state.changed", { revision: 5, pluginId: id,
    state: { ...initial, note: "New PC default", limit: 2.5 } });
  name = "Renamed profile";
  await repo.refreshCatalog();
  expect(dashboard.cards[0].plugin.name).toBe(name);
  await controls().save.execute();
  expect(requests).toEqual([{ note: "", limit: 2.5, output: "phones", auto: false }]);
  expect(dashboard.errorMessage).toBe("无法保存设置");

  closeCards();
  onTestFinished(dashboard.openCards());
  await controls().save.execute();
  expect(requests[1]).toEqual({ note: "New PC default", limit: 2.5, output: "speaker", auto: true });
  expect(streams).toHaveLength(1);
});

it("stops outdated dashboard actions without surfacing results on the new card", async () => {
  const id = "example.controls";
  const path = `/api/v3/commands/${id}/run`;
  const firstReply = Promise.withResolvers<Response>();
  const requests: string[] = [];
  let available = true;
  let label = "Run";
  const { repo, dashboard, closeCards } = control(({ pathname, origin }) => {
    if (pathname === "/api/v3/catalog") return Response.json({ plugins: available ? [
      { id, ui: { root: { type: "Button", label, command: "run" } } },
    ] : [] });
    if (pathname !== path) return;
    requests.push(origin);
    return requests.length === 1 ? firstReply.promise : Response.json({ success: true });
  });
  const button = () => dashboard.cards[0].model as ButtonElementModel;
  await repo.connectWithSession(pc);

  await repo.setBackgrounded(true);
  expect(button().isEnabled).toBe(false);
  await button().execute();
  expect(requests).toEqual([]);
  await repo.setBackgrounded(false);

  const closed = button();
  const pending = closed.execute();
  expect(requests).toEqual([pc.hostUrl]);
  closeCards();
  let visibleLabel: string | undefined;
  onTestFinished(dashboard.openCards(() => {
    visibleLabel = (dashboard.cards[0]?.model as ButtonElementModel | undefined)?.label;
  }));
  firstReply.resolve(Response.json({ success: false, message: "旧控制页的失败结果" }));
  await pending;
  expect(dashboard.errorMessage).toBeNull();
  await closed.execute();
  expect(requests).toEqual([pc.hostUrl]);

  const removed = button();
  available = false;
  await repo.refreshCatalog();
  expect(visibleLabel).toBeUndefined();
  available = true;
  await repo.refreshCatalog();
  await removed.execute();

  const replaced = button();
  label = "Run again";
  await repo.refreshCatalog();
  expect(visibleLabel).toBe("Run again");
  await replaced.execute();

  const oldAuthorization = button();
  const backup = { ...pc, deviceId: "backup-phone", deviceKey: "fixture-backup" };
  await repo.connectWithSession(backup);
  await oldAuthorization.execute();

  const oldAddress = button();
  const moved = { ...backup, hostUrl: "http://192.168.1.52:8080" };
  await repo.connectWithSession(moved);
  await oldAddress.execute();
  await button().execute();
  expect(requests).toEqual([pc.hostUrl, moved.hostUrl]);

  const oldPc = button();
  await repo.connectWithSession(other);
  await oldPc.execute();
  await button().execute();
  expect(requests).toEqual([pc.hostUrl, moved.hostUrl, other.hostUrl]);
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
    expect(dashboard.status).toBe("reconnecting");
    expect(repo.getState()).toMatchObject(snapshot(5, 50));
    for (let i = 0; i < 6; i++) await vi.advanceTimersToNextTimerAsync();
    expect(retries).toHaveLength(6);
    const delays = retries.map((time, i) => time - (retries[i - 1] ?? 0));
    expect(delays[0]).toBeGreaterThan(0);
    expect(delays[1]).toBeGreaterThan(delays[0]);
    expect(delays.slice(1).every((delay, i) => delay >= delays[i])).toBe(true);
    expect(delays[5]).toBe(delays[4]);
    expect(repo.getState()).toMatchObject(snapshot(5, 50));

    offline = false;
    current = snapshot(12, 60);
    await vi.advanceTimersToNextTimerAsync();
    expect(repo.getState()).toMatchObject({ status: "connected", ...snapshot(12, 60) });
    streams[1].volume(5, 15);
    expect(repo.getState()).toMatchObject(snapshot(12, 60));
    streams[1].volume(13, 70);
    expect(repo.getState()).toMatchObject(snapshot(13, 70));

    current = snapshot(16, 75);
    streams[1].volume(16, 25);
    await vi.advanceTimersByTimeAsync(0);
    expect(repo.getState()).toMatchObject(snapshot(16, 75));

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
    expect(repo.getState()).toMatchObject(snapshot(1, 55));
    streams[0].volume(2, 80);
    oldSnapshot.resolve(Response.json(snapshot(21, 15)));
    await refresh;
    expect(dashboard.isRefreshing).toBe(false);
    expect(repo.getState()).toMatchObject(snapshot(2, 80));
  });

  it("retains the last state on a failed manual refresh and lets the user try again", async () => {
    const failed = Promise.withResolvers<Response>();
    let reply: Response | Promise<Response> = Response.json(snapshot(4, 35));
    const { repo, dashboard, closeCards } = control(({ pathname }) => pathname === "/api/v3/state" ? reply : undefined);
    await repo.connectWithSession(pc);
    reply = failed.promise;
    const refresh = dashboard.refreshAll();
    closeCards();
    onTestFinished(dashboard.openCards());
    expect(dashboard.isRefreshing).toBe(true);
    failed.resolve(Response.json({ message: "服务暂时不可用" }, { status: 503 }));
    await refresh;
    expect(dashboard).toMatchObject({ isRefreshing: false, errorMessage: expect.any(String) });
    expect(repo.getState()).toMatchObject(snapshot(4, 35));

    reply = Response.json(snapshot(6, 55));
    await dashboard.refreshAll();
    expect(dashboard).toMatchObject({ isRefreshing: false, errorMessage: null });
    expect(repo.getState()).toMatchObject(snapshot(6, 55));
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
    expect(dashboard.serverDisplayName).toBe("Studio PC");
    expect(repo.getState()).toMatchObject(snapshot(8, 70));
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
    expect(repo.getState()).toMatchObject(snapshot(5, 50));
    await repo.setBackgrounded(false);
    expect(repo.getState()).toMatchObject({ status: "connected", ...snapshot(4, 35) });
    streams[1].volume(5, 55);
    expect(repo.getState()).toMatchObject(snapshot(5, 55));
    await repo.connectWithSession(other);
    expect(streams[1].aborted).toBe(true);
    streams[1].volume(9, 10);
    expect(dashboard.serverDisplayName).toBe("Studio PC");
    expect(repo.getState()).toMatchObject(snapshot(8, 70));
    streams[2].volume(9, 75);
    expect(repo.getState()).toMatchObject(snapshot(9, 75));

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
    expect(dashboard.errorMessage).toMatch(retained ? /已保留原配对/ : /当前配对的访问授权已被撤销或已失效/);
    expect((await store.getSession(pc.serverId))?.deviceId ?? null).toBe(retained ? pc.deviceId : null);
  });

  it("terminates this device, not another device, and prevents commands or reconnect until exit", async () => {
    const requests: string[] = [];
    const { repo, dashboard, store } = control(({ pathname }) => {
      if (pathname === "/api/v3/catalog") return Response.json({ plugins: [{
        id: "sound", ui: { root: { type: "Button", command: "refresh" } },
      }] });
      if (pathname === "/api/v3/commands/sound/refresh") {
        requests.push(pathname);
        return Response.json({ success: true });
      }
    });
    await repo.connectWithSession(pc);
    const refresh = dashboard.cards[0].model as ButtonElementModel;
    streams[0].event("device.revoked", { deviceId: "tablet" });
    await vi.advanceTimersByTimeAsync(0);
    await expect(refresh.execute()).resolves.toEqual({ success: true });
    streams[0].event("device.revoked", { deviceId: pc.deviceId });
    await vi.advanceTimersByTimeAsync(0);
    expect(dashboard).toMatchObject({ status: "terminated", serverDisplayName: "Office PC" });
    expect(repo.getState().states).toEqual({});
    expect(await store.getSession("office")).toBeNull();
    expect(streams[0].aborted).toBe(true);
    await refresh.execute();
    await vi.advanceTimersByTimeAsync(30000);
    expect(requests).toEqual(["/api/v3/commands/sound/refresh"]);
    expect(streams).toHaveLength(1);
    dashboard.handleAcknowledgeTerminated();
    expect(dashboard.status).toBe("idle");
  });

  it("shows a termination cleanup failure instead of an earlier action error", async () => {
    const secureStore = new InMemorySecureKeyValueStore();
    const { repo, dashboard, store } = control(undefined, secureStore);
    await repo.connectWithSession(pc);
    dashboard.setErrorMessage("操作失败");
    vi.spyOn(secureStore, "setItemAsync").mockRejectedValueOnce(new Error("Keystore unavailable"));

    streams[0].event("device.revoked", { deviceId: pc.deviceId });
    await vi.advanceTimersByTimeAsync(0);

    expect(dashboard.status).toBe("terminated");
    expect(dashboard.errorMessage).toBe("当前配对的访问授权已被撤销或已失效；未能清除此配对在手机上的信息。");
    expect((await store.getSession(pc.serverId))?.deviceId).toBe(pc.deviceId);
  });

  it("targets same-named authorizations by device ID and only clears the local pair on self-revocation", async () => {
    const requests: unknown[] = [];
    const { repo, dashboard, store } = control(({ pathname }, init) => {
      if (pathname === "/api/v3/devices") {
        return Response.json({ devices: [
          { deviceId: "phone", deviceName: "Phone", isCurrent: true },
          { deviceId: "tablet", deviceName: "Phone", isCurrent: false },
        ] });
      }
      if (!pathname.startsWith("/api/v3/devices/")) return;
      requests.push([pathname, init?.method, new Headers(init?.headers).get("Authorization"), init?.body]);
      return init?.method === "DELETE" ? new Response(null, { status: 204 }) : Response.json({ deviceId: "tablet", deviceName: "Office tablet" });
    });
    const controller = new DeviceManagementController(repo);
    await repo.connectWithSession(pc);
    await store.saveSession(other);
    await store.setActiveServerId(pc.serverId);
    await controller.loadDevices();
    await controller.renameDevice("tablet", "Office tablet");
    expect(controller.pairedDevices.map(({ deviceId, deviceName }) => [deviceId, deviceName])).toEqual([
      ["phone", "Phone"], ["tablet", "Office tablet"],
    ]);
    await controller.revokeDeviceAuthorization("tablet");
    expect(controller.pairedDevices.map(({ deviceId }) => deviceId)).toEqual(["phone"]);
    expect(dashboard.status).toBe("connected");
    expect((await store.getActiveSession())?.deviceId).toBe(pc.deviceId);
    await controller.revokeDeviceAuthorization(pc.deviceId);
    expect(dashboard.status).toBe("idle");
    expect(await store.getSession("office")).toBeNull();
    expect((await store.getSession("studio"))?.deviceId).toBe(other.deviceId);
    expect(requests).toEqual([
      ["/api/v3/devices/tablet", "PUT", "Bearer fixture-token", '{"deviceName":"Office tablet"}'],
      ["/api/v3/devices/tablet", "DELETE", "Bearer fixture-token", undefined],
      ["/api/v3/devices/phone", "DELETE", "Bearer fixture-token", undefined],
    ]);
  });
});
