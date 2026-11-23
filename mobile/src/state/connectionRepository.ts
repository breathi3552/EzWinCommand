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
import type { MdnsDiscoveryClient } from "../discovery/mdnsDiscoveryClient";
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

export {
  type SseEvent,
  type SseEventHandler,
  type SseErrorHandler,
  type ISseConnection,
  type ISseClient,
  FetchSseClient,
  XhrSseClient,
  createDefaultSseClient,
} from "../api/sseClient";
import {
  type ISseConnection,
  type ISseClient,
  createDefaultSseClient,
} from "../api/sseClient";

export interface ConnectionRepositoryOptions {
  sessionStore: SessionStore;
  fetchFn?: typeof fetch;
  sseClient?: ISseClient;
  reconnectDelays?: number[];
  scheduleTimer?: (fn: () => void, delay: number) => unknown;
  clearTimer?: (handle: unknown) => void;
  discoveryClient?: MdnsDiscoveryClient;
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
  private readonly reconnectDelays: number[];
  private readonly scheduleTimer: (fn: () => void, delay: number) => unknown;
  private readonly clearTimer: (handle: unknown) => void;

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
  private reconnectAttempt = 0;
  private reconnectTimer: unknown = null;
  private connectionEpoch = 0;
  private unsubDiscovery: (() => void) | null = null;

