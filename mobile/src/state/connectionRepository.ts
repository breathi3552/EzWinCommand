import {
  EzWinApiClient,
  normalizeHostUrl,
  validateLanAddress,
  ApiError,
} from "../api/ezwinApiClient";
import type {
  CatalogResponse,
  CommandExecutionResponse,
  DeviceDto,
  PairingRequestResponse,
  StateChangedEvent,
  StateSnapshotResponse,
} from "../api/protocol";
import type { PairedSession, SessionStore } from "../storage/sessionStore";

export type ConnectionStatus =
  | "idle"
  | "connecting"
  | "pairing"
  | "connected"
  | "reconnecting"
  | "terminated";

export interface ConnectionState {
  status: ConnectionStatus;
  session: PairedSession | null;
  catalog: CatalogResponse | null;
  states: Record<string, any>;
  revision: number;
  errorMessage: string | null;
  isBackgrounded: boolean;
}

export interface ISseConnection {
  close(): void;
}

export type SseEventHandler = (event: {
  event?: string;
  data: string;
  id?: string;
}) => void | Promise<void>;

export type SseErrorHandler = (error: any) => void;

export interface ISseClient {
  connect(
    url: string,
    headers: Record<string, string>,
    onEvent: SseEventHandler,
    onError: SseErrorHandler
  ): ISseConnection;
}

/**
 * Standard fetch-based SSE client implementation for runtime
 */
export class FetchSseClient implements ISseClient {
  constructor(private readonly fetchFn: typeof fetch = globalThis.fetch) {}

  connect(
    url: string,
    headers: Record<string, string>,
    onEvent: SseEventHandler,
    onError: SseErrorHandler
  ): ISseConnection {
    const controller = new AbortController();

    (async () => {
      try {
        const response = await this.fetchFn(url, {
          headers: {
            Accept: "text/event-stream",
            ...headers,
          },
          signal: controller.signal,
        });

        if (!response.ok) {
          onError(new ApiError(response.status, response.statusText));
          return;
        }

        if (!response.body) {
          return;
        }

        const reader = response.body.getReader();
        const decoder = new TextDecoder();
        let buffer = "";

        while (!controller.signal.aborted) {
          const { done, value } = await reader.read();
          if (done) break;

          buffer += decoder.decode(value, { stream: true });
          const lines = buffer.split("\n");
          buffer = lines.pop() ?? "";

          let currentEvent = "";
          let currentData = "";
          let currentId = "";

          for (const line of lines) {
            const trimmed = line.trim();
            if (trimmed === "") {
              if (currentData) {
                onEvent({
                  event: currentEvent || undefined,
                  data: currentData,
                  id: currentId || undefined,
                });
                currentEvent = "";
                currentData = "";
                currentId = "";
              }
              continue;
            }

            if (trimmed.startsWith(":")) {
              // Comment / keepalive
              continue;
            }

            if (trimmed.startsWith("event:")) {
              currentEvent = trimmed.slice(6).trim();
            } else if (trimmed.startsWith("data:")) {
              currentData = currentData
                ? `${currentData}\n${trimmed.slice(5).trim()}`
                : trimmed.slice(5).trim();
            } else if (trimmed.startsWith("id:")) {
              currentId = trimmed.slice(3).trim();
            }
          }
        }
      } catch (err) {
        if (!controller.signal.aborted) {
          onError(err);
        }
      }
    })();

    return {
      close: () => controller.abort(),
    };
  }
}

export interface ConnectionRepositoryOptions {
  sessionStore: SessionStore;
  fetchFn?: typeof fetch;
  sseClient?: ISseClient;
}

export type StateListener = (state: ConnectionState) => void;

interface PendingPairingContext {
  pairingId: string;
  serverId: string;
  serverDisplayName: string;
  hostUrl: string;
}

export class ConnectionRepository {
  private readonly sessionStore: SessionStore;
  private readonly fetchFn?: typeof fetch;
  private readonly sseClient: ISseClient;

  private state: ConnectionState = {
    status: "idle",
    session: null,
    catalog: null,
    states: {},
    revision: 0,
    errorMessage: null,
    isBackgrounded: false,
  };

  private listeners: Set<StateListener> = new Set();
  private activeSseConnection: ISseConnection | null = null;
  private pendingPairing: PendingPairingContext | null = null;
  private isSelfRevoking = false;

  constructor(options: ConnectionRepositoryOptions) {
    this.sessionStore = options.sessionStore;
    this.fetchFn = options.fetchFn;
    this.sseClient = options.sseClient ?? new FetchSseClient(this.fetchFn);
  }

  public getState(): ConnectionState {
    return this.state;
  }

