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

export class InMemorySecureKeyValueStore implements ISecureKeyValueStore {
  private map = new Map<string, string>();

  async getItemAsync(key: string): Promise<string | null> {
    return this.map.get(key) ?? null;
  }

  async setItemAsync(key: string, value: string): Promise<void> {
    this.map.set(key, value);
  }

  async deleteItemAsync(key: string): Promise<void> {
    this.map.delete(key);
  }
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

const SESSIONS_STORAGE_KEY = "ezwin_paired_sessions_v1";
const ACTIVE_SERVER_ID_KEY = "ezwin_active_server_id_v1";
const CUSTOM_DEVICE_NAME_KEY = "ezwin_custom_device_name_v1";

export class SessionStore {
  constructor(private readonly store: ISecureKeyValueStore) {}

  public async getSessions(): Promise<PairedSession[]> {
    try {
      const raw = await this.store.getItemAsync(SESSIONS_STORAGE_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  }

  public async getSession(serverId: string): Promise<PairedSession | null> {
    const list = await this.getSessions();
    return list.find((s) => s.serverId === serverId) ?? null;
  }

  public async getActiveSession(): Promise<PairedSession | null> {
    const activeId = await this.store.getItemAsync(ACTIVE_SERVER_ID_KEY);
    if (!activeId) {
      return null;
    }
    const sessions = await this.getSessions();
    return sessions.find((s) => s.serverId === activeId) ?? null;
  }

  public async setActiveServerId(serverId: string | null): Promise<void> {
    if (serverId) {
      await this.store.setItemAsync(ACTIVE_SERVER_ID_KEY, serverId);
    } else {
      await this.store.deleteItemAsync(ACTIVE_SERVER_ID_KEY);
    }
  }

  public async getCustomDeviceName(): Promise<string | null> {
    try {
      return await this.store.getItemAsync(CUSTOM_DEVICE_NAME_KEY);
    } catch {
      return null;
    }
  }

  public async saveCustomDeviceName(name: string): Promise<void> {
    const trimmed = name.trim();
    if (trimmed.length > 0) {
      await this.store.setItemAsync(CUSTOM_DEVICE_NAME_KEY, trimmed);
    }
  }

  /**
   * Persists paired credentials with read-back verification (PAIR-12, PAIR-14, APP-19).
   */
  public async saveSession(session: PairedSession): Promise<void> {
    const currentSessions = await this.getSessions();
    const updated = currentSessions.filter((s) => s.serverId !== session.serverId);
    updated.push(session);

    const serialized = JSON.stringify(updated);
    await this.store.setItemAsync(SESSIONS_STORAGE_KEY, serialized);

    // Read-back verification
    const readBackRaw = await this.store.getItemAsync(SESSIONS_STORAGE_KEY);
    if (!readBackRaw) {
      throw new Error(
        `Read-back verification failed for session ${session.serverId}: storage returned null.`
      );
    }

    try {
      const readBackList: PairedSession[] = JSON.parse(readBackRaw);
      const verified = readBackList.find((s) => s.serverId === session.serverId);
      if (
        !verified ||
        verified.deviceId !== session.deviceId ||
        verified.deviceKey !== session.deviceKey
      ) {
        throw new Error(
          `Read-back verification mismatch for session ${session.serverId}.`
        );
      }
    } catch (err: any) {
      throw new Error(
        `Read-back verification failed for session ${session.serverId}: ${err.message}`
      );
    }

    // Mark as active session
    await this.setActiveServerId(session.serverId);
  }

  /**
   * Updates host address when same serverId is verified at new IP (NET-14).
   */
  public async updateSessionHost(
    serverId: string,
    hostOrUrl: string,
    port?: number
  ): Promise<void> {
    const session = await this.getSession(serverId);
    if (!session) {
      return;
    }

    let normalizedHostUrl: string;
    if (port !== undefined) {
      normalizedHostUrl = `http://${hostOrUrl}:${port}`;
    } else if (!/^https?:\/\//i.test(hostOrUrl)) {
      normalizedHostUrl = `http://${hostOrUrl}`;
    } else {
      normalizedHostUrl = hostOrUrl;
    }
    normalizedHostUrl = normalizedHostUrl.replace(/\/+$/, "");

    const updated: PairedSession = {
      ...session,
      hostUrl: normalizedHostUrl,
      lastConnectedAt: new Date().toISOString(),
    };

    await this.saveSession(updated);
  }

  public async removeSession(serverId: string): Promise<void> {
    const currentSessions = await this.getSessions();
    const updated = currentSessions.filter((s) => s.serverId !== serverId);

    const serialized = JSON.stringify(updated);
    await this.store.setItemAsync(SESSIONS_STORAGE_KEY, serialized);

    const activeId = await this.store.getItemAsync(ACTIVE_SERVER_ID_KEY);
    if (activeId === serverId) {
      if (updated.length > 0) {
        await this.setActiveServerId(updated[0].serverId);
      } else {
        await this.setActiveServerId(null);
      }
    }
  }
}