  constructor(options: ConnectionRepositoryOptions) {
    this.sessionStore = options.sessionStore;
    this.fetchFn = options.fetchFn;
    this.sseClient = options.sseClient ?? createDefaultSseClient(this.fetchFn);
    this.reconnectDelays = options.reconnectDelays ?? [1000, 2000, 4000, 8000, 15000];
    this.scheduleTimer =
      options.scheduleTimer ?? ((fn, delay) => setTimeout(fn, delay));
    this.clearTimer =
      options.clearTimer ??
      ((handle) => {
        clearTimeout(handle as number);
      });

    if (options.discoveryClient) {
      this.unsubDiscovery = options.discoveryClient.onServersChanged(async (servers) => {
        const currentSession = this.state.session;
        if (!currentSession) return;
        const matched = servers.find((s) => s.serverId === currentSession.serverId);
        if (matched && matched.hostUrl !== currentSession.hostUrl) {
          await this.sessionStore.updateSessionHost(matched.serverId, matched.hostUrl);
          if (this.state.status === "reconnecting" || this.state.status === "connecting") {
            const updated = { ...currentSession, hostUrl: matched.hostUrl };
            await this.connectWithSession(updated);
          }
        }
      });
    }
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
    this.connectionEpoch++;
    this.clearReconnectTimer();
    this.reconnectAttempt = 0;
    this.closeSse();
    this.updateState({
      status: "connecting",
      session,
      errorMessage: null,
    });

    if (!validateLanAddress(session.hostUrl)) {
      this.updateState({
        status: "idle",
        errorMessage: `目标地址 '${session.hostUrl}' 不是有效的局域网地址。`,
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
          errorMessage: `服务器标识不匹配：期望 ${session.serverId}，收到 ${identity.serverId}`,
        });
        this.scheduleReconnect();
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
    } catch (err: unknown) {
      if (err instanceof ApiError && (err.status === 401 || err.status === 403)) {
        await this.handleAuthFailure(err);
      } else {
        this.updateState({
          status: "reconnecting",
          errorMessage:
            err instanceof Error ? err.message : "连接服务器失败，正在重试...",
        });
        this.scheduleReconnect();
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

    try {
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
    } catch (err: unknown) {
      if (this.pendingPairing) {
        this.updateState({
          status: "pairing",
          errorMessage: err instanceof Error ? err.message : "配对验证失败",
        });
      }
      throw err;
    }
  }

  public cancelPairing(): void {
    this.connectionEpoch++;
    const pending = this.pendingPairing;
    this.pendingPairing = null;
    this.clearReconnectTimer();

    if (pending) {
      const client = new EzWinApiClient({
        baseUrl: pending.hostUrl,
        fetchFn: this.fetchFn,
      });
      client.cancelPairing(pending.pairingId).catch(() => {});
    }

    this.updateState({ status: "idle", errorMessage: null });
  }

  public disconnect(): void {
    this.connectionEpoch++;
    this.clearReconnectTimer();
    this.reconnectAttempt = 0;
    this.closeSse();
    this.sessionStore.setActiveServerId(null).catch(() => {});
    this.updateState({
      status: "idle",
      session: null,
      catalog: null,
      states: {},
      revision: 0,
      errorMessage: null,
    });
  }

  public acknowledgeTerminated(): void {
    const currentSession = this.state.session;
    this.disconnect();
    if (currentSession) {
      this.sessionStore.removeSession(currentSession.serverId).catch(() => {});
    }
  }

  public destroy(): void {
    this.clearReconnectTimer();
    this.closeSse();
    if (this.unsubDiscovery) {
      this.unsubDiscovery();
      this.unsubDiscovery = null;
    }
  }


  public clearReconnectTimer(): void {
    if (this.reconnectTimer) {
      try {
        this.clearTimer(this.reconnectTimer);
      } catch {}
      this.reconnectTimer = null;
    }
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

    if (eventType === "state_changed" || eventType === "state.changed") {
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
    } else if (eventType === "catalog_changed" || eventType === "plugin.catalog_changed") {
      await this.refreshCatalog();
    } else if (eventType === "device.revoked" || eventType === "device_revoked") {
      try {
        const payload = typeof event.data === "string" ? JSON.parse(event.data) : event.data;
        if (payload?.deviceId && this.state.session?.deviceId === payload.deviceId) {
          await this.handleAuthFailure(new ApiError(401, "此设备的访问授权已被电脑端移除"));
        }
      } catch {
        // ignore JSON parse error
      }
    }
  }

  private async handleSseError(error: unknown): Promise<void> {
    if (this.isSelfRevoking || this.state.status === "idle" || this.state.status === "terminated") {
      return;
    }

    if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
      await this.handleAuthFailure(error);
      return;
    }

    // Reconnecting state with exponential backoff (MEDIA-12, MEDIA-15)
    this.updateState({
      status: "reconnecting",
      errorMessage:
        error instanceof Error ? error.message : "事件流连接已断开，正在重试...",
    });

    this.scheduleReconnect();
  }

  public scheduleReconnect(): void {
    this.clearReconnectTimer();

    if (
      this.state.status === "idle" ||
      this.state.status === "terminated" ||
      this.state.isBackgrounded ||
      !this.state.session
    ) {
      return;
    }

    const delayIndex = Math.min(this.reconnectAttempt, this.reconnectDelays.length - 1);
    const delay = this.reconnectDelays[delayIndex];
    this.reconnectAttempt++;

    this.reconnectTimer = this.scheduleTimer(async () => {
      this.reconnectTimer = null;
      await this.attemptReconnect();
    }, delay);
  }

  private shouldAbortReconnect(epoch: number, serverId?: string): boolean {
    const currentState = this.getState();
    if (this.connectionEpoch !== epoch) return true;
    if (currentState.status === "idle" || currentState.status === "terminated") return true;
    if (currentState.isBackgrounded) return true;
    if (serverId && currentState.session?.serverId !== serverId) return true;
    return false;
  }

  public async attemptReconnect(): Promise<void> {
    const currentSession = this.getState().session;
    if (!currentSession || this.shouldAbortReconnect(this.connectionEpoch)) {
      return;
    }

    const epoch = this.connectionEpoch;

    // NET-14 Scenario B: Always fetch latest session from sessionStore before reconnecting
    const freshSession = await this.sessionStore.getSession(currentSession.serverId);
    if (this.shouldAbortReconnect(epoch, currentSession.serverId)) {
      return;
    }

    const session = freshSession ?? currentSession;
    if (freshSession && freshSession.hostUrl !== currentSession.hostUrl) {
      this.updateState({ session: freshSession });
    }

    try {
      const probeClient = new EzWinApiClient({
        baseUrl: session.hostUrl,
        fetchFn: this.fetchFn,
      });

      const identity = await probeClient.getIdentity();

      if (this.shouldAbortReconnect(epoch, session.serverId)) {
        return;
      }

      if (identity.serverId !== session.serverId) {
        this.updateState({
          status: "reconnecting",
          errorMessage: `服务器标识不匹配：期望 ${session.serverId}，收到 ${identity.serverId}`,
        });
        this.scheduleReconnect();
        return;
      }

      if (identity.displayName && identity.displayName !== session.serverDisplayName) {
        session.serverDisplayName = identity.displayName;
        await this.sessionStore.saveSession(session);
      }

      const client = this.getApiClient(session);
      if (!client) return;

      const [catalog, snapshot] = await Promise.all([
        client.getCatalog(),
        client.getState(),
      ]);

      if (this.shouldAbortReconnect(epoch, session.serverId)) {
        return;
      }

      this.reconnectAttempt = 0;
      this.updateState({
        status: "connected",
        session,
        catalog,
        states: snapshot.states || {},
        revision: snapshot.revision || 0,
        errorMessage: null,
      });

      if (!this.getState().isBackgrounded) {
        this.startSse(session, snapshot.revision || 0);
      }
    } catch (err: unknown) {
      if (this.shouldAbortReconnect(epoch, session.serverId)) {
        return;
      }

      if (err instanceof ApiError && (err.status === 401 || err.status === 403)) {
        await this.handleAuthFailure(err);
      } else {
        this.updateState({
          status: "reconnecting",
          errorMessage:
            err instanceof Error ? err.message : "无法连接至服务器，正在重试...",
        });
        this.scheduleReconnect();
      }
    }
  }

  private async handleAuthFailure(err: unknown): Promise<void> {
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
        this.clearReconnectTimer();
        this.closeSse();
        await this.sessionStore.removeSession(currentSession.serverId);
        this.updateState({
          status: "terminated",
          session: currentSession,
          catalog: null,
          states: {},
          revision: 0,
          errorMessage: "此设备的访问授权已被电脑端移除或已失效",
        });
        return;
      }
    } catch {
      // Identity check failed (server unreachable / network down) -> retain session! (DEV-13)
    }

