import type {
  CatalogResponse,
  CommandExecutionResponse,
  DeviceDto,
  DeviceListResponse,
  PairingCompleteRequest,
  PairingCompleteResponse,
  PairingRequestResponse,
  ServerIdentityResponse,
  StateSnapshotResponse,
  UpdateDeviceRequest,
} from "./protocol";

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly statusText: string,
    public readonly errorBody?: unknown,
    message?: string
  ) {
    const body = errorBody as Record<string, unknown> | undefined;
    const extractedMessage =
      message ??
      (typeof body?.message === "string" ? body.message : undefined) ??
      (typeof body?.errorMessage === "string" ? body.errorMessage : undefined) ??
      (typeof body?.error === "string"
        ? body.error
        : typeof (body?.error as Record<string, unknown> | undefined)?.message === "string"
        ? ((body?.error as Record<string, unknown>).message as string)
        : undefined) ??
      (typeof body?.detail === "string" ? body.detail : undefined) ??
      (typeof body?.title === "string"
        ? `${body.title}${typeof body.detail === "string" ? `: ${body.detail}` : ""}`
        : undefined) ??
      `HTTP ${status}: ${statusText}`;
    super(String(extractedMessage));
    this.name = "ApiError";
  }
}

export { ApiError as EzWinApiError };

// RN's built-in URL does not implement hostname, protocol or port. Parse only
// the LAN authority syntax this app accepts, never a path or userinfo.
export function normalizeHostUrl(input: string): string {
  const match = /^(?:(https?):\/\/)?(localhost|\d{1,3}(?:\.\d{1,3}){3})(?::(\d{1,5}))?\/?$/i
    .exec(input.trim());
  if (!match) throw new Error("请输入局域网 IPv4 地址和可选端口，例如 192.168.1.100:8080。");

  const protocol = match[1]?.toLowerCase() ?? "http";
  let host = match[2].toLowerCase();
  const port = match[3] === undefined ? (protocol === "https" ? 443 : 8080) : Number(match[3]);
  if (host !== "localhost") {
    const octets = host.split(".").map(Number);
    const [a, b] = octets;
    if (octets.some((n) => n > 255) ||
        !(a === 127 || a === 10 || (a === 172 && b >= 16 && b <= 31) || (a === 192 && b === 168))) {
      throw new Error("只能连接局域网地址。");
    }
    host = octets.join(".");
  }
  if (port < 1 || port > 65535) throw new Error("端口必须在 1 至 65535 之间。");
  return `${protocol}://${host}:${port}`;
}

export function validateLanAddress(urlStr: string): boolean {
  try {
    normalizeHostUrl(urlStr);
    return true;
  } catch {
    return false;
  }
}

export interface EzWinApiClientOptions {
  baseUrl: string;
  deviceKey?: string;
  fetchFn?: typeof fetch;
  signal?: AbortSignal;
}

export class EzWinApiClient {
  public baseUrl: string;
  public deviceKey?: string;
  private readonly fetchFn: typeof fetch;
  private readonly signal?: AbortSignal;

  constructor(options: EzWinApiClientOptions) {
    this.baseUrl = normalizeHostUrl(options.baseUrl);
    this.deviceKey = options.deviceKey;
    this.fetchFn = options.fetchFn ?? globalThis.fetch;
    this.signal = options.signal;
  }

  private async request<T>(path: string, options: RequestInit = {}, timeoutMs = 10000): Promise<T> {
    const headers: Record<string, string> = {};
    if (this.deviceKey) headers.Authorization = `Bearer ${this.deviceKey}`;
    if (options.body) headers["Content-Type"] = "application/json";

    const controller = new AbortController();
    const abort = () => controller.abort();
    if (this.signal?.aborted) throw new Error("连接已取消。");
    this.signal?.addEventListener("abort", abort);
    const timer = setTimeout(abort, timeoutMs);
    try {
      const response = await this.fetchFn(`${this.baseUrl}${path}`, {
        ...options,
        headers,
        redirect: "error",
        signal: controller.signal,
      });
      if (!response.ok) {
        const errorBody = await response.json().catch(() => null);
        throw new ApiError(response.status, response.statusText, errorBody);
      }
      return response.status === 204 ? undefined as T : await response.json() as T;
    } catch (error) {
      if (controller.signal.aborted) {
        throw new Error(this.signal?.aborted ? "连接已取消。" : "请求超时，请检查电脑是否可达。");
      }
      throw error;
    } finally {
      clearTimeout(timer);
      this.signal?.removeEventListener("abort", abort);
    }
  }

