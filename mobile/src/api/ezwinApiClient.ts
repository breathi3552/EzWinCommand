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

/**
 * Normalizes host address into full URL form http://ip:port without trailing slashes.
 * Default port is 8080 if not specified.
 */
export function normalizeHostUrl(input: string): string {
  let cleaned = input.trim().replace(/\/+$/, "");
  if (!/^https?:\/\//i.test(cleaned)) {
    cleaned = `http://${cleaned}`;
  }

  const url = new URL(cleaned);
  let port = url.port;
  if (!port) {
    port = url.protocol === "https:" ? "443" : "8080";
  }

  return `${url.protocol}//${url.hostname}:${port}`;
}

/**
 * RFC1918 and Localhost check (NET-10).
 * App restricts HTTP target to localhost and RFC1918 private IPv4 ranges.
 */
export function validateLanAddress(urlStr: string): boolean {
  try {
    const url = new URL(urlStr);
    const host = url.hostname.toLowerCase();

    if (host === "localhost" || host === "127.0.0.1") {
      return true;
    }

    const ipv4Regex = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/;
    const match = host.match(ipv4Regex);
    if (!match) {
      return false;
    }

    const [_, aStr, bStr, cStr, dStr] = match;
    const a = parseInt(aStr, 10);
    const b = parseInt(bStr, 10);
    const c = parseInt(cStr, 10);
    const d = parseInt(dStr, 10);

    if ([a, b, c, d].some((octet) => octet < 0 || octet > 255)) {
      return false;
    }

    // 127.0.0.0/8 (Loopback)
    if (a === 127) return true;

    // 10.0.0.0/8 (RFC1918)
    if (a === 10) return true;

    // 172.16.0.0/12 (RFC1918: 172.16.0.0 – 172.31.255.255)
    if (a === 172 && b >= 16 && b <= 31) return true;

    // 192.168.0.0/16 (RFC1918)
    if (a === 192 && b === 168) return true;

    return false;
  } catch {
    return false;
  }
}

export interface EzWinApiClientOptions {
  baseUrl: string;
  deviceKey?: string;
  fetchFn?: typeof fetch;
}

export class EzWinApiClient {
  public baseUrl: string;
  public deviceKey?: string;
  private readonly fetchFn: typeof fetch;

  constructor(options: EzWinApiClientOptions) {
    this.baseUrl = normalizeHostUrl(options.baseUrl);
    this.deviceKey = options.deviceKey;
    this.fetchFn = options.fetchFn ?? globalThis.fetch;
  }

  private async request<T>(path: string, options: RequestInit = {}): Promise<T> {
    const url = `${this.baseUrl}${path.startsWith("/") ? path : `/${path}`}`;
    const headers: Record<string, string> = {};
    if (options.headers) {
      if (typeof Headers !== "undefined" && options.headers instanceof Headers) {
        options.headers.forEach((val: string, key: string) => {
          headers[key] = val;
        });
      } else if (Array.isArray(options.headers)) {
        (options.headers as [string, string][]).forEach(([key, val]) => {
          headers[key] = val;
        });
      } else {
        Object.assign(headers, options.headers);
      }
    }

    if (this.deviceKey && !headers["Authorization"] && !headers["authorization"]) {
      headers["Authorization"] = `Bearer ${this.deviceKey}`;
    }

    if (options.body && !headers["Content-Type"] && !headers["content-type"]) {
      headers["Content-Type"] = "application/json";
    }

    const response = await this.fetchFn(url, {
      ...options,
      headers,
    });

    if (!response.ok) {
      let errorBody: any = null;
      try {
        errorBody = await response.json();
      } catch {
        // ignore non-json response
      }
      throw new ApiError(response.status, response.statusText, errorBody);
    }

    if (response.status === 204) {
      return undefined as unknown as T;
    }

    return (await response.json()) as T;
  }

  /**
   * Retrieves server identity and verifies protocol version compatibility (NET-11).
   */
  public async getIdentity(): Promise<ServerIdentityResponse> {
    const identity = await this.request<ServerIdentityResponse>("/api/v3/identity", {
      method: "GET",
    });

    if (identity.protocolVersion !== "v3") {
      throw new Error(
        `Incompatible server protocol version: '${identity.protocolVersion}'. Client requires 'v3'.`
      );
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
  public async cancelPairing(requestId: string): Promise<void> {
    await this.request<void>("/api/pair/cancel", {
      method: "POST",
      body: JSON.stringify({ requestId }),
    });
  }

  public static async cancelPairing(
    host: string,
    port: number | string,
    requestId: string,
    fetchFn?: typeof fetch
  ): Promise<void> {
    const baseUrl = normalizeHostUrl(`http://${host}:${port}`);
    const client = new EzWinApiClient({ baseUrl, fetchFn });
    await client.cancelPairing(requestId);
  }

  public async getCatalog(): Promise<CatalogResponse> {
    return this.request<CatalogResponse>("/api/v3/catalog", {
      method: "GET",
    });
  }

  public async getState(): Promise<StateSnapshotResponse> {
    return this.request<StateSnapshotResponse>("/api/v3/state", {
      method: "GET",
    });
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
    params?: any
  ): Promise<CommandExecutionResponse> {
    const path = `/api/v3/commands/${encodeURIComponent(pluginId)}/${encodeURIComponent(commandId)}`;
    return this.request<CommandExecutionResponse>(path, {
      method: "POST",
      body: params !== undefined ? JSON.stringify(params) : undefined,
    });
  }
}
