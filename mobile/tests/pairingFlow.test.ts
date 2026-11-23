import { describe, it, expect, vi } from "vitest";
import {
  resolveDefaultDeviceName,
  sanitizeDeviceNameUpdate,
  DEFAULT_DEVICE_NAME_FALLBACK,
} from "../src/storage/deviceNameResolver";
import {
  InMemorySecureKeyValueStore,
  SessionStore,
  type ISecureKeyValueStore,
  type PairedSession,
} from "../src/storage/sessionStore";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { ConnectionController } from "../src/screens/ConnectionController";
import { MdnsDiscoveryClient, type IMdnsScannerAdapter } from "../src/discovery/mdnsDiscoveryClient";
import { ApiError } from "../src/api/ezwinApiClient";

describe("pairingFlow (MOB-03, MOB-04, PAIR-*, APP-04~08)", () => {
  describe("Device name resolution and protection against blank overwrite (APP-05)", () => {
    it("derives default device name from non-sensitive hardware model info and avoids duplicate brand prefix", () => {
      // In setup.ts: Manufacturer: 'Xiaomi', Model: '22041211AC', Brand: 'Redmi'
      const defaultName = resolveDefaultDeviceName();
      expect(defaultName).toBe("Xiaomi 22041211AC");

      // Custom name takes precedence
      expect(resolveDefaultDeviceName("我的红米手机")).toBe("我的红米手机");
      expect(resolveDefaultDeviceName("  ")).toBe("Xiaomi 22041211AC");
    });

    it("protects against empty/whitespace device name overwrites by keeping previous valid name", () => {
      const initialName = "客厅控制端";

      expect(sanitizeDeviceNameUpdate(initialName, "")).toBe(initialName);
      expect(sanitizeDeviceNameUpdate(initialName, "   ")).toBe(initialName);
      expect(sanitizeDeviceNameUpdate(initialName, null)).toBe(initialName);
      expect(sanitizeDeviceNameUpdate(initialName, undefined)).toBe(initialName);

      // Valid update is trimmed
      expect(sanitizeDeviceNameUpdate(initialName, "  书房控制端  ")).toBe("书房控制端");
    });
  });

  describe("4-digit pairing code input constraints (PAIR-04, APP-04, MOB-03)", () => {
    it("does not trigger submission for 1 to 3 digits, filters non-digits, and auto-submits exactly once on 4th digit", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      let submitCallCount = 0;
      let lastSubmittedCode = "";

      const fakeFetch: typeof fetch = async (url, init) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-pair-target",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        if (urlStr.includes("/api/v3/pairing/request")) {
          return new Response(
            JSON.stringify({
              pairingId: "pair-session-100",
              deviceName: "Xiaomi 22041211AC",
              status: "pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        if (urlStr.includes("/api/v3/pairing/complete")) {
          submitCallCount++;
          const body = JSON.parse(String(init?.body)) as { code: string };
          lastSubmittedCode = body.code;
          return new Response(
            JSON.stringify({
              deviceId: "dev-mob-1",
              deviceKey: "key-sec-1",
              serverId: "srv-pair-target",
              protocolVersion: "v3",
            }),
            { status: 200, headers: { "Content-Type": "application/json" } }
          );
        }
        if (urlStr.includes("/api/v3/catalog")) {
          return new Response(JSON.stringify({ plugins: [] }), { status: 200 });
        }
        if (urlStr.includes("/api/v3/state")) {
          return new Response(JSON.stringify({ revision: 1, states: {} }), { status: 200 });
        }
        return new Response("Not found", { status: 404 });
      };

      const fakeAdapter: IMdnsScannerAdapter = {
        startScan: () => () => {},
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: fakeAdapter,
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();

      // Initiate pairing
      await controller.startPairing("192.168.1.50:8080");
      expect(controller.isPairingDialogVisible).toBe(true);
      expect(repo.getState().status).toBe("pairing");

      // Enter 1 digit
      controller.setPairingCode("1");
      expect(controller.pairingCode).toBe("1");
      expect(submitCallCount).toBe(0);

      // Enter 2 digits with non-digit character (e.g. '12a') -> filtered
      controller.setPairingCode("12a");
      expect(controller.pairingCode).toBe("12");
      expect(submitCallCount).toBe(0);

      // Enter 3 digits
      controller.setPairingCode("123");
      expect(controller.pairingCode).toBe("123");
      expect(submitCallCount).toBe(0);

      // Enter 4th digit -> auto-submits exactly once without button click!
      controller.setPairingCode("1234");
      expect(controller.pairingCode).toBe("1234");

      // Await submission completion
      const { promise: donePromise, resolve: resolveDone } = Promise.withResolvers<void>();
      const unsub = repo.subscribe((state) => {
        if (state.status === "connected") {
          resolveDone();
        }
      });
      await donePromise;
      unsub();

      expect(submitCallCount).toBe(1);
      expect(lastSubmittedCode).toBe("1234");
      expect(controller.isPairingDialogVisible).toBe(false);
      expect(repo.getState().status).toBe("connected");

      repo.destroy();
      controller.destroy();
    });
  });

  describe("Pairing failure retry, session preservation, and rate limiting (PAIR-08, APP-04)", () => {
    it("preserves the same pairing session on error, does not loop auto-submitting, and allows re-submission after backspacing", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      let pairingRequestCount = 0;
      let verifyAttemptCount = 0;

      const fakeFetch: typeof fetch = async (url, init) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-retry-target",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/request")) {
          pairingRequestCount++;
          return new Response(
            JSON.stringify({
              pairingId: "fixed-pairing-session-id",
              deviceName: "Xiaomi",
              status: "pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/complete")) {
          verifyAttemptCount++;
          const body = JSON.parse(String(init?.body)) as { code: string; pairingId: string };
          expect(body.pairingId).toBe("fixed-pairing-session-id");

          if (body.code === "9999") {
            // Success on second try
            return new Response(
              JSON.stringify({
                deviceId: "dev-retry-1",
                deviceKey: "sec-key-retry",
                serverId: "srv-retry-target",
                protocolVersion: "v3",
              }),
              { status: 200 }
            );
          }

          // First attempt failed
          return new Response(
            JSON.stringify({ errorCode: "INVALID_CODE", message: "验证码错误" }),
            { status: 400 }
          );
        }
        if (urlStr.includes("/api/v3/catalog")) {
          return new Response(JSON.stringify({ plugins: [] }), { status: 200 });
        }
        if (urlStr.includes("/api/v3/state")) {
          return new Response(JSON.stringify({ revision: 1, states: {} }), { status: 200 });
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: { startScan: () => () => {} },
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();
      await controller.startPairing("192.168.1.50:8080");
      expect(pairingRequestCount).toBe(1);

      // Attempt 1: wrong code "1111"
      controller.setPairingCode("1111");

      // Wait for async verify rejection
      const { promise: failedPromise, resolve: resolveFailed } = Promise.withResolvers<void>();
      const unsubFail = controller.subscribe(() => {
        if (!controller.isSubmittingCode && controller.errorMessage) {
          resolveFailed();
        }
      });
      await failedPromise;
      unsubFail();

      expect(verifyAttemptCount).toBe(1);
      // Pairing request must NOT be recreated (same pairingId remains on PC screen)
      expect(pairingRequestCount).toBe(1);
      expect(controller.errorMessage).toBeTruthy();
      expect(controller.isPairingDialogVisible).toBe(true);

      // Does not loop: setting pairingCode to same "1111" without modification does not re-submit
      controller.setPairingCode("1111");
      expect(verifyAttemptCount).toBe(1);

      // Backspace to 3 digits
      controller.setPairingCode("999");
      expect(verifyAttemptCount).toBe(1);

      // Type 4th digit with new code "9999" -> submits again!
      controller.setPairingCode("9999");

      const { promise: successPromise, resolve: resolveSuccess } = Promise.withResolvers<void>();
      const unsubSuccess = repo.subscribe((state) => {
        if (state.status === "connected") {
          resolveSuccess();
        }
      });
      await successPromise;
      unsubSuccess();

      expect(verifyAttemptCount).toBe(2);
      expect(pairingRequestCount).toBe(1);
      expect(controller.isPairingDialogVisible).toBe(false);

      repo.destroy();
      controller.destroy();
    });

    it("displays clear Chinese lockout banner when receiving 429 Too Many Requests (PAIR-08)", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const fakeFetch: typeof fetch = async (url) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-lockout-target",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/request")) {
          return new Response(
            JSON.stringify({
              pairingId: "pair-lockout-id",
              deviceName: "Xiaomi",
              status: "pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/complete")) {
          // 429 Rate limited / locked out after 5 consecutive failures
          return new Response(
            JSON.stringify({
              errorCode: "PAIRING_LOCKED",
              message: "错误次数过多，配对已被锁定 30 秒",
            }),
            { status: 429, statusText: "Too Many Requests" }
          );
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: { startScan: () => () => {} },
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();
      await controller.startPairing("192.168.1.50:8080");

      controller.setPairingCode("0000");

      const { promise: lockPromise, resolve: resolveLock } = Promise.withResolvers<void>();
      const unsub = controller.subscribe(() => {
        if (!controller.isSubmittingCode && controller.errorMessage) {
          resolveLock();
        }
      });
      await lockPromise;
      unsub();

      expect(controller.errorMessage).toContain("错误次数过多，配对已被锁定");

      repo.destroy();
      controller.destroy();
    });
  });

  describe("Cancellation and saved session bypass (PAIR-10, NET-12)", () => {
    it("calls server cancel endpoint and resets state when user cancels pairing", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      let serverCancelCalled = false;
      let canceledRequestId = "";

      const fakeFetch: typeof fetch = async (url, init) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-cancel-target",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/request")) {
          return new Response(
            JSON.stringify({
              pairingId: "pair-to-cancel",
              deviceName: "Xiaomi",
              status: "pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/cancel")) {
          serverCancelCalled = true;
          const body = JSON.parse(String(init?.body)) as { requestId: string };
          canceledRequestId = body.requestId;
          return new Response(null, { status: 204 });
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: { startScan: () => () => {} },
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();
      await controller.startPairing("192.168.1.50:8080");
      expect(controller.isPairingDialogVisible).toBe(true);

      controller.cancelPairing();

      expect(controller.isPairingDialogVisible).toBe(false);
      expect(controller.pairingCode).toBe("");
      expect(repo.getState().status).toBe("idle");
      expect(serverCancelCalled).toBe(true);
      expect(canceledRequestId).toBe("pair-to-cancel");

      repo.destroy();
      controller.destroy();
    });

    it("connects directly using saved credentials without showing pairing dialog when selecting paired computer", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const existingSession: PairedSession = {
        serverId: "srv-already-paired",
        serverDisplayName: "Office-PC",
        hostUrl: "http://192.168.1.60:8080",
        deviceId: "dev-saved-1",
        deviceKey: "sec-key-saved-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };

      await sessionStore.saveSession(existingSession);

      let identityProbed = false;

      const fakeFetch: typeof fetch = async (url) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          identityProbed = true;
          return new Response(
            JSON.stringify({
              serverId: "srv-already-paired",
              displayName: "Office-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/catalog")) {
          return new Response(JSON.stringify({ plugins: [] }), { status: 200 });
        }
        if (urlStr.includes("/api/v3/state")) {
          return new Response(JSON.stringify({ revision: 1, states: {} }), { status: 200 });
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: { startScan: () => () => {} },
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();

      await controller.handleSelectDiscoveredServer({
        serverId: "srv-already-paired",
        displayName: "Office-PC",
        hostUrl: "http://192.168.1.60:8080",
        port: 8080,
        protocolVersion: "v3",
      });

      // Pairing dialog is never opened
      expect(controller.isPairingDialogVisible).toBe(false);
      expect(identityProbed).toBe(true);
      expect(repo.getState().status).toBe("connected");
      expect(repo.getState().session?.serverId).toBe("srv-already-paired");

      repo.destroy();
      controller.destroy();
    });
  });

  describe("MOB-04: Storage persistence failure blocks screen transition", () => {
    it("strictly prevents transitioning to connected state if sessionStore throws during credential save", async () => {
      // Fake SecureStore that fails on save (e.g. Android Keystore encryption failure / out of disk)
      const failingStore: ISecureKeyValueStore = {
        getItemAsync: async () => null,
        setItemAsync: async () => {
          throw new Error("Android Keystore crypto error: KEY_PERMANENTLY_INVALIDATED");
        },
        deleteItemAsync: async () => {},
      };

      const sessionStore = new SessionStore(failingStore);

      const fakeFetch: typeof fetch = async (url) => {
        const urlStr = String(url);
        if (urlStr.includes("/api/v3/identity")) {
          return new Response(
            JSON.stringify({
              serverId: "srv-store-fail",
              displayName: "Host-PC",
              protocolVersion: "v3",
              port: 8080,
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/request")) {
          return new Response(
            JSON.stringify({
              pairingId: "pair-store-fail-id",
              deviceName: "Xiaomi",
              status: "pending",
              expiresAt: new Date(Date.now() + 300000).toISOString(),
            }),
            { status: 200 }
          );
        }
        if (urlStr.includes("/api/v3/pairing/complete")) {
          return new Response(
            JSON.stringify({
              deviceId: "dev-transient",
              deviceKey: "key-transient",
              serverId: "srv-store-fail",
              protocolVersion: "v3",
            }),
            { status: 200 }
          );
        }
        return new Response("Not found", { status: 404 });
      };

      const discoveryClient = new MdnsDiscoveryClient({
        scannerAdapter: { startScan: () => () => {} },
        fetchFn: fakeFetch,
      });

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: fakeFetch,
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      const controller = new ConnectionController({
        connectionRepo: repo,
        discoveryClient,
        sessionStore,
      });

      await controller.init();
      await controller.startPairing("192.168.1.50:8080");

      controller.setPairingCode("1234");

      const { promise: failPromise, resolve: resolveFail } = Promise.withResolvers<void>();
      const unsub = controller.subscribe(() => {
        if (!controller.isSubmittingCode && controller.errorMessage) {
          resolveFail();
        }
      });
      await failPromise;
      unsub();

      // Controller caught storage error and did NOT transition to connected
      expect(controller.errorMessage).toContain("KEY_PERMANENTLY_INVALIDATED");
      expect(controller.isPairingDialogVisible).toBe(true);
      expect(repo.getState().status).not.toBe("connected");
      expect(repo.getState().session).toBeNull();

      repo.destroy();
      controller.destroy();
    });
  });
});
