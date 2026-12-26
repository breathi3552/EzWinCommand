import { normalizeHostUrl } from "../api/ezwinApiClient";

/** Locally saved pairing information for a PC, independent of its connection status. */
export interface PairedSession {
  serverId: string;
  serverDisplayName: string;
  hostUrl: string;
  deviceId: string;
  deviceKey: string;
  pairedAt: string;
  lastConnectedAt: string;
}

export interface ISecureKeyValueStore {
  getItemAsync(key: string): Promise<string | null>;
  setItemAsync(key: string, value: string): Promise<void>;
  deleteItemAsync(key: string): Promise<void>;
}

/**
 * Expo SecureStore implementation for Android Keystore encrypted storage (PAIR-15).
 */
export class ExpoSecureKeyValueStore implements ISecureKeyValueStore {
  private secureStoreModule: any;

  constructor(secureStoreModule?: any) {
    if (secureStoreModule) {
      this.secureStoreModule = secureStoreModule;
    } else {
      try {
        this.secureStoreModule = require("expo-secure-store");
      } catch {
        this.secureStoreModule = null;
      }
    }
  }

  async getItemAsync(key: string): Promise<string | null> {
    if (!this.secureStoreModule) {
      return null;
    }
    return this.secureStoreModule.getItemAsync(key);
  }

  async setItemAsync(key: string, value: string): Promise<void> {
    if (!this.secureStoreModule) {
      throw new Error("expo-secure-store module not available");
    }
    await this.secureStoreModule.setItemAsync(key, value);
  }

  async deleteItemAsync(key: string): Promise<void> {
    if (!this.secureStoreModule) {
      return;
    }
    await this.secureStoreModule.deleteItemAsync(key);
  }
}

const LEGACY_SESSIONS_KEY = "ezwin_paired_sessions_v1";
const LEGACY_ACTIVE_KEY = "ezwin_active_server_id_v1";
const CUSTOM_DEVICE_NAME_KEY = "ezwin_custom_device_name_v1";
const COMMIT_KEY = "ezwin_sessions_current";
const SLOT_KEYS = { a: "ezwin_sessions_a", b: "ezwin_sessions_b" } as const;
type Slot = keyof typeof SLOT_KEYS;

interface SessionLedger {
  sessions: PairedSession[];
  activeId: string | null;
}

export class SessionStore {
  private pendingWrite = Promise.resolve();

  constructor(private readonly store: ISecureKeyValueStore) {}

  private async readLedger(): Promise<SessionLedger & { slot: Slot | null }> {
    const slot = await this.store.getItemAsync(COMMIT_KEY);
    if (slot === null) {
      const raw = await this.store.getItemAsync(LEGACY_SESSIONS_KEY);
      const activeId = await this.store.getItemAsync(LEGACY_ACTIVE_KEY);
      const sessions = raw === null ? [] : JSON.parse(raw);
      if (!Array.isArray(sessions)) throw new Error("保存的电脑记录无法读取。");
      return { slot: null, sessions, activeId };
    }
    if (slot !== "a" && slot !== "b") throw new Error("保存的电脑记录无法读取。");
    const raw = await this.store.getItemAsync(SLOT_KEYS[slot]);
    const ledger = raw === null ? null : JSON.parse(raw) as SessionLedger;
    if (!Array.isArray(ledger?.sessions)) throw new Error("已验证的电脑记录无法读取。");
    return { ...ledger, slot };
  }

  private serialize<T>(operation: () => Promise<T>): Promise<T> {
    const work = this.pendingWrite.then(operation);
    this.pendingWrite = work.then(() => {}, () => {});
    return work;
  }

  private write(change: (ledger: SessionLedger) => boolean): Promise<void> {
    return this.serialize(async () => {
      const { slot, ...ledger } = await this.readLedger();
      if (!change(ledger)) return;
      const nextSlot = slot === "a" ? "b" : "a";
      const serialized = JSON.stringify(ledger);
      // Verify the entire encrypted record before exposing the new slot.
      await this.store.setItemAsync(SLOT_KEYS[nextSlot], serialized);
      if (await this.store.getItemAsync(SLOT_KEYS[nextSlot]) !== serialized) {
        throw new Error("安全存储回读校验失败。");
      }
      await this.store.setItemAsync(COMMIT_KEY, nextSlot);
      if (await this.store.getItemAsync(COMMIT_KEY) !== nextSlot) {
        throw new Error("安全存储提交校验失败。");
      }
      // The previous generation may contain revoked credentials; do not
      // use it as a fallback after a successful commit.
      if (slot) {
        await this.store.deleteItemAsync(SLOT_KEYS[slot]);
      } else {
        await this.store.deleteItemAsync(LEGACY_SESSIONS_KEY);
        await this.store.deleteItemAsync(LEGACY_ACTIVE_KEY);
      }
    });
  }

  public async getSessions(): Promise<PairedSession[]> {
    return this.serialize(async () => (await this.readLedger()).sessions);
  }

  public async getSession(serverId: string): Promise<PairedSession | null> {
    return (await this.getSessions()).find((s) => s.serverId === serverId) ?? null;
  }

  public async getActiveSession(): Promise<PairedSession | null> {
    return this.serialize(async () => {
      const { activeId, sessions } = await this.readLedger();
      return sessions.find((s) => s.serverId === activeId) ?? null;
    });
  }

  public setActiveServerId(serverId: string | null): Promise<void> {
    return this.write((ledger) => {
      if (ledger.activeId === serverId) return false;
      ledger.activeId = serverId;
      return true;
    });
  }

  public async getCustomDeviceName(): Promise<string | null> {
    return this.store.getItemAsync(CUSTOM_DEVICE_NAME_KEY);
  }

  public async saveCustomDeviceName(name: string): Promise<void> {
    const trimmed = name.trim();
    if (trimmed.length > 0) await this.store.setItemAsync(CUSTOM_DEVICE_NAME_KEY, trimmed);
  }

  /** Commit credentials and the active selection together. */
  public saveSession(session: PairedSession): Promise<void> {
    return this.write((ledger) => {
      ledger.sessions = ledger.sessions.filter((s) => s.serverId !== session.serverId);
      ledger.sessions.push(session);
      ledger.activeId = session.serverId;
      return true;
    });
  }

  /** Update existing metadata without replacing credentials or selecting another PC. */
  public updateSessionHost(serverId: string, hostOrUrl: string, port?: number): Promise<void> {
    const hostUrl = normalizeHostUrl(port === undefined ? hostOrUrl : `${hostOrUrl}:${port}`);
    return this.write(({ sessions }) => {
      const index = sessions.findIndex((s) => s.serverId === serverId);
      if (index === -1 || sessions[index].hostUrl === hostUrl) return false;
      sessions[index] = { ...sessions[index], hostUrl };
      return true;
    });
  }

  public removeSession(serverId: string, deviceId?: string): Promise<void> {
    return this.write((ledger) => {
      const index = ledger.sessions.findIndex((s) =>
        s.serverId === serverId && (deviceId === undefined || s.deviceId === deviceId));
      if (index === -1) return false;
      ledger.sessions.splice(index, 1);
      if (ledger.activeId === serverId) ledger.activeId = null;
      return true;
    });
  }
}
