import { vi, type Mock } from "vitest";
import { MdnsDiscoveryClient } from "../src/discovery/mdnsDiscoveryClient";
import { createNativeMdnsScannerAdapter, type NativeZeroconfLike } from "../src/discovery/nativeMdnsAdapter";
import { ConnectionController } from "../src/screens/ConnectionController";
import { ConnectionRepository } from "../src/state/connectionRepository";
import { ExpoSecureKeyValueStore, SessionStore, type ISecureKeyValueStore } from "../src/storage/sessionStore";
import { InMemorySecureKeyValueStore } from "./memorySecureStore";

export const pc = "http://192.168.1.50:8080";
export const issued = { serverId: "office-pc", deviceId: "android", deviceKey: "test-credential", protocolVersion: "v3" };
export const pairingId = "request-to-office";
export const deviceName = "Living room phone";
export const pendingPairing = () => Response.json({
  pairingId, deviceName, status: "pending", expiresAt: new Date(Date.now() + 60_000).toISOString(),
});
export const identity = (serverId = issued.serverId, protocolVersion = "v3") => Response.json({
  serverId, protocolVersion, displayName: "Office PC", port: 8080,
});

class NativeScan implements NativeZeroconfLike {
  private readonly listeners = new Map<string, (...args: unknown[]) => void>();
  readonly scan = vi.fn<NativeZeroconfLike["scan"]>();
  readonly stop = vi.fn();
  on(event: string, listener: (...args: unknown[]) => void) {
    this.listeners.set(event, listener);
  }
  removeAllListeners() { this.listeners.clear(); }
  callback(event: string) {
    const listener = this.listeners.get(event);
    if (!listener) throw new Error(`No native listener: ${event}`);
    return listener;
  }
  announce(name: string, address: string, attributes: Record<string, unknown> = {}) {
    this.callback("resolved")({ name, host: address, port: 8080, ...attributes });
  }
}

interface HttpRequest {
  host: string;
  path: string;
  method: string;
  body?: unknown;
  authorization: string | null;
  signal?: RequestInit["signal"];
}

type Reply = (request: HttpRequest) => Response | Promise<Response>;

export interface ConnectionHarness {
  controller: ConnectionController;
  repo: ConnectionRepository;
  store: SessionStore;
  secure: ISecureKeyValueStore & { setItemAsync: Mock<ISecureKeyValueStore["setItemAsync"]> };
  requests: HttpRequest[];
  respond(host: string, path: string, reply: Reply): void;
  pairable(host?: string): void;
  control(host?: string): void;
  scan(): NativeScan;
  dispose(): void;
}

export async function connectionHarness(): Promise<ConnectionHarness> {
  const memory = new InMemorySecureKeyValueStore();
  const secure = {
    getItemAsync: (key: string) => memory.getItemAsync(key),
    setItemAsync: vi.fn((key: string, data: string) => memory.setItemAsync(key, data)),
    deleteItemAsync: (key: string) => memory.deleteItemAsync(key),
  };
  const store = new SessionStore(new ExpoSecureKeyValueStore(secure));
  const requests: HttpRequest[] = [];
  const routes = new Map<string, Reply>();
  function respond(host: string, path: string, response: Reply) {
    routes.set(`${host}/api/v3/${path}`, response);
  }
  const fetchFn: typeof fetch = async (input, options) => {
    const url = String(input);
    const [host, path] = url.split("/api/v3/");
    const request = {
      host, path, method: options?.method ?? "GET", signal: options?.signal,
      body: options?.body == null ? undefined : JSON.parse(String(options.body)),
      authorization: new Headers(options?.headers).get("Authorization"),
    };
    requests.push(request);
    return routes.get(url)?.(request) ?? new Response(null, { status: 404 });
  };
  const scans: NativeScan[] = [];
  const discoveryClient = new MdnsDiscoveryClient({ fetchFn, scannerAdapter: createNativeMdnsScannerAdapter({
    zeroconfFactory: () => {
      const scan = new NativeScan();
      scans.push(scan);
      return scan;
    },
  }) });
  const repo = new ConnectionRepository({
    sessionStore: store, discoveryClient, fetchFn, sseClient: { connect: () => ({ close() {} }) },
  });
  const controller = new ConnectionController({ connectionRepo: repo, discoveryClient, sessionStore: store });
  await controller.init();

  const pairable = (host = pc) => {
    respond(host, "identity", () => identity());
    respond(host, "pairing/request", pendingPairing);
    respond(host, "pairing/cancel", () => new Response(null, { status: 204 }));
  };
  const control = (host = pc) => {
    const protectedResponse = (body: unknown) => ({ authorization }: HttpRequest) =>
      authorization === `Bearer ${issued.deviceKey}` ? Response.json(body) : new Response(null, { status: 401 });
    respond(host, "catalog", protectedResponse({ plugins: [] }));
    respond(host, "state", protectedResponse({ revision: 7, states: {} }));
  };
  return {
    controller, repo, store, secure, requests, respond, pairable, control,
    scan: () => scans.at(-1)!,
    dispose() { controller.destroy(); repo.destroy(); },
  };
}
