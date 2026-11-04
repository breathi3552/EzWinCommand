import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  SessionStore,
  InMemorySecureKeyValueStore,
  type PairedSession,
  type ISecureKeyValueStore,
} from "../src/storage/sessionStore";

describe("Hardware Secure Storage & Session Store (PAIR-12, PAIR-14, APP-19, NET-14)", () => {
  let memoryStore: InMemorySecureKeyValueStore;
  let sessionStore: SessionStore;

  const sampleSession1: PairedSession = {
    serverId: "srv-001",
    serverDisplayName: "Gaming Desktop",
    hostUrl: "http://192.168.1.100:8080",
    deviceId: "dev-phone-1",
    deviceKey: "secret-device-key-abc",
    pairedAt: "2025-01-01T00:00:00Z",
    lastConnectedAt: "2025-01-01T00:00:00Z",
  };

  const sampleSession2: PairedSession = {
    serverId: "srv-002",
    serverDisplayName: "Office PC",
    hostUrl: "http://192.168.1.101:8080",
    deviceId: "dev-phone-2",
    deviceKey: "secret-device-key-def",
    pairedAt: "2025-01-02T00:00:00Z",
    lastConnectedAt: "2025-01-02T00:00:00Z",
  };

  beforeEach(() => {
    memoryStore = new InMemorySecureKeyValueStore();
    sessionStore = new SessionStore(memoryStore);
  });

  it("saves session and passes read-back verification (PAIR-12, APP-19)", async () => {
    await sessionStore.saveSession(sampleSession1);

    const saved = await sessionStore.getSession("srv-001");
    expect(saved).toEqual(sampleSession1);

    const active = await sessionStore.getActiveSession();
    expect(active?.serverId).toBe("srv-001");
  });

  it("aborts and throws if read-back verification fails (PAIR-14)", async () => {
    const corruptStore: ISecureKeyValueStore = {
      getItemAsync: vi.fn().mockResolvedValue(null), // Simulate failed read-back / corrupted write
      setItemAsync: vi.fn().mockResolvedValue(undefined),
      deleteItemAsync: vi.fn().mockResolvedValue(undefined),
    };

    const faultySessionStore = new SessionStore(corruptStore);

    await expect(faultySessionStore.saveSession(sampleSession1)).rejects.toThrow(
      /read-back verification/i
    );

    // Active session must not be set
    const active = await faultySessionStore.getActiveSession();
    expect(active).toBeNull();
  });

  it("updates host address when same serverId is seen at a new IP (NET-14)", async () => {
    await sessionStore.saveSession(sampleSession1);

    await sessionStore.updateSessionHost("srv-001", "http://192.168.1.150:8080");

    const updated = await sessionStore.getSession("srv-001");
    expect(updated?.hostUrl).toBe("http://192.168.1.150:8080");
    expect(updated?.deviceKey).toBe("secret-device-key-abc");
  });

  it("supports switching active session and removing paired session", async () => {
    await sessionStore.saveSession(sampleSession1);
    await sessionStore.saveSession(sampleSession2);

    let active = await sessionStore.getActiveSession();
    expect(active?.serverId).toBe("srv-002");

    await sessionStore.setActiveServerId("srv-001");
    active = await sessionStore.getActiveSession();
    expect(active?.serverId).toBe("srv-001");

    await sessionStore.removeSession("srv-001");
    const sessions = await sessionStore.getSessions();
    expect(sessions).toHaveLength(1);
    expect(sessions[0].serverId).toBe("srv-002");

    // Active server cleared or switched
    active = await sessionStore.getActiveSession();
    expect(active?.serverId).toBe("srv-002");
  });
});