  public subscribe(listener: StateListener): () => void {
    this.listeners.add(listener);
    listener(this.state);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private updateState(partial: Partial<ConnectionState>): void {
    this.state = {
      ...this.state,
      ...partial,
    };
    for (const listener of this.listeners) {
      listener(this.state);
    }
  }

  private getApiClient(session?: PairedSession | null): EzWinApiClient | null {
    const s = session ?? this.state.session;
    if (!s) return null;
    return new EzWinApiClient({
      baseUrl: s.hostUrl,
      deviceKey: s.deviceKey,
      fetchFn: this.fetchFn,
    });
  }

  public async restoreActiveSession(): Promise<void> {
    const active = await this.sessionStore.getActiveSession();
    if (!active) {
      this.updateState({ status: "idle", session: null });
      return;
    }

    await this.connectWithSession(active);
  }

  public async connectWithSession(session: PairedSession): Promise<void> {
    this.closeSse();
    this.updateState({
      status: "connecting",
      session,
      errorMessage: null,
    });

    if (!validateLanAddress(session.hostUrl)) {
      this.updateState({
        status: "idle",
        errorMessage: `Target address '${session.hostUrl}' is not a valid LAN address.`,
      });
      return;
    }

    try {
      const probeClient = new EzWinApiClient({
        baseUrl: session.hostUrl,
        fetchFn: this.fetchFn,
      });

      const identity = await probeClient.getIdentity();

      // Check server identity
      if (identity.serverId !== session.serverId) {
        this.updateState({
          status: "reconnecting",
          errorMessage: `Server identity mismatch. Expected ${session.serverId}, got ${identity.serverId}`,
        });
        return;
      }

      // If server display name updated, persist
      if (identity.displayName && identity.displayName !== session.serverDisplayName) {
        session.serverDisplayName = identity.displayName;
        await this.sessionStore.saveSession(session);
      }

      const client = this.getApiClient(session)!;
      const [catalog, snapshot] = await Promise.all([
        client.getCatalog(),
        client.getState(),
      ]);

      this.updateState({
        status: "connected",
        session,
        catalog,
        states: snapshot.states || {},
        revision: snapshot.revision || 0,
        errorMessage: null,
      });

      if (!this.state.isBackgrounded) {
        this.startSse(session, snapshot.revision || 0);
      }
    } catch (err: any) {
      if (err instanceof ApiError && (err.status === 401 || err.status === 403)) {
        await this.handleAuthFailure(err);
      } else {
        this.updateState({
          status: "reconnecting",
          errorMessage: err.message || "Failed to connect to server.",
        });
      }
    }
  }

  public async initiatePairing(
    hostUrlInput: string,
    deviceName: string
  ): Promise<PairingRequestResponse> {
    const hostUrl = normalizeHostUrl(hostUrlInput);
    if (!validateLanAddress(hostUrl)) {
      throw new Error(`Target address '${hostUrl}' is not a valid LAN address.`);
    }

    this.updateState({ status: "connecting", errorMessage: null });

    const client = new EzWinApiClient({
      baseUrl: hostUrl,
      fetchFn: this.fetchFn,
    });

    const identity = await client.getIdentity();
    const reqResponse = await client.requestPairing(deviceName);

    this.pendingPairing = {
      pairingId: reqResponse.pairingId,
      serverId: identity.serverId,
      serverDisplayName: identity.displayName,
      hostUrl,
    };

    this.updateState({ status: "pairing", errorMessage: null });
    return reqResponse;
  }

  public async submitPairingCode(code: string): Promise<void> {
    const pending = this.pendingPairing;
    if (!pending) {
      throw new Error("No pairing request in progress");
    }

    // Validate strictly 4 ASCII digits (PAIR-04)
    const trimmedCode = code.trim();
    if (!/^\d{4}$/.test(trimmedCode)) {
      throw new Error("Pairing code must be exactly 4 digits");
    }

    this.updateState({ status: "connecting", errorMessage: null });

    const client = new EzWinApiClient({
      baseUrl: pending.hostUrl,
      fetchFn: this.fetchFn,
    });

    const completeRes = await client.completePairing({
      pairingId: pending.pairingId,
      serverId: pending.serverId,
      code: trimmedCode,
    });

    const session: PairedSession = {
      serverId: completeRes.serverId,
      serverDisplayName: pending.serverDisplayName,
      hostUrl: pending.hostUrl,
      deviceId: completeRes.deviceId,
      deviceKey: completeRes.deviceKey,
      pairedAt: new Date().toISOString(),
      lastConnectedAt: new Date().toISOString(),
    };

    // Save with read-back verification (PAIR-12)
    await this.sessionStore.saveSession(session);
    this.pendingPairing = null;

    await this.connectWithSession(session);
  }

  public cancelPairing(): void {
    this.pendingPairing = null;
    this.updateState({ status: "idle", errorMessage: null });
  }

  public disconnect(): void {
    this.closeSse();
    this.updateState({
      status: "idle",
      session: null,
      catalog: null,
      states: {},
      revision: 0,
      errorMessage: null,
    });
  }

  private startSse(session: PairedSession, sinceRevision: number): void {
    this.closeSse();

    const sseUrl = `${session.hostUrl}/api/v3/events?since=${sinceRevision}`;
    const headers = {
      Authorization: `Bearer ${session.deviceKey}`,
    };

    this.activeSseConnection = this.sseClient.connect(
      sseUrl,
      headers,
      (event) => this.handleSseEvent(event),
      (error) => this.handleSseError(error)
    );
  }

  private closeSse(): void {
    if (this.activeSseConnection) {
      try {
        this.activeSseConnection.close();
      } catch {
        // ignore
      }
      this.activeSseConnection = null;
    }
  }

  private async handleSseEvent(event: {
    event?: string;
    data: string;
    id?: string;
  }): Promise<void> {
    const eventType = event.event || "message";

    if (eventType === "state_changed") {
      try {
        const payload: StateChangedEvent = JSON.parse(event.data);
        // Strictly enforce monotonic revision (MEDIA-11)
        if (payload.revision <= this.state.revision) {
          // Discard stale out-of-order event
          return;
        }

        this.updateState({
          revision: payload.revision,
          states: {
            ...this.state.states,
            [payload.pluginId]: payload.state,
          },
        });
      } catch {
        // ignore invalid JSON
      }
    } else if (eventType === "catalog_changed") {
      await this.refreshCatalog();
    }
  }

  private async handleSseError(error: any): Promise<void> {
    if (this.isSelfRevoking || this.state.status === "idle") {
      return;
    }

    if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
      await this.handleAuthFailure(error);
      return;
    }

    // Reconnecting state with backoff
    this.updateState({
      status: "reconnecting",
      errorMessage: error?.message || "Event stream disconnected",
    });
  }