  /**
   * Retrieves server identity and verifies protocol version compatibility (NET-11).
   */
  public async getIdentity(): Promise<ServerIdentityResponse> {
    const identity = await this.request<ServerIdentityResponse>("/api/v3/identity", {
      method: "GET",
    });

    if (identity?.protocolVersion !== "v3") {
      throw new ApiError(426, "Upgrade Required", undefined,
        `电脑协议版本不兼容（${identity?.protocolVersion ?? "未知"}），请更新电脑端或手机端。`);
    }
    if (typeof identity.serverId !== "string" || !identity.serverId.trim() ||
        typeof identity.displayName !== "string") {
      throw new Error("电脑返回的身份信息无效。");
    }

    return identity;
  }

  public async requestPairing(deviceName: string): Promise<PairingRequestResponse> {
    return this.request<PairingRequestResponse>("/api/v3/pairing/request", {
      method: "POST",
      body: JSON.stringify({ deviceName }),
    });
  }

  public async completePairing(
    req: PairingCompleteRequest
  ): Promise<PairingCompleteResponse> {
    return this.request<PairingCompleteResponse>("/api/v3/pairing/complete", {
      method: "POST",
      body: JSON.stringify(req),
    });
  }
  /**
   * Cancels active pairing request synchronously on host (PAIR-10).
   */
  public async cancelPairing(pairingRequestId: string): Promise<void> {
    await this.request<void>("/api/v3/pairing/cancel", {
      method: "POST",
      body: JSON.stringify({ pairingId: pairingRequestId }),
    });
  }

  public static async cancelPairing(
    host: string,
    port: number | string,
    pairingRequestId: string,
    fetchFn?: typeof fetch
  ): Promise<void> {
    const baseUrl = normalizeHostUrl(`http://${host}:${port}`);
    const client = new EzWinApiClient({ baseUrl, fetchFn });
    await client.cancelPairing(pairingRequestId);
  }

  public async getCatalog(): Promise<CatalogResponse> {
    const catalog = await this.request<CatalogResponse>("/api/v3/catalog");
    if (!Array.isArray(catalog?.plugins)) throw new Error("电脑返回了无效的插件目录。");
    return catalog;
  }

  public async getState(): Promise<StateSnapshotResponse> {
    const snapshot = await this.request<StateSnapshotResponse>("/api/v3/state");
    if (!Number.isSafeInteger(snapshot?.revision) || snapshot.revision < 0 ||
        !snapshot.states || typeof snapshot.states !== "object" || Array.isArray(snapshot.states)) {
      throw new Error("电脑返回了无效的状态快照。");
    }
    return snapshot;
  }

  public async getDevices(): Promise<DeviceListResponse> {
    return this.request<DeviceListResponse>("/api/v3/devices", {
      method: "GET",
    });
  }

  public async updateDevice(
    deviceId: string,
    deviceName: string
  ): Promise<DeviceDto> {
    const body: UpdateDeviceRequest = { deviceName };
    return this.request<DeviceDto>(`/api/v3/devices/${encodeURIComponent(deviceId)}`, {
      method: "PUT",
      body: JSON.stringify(body),
    });
  }

  public async deleteDevice(deviceId: string): Promise<void> {
    await this.request<void>(`/api/v3/devices/${encodeURIComponent(deviceId)}`, {
      method: "DELETE",
    });
  }

  public async executeCommand(
    pluginId: string,
    commandId: string,
    params?: unknown
  ): Promise<CommandExecutionResponse> {
    const path = `/api/v3/commands/${encodeURIComponent(pluginId)}/${encodeURIComponent(commandId)}`;
    return this.request<CommandExecutionResponse>(path, {
      method: "POST",
      body: params !== undefined ? JSON.stringify(params) : undefined,
    }, 120000);
  }
}
