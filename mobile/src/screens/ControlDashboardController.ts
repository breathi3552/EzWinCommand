import type { PluginCatalogItemDto } from "../api/protocol";
import { DeclarativeUiEngine, resolveErrorMessage, type UiElementModel } from "../renderer/declarativeUiEngine";
import type {
  ConnectionRepository,
  ConnectionState,
  ConnectionStatus,
} from "../state/connectionRepository";

export interface DashboardCard {
  readonly key: string;
  readonly plugin: PluginCatalogItemDto;
  readonly model: UiElementModel | null;
}

interface CardEntry extends DashboardCard {
  plugin: PluginCatalogItemDto;
  definition: string | undefined;
  state: Record<string, unknown>;
  retire: () => void;
}

const engine = new DeclarativeUiEngine();
const emptyState = {};

export class ControlDashboardController {
  private entries: CardEntry[] = [];
  private repoState: ConnectionState;
  private onChange?: () => void;
  private closeCards?: () => void;
  private unsubscribe?: () => void;
  private dismissedRepoError: string | null = null;
  private actionError: string | null = null;
  private refreshOperation?: object;

  public isRefreshing: boolean = false;

  public get cards(): readonly DashboardCard[] {
    return this.entries;
  }

  public get status(): ConnectionStatus {
    return this.repoState.status;
  }

  public get canControl(): boolean {
    return this.status === "connected" && !this.repoState.isBackgrounded;
  }

  public get deviceKey(): string | undefined {
    return this.canControl ? this.repoState.session?.deviceKey : undefined;
  }

  public get hasCatalog(): boolean {
    return this.repoState.catalog !== null;
  }

  public get serverDisplayName(): string {
    return this.repoState.session?.serverDisplayName || "Windows 主机";
  }

  public get errorMessage(): string | null {
    const repoError = this.repoState.errorMessage;
    if (this.status === "terminated") return repoError;
    return this.actionError ?? (repoError === this.dismissedRepoError ? null : repoError);
  }

  constructor(private readonly connectionRepo: ConnectionRepository) {
    this.repoState = connectionRepo.getState();
  }

  public openCards(onChange?: () => void): () => void {
    this.closeCards?.();
    // 刷新和错误属于当前授权，离开控制页时只停用卡片。
    this.unsubscribe ??= this.connectionRepo.subscribe((state) => {
      this.syncCards(state);
      this.onChange?.();
    });
    const close = () => {
      if (this.closeCards !== close) return;
      this.closeCards = undefined;
      this.onChange = undefined;
      this.retireCards();
    };
    this.closeCards = close;
    this.onChange = onChange;
    this.syncCards(this.repoState, true);
    onChange?.();
    return close;
  }

  public destroy(): void {
    this.closeCards?.();
    this.unsubscribe?.();
    this.unsubscribe = undefined;
    this.refreshOperation = undefined;
    this.isRefreshing = false;
  }

  private syncCards(state: ConnectionState, opening = false): void {
    const previous = this.repoState;
    const session = state.session;
    const authorizationChanged = previous.session?.serverId !== session?.serverId ||
      previous.session?.deviceId !== session?.deviceId;
    const scopeChanged = authorizationChanged || previous.session?.hostUrl !== session?.hostUrl;
    this.repoState = state;
    if (authorizationChanged) {
      this.actionError = null;
      this.dismissedRepoError = null;
      this.refreshOperation = undefined;
      this.isRefreshing = false;
    }
    if (previous.errorMessage !== state.errorMessage) this.dismissedRepoError = null;
    if (!this.closeCards) return;

    if (scopeChanged) this.retireCards();
    if (opening || scopeChanged || previous.catalog !== state.catalog) {
      this.reconcileCards(state);
    }
    const interactive = this.canControl;
    for (const entry of this.entries) {
      entry.model?.setInteractive(interactive);
      const pluginState = state.states[entry.plugin.id] ?? emptyState;
      if (entry.state !== pluginState) {
        entry.state = pluginState;
        entry.model?.updateState(pluginState);
      }
    }
  }

  private reconcileCards({ catalog, session, states }: ConnectionState): void {
    const oldEntries = new Map<string, CardEntry>();
    for (const entry of this.entries) oldEntries.set(entry.plugin.id, entry);
    const entries: CardEntry[] = [];
    for (const plugin of catalog?.plugins ?? []) {
      const old = oldEntries.get(plugin.id);
      oldEntries.delete(plugin.id);
      const root = plugin.ui?.root;
      const definition = root && JSON.stringify(root);
      if (old && old.definition === definition) {
        old.plugin = plugin;
        entries.push(old);
        continue;
      }
      old?.retire();
      const state = states[plugin.id] ?? emptyState;
      let active = true;
      const model = root ? engine.buildElement(root, plugin.id, state,
        async (_, commandId, args) => {
          if (!active || !this.canControl) return;
          const result = await this.connectionRepo.executeCommand(plugin.id, commandId, args);
          return active ? result : undefined;
        },
        session?.hostUrl,
        (message) => {
          if (active && this.canControl) this.setErrorMessage(message);
        },
      ) : null;
      entries.push({
        key: JSON.stringify([session?.serverId, session?.deviceId, plugin.id]),
        plugin, model, definition, state,
        retire: () => {
          active = false;
          model?.setInteractive(false);
        },
      });
    }
    for (const entry of oldEntries.values()) entry.retire();
    this.entries = entries;
  }

  private retireCards(): void {
    for (const entry of this.entries) entry.retire();
    this.entries = [];
  }

  public setErrorMessage(msg: string | null): void {
    this.actionError = msg;
    if (msg === null) this.dismissedRepoError = this.repoState.errorMessage;
    this.onChange?.();
  }

  public async refreshAll(): Promise<void> {
    if (this.isRefreshing) return;
    const operation = {};
    this.refreshOperation = operation;
    this.actionError = null;
    this.isRefreshing = true;
    this.onChange?.();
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
        this.onChange?.();
      }
    }
  }

  public handleAcknowledgeTerminated(): void {
    this.connectionRepo.acknowledgeTerminated();
  }

  public disconnect(): void {
    this.connectionRepo.disconnect();
  }
}
