import { ApiError, EzWinApiClient, normalizeHostUrl } from "../api/ezwinApiClient";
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
import { createDefaultSseClient, type ISseClient, type ISseConnection, type SseEvent } from "../api/sseClient";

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

export type ConnectionStatus = "idle" | "connecting" | "pairing" | "connected" | "reconnecting" | "terminated";

export interface ConnectionState {
  status: ConnectionStatus;
  pairingPhase: PairingPhase["kind"] | null;
  pairingBusy: boolean;
  session: PairedSession | null;
  catalog: CatalogResponse | null;
  states: Record<string, any>;
  revision: number;
  errorMessage: string | null;
  isBackgrounded: boolean;
}

export interface ConnectionRepositoryOptions {
  sessionStore: SessionStore;
  fetchFn?: typeof fetch;
  sseClient?: ISseClient;
  discoveryClient?: MdnsDiscoveryClient;
}

export type StateListener = (state: ConnectionState) => void;

type PairingPhase =
  | { kind: "code"; request: PairingRequestResponse; serverId: string; serverDisplayName: string; hostUrl: string }
  | { kind: "save"; session: PairedSession };

interface PairingAttempt {
  phase: PairingPhase;
  submitting: boolean;
}

const disconnected = { session: null, catalog: null, states: {}, revision: 0 };
const reconnectDelays = [1000, 2000, 4000, 8000, 15000];

function isUnauthorized(error: unknown): error is ApiError {
  return error instanceof ApiError && (error.status === 401 || error.status === 403);
}

export class ConnectionRepository {
  private readonly sseClient: ISseClient;
  private state: ConnectionState = {
    ...disconnected,
    status: "idle",
    pairingPhase: null,
    pairingBusy: false,
    errorMessage: null,
    isBackgrounded: false,
  };
  private listeners = new Set<StateListener>();
  private activeSseConnection: ISseConnection | null = null;
  private pairingAttempt: PairingAttempt | null = null;
  private selfRevoking: PairedSession | null = null;
  private reconnectAttempt = 0;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;
  private owner = new AbortController();
  private catalogRequest = 0;
  private snapshotRequest = 0;
  private unsubDiscovery?: () => void;

  constructor(private readonly options: ConnectionRepositoryOptions) {
    this.sseClient = options.sseClient ?? createDefaultSseClient(options.fetchFn);
    this.unsubDiscovery = options.discoveryClient?.onServerVerified((server) => {
      void this.adoptDiscoveredHost(server.serverId, server.hostUrl);
    });
  }

  private get sessionStore(): SessionStore {
    return this.options.sessionStore;
  }

  public getState(): ConnectionState {
    return this.state;
  }

  public subscribe(listener: StateListener): () => void {
    this.listeners.add(listener);
    listener(this.state);
    return () => { this.listeners.delete(listener); };
  }

  private updateState(partial: Partial<ConnectionState>): void {
    this.state = {
      ...this.state, ...partial,
      pairingPhase: this.pairingAttempt?.phase.kind ?? null,
      pairingBusy: this.pairingAttempt?.submitting ?? false,
    };
    for (const listener of this.listeners) listener(this.state);
  }

  private newOwner(): AbortSignal {
    this.owner.abort();
    this.owner = new AbortController();
    this.clearReconnectTimer();
    this.closeSse();
    return this.owner.signal;
  }

  private api(hostUrl: string, signal?: AbortSignal, deviceKey?: string): EzWinApiClient {
    return new EzWinApiClient({ baseUrl: hostUrl, signal, deviceKey, fetchFn: this.options.fetchFn });
  }

  public async restoreActiveSession(): Promise<void> {
    const { signal } = this.owner;
    try {
      const session = await this.sessionStore.getActiveSession();
      if (!signal.aborted && session) await this.connectWithSession(session);
    } catch {
      if (!signal.aborted) this.updateState({ errorMessage: "无法读取已保存的电脑。请重新打开应用后重试。" });
    }
  }

  public async connectWithSession(session: PairedSession, useLatestAddress = false): Promise<void> {
    if (this.pairingAttempt?.submitting) return;
    this.discardPairingAttempt();
    const signal = this.newOwner();
    this.reconnectAttempt = 0;
    const sameHost = this.state.session?.serverId === session.serverId &&
      this.state.session.deviceKey === session.deviceKey;
    this.updateState({
      ...(sameHost ? {} : disconnected),
      status: "connecting", session, errorMessage: null,
    });
    if (this.state.isBackgrounded) return;
    try {
      const target = useLatestAddress ? await this.sessionStore.getSession(session.serverId) : session;
      if (signal.aborted) return;
      if (!target) {
        this.updateState({ ...disconnected, status: "idle", errorMessage: "这台电脑的配对信息已从手机清除。" });
        return;
      }
      this.updateState({ session: target });
      await this.synchronize(target, signal, true);
    } catch (error) {
      if (!signal.aborted) this.reconnectWithError(error);
    }
  }

