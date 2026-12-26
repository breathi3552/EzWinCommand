import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { connectionHarness, deviceName, issued, pairingId, pc, pendingPairing, type ConnectionHarness } from "./connectionHarness";

let h: ConnectionHarness;

beforeEach(async () => {
  vi.useFakeTimers();
  h = await connectionHarness();
  h.pairable();
  h.control();
});

afterEach(() => {
  h.dispose();
  vi.useRealTimers();
});

const finishInput = () => vi.advanceTimersByTimeAsync(0);

it("PAIR-04/06: only four ASCII digits submit, once, to the verified PC's pending request", async () => {
  const completed = Promise.withResolvers<Response>();
  const catalog = Promise.withResolvers<Response>();
  h.respond(pc, "catalog", () => catalog.promise);
  h.respond(pc, "pairing/complete", () => completed.promise);
  h.controller.setDeviceName(deviceName);
  await h.controller.startPairing(pc);
  const submissions = () => h.requests.filter(({ path }) => path === "pairing/complete");

  for (const [input, visible] of [["1", "1"], ["12a", "12"], ["123", "123"], ["１２３４", ""], ["١٢٣٤", ""], ["123４", "123"]]) {
    h.controller.setPairingCode(input);
    expect(h.controller.pairingCode).toBe(visible);
    expect(submissions()).toEqual([]);
  }
  h.controller.setPairingCode("0123");
  h.controller.setPairingCode("0123");
  h.controller.leavePairingFlow();
  expect(h.controller.isSubmittingCode).toBe(true);
  completed.resolve(Response.json(issued));
  await finishInput();
  expect(h.repo.getState().status).toBe("connecting");
  h.controller.leavePairingFlow();
  catalog.resolve(Response.json({ plugins: [] }));
  await finishInput();

  expect(h.requests.find(({ path }) => path === "pairing/request")?.body).toEqual({ deviceName });
  expect(submissions()).toMatchObject([{ host: pc, method: "POST", body: {
    pairingId, serverId: "office-pc", code: "0123",
  } }]);
  expect(h.requests.some(({ path }) => path === "pairing/cancel")).toBe(false);
  expect(h.repo.getState().status).toBe("connected");
});

it("PAIR-08: a wrong code leaves the same request open for a deliberate correction", async () => {
  const reply = vi.fn()
    .mockImplementationOnce(() => Response.json({ errorCode: "INVALID_CODE" }, { status: 400 }))
    .mockImplementationOnce(() => Response.json(issued));
  h.respond(pc, "pairing/complete", reply);
  await h.controller.startPairing(pc);

  h.controller.setPairingCode("1111");
  await finishInput();
  expect(h.controller.isPairingDialogVisible).toBe(true);
  expect(h.controller.errorMessage).toBeTruthy();
  expect(await h.store.getActiveSession()).toBeNull();

  h.controller.setPairingCode("1111");
  expect(reply).toHaveBeenCalledTimes(1);
  h.controller.setPairingCode("111");
  h.controller.setPairingCode("1112");
  await finishInput();

  expect(h.requests.filter(({ path }) => path === "pairing/request")).toHaveLength(1);
  expect(h.requests.filter(({ path }) => path === "pairing/complete").map(({ body }) => body)).toEqual([
    { pairingId, serverId: "office-pc", code: "1111" },
    { pairingId, serverId: "office-pc", code: "1112" },
  ]);
  expect(h.repo.getState().status).toBe("connected");
});

it("PAIR-08: the lockout prevents sending another code until the PC permits retries", async () => {
  const lockedUntil = new Date(Date.now() + 5000).toISOString();
  const reply = vi.fn()
    .mockImplementationOnce(() => Response.json({ errorCode: "PAIRING_LOCKED", lockedUntil }, { status: 429 }))
    .mockImplementationOnce(() => Response.json(issued));
  h.respond(pc, "pairing/complete", reply);
  await h.controller.startPairing(pc);
  h.controller.setPairingCode("1111");
  await finishInput();

  expect(h.controller.isPairingLocked).toBe(true);
  expect(h.controller.errorMessage).toMatch(/配对已被锁定/);
  vi.advanceTimersByTime(4999);
  h.controller.setPairingCode("0111");
  expect(reply).toHaveBeenCalledTimes(1);

  vi.advanceTimersByTime(1);
  h.controller.setPairingCode("0111");
  await finishInput();
  expect(h.repo.getState().status).toBe("connected");
});

it("only a fresh request accepts input after the pending code expires", async () => {
  h.respond(pc, "pairing/complete", () => Response.json(issued));
  await h.controller.startPairing(pc);
  await vi.advanceTimersByTimeAsync(60_000);
  expect(h.controller.pairingExpired).toBe(true);
  h.controller.setPairingCode("0123");
  await finishInput();
  expect(h.requests.some(r => r.path === "pairing/complete")).toBe(false);

  h.respond(pc, "pairing/request", async () => Response.json({ ...await pendingPairing().json(), pairingId: "fresh" }));
  await h.controller.retryPairingRequest();
  h.controller.setPairingCode("0123");
  await finishInput();
  expect(h.requests.filter(r => r.path === "pairing/complete")).toMatchObject([{ body: { pairingId: "fresh" } }]);
  expect(h.repo.getState().status).toBe("connected");
});