  private async handleAuthFailure(err: any): Promise<void> {
    const currentSession = this.state.session;
    if (!currentSession) {
      this.updateState({ status: "idle", errorMessage: "Authentication failed" });
      return;
    }

    try {
      // Re-probe unauthenticated identity endpoint (DEV-12, DEV-13)
      const probeClient = new EzWinApiClient({
        baseUrl: currentSession.hostUrl,
        fetchFn: this.fetchFn,
      });
      const identity = await probeClient.getIdentity();

      if (identity.serverId === currentSession.serverId) {
        // Same server confirmed online, meaning our credentials were truly revoked! (DEV-12)
        this.closeSse();
        await this.sessionStore.removeSession(currentSession.serverId);
        this.updateState({
          status: "terminated",
          session: null,
          catalog: null,
          states: {},
          revision: 0,
          errorMessage: "Device credentials revoked by the host.",
        });
        return;
      }
    } catch {
      // Identity check failed (server unreachable / network down) -> retain session! (DEV-13)
    }

    // Retain session and stay in reconnecting
    this.updateState({
      status: "reconnecting",
      errorMessage: "Authentication error. Retrying...",
    });
  }

  public async refreshCatalog(): Promise<void> {
    const client = this.getApiClient();
    if (!client) return;
    try {
      const catalog = await client.getCatalog();
      this.updateState({ catalog });
    } catch {
      // ignore
    }
  }

  public async setBackgrounded(backgrounded: boolean): Promise<void> {
    if (this.state.isBackgrounded === backgrounded) {
      return;
    }

    this.updateState({ isBackgrounded: backgrounded });

    if (backgrounded) {
      // Disconnect SSE while backgrounded (APP-15)
      this.closeSse();
    } else {
      // Returning to foreground: restore state and reconnect SSE
      if (this.state.session) {
        await this.connectWithSession(this.state.session);
      }
    }
  }

  public async getDevices(): Promise<DeviceDto[]> {
    const client = this.getApiClient();
    if (!client) return [];
    const res = await client.getDevices();
    return res.devices;
  }

  public async renameDevice(deviceId: string, newName: string): Promise<DeviceDto> {
    const client = this.getApiClient();
    if (!client) throw new Error("No connected client");
    return client.updateDevice(deviceId, newName);
  }

  public async revokeDevice(deviceId: string): Promise<void> {
    const currentSession = this.state.session;
    const isSelf = currentSession && currentSession.deviceId === deviceId;

    if (isSelf) {
      this.isSelfRevoking = true;
    }

    try {
      const client = this.getApiClient();
      if (client) {
        await client.deleteDevice(deviceId);
      }
    } finally {
      if (isSelf) {
        this.closeSse();
        if (currentSession) {
          await this.sessionStore.removeSession(currentSession.serverId);
        }
        this.isSelfRevoking = false;
        this.updateState({
          status: "idle",
          session: null,
          catalog: null,
          states: {},
          revision: 0,
          errorMessage: null,
        });
      }
    }
  }

  public async executeCommand(
    pluginId: string,
    commandId: string,
    params?: any
  ): Promise<CommandExecutionResponse> {
    const client = this.getApiClient();
    if (!client) throw new Error("No connected client");
    return client.executeCommand(pluginId, commandId, params);
  }
}
