import { describe, it, expect, vi } from "vitest";
import {
  XhrSseClient,
  type ISseConnection,
  type SseEvent,
} from "../src/api/sseClient";
import { ApiError } from "../src/api/ezwinApiClient";
import { ConnectionRepository } from "../src/state/connectionRepository";
import {
  InMemorySecureKeyValueStore,
  SessionStore,
  type PairedSession,
} from "../src/storage/sessionStore";
import { ControlDashboardController } from "../src/screens/ControlDashboardController";

class MockXhr {
  public method = "";
  public url = "";
  public requestHeaders: Record<string, string> = {};
  public status = 200;
  public statusText = "OK";
  public readyState = 0;
  public responseText = "";

  public onreadystatechange: (() => void) | null = null;
  public onprogress: (() => void) | null = null;
  public onerror: (() => void) | null = null;
  public aborted = false;

  public open(method: string, url: string): void {
    this.method = method;
    this.url = url;
    this.readyState = 1;
  }

  public setRequestHeader(name: string, value: string): void {
    this.requestHeaders[name] = value;
  }

  public send(): void {
    this.readyState = 2;
    this.onreadystatechange?.();
  }

  public abort(): void {
    this.aborted = true;
  }

  public pushChunk(chunk: string, readyState = 3): void {
    this.responseText += chunk;
    this.readyState = readyState;
    this.onprogress?.();
    this.onreadystatechange?.();
  }

  public closeServerStream(): void {
    this.readyState = 4;
    this.status = 200;
    this.onreadystatechange?.();
  }
}