  private async synchronize(session: PairedSession, signal: AbortSignal, remember: boolean): Promise<void> {
    let verified = false;
    try {
      const hostUrl = normalizeHostUrl(session.hostUrl);
      const identity = await this.api(hostUrl, signal).getIdentity();
      if (signal.aborted) return;
      if (identity.serverId !== session.serverId) {
        throw new Error("此地址现在指向另一台电脑。已保留原配对，请重新扫描或核对地址。");
      }
      verified = true;

      const client = this.api(hostUrl, signal, session.deviceKey);
      const [catalog, snapshot] = await Promise.all([client.getCatalog(), client.getState()]);
      if (signal.aborted) return;

      const serverDisplayName = identity.displayName || session.serverDisplayName;
      const connected = { ...session, hostUrl, serverDisplayName };
      if (remember || hostUrl !== session.hostUrl || serverDisplayName !== session.serverDisplayName) {
        connected.lastConnectedAt = new Date().toISOString();
        await this.sessionStore.saveSession(connected);
        if (signal.aborted) return;
      }
      this.reconnectAttempt = 0;
      // A new stream is a new revision baseline, including after a Host restart.
      this.updateState({
        status: "connected", session: connected, catalog,
        revision: snapshot.revision, states: snapshot.states, errorMessage: null,
      });
      if (!signal.aborted) this.startSse(connected, signal);
    } catch (error) {
      if (signal.aborted) return;
      if (verified && isUnauthorized(error)) await this.handleAuthFailure(session, signal);
      else this.reconnectWithError(error);
    }
  }

  private async adoptDiscoveredHost(serverId: string, hostUrl: string): Promise<void> {
    const current = this.state.session;
    if (current?.serverId === serverId && current.hostUrl !== hostUrl &&
        this.state.status !== "terminated" && !this.state.isBackgrounded && !this.selfRevoking) {
      if (this.state.status !== "connected") {
        // Recheck identity and authenticated state before making a changed address active.
        await this.connectWithSession({ ...current, hostUrl });
      }
    } else if (current?.serverId !== serverId) {
      try {
        await this.sessionStore.updateSessionHost(serverId, hostUrl);
      } catch (error) {
        if (this.state.status === "idle") this.updateState({ errorMessage: `无法保存电脑地址：${String(error)}` });
      }
    }
  }

  public async initiatePairing(hostInput: string, deviceName: string, expectedServerId?: string): Promise<PairingRequestResponse | null> {
    if (this.pairingAttempt?.submitting) return null;
    this.discardPairingAttempt();
    const signal = this.newOwner();
    this.updateState({ ...disconnected, status: "connecting", errorMessage: null });
    try {
      const hostUrl = normalizeHostUrl(hostInput);
      const identity = await this.api(hostUrl, signal).getIdentity();
      if (signal.aborted) return null;
      if (expectedServerId && expectedServerId !== identity.serverId) {
        throw new Error("电脑身份已变化，请重新扫描后再试。");
      }
      const saved = await this.sessionStore.getSession(identity.serverId);
      if (signal.aborted) return null;
      if (saved) {
        await this.connectWithSession({ ...saved, hostUrl });
        return null;
      }

      // Once the request reaches the PC, keep its reply so a late request ID can be cancelled.
      const client = this.api(hostUrl);
      const request = await client.requestPairing(deviceName);
      if (signal.aborted) {
        await client.cancelPairing(request.pairingId).catch(() => {});
        return null;
      }
      this.pairingAttempt = {
        phase: { kind: "code", request, hostUrl, serverId: identity.serverId, serverDisplayName: identity.displayName },
        submitting: false,
      };
      this.updateState({ status: "pairing" });
      return request;
    } catch (error) {
      if (signal.aborted) return null;
      this.updateState({ status: "idle", errorMessage: error instanceof Error ? error.message : "发起配对失败" });
      throw error;
    }
  }

