import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { connectionHarness, identity, issued, pc, type ConnectionHarness } from "./connectionHarness";

let h: ConnectionHarness;
const relocated = "http://192.168.1.66:8080";

const saved = {
  serverId: issued.serverId, deviceId: issued.deviceId, deviceKey: issued.deviceKey,
  serverDisplayName: "Office PC", hostUrl: pc, pairedAt: "", lastConnectedAt: "",
};
beforeEach(async () => {
  vi.useFakeTimers();
  h = await connectionHarness();
});

afterEach(() => {
  h.dispose();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

it("NET-09/10: manual LAN authority works without React Native URL accessors; unsafe inputs stay offline", async () => {
  vi.stubGlobal("URL", class {
    get hostname(): never { throw new Error("URL.hostname is not implemented"); }
    get port(): never { throw new Error("URL.port is not implemented"); }
  });
  h.pairable();
  for (const untrusted of ["8.8.8.8", "http://192.168.1.50@example.com"]) {
    h.controller.setManualHost(untrusted);
    await h.controller.startPairing();
    expect(h.controller.errorMessage).toBeTruthy();
    expect(h.requests).toEqual([]);
  }

  h.controller.setManualHost(" 192.168.1.50 ");
  await h.controller.startPairing();
  expect(h.requests.map(({ host, path }) => [host, path])).toEqual([[pc, "identity"], [pc, "pairing/request"]]);
  expect(h.controller.isPairingDialogVisible).toBe(true);
});

it("NET-04/08/11: only HTTP-verified, compatible PCs appear, using the authoritative identity", async () => {
  h.respond(pc, "identity", () => identity());
  h.respond("http://192.168.1.51:8080", "identity", () => identity("legacy-pc", "v2"));
  h.controller.startDiscovery();
  h.scan().announce("Untrusted broadcast name", "pc.local.", {
    addresses: ["127.0.0.1", "169.254.0.5", "fe80::1%wlan0", "192.168.1.50"],
    txt: { server_id: "untrusted-broadcast-id" },
  });
  h.scan().announce("Legacy PC", "192.168.1.51");
  h.scan().announce("No identity here", "192.168.1.52");
  await vi.advanceTimersByTimeAsync(0);

  expect(h.controller.discoveredServers).toMatchObject([
    { serverId: "office-pc", displayName: "Office PC", hostUrl: pc },
  ]);
  expect(h.controller.discoveryMessage).toEqual(expect.stringMatching(/协议版本不兼容.*更新/));
});

it("NET-08/12: multiple interfaces for one verified PC produce one row until the last interface is removed", async () => {
  h.respond(pc, "identity", () => identity());
  h.respond(relocated, "identity", () => identity());
  h.controller.startDiscovery();
  h.scan().announce("Ethernet instance", "192.168.1.50");
  h.scan().announce("Wi-Fi instance", "192.168.1.66");
  await vi.advanceTimersByTimeAsync(0);
  expect(h.controller.discoveredServers.map(({ serverId }) => serverId)).toEqual(["office-pc"]);

  h.scan().callback("remove")("Wi-Fi instance");
  expect(h.controller.discoveredServers.map(({ hostUrl }) => hostUrl)).toEqual([pc]);
  h.scan().callback("remove")("Ethernet instance");
  expect(h.controller.discoveredServers).toEqual([]);
});

it.each(["stop", "refresh", "service lost"])("NET-15: %s ignores a superseded result already in flight", async (action) => {
  const stale = Promise.withResolvers<Response>();
  h.respond(pc, "identity", () => stale.promise);
  h.respond(relocated, "identity", () => identity("new-pc"));
  h.controller.startDiscovery();
  const oldScan = h.scan();
  const lateCallback = oldScan.callback("resolved");
  oldScan.announce("Old instance", "192.168.1.50");
  const probe = h.requests.find(({ host }) => host === pc);
  expect(probe).toBeDefined();

  if (action === "stop") h.controller.stopDiscovery();
  else if (action === "refresh") h.controller.startDiscovery();
  else oldScan.callback("remove")("Old instance");
  expect(probe?.signal?.aborted).toBe(true);
  if (action !== "stop") h.scan().announce("New instance", "192.168.1.66");
  if (action !== "service lost") lateCallback({ name: "Already dispatched", host: "192.168.1.50", port: 8080 });
  stale.resolve(identity());
  await vi.advanceTimersByTimeAsync(0);

  expect(h.requests.filter(({ host }) => host === pc)).toHaveLength(1);
  expect(h.controller.discoveredServers.map(({ serverId }) => serverId)).toEqual(action === "stop" ? [] : ["new-pc"]);
});

it.each(["deadline", "native failure"])("NET-06/07: %s releases the native scan and leaves manual pairing usable", async (ending) => {
  h.pairable();
  h.controller.startDiscovery();
  const scanning = h.scan();
  expect(h.controller.isScanning).toBe(true);
  expect(scanning.scan).toHaveBeenCalledWith("ezwincommand", "tcp", "local.");

  if (ending === "deadline") await vi.advanceTimersByTimeAsync(9000);
  else {
    scanning.callback("error")(new Error("Wi-Fi lost"));
    expect(h.controller.discoveryMessage).toEqual(expect.stringMatching(/手动输入/));
  }
  expect(h.controller.isScanning).toBe(false);
  expect(scanning.stop).toHaveBeenCalledTimes(1);
  await h.controller.startPairing(pc);
  expect(h.controller.isPairingDialogVisible).toBe(true);
});

it("NET-08/12/15: selecting a discovered address only uses saved credentials after verifying identity again", async () => {
  h.pairable();
  h.control();
  await h.store.saveSession(saved);
  h.controller.startDiscovery();
  h.scan().announce("Office instance", "192.168.1.50");
  await vi.advanceTimersByTimeAsync(0);
  const [selected] = h.controller.discoveredServers;
  expect(selected?.serverId).toBe("office-pc");

  h.respond(pc, "identity", () => identity("replacement-pc"));
  await h.controller.handleSelectDiscoveredServer(selected);
  expect(h.controller.errorMessage).toEqual(expect.stringMatching(/身份已变化/));
  expect(h.controller.isPairingDialogVisible).toBe(false);
  expect(h.requests.map(({ path }) => path)).toEqual(["identity", "identity"]);

  h.respond(pc, "identity", () => identity());
  await h.controller.handleSelectDiscoveredServer(selected);
  expect(h.repo.getState().status).toBe("connected");
  expect(h.controller.isPairingDialogVisible).toBe(false);
  expect(h.requests.some(({ path }) => path.startsWith("pairing/"))).toBe(false);
});

it("NET-12/13/14: a verified address change recovers the saved session without re-pairing", async () => {
  await h.store.saveSession(saved);
  h.respond(pc, "identity", () => { throw new Error("Address no longer reachable"); });
  await h.repo.restoreActiveSession();
  expect(h.repo.getState().status).toBe("reconnecting");
  expect((await h.store.getActiveSession())?.hostUrl).toBe(pc);
  expect(h.requests.filter(({ authorization }) => authorization !== null)).toEqual([]);

  h.respond(relocated, "identity", () => identity());
  h.control(relocated);
  h.controller.startDiscovery();
  h.scan().announce("Same PC at its new address", "192.168.1.66");
  await vi.advanceTimersByTimeAsync(0);

  expect(h.repo.getState()).toMatchObject({ status: "connected", session: { hostUrl: relocated }, revision: 7 });
  expect(h.controller.isPairingDialogVisible).toBe(false);
  expect(await h.store.getActiveSession()).toMatchObject({ serverId: "office-pc", hostUrl: relocated, deviceKey: "test-credential" });
  expect(h.requests.filter(({ authorization }) => authorization !== null)).toMatchObject([
    { host: relocated, path: "catalog", authorization: "Bearer test-credential" },
    { host: relocated, path: "state", authorization: "Bearer test-credential" },
  ]);
  expect(h.requests.some(({ path }) => path.startsWith("pairing/"))).toBe(false);
});