describe("sseStreamAndReconnection (MOB-05, MOB-06, APP-18~24, DEV-14)", () => {
  describe("XhrSseClient: Streaming frame parsing across large input space", () => {
    it("assembles fragmented frames split across multiple chunks", () => {
      let activeXhr: MockXhr | null = null;
      const client = new XhrSseClient({
        xhrFactory: () => {
          activeXhr = new MockXhr();
          return activeXhr as unknown as XMLHttpRequest;
        },
      });

      const events: SseEvent[] = [];
      client.connect(
        "http://192.168.1.50:8080/api/v3/events",
        {},
        (evt) => {
          events.push(evt);
        },
        () => {}
      );

      expect(activeXhr).not.toBeNull();

      // Chunk 1: half frame
      activeXhr!.pushChunk("event: state_changed\ndata: {\"revision\": 1, \"pluginId\": \"ezwin");
      expect(events).toHaveLength(0);

      // Chunk 2: remaining half frame followed by double newline
      activeXhr!.pushChunk(".audio-device\", \"state\": {\"volume\": 75}}\nid: 1\n\n");
      expect(events).toHaveLength(1);
      expect(events[0].event).toBe("state_changed");
      expect(events[0].id).toBe("1");
      const parsed = JSON.parse(events[0].data) as { revision: number; pluginId: string };
      expect(parsed.revision).toBe(1);
      expect(parsed.pluginId).toBe("ezwin.audio-device");
    });

    it("handles delimiter variations: CRLF, LF, standalone CR, and split CRLF across chunks", () => {
      let activeXhr: MockXhr | null = null;
      const client = new XhrSseClient({
        xhrFactory: () => {
          activeXhr = new MockXhr();
          return activeXhr as unknown as XMLHttpRequest;
        },
      });

      const events: SseEvent[] = [];
      client.connect(
        "http://192.168.1.50:8080/api/v3/events",
        {},
        (evt) => {
          events.push(evt);
        },
        () => {}
      );

      // 1. CRLF
      activeXhr!.pushChunk("event: ev1\r\ndata: crlf-data\r\n\r\n");
      expect(events).toHaveLength(1);
      expect(events[0].event).toBe("ev1");
      expect(events[0].data).toBe("crlf-data");

      // 2. Standalone LF
      activeXhr!.pushChunk("event: ev2\ndata: lf-data\n\n");
      expect(events).toHaveLength(2);
      expect(events[1].event).toBe("ev2");
      expect(events[1].data).toBe("lf-data");

      // 3. Standalone CR
      activeXhr!.pushChunk("event: ev3\rdata: cr-data\r\r");
      expect(events).toHaveLength(3);
      expect(events[2].event).toBe("ev3");
      expect(events[2].data).toBe("cr-data");

      // 4. Split CRLF (\r at end of chunk 1, \n at start of chunk 2)
      activeXhr!.pushChunk("event: ev4\r\ndata: split-crlf\r");
      expect(events).toHaveLength(3);
      activeXhr!.pushChunk("\n\r\n");
      expect(events).toHaveLength(4);
      expect(events[3].event).toBe("ev4");
      expect(events[3].data).toBe("split-crlf");
    });

    it("strictly adheres to WHATWG SSE: removes a single leading space after 'data:' and concatenates multi-line data", () => {
      let activeXhr: MockXhr | null = null;
      const client = new XhrSseClient({
        xhrFactory: () => {
          activeXhr = new MockXhr();
          return activeXhr as unknown as XMLHttpRequest;
        },
      });

      const events: SseEvent[] = [];
      client.connect(
        "http://192.168.1.50:8080/api/v3/events",
        {},
        (evt) => {
          events.push(evt);
        },
        () => {}
      );

      // Single space stripped
      activeXhr!.pushChunk("data: hello world\n\n");
      // No space after colon
      activeXhr!.pushChunk("data:no-space\n\n");
      // Two spaces after colon -> exactly 1 space stripped per spec
      activeXhr!.pushChunk("data:  leading-space\n\n");
      // Multi-line data concatenated with \n
      activeXhr!.pushChunk("data: line1\ndata: line2\ndata: line3\n\n");

      expect(events).toHaveLength(4);
      expect(events[0].data).toBe("hello world");
      expect(events[1].data).toBe("no-space");
      expect(events[2].data).toBe(" leading-space");
      expect(events[3].data).toBe("line1\nline2\nline3");
    });

    it("skips SSE comments (: comment) and keep-alive pings without emitting events", () => {
      let activeXhr: MockXhr | null = null;
      const client = new XhrSseClient({
        xhrFactory: () => {
          activeXhr = new MockXhr();
          return activeXhr as unknown as XMLHttpRequest;
        },
      });

      const events: SseEvent[] = [];
      client.connect(
        "http://192.168.1.50:8080/api/v3/events",
        {},
        (evt) => {
          events.push(evt);
        },
        () => {}
      );

      activeXhr!.pushChunk(": keep-alive ping\n\n");
      activeXhr!.pushChunk(":\n\n");
      activeXhr!.pushChunk(": another comment\r\n\r\n");

      expect(events).toHaveLength(0);
    });

    it("raises an error when server ends the stream at readyState 4 and status 200", () => {
      let activeXhr: MockXhr | null = null;
      const client = new XhrSseClient({
        xhrFactory: () => {
          activeXhr = new MockXhr();
          return activeXhr as unknown as XMLHttpRequest;
        },
      });

      let capturedError: unknown = null;
      client.connect(
        "http://192.168.1.50:8080/api/v3/events",
        {},
        () => {},
        (err) => {
          capturedError = err;
        }
      );

      activeXhr!.closeServerStream();
      expect(capturedError).toBeInstanceOf(Error);
      expect((capturedError as Error).message).toContain("SSE connection ended by server");
    });

    it("smoothly rotates connection when responseText reaches 512KB threshold without raising error", () => {
      const createdXhrs: MockXhr[] = [];
      const client = new XhrSseClient({
        maxBufferLength: 1024, // 1KB threshold for fast test verification
        xhrFactory: () => {
          const x = new MockXhr();
          createdXhrs.push(x);
          return x as unknown as XMLHttpRequest;
        },
      });

      const events: SseEvent[] = [];
      let errorRaised = false;

      client.connect(
        "http://192.168.1.50:8080/api/v3/events?since=10",
        { Authorization: "Bearer test-key" },
        (evt) => {
          events.push(evt);
        },
        () => {
          errorRaised = true;
        }
      );

      expect(createdXhrs).toHaveLength(1);

      // Dispatch event with ID 15
      createdXhrs[0].pushChunk("id: 15\nevent: state_changed\ndata: {\"rev\":15}\n\n");
      expect(events).toHaveLength(1);

      // Exceed maxBufferLength (1024 bytes)
      const bigPayload = "a".repeat(1100);
      createdXhrs[0].pushChunk(`: ${bigPayload}\n\n`);

      // Smooth rotation: old XHR aborted, second XHR spawned
      expect(errorRaised).toBe(false);
      expect(createdXhrs).toHaveLength(2);
      expect(createdXhrs[0].aborted).toBe(true);

      // New connection updated since=15 in query and Last-Event-ID header
      expect(createdXhrs[1].url).toContain("since=15");
      expect(createdXhrs[1].requestHeaders["Last-Event-ID"]).toBe("15");
    });
  });

  describe("ConnectionRepository: Disconnection, backoff, and snapshot compensation (MOB-06)", () => {
    it("executes exponential backoff 1s -> 2s -> 4s -> 8s -> 15s on reconnection and resets attempt on success", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-backoff-test",
        serverDisplayName: "Host-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-1",
        deviceKey: "key-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      const scheduledDelays: number[] = [];
      const scheduledTimers: Array<() => void> = [];

      let fakeClock = 0;
      const repo = new ConnectionRepository({
        sessionStore,
        reconnectDelays: [1000, 2000, 4000, 8000, 15000],
        scheduleTimer: (fn, delay) => {
          scheduledDelays.push(delay);
          scheduledTimers.push(fn);
          return scheduledTimers.length;
        },
        clearTimer: () => {},
        fetchFn: async (url) => {
          const urlStr = String(url);
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-backoff-test",
                displayName: "Host-PC",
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
            return new Response(JSON.stringify({ revision: 10, states: {} }), { status: 200 });
          }
          return new Response("Not found", { status: 404 });
        },
        sseClient: {
          connect: (_url, _headers, _onEvt, onError) => {
            // Trigger SSE disconnection
            setTimeout(() => {
              onError(new Error("Socket dropped"));
            }, 0);
            return { close: () => {} };
          },
        },
      });

      await repo.connectWithSession(session);
      expect(repo.getState().status).toBe("connected");

      // Trigger backoff schedule
      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000]);

      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000, 2000]);

      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000, 2000, 4000]);

      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000, 2000, 4000, 8000]);

      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000, 2000, 4000, 8000, 15000]);

      // Max capped at 15000
      repo.scheduleReconnect();
      expect(scheduledDelays).toEqual([1000, 2000, 4000, 8000, 15000, 15000]);

      repo.destroy();
    });

    it("pulls full snapshot /api/v3/state on reconnect to compensate for gap revisions (MOB-06)", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-gap-test",
        serverDisplayName: "Host-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-1",
        deviceKey: "key-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      let sseHandler: ((evt: SseEvent) => void) | null = null;
      let currentStateRevision = 1;

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-gap-test",
                displayName: "Host-PC",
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
            return new Response(
              JSON.stringify({
                revision: currentStateRevision,
                states: {
                  "ezwin.audio-device": { volume: 60 },
                },
              }),
              { status: 200 }
            );
          }
          return new Response("Not found", { status: 404 });
        },
        sseClient: {
          connect: (_url, _headers, onEvt) => {
            sseHandler = onEvt;
            return { close: () => {} };
          },
        },
      });

      await repo.connectWithSession(session);
      expect(repo.getState().revision).toBe(1);

      // Server revision jumps to 10 during offline/network drop
      currentStateRevision = 10;

      // Reconnect
      await repo.attemptReconnect();

      expect(repo.getState().status).toBe("connected");
      expect(repo.getState().revision).toBe(10);
      expect(repo.getState().states["ezwin.audio-device"]).toEqual({ volume: 60 });

      // Stale SSE event with revision 5 is discarded (MEDIA-11)
      sseHandler!({
        event: "state_changed",
        data: JSON.stringify({
          revision: 5,
          pluginId: "ezwin.audio-device",
          state: { volume: 30 },
        }),
      });

      // Still 60, not overwritten by stale 30
      expect(repo.getState().states["ezwin.audio-device"]).toEqual({ volume: 60 });
      expect(repo.getState().revision).toBe(10);

      repo.destroy();
    });

    it("clears auto-reconnect memory on manual disconnect and retains paired credentials for 1-click reconnect", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-manual-disconnect",
        serverDisplayName: "Host-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-1",
        deviceKey: "key-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-manual-disconnect",
                displayName: "Host-PC",
                protocolVersion: "v3",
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
        },
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      await repo.connectWithSession(session);
      expect(repo.getState().status).toBe("connected");

      // User clicks Disconnect
      repo.disconnect();

      expect(repo.getState().status).toBe("idle");
      expect(repo.getState().session).toBeNull();

      // Active session in store is cleared
      const activeAfterDisconnect = await sessionStore.getActiveSession();
      expect(activeAfterDisconnect).toBeNull();

      // But paired session credentials are preserved in list
      const allSessions = await sessionStore.getSessions();
      expect(allSessions).toHaveLength(1);
      expect(allSessions[0].serverId).toBe("srv-manual-disconnect");

      // App cold restart: restoreActiveSession() stays in idle, doesn't reconnect automatically
      await repo.restoreActiveSession();
      expect(repo.getState().status).toBe("idle");

      repo.destroy();
    });
  });

  describe("MOB-05: Authorization revocation (401/403 and device.revoked)", () => {
    it("confirms target identity on 401, clears revoked session, and enters terminated state with server context", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-revoked-target",
        serverDisplayName: "Office-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-revoked",
        deviceKey: "bad-token",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      let sseErrorHandler: ((err: unknown) => void) | null = null;

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          // Public identity endpoint confirms same server is online
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-revoked-target",
                displayName: "Office-PC",
                protocolVersion: "v3",
              }),
              { status: 200 }
            );
          }
          if (urlStr.includes("/api/v3/catalog") || urlStr.includes("/api/v3/state")) {
            return new Response(JSON.stringify({ message: "Token revoked" }), {
              status: 401,
              statusText: "Unauthorized",
            });
          }
          return new Response("Not found", { status: 404 });
        },
        sseClient: {
          connect: (_url, _headers, _onEvt, onErr) => {
            sseErrorHandler = onErr;
            return { close: () => {} };
          },
        },
      });

      await repo.connectWithSession(session);

      // Repo tried to connect, hit 401, re-probed identity (same serverId) -> confirmed revoked!
      expect(repo.getState().status).toBe("terminated");
      expect(repo.getState().errorMessage).toContain("此设备的访问授权已被电脑端移除");
      // Retains session display context for UI explanation
      expect(repo.getState().session?.serverDisplayName).toBe("Office-PC");

      // Credential permanently removed from storage
      const inStore = await sessionStore.getSession("srv-revoked-target");
      expect(inStore).toBeNull();

      // User acknowledges termination and returns to connection screen
      repo.acknowledgeTerminated();
      expect(repo.getState().status).toBe("idle");
      expect(repo.getState().session).toBeNull();

      repo.destroy();
    });

    it("retains session and does not delete credentials if 401 was accompanied by network drop or identity failure (DEV-13)", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-retain-on-net-drop",
        serverDisplayName: "Office-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-1",
        deviceKey: "key-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          // Both protected endpoints AND identity fail (network drop / rogue AP)
          if (urlStr.includes("/api/v3/catalog")) {
            return new Response("Unauthorized", { status: 401 });
          }
          throw new Error("Network unreachable");
        },
        sseClient: { connect: () => ({ close: () => {} }) },
      });

      await repo.connectWithSession(session);

      // Identity could not be verified -> does NOT treat as permanent revocation!
      expect(repo.getState().status).toBe("reconnecting");

      // Session credentials strictly retained in storage
      const retained = await sessionStore.getSession("srv-retain-on-net-drop");
      expect(retained).not.toBeNull();

      repo.destroy();
    });

    it("enters terminated state when SSE event 'device.revoked' is received for current device", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-sse-revoke",
        serverDisplayName: "Office-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-my-phone",
        deviceKey: "token-phone",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      let sseHandler: ((evt: SseEvent) => void) | null = null;

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-sse-revoke",
                displayName: "Office-PC",
                protocolVersion: "v3",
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
        },
        sseClient: {
          connect: (_url, _headers, onEvt) => {
            sseHandler = onEvt;
            return { close: () => {} };
          },
        },
      });

      await repo.connectWithSession(session);
      expect(repo.getState().status).toBe("connected");

      // Server broadcasts device.revoked event
      await sseHandler!({
        event: "device.revoked",
        data: JSON.stringify({ deviceId: "dev-my-phone" }),
      });

      expect(repo.getState().status).toBe("terminated");
      expect(repo.getState().errorMessage).toContain("此设备的访问授权已被电脑端移除");

      repo.destroy();
    });
  });

  describe("Lifecycle and Pull-to-Refresh coordination (APP-15, MEDIA-14)", () => {
    it("suspends SSE on background and fully restores state and SSE when returning to foreground", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const session: PairedSession = {
        serverId: "srv-lifecycle",
        serverDisplayName: "Host-PC",
        hostUrl: "http://192.168.1.50:8080",
        deviceId: "dev-1",
        deviceKey: "key-1",
        pairedAt: new Date().toISOString(),
        lastConnectedAt: new Date().toISOString(),
      };
      await sessionStore.saveSession(session);

      let sseClosed = false;
      let sseConnectedCount = 0;

      const repo = new ConnectionRepository({
        sessionStore,
        fetchFn: async (url) => {
          const urlStr = String(url);
          if (urlStr.includes("/api/v3/identity")) {
            return new Response(
              JSON.stringify({
                serverId: "srv-lifecycle",
                displayName: "Host-PC",
                protocolVersion: "v3",
              }),
              { status: 200 }
            );
          }
          if (urlStr.includes("/api/v3/catalog")) {
            return new Response(JSON.stringify({ plugins: [] }), { status: 200 });
          }
          if (urlStr.includes("/api/v3/state")) {
            return new Response(JSON.stringify({ revision: 3, states: {} }), { status: 200 });
          }
          return new Response("Not found", { status: 404 });
        },
        sseClient: {
          connect: () => {
            sseConnectedCount++;
            sseClosed = false;
            return {
              close: () => {
                sseClosed = true;
              },
            };
          },
        },
      });

      await repo.connectWithSession(session);
      expect(sseConnectedCount).toBe(1);
      expect(sseClosed).toBe(false);

      // App transitions to background
      await repo.setBackgrounded(true);
      expect(repo.getState().isBackgrounded).toBe(true);
      expect(sseClosed).toBe(true);

      // App returns to foreground
      await repo.setBackgrounded(false);
      expect(repo.getState().isBackgrounded).toBe(false);
      expect(sseConnectedCount).toBe(2);
      expect(repo.getState().status).toBe("connected");

      repo.destroy();
    });

    it("resets pull-to-refresh spinner in controller finally block even when refresh fails", async () => {
      const memoryStore = new InMemorySecureKeyValueStore();
      const sessionStore = new SessionStore(memoryStore);

      const repo = new ConnectionRepository({
        sessionStore,
      });

      const controller = new ControlDashboardController(repo);

      // Refreshing without active connection throws
      await controller.refreshAll();

      expect(controller.isRefreshing).toBe(false);
      expect(controller.errorMessage).toBe("当前未连接到服务器");

      controller.destroy();
      repo.destroy();
    });
  });

  describe("Requirement Conformance Gaps (it.fails strict xfail)", () => {
    it.fails(
      "[GAP-MOB-03] ConnectionRepository ignores 'state.changed' SSE events because it only matches 'state_changed'",
      async () => {
        const memoryStore = new InMemorySecureKeyValueStore();
        const sessionStore = new SessionStore(memoryStore);

        const session: PairedSession = {
          serverId: "srv-sse-dot-syntax",
          serverDisplayName: "Host-PC",
          hostUrl: "http://192.168.1.50:8080",
          deviceId: "dev-1",
          deviceKey: "key-1",
          pairedAt: new Date().toISOString(),
          lastConnectedAt: new Date().toISOString(),
        };
        await sessionStore.saveSession(session);

        let sseHandler: ((evt: SseEvent) => void) | null = null;

        const repo = new ConnectionRepository({
          sessionStore,
          fetchFn: async (url) => {
            const urlStr = String(url);
            if (urlStr.includes("/api/v3/identity")) {
              return new Response(
                JSON.stringify({
                  serverId: "srv-sse-dot-syntax",
                  displayName: "Host-PC",
                  protocolVersion: "v3",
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
          },
          sseClient: {
            connect: (_url, _headers, onEvt) => {
              sseHandler = onEvt;
              return { close: () => {} };
            },
          },
        });

        await repo.connectWithSession(session);

        // BEHAVIOR-SPEC.md line 238 states event: "state.changed" is standard dot notation
        await sseHandler!({
          event: "state.changed",
          data: JSON.stringify({
            revision: 2,
            pluginId: "ezwin.audio-device",
            state: { volume: 88 },
          }),
        });

        // Strict assertion per BEHAVIOR-SPEC.md: state should update
        expect(repo.getState().revision).toBe(2);
        expect(repo.getState().states["ezwin.audio-device"]).toEqual({ volume: 88 });

        repo.destroy();
      }
    );
  });
});