  public async submitPairingCode(code: string): Promise<void> {
    const attempt = this.pairingAttempt;
    if (!attempt) throw new Error("请先发起配对。");
    const pending = attempt.phase;
    if (attempt.submitting || pending.kind !== "code") return;
    if (!/^[0-9]{4}$/.test(code)) throw new Error("配对码必须为 4 位数字。");
    await this.runPairingStep(attempt, async (signal) => {
      const result = await this.api(pending.hostUrl).completePairing({
        pairingId: pending.request.pairingId, serverId: pending.serverId, code,
      });
      if (result.serverId !== pending.serverId || result.protocolVersion !== "v3" || !result.deviceKey || !result.deviceId) {
        throw new Error("电脑返回了无效的配对凭据。");
      }
      const now = new Date().toISOString();
      const session: PairedSession = {
        serverId: result.serverId, serverDisplayName: pending.serverDisplayName, hostUrl: pending.hostUrl,
        deviceId: result.deviceId, deviceKey: result.deviceKey, pairedAt: now, lastConnectedAt: now,
      };
      await this.savePairing(attempt, session, signal);
    });
  }

  public async retrySave(): Promise<void> {
    const attempt = this.pairingAttempt;
    if (!attempt || attempt.submitting || attempt.phase.kind !== "save") return;
    const { session } = attempt.phase;
    await this.runPairingStep(attempt, (signal) => this.savePairing(attempt, session, signal));
  }

  private async runPairingStep(attempt: PairingAttempt, run: (signal: AbortSignal) => Promise<void>): Promise<void> {
    attempt.submitting = true;
    const { signal } = this.owner;
    this.updateState({ errorMessage: null });
    try {
      await run(signal);
    } catch (error) {
      attempt.submitting = false;
      if (!signal.aborted) this.updateState({ errorMessage: error instanceof Error ? error.message : "配对失败" });
      throw error;
    }
  }

  private async savePairing(attempt: PairingAttempt, session: PairedSession, signal: AbortSignal): Promise<void> {
    // PAIR-13: no page cancellation between verifying the code and committing its credentials.
    try {
      await this.sessionStore.saveSession(session);
    } catch {
      // 首次写入期间仍显示配对进度，只有保存失败才提供重试。
      attempt.phase = { kind: "save", session };
      throw new Error("电脑已授予本次配对的访问授权，但手机无法保存配对信息。请重试保存，无需再次输入配对码。");
    }
    if (signal.aborted) return;
    this.pairingAttempt = null;
    this.updateState({ status: "connecting", session });
    if (!this.state.isBackgrounded) await this.synchronize(session, signal, false);
  }

  private discardPairingAttempt(): void {
    const phase = this.pairingAttempt?.phase;
    this.pairingAttempt = null;
    if (!phase) return;
    if (phase.kind === "save") {
      const issued = phase.session;
      void this.api(issued.hostUrl).getIdentity().then(async (identity) => {
        if (identity.serverId === issued.serverId) {
          await this.api(issued.hostUrl, undefined, issued.deviceKey).deleteDevice(issued.deviceId);
          await this.sessionStore.removeSession(issued.serverId, issued.deviceId);
        }
      }).catch(() => {});
    } else {
      void this.api(phase.hostUrl).cancelPairing(phase.request.pairingId).catch(() => {});
    }
  }

  public leavePairingFlow(): void {
    if (this.pairingAttempt?.submitting) return;
    this.newOwner();
    this.discardPairingAttempt();
    this.updateState({ ...disconnected, status: "idle", errorMessage: null });
  }

  public disconnect(): void {
    if (this.pairingAttempt?.submitting) return;
    const signal = this.newOwner();
    this.discardPairingAttempt();
    this.reconnectAttempt = 0;
    this.updateState({ ...disconnected, status: "idle", errorMessage: null });
    void this.sessionStore.setActiveServerId(null).catch((error) => {
      if (!signal.aborted) this.updateState({ errorMessage: `无法保存断开连接设置：${String(error)}` });
    });
  }

  public acknowledgeTerminated(): void {
    this.disconnect();
  }

  public destroy(): void {
    this.newOwner();
    if (!this.pairingAttempt?.submitting) this.discardPairingAttempt();
    this.unsubDiscovery?.();
    this.unsubDiscovery = undefined;
  }

  private clearReconnectTimer(): void {
    if (this.reconnectTimer !== null) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
  }

  private startSse(session: PairedSession, signal: AbortSignal): void {
    const connection = this.sseClient.connect(
      `${session.hostUrl}/api/v3/events?since=${this.state.revision}`,
      { Authorization: `Bearer ${session.deviceKey}` },
      (event) => {
        if (!signal.aborted && this.selfRevoking !== session) return this.handleSseEvent(event, session, signal);
      },
      (error) => {
        if (signal.aborted || this.selfRevoking === session) return;
        if (isUnauthorized(error)) void this.handleAuthFailure(session, signal);
        else {
          this.newOwner();
          this.reconnectWithError(error);
        }
      },
    );
    if (signal.aborted) connection.close();
    else this.activeSseConnection = connection;
  }

