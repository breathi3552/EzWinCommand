import type {
  CommandExecutionResponse,
  PluginCatalogItemDto,
} from "../api/protocol";
import { resolveErrorMessage } from "../renderer/declarativeUiEngine";
import type {
  ConnectionRepository,
  ConnectionState,
  ConnectionStatus,
} from "../state/connectionRepository";

export type DashboardListener = () => void;

export class ControlDashboardController {
  private readonly listeners: Set<DashboardListener> = new Set();
  private unsubRepo?: () => void;
  private repoError: string | null = null;
  private dismissedRepoError: string | null = null;
  private actionError: string | null = null;
  private refreshOperation?: object;

  public plugins: PluginCatalogItemDto[] = [];
  public states: Record<string, any> = {};
  public serverDisplayName: string = "";
  public hostUrl: string = "";
  public status: ConnectionStatus = "idle";
  public sessionKey = "";
  public hasCatalog = false;
  public isBackgrounded = false;
  public revision: number = 0;
  public isRefreshing: boolean = false;

  public get errorMessage(): string | null {
    if (this.status === "terminated") return this.repoError;
    return this.actionError ?? (this.repoError === this.dismissedRepoError ? null : this.repoError);
  }
  constructor(public readonly connectionRepo: ConnectionRepository) {
    this.syncFromRepoState(this.connectionRepo.getState());
    this.unsubRepo = this.connectionRepo.subscribe((repoState) => {
      this.syncFromRepoState(repoState);
      this.notify();
    });
  }

  private syncFromRepoState(repoState: ConnectionState): void {
    const session = repoState.session;
    const key = session ? `${session.serverId}/${session.deviceId}` : "";
    if (key !== this.sessionKey) {
      this.sessionKey = key;
      this.actionError = null;
      this.dismissedRepoError = null;
      this.refreshOperation = undefined;
      this.isRefreshing = false;
    }
    this.hasCatalog = repoState.catalog !== null;
    this.isBackgrounded = repoState.isBackgrounded;
    this.plugins = repoState.catalog?.plugins || [];
    this.states = repoState.states || {};
    this.serverDisplayName = repoState.session?.serverDisplayName || "Windows 主机";
    this.hostUrl = repoState.session?.hostUrl || "";
    this.status = repoState.status;
    if (this.repoError !== repoState.errorMessage) this.dismissedRepoError = null;
    this.repoError = repoState.errorMessage;
    this.revision = repoState.revision;
  }
  public subscribe(listener: DashboardListener): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private notify(): void {
    for (const listener of this.listeners) {
      try {
        listener();
      } catch {
        // ignore
      }
    }
  }

  public setErrorMessage(msg: string | null): void {
    this.actionError = msg;
    if (msg === null) this.dismissedRepoError = this.repoError;
    this.notify();
  }

  public async refreshAll(): Promise<void> {
    if (this.isRefreshing) return;
    const operation = {};
    this.refreshOperation = operation;
    this.actionError = null;
    this.isRefreshing = true;
    this.notify();
    try {
      await this.connectionRepo.refreshAll();
    } catch (err: unknown) {
      if (this.refreshOperation === operation) {
        this.actionError = resolveErrorMessage(err, "刷新失败");
      }
    } finally {
      if (this.refreshOperation === operation) {
        this.refreshOperation = undefined;
        this.isRefreshing = false;
        this.notify();
      }
    }
  }

  public executeCommand(
    pluginId: string,
    commandId: string,
    args?: any
  ): Promise<CommandExecutionResponse> {
    return this.connectionRepo.executeCommand(pluginId, commandId, args);
  }

  public handleAcknowledgeTerminated(): void {
    this.connectionRepo.acknowledgeTerminated();
  }

  public disconnect(): void {
    this.connectionRepo.disconnect();
  }

  public destroy(): void {
    this.refreshOperation = undefined;
    if (this.unsubRepo) {
      this.unsubRepo();
      this.unsubRepo = undefined;
    }
    this.listeners.clear();
  }
}