    // Retain session and stay in reconnecting
    this.updateState({
      status: "reconnecting",
      errorMessage: "凭据校验异常，正在重试连接...",
    });
    this.scheduleReconnect();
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
      // Disconnect SSE and cancel pending reconnect timer while backgrounded (APP-15)
      this.clearReconnectTimer();
      this.closeSse();
    } else {
      // Returning to foreground: restore state and reconnect SSE
      if (this.state.session) {
        await this.connectWithSession(this.state.session);
      }
    }
  }

  /**
   * Dispatches refresh commands to active plugins and pulls full state snapshot (MEDIA-14).
   */
  public async refreshAll(): Promise<void> {
    const client = this.getApiClient();
    if (!client) {
      throw new Error("当前未连接到服务器");
    }

    if (this.state.catalog?.plugins) {
      for (const plugin of this.state.catalog.plugins) {
        const cmdNames = (plugin.commands || []).map((c) => c.id);
        if (cmdNames.includes("refresh")) {
          try {
            await client.executeCommand(plugin.id, "refresh");
          } catch {}
        } else if (cmdNames.includes("refresh_devices")) {
          try {
            await client.executeCommand(plugin.id, "refresh_devices");
          } catch {}
        }
      }
    }

    const [catalog, snapshot] = await Promise.all([
      client.getCatalog(),
      client.getState(),
    ]);

    this.updateState({
      catalog,
      states: snapshot.states || {},
      revision: Math.max(this.state.revision, snapshot.revision || 0),
      errorMessage: null,
    });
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