  private closeSse(): void {
    const connection = this.activeSseConnection;
    this.activeSseConnection = null;
    connection?.close();
  }

  private async handleSseEvent(event: SseEvent, session: PairedSession, signal: AbortSignal): Promise<void> {
    const kind = event.event;
    let payload: unknown;
    try { payload = JSON.parse(event.data); } catch { return; }
    if (!payload || typeof payload !== "object") return;

    if (kind === "state_changed" || kind === "state.changed") {
      const { revision, pluginId, state } = payload as StateChangedEvent;
      if (!Number.isSafeInteger(revision) || typeof pluginId !== "string" || revision <= this.state.revision) return;
      if (revision !== this.state.revision + 1) {
        await this.attemptReconnect();
        return;
      }
      this.updateState({ revision, states: { ...this.state.states, [pluginId]: state } });
    } else if (kind === "state.snapshot") {
      const { revision, states } = payload as StateSnapshotResponse;
      if (Number.isSafeInteger(revision) && revision >= 0 && states && typeof states === "object" && !Array.isArray(states)) {
        const restarted = revision < this.state.revision;
        // In-flight HTTP snapshots belong to the previous revision baseline.
        this.snapshotRequest++;
        this.updateState({ revision, states });
        if (restarted) await this.refreshCatalog();
      }
    } else if (kind === "catalog_changed" || kind === "plugin.catalog_changed" || kind === "catalog.changed") {
      await this.refreshCatalog();
    } else if ((kind === "device.revoked" || kind === "device_revoked") &&
        "deviceId" in payload && payload.deviceId === session.deviceId) {
      await this.handleAuthFailure(session, signal);
    }
  }

  private reconnectWithError(error: unknown): void {
    this.updateState({ status: "reconnecting", errorMessage: error instanceof Error ? error.message : "连接断开，正在重试…" });
    this.scheduleReconnect();
  }

  private scheduleReconnect(): void {
    this.clearReconnectTimer();
    if (!this.state.session || this.state.isBackgrounded || this.selfRevoking || this.state.status === "terminated") return;
    const { signal } = this.owner;
    const delay = reconnectDelays[Math.min(this.reconnectAttempt++, reconnectDelays.length - 1)];
    const handle = setTimeout(() => {
      if (this.reconnectTimer !== handle || signal.aborted) return;
      this.reconnectTimer = null;
      return this.attemptReconnect();
    }, delay);
    this.reconnectTimer = handle;
  }

  private async attemptReconnect(): Promise<void> {
    const session = this.state.session;
    if (!session || this.state.isBackgrounded || this.selfRevoking || this.state.status === "terminated") return;
    const signal = this.newOwner();
    const wasConnecting = this.state.status === "connecting";
    this.updateState({ status: "reconnecting" });
    try {
      const saved = await this.sessionStore.getSession(session.serverId);
      if (signal.aborted) return;
      // Keep an in-progress verified address migration rather than replacing it with the old record.
      const target = saved?.deviceKey === session.deviceKey && !wasConnecting
        ? saved : session;
      await this.synchronize(target, signal, false);
    } catch (error) {
      if (!signal.aborted) this.reconnectWithError(error);
    }
  }

  private async handleAuthFailure(session: PairedSession, previous: AbortSignal): Promise<void> {
    if (previous.aborted || this.selfRevoking === session) return;
    const signal = this.newOwner();
    this.updateState({ status: "reconnecting", errorMessage: "正在复核电脑身份和当前配对的访问授权…" });
    try {
      const identity = await this.api(session.hostUrl, signal).getIdentity();
      if (signal.aborted) return;
      if (identity.serverId !== session.serverId) {
        this.reconnectWithError(new Error("此地址现在指向另一台电脑，已保留原配对。"));
        return;
      }
    } catch {
      if (!signal.aborted) this.reconnectWithError(new Error("无法复核电脑身份，已保留原配对，正在重试…"));
      return;
    }

    let errorMessage = "当前配对的访问授权已被撤销或已失效";
    try {
      await this.sessionStore.removeSession(session.serverId, session.deviceId);
    } catch {
      errorMessage += "；未能清除此配对在手机上的信息。";
    }
    if (!signal.aborted) this.updateState({ ...disconnected, session, status: "terminated", errorMessage });
  }

