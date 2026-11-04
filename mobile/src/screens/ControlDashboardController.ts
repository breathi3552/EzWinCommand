import type {
  CommandExecutionResponse,
  PluginCatalogItemDto,
} from "../api/protocol";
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
    this.serverDisplayName = repoState.session?.serverDisplayName || "Windows Host";
    this.hostUrl = repoState.session?.hostUrl || "";
    this.status = repoState.status;
    this.errorMessage = repoState.errorMessage;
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

  public async executeCommand(
    pluginId: string,
    commandId: string,
    args?: any
  ): Promise<CommandExecutionResponse> {
    return await this.connectionRepo.executeCommand(pluginId, commandId, args);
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
