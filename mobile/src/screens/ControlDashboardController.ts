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

  public plugins: PluginCatalogItemDto[] = [];
  public states: Record<string, any> = {};
  public serverDisplayName: string = "";
  public hostUrl: string = "";
  public status: ConnectionStatus = "idle";
  public errorMessage: string | null = null;
  public revision: number = 0;
  public isRefreshing: boolean = false;
  constructor(public readonly connectionRepo: ConnectionRepository) {
    this.syncFromRepoState(this.connectionRepo.getState());
    this.unsubRepo = this.connectionRepo.subscribe((repoState) => {
      this.syncFromRepoState(repoState);
      this.notify();
    });
  }

  private syncFromRepoState(repoState: ConnectionState): void {
    this.plugins = repoState.catalog?.plugins || [];
    this.states = repoState.states || {};
    this.serverDisplayName = repoState.session?.serverDisplayName || "Windows 主机";
    this.hostUrl = repoState.session?.hostUrl || "";
    this.status = repoState.status;
    if (repoState.errorMessage && !this.errorMessage) {
      this.errorMessage = repoState.errorMessage;
    }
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
    this.errorMessage = msg;
    this.notify();
  }

  public async refreshAll(): Promise<void> {
    this.isRefreshing = true;
    this.notify();
    try {
      await this.connectionRepo.refreshAll();
    } catch (err: unknown) {
      this.errorMessage = err instanceof Error ? err.message : "刷新失败";
    } finally {
      this.isRefreshing = false;
      this.notify();
    }
  }

  public async executeCommand(
    pluginId: string,
    commandId: string,
    args?: any
  ): Promise<CommandExecutionResponse> {
    try {
      const res = await this.connectionRepo.executeCommand(pluginId, commandId, args);
      if (res && res.success === false) {
        this.setErrorMessage(resolveErrorMessage(res, "操作执行失败"));
      }
      return res;
    } catch (err: unknown) {
      const msg = resolveErrorMessage(err, "操作执行失败");
      this.setErrorMessage(msg);
      throw err;
    }
  }

  public handleAcknowledgeTerminated(): void {
    this.connectionRepo.acknowledgeTerminated();
  }

  public disconnect(): void {
    this.connectionRepo.disconnect();
  }

  public destroy(): void {
    if (this.unsubRepo) {
      this.unsubRepo();
      this.unsubRepo = undefined;
    }
    this.listeners.clear();
  }
}