  public async refreshCatalog(): Promise<void> {
    const session = this.state.session;
    if (!session || this.state.status !== "connected") return;
    const { signal } = this.owner;
    const request = ++this.catalogRequest;
    try {
      const catalog = await this.api(session.hostUrl, signal, session.deviceKey).getCatalog();
      if (!signal.aborted && request === this.catalogRequest) this.updateState({ catalog });
    } catch (error) {
      if (signal.aborted || request !== this.catalogRequest) return;
      if (isUnauthorized(error)) await this.handleAuthFailure(session, signal);
      else {
        this.newOwner();
        this.reconnectWithError(error);
      }
    }
  }

  public async setBackgrounded(backgrounded: boolean): Promise<void> {
    if (this.state.isBackgrounded === backgrounded) return;
    this.updateState({ isBackgrounded: backgrounded });
    if (!this.state.session || this.state.status === "terminated" || this.selfRevoking) return;
    if (backgrounded) this.newOwner();
    else await this.attemptReconnect();
  }

  private async connectedRequest<T>(run: (client: EzWinApiClient, signal: AbortSignal) => Promise<T>): Promise<T> {
    const session = this.state.session;
    if (!session || this.state.status !== "connected" || this.state.isBackgrounded || this.selfRevoking) {
      throw new Error("当前未连接到服务器");
    }
    const { signal } = this.owner;
    try {
      const result = await run(this.api(session.hostUrl, signal, session.deviceKey), signal);
      if (signal.aborted) throw new Error("连接已切换或暂停。");
      return result;
    } catch (error) {
      if (isUnauthorized(error)) await this.handleAuthFailure(session, signal);
      throw error;
    }
  }

  public async refreshAll(): Promise<void> {
    await this.connectedRequest(async (client, signal) => {
      let refreshError: unknown;
      for (const plugin of this.state.catalog?.plugins ?? []) {
        const command = plugin.commands.find((c) => c.id === "refresh" || c.id === "refresh_devices");
        if (!command || signal.aborted) continue;
        try {
          const result = await client.executeCommand(plugin.id, command.id);
          if (!result.success) throw new Error(result.message || `${plugin.name} 刷新失败`);
        } catch (error) {
          if (isUnauthorized(error)) throw error;
          refreshError ??= error;
        }
      }
      const catalogRequest = ++this.catalogRequest;
      const snapshotRequest = ++this.snapshotRequest;
      const [catalog, snapshot] = await Promise.all([client.getCatalog(), client.getState()]);
      if (signal.aborted) return;
      this.updateState({
        ...(catalogRequest === this.catalogRequest ? { catalog } : {}),
        ...(snapshotRequest === this.snapshotRequest && snapshot.revision >= this.state.revision
          ? { revision: snapshot.revision, states: snapshot.states } : {}),
      });
      if (refreshError) throw refreshError;
    });
  }

  public async getDevices(): Promise<DeviceDto[]> {
    const response = await this.connectedRequest((client) => client.getDevices());
    return response.devices;
  }

  public async renameDevice(deviceId: string, newName: string): Promise<DeviceDto> {
    const name = newName.trim();
    if (!name || name.length > 64) throw new Error("配对名称必须为 1 至 64 个字符。");
    return this.connectedRequest((client) => client.updateDevice(deviceId, name));
  }

  public async revokeDeviceAuthorization(deviceId: string): Promise<void> {
    const session = this.state.session;
    if (!session || this.state.status !== "connected" || this.state.isBackgrounded || this.selfRevoking) {
      throw new Error("当前未连接到电脑。");
    }
    if (deviceId !== session.deviceId) {
      await this.connectedRequest((client) => client.deleteDevice(deviceId));
      return;
    }
    this.selfRevoking = session;
    const signal = this.newOwner();
    try {
      await this.api(session.hostUrl, undefined, session.deviceKey).deleteDevice(deviceId);
      await this.sessionStore.removeSession(session.serverId, deviceId);
      if (!signal.aborted) {
        this.newOwner();
        this.updateState({ ...disconnected, status: "idle", errorMessage: null });
      }
    } catch (error) {
      this.selfRevoking = null;
      if (!signal.aborted) {
        if (isUnauthorized(error)) await this.handleAuthFailure(session, signal);
        else this.reconnectWithError(error);
      }
      throw error;
    } finally {
      if (this.selfRevoking === session) this.selfRevoking = null;
    }
  }

  public async executeCommand(pluginId: string, commandId: string, params?: unknown): Promise<CommandExecutionResponse> {
    return this.connectedRequest((client) => client.executeCommand(pluginId, commandId, params));
  }
}