it.each(["visible", "late"])("PAIR-10/NET-15: cancelling a %s request targets only its request ID", async (arrival) => {
  const result = Promise.withResolvers<Response>();
  if (arrival === "late") h.respond(pc, "pairing/request", () => result.promise);
  const started = h.controller.startPairing(pc);
  if (arrival === "visible") {
    await started;
    expect(h.controller.pairingRequestId).toBe(pairingId);
    expect(h.controller.isPairingDialogVisible).toBe(true);
  } else {
    await finishInput(); // Deliver the request to the PC but keep its response in flight.
    expect(h.requests.some(({ path }) => path === "pairing/request")).toBe(true);
  }

  h.controller.leavePairingFlow();
  result.resolve(pendingPairing());
  await started;

  expect(h.requests.filter(({ path, method }) => path === "pairing/cancel" || method === "DELETE")).toMatchObject([
    { host: pc, path: "pairing/cancel", method: "POST", body: { pairingId } },
  ]);
  expect(h.controller.isPairingDialogVisible).toBe(false);
  expect(h.repo.getState().status).toBe("idle");
});

it("PAIR-06/07: never uses credentials issued for a different PC", async () => {
  h.respond(pc, "pairing/complete", () => Response.json({ ...issued, serverId: "other-pc" }));
  await h.controller.startPairing(pc);
  h.controller.setPairingCode("0123");
  await finishInput();

  expect(h.repo.getState().status).toBe("pairing");
  expect(await h.store.getActiveSession()).toBeNull();
  expect(h.requests.filter(({ authorization }) => authorization !== null)).toEqual([]);
});

it.each(["write rejected", "corrupt readback"])("PAIR-12/14: %s preserves the old session; retry saves without resending the code", async (fault) => {
  await h.store.saveSession({
    serverId: "other-pc", serverDisplayName: "Previous PC", hostUrl: "http://192.168.1.60:8080",
    deviceId: "other-device", deviceKey: "previous-test-credential", pairedAt: "", lastConnectedAt: "",
  });
  const write = h.secure.setItemAsync.getMockImplementation()!;
  const saving = Promise.withResolvers<void>();
  h.secure.setItemAsync.mockImplementation(async (key, data) => {
    if (!data.includes(issued.deviceKey)) return write(key, data);
    await saving.promise;
    if (fault === "write rejected") throw new Error("Keystore unavailable");
    return write(key, data.replace(issued.deviceKey, "corrupted"));
  });
  h.respond(pc, "pairing/complete", () => Response.json(issued));
  await h.controller.startPairing(pc);
  h.controller.setPairingCode("0123");
  await finishInput();
  expect(h.controller.isSubmittingCode).toBe(true);
  expect(h.controller.canRetrySaving).toBe(false);
  saving.resolve();
  await finishInput();

  expect(h.repo.getState().status).toBe("pairing");
  expect(h.controller.canRetrySaving).toBe(true);
  expect(h.controller.pairingCode).toBe("");
  await vi.advanceTimersByTimeAsync(60_000);
  expect(h.controller.pairingExpired).toBe(false);
  expect(h.controller.errorMessage).toContain("手机无法保存配对信息");
  expect(h.controller.errorMessage).toContain("无需再次输入配对码");
  expect(await h.store.getActiveSession()).toMatchObject({ serverId: "other-pc", deviceKey: "previous-test-credential" });
  expect(await h.store.getSession("office-pc")).toBeNull();
  expect(h.requests.filter(({ authorization }) => authorization !== null)).toEqual([]);

  h.secure.setItemAsync.mockImplementation(write);
  await h.controller.retrySave();

  expect(h.requests.filter(({ path }) => path === "pairing/complete")).toHaveLength(1);
  expect(await h.store.getActiveSession()).toMatchObject({ serverId: "office-pc", deviceKey: "test-credential" });
  expect(await h.store.getSession("other-pc")).toMatchObject({ deviceId: "other-device" });
  expect(h.repo.getState().status).toBe("connected");
});

it("abandoning a failed save cleans up the new authorization, not a pending request", async () => {
  h.secure.setItemAsync.mockRejectedValue(new Error("Keystore unavailable"));
  h.respond(pc, "pairing/complete", () => Response.json(issued));
  h.respond(pc, `devices/${issued.deviceId}`, () => new Response(null, { status: 204 }));
  await h.controller.startPairing(pc);
  h.controller.setPairingCode("0123");
  await finishInput();
  expect(h.controller.canRetrySaving).toBe(true);

  h.controller.leavePairingFlow();
  await finishInput();

  expect(h.requests.filter(({ path, method }) => path === "pairing/cancel" || method === "DELETE")).toMatchObject([
    { host: pc, path: `devices/${issued.deviceId}`, method: "DELETE" },
  ]);
  expect(h.controller.isPairingDialogVisible).toBe(false);
  expect(await h.store.getSession(issued.serverId)).toBeNull();
});
