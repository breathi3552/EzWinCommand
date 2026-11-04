import { describe, it, expect, vi } from "vitest";
import {
  EzWinApiClient,
  normalizeHostUrl,
  validateLanAddress,
} from "../src/api/ezwinApiClient";
import type {
  ServerIdentityResponse,
  PairingRequestResponse,
  PairingCompleteResponse,
  DeviceListResponse,
  CatalogResponse,
  StateSnapshotResponse,
} from "../src/api/protocol";

describe("Address Normalization & LAN Validation (NET-09, NET-10)", () => {
  it("normalizes addresses without scheme or port using default port 8080", () => {
    expect(normalizeHostUrl("192.168.1.50")).toBe("http://192.168.1.50:8080");
    expect(normalizeHostUrl("localhost")).toBe("http://localhost:8080");
    expect(normalizeHostUrl("127.0.0.1")).toBe("http://127.0.0.1:8080");
  });

  it("normalizes addresses with explicit port and removes trailing slashes", () => {
    expect(normalizeHostUrl("192.168.1.50:9000")).toBe("http://192.168.1.50:9000");
    expect(normalizeHostUrl("http://10.0.0.12:8080/")).toBe("http://10.0.0.12:8080");
    expect(normalizeHostUrl("https://172.16.5.4:8443///")).toBe("https://172.16.5.4:8443");
  });

  it("accepts valid RFC1918 private IPv4 and loopback addresses", () => {
    expect(validateLanAddress("http://localhost:8080")).toBe(true);
    expect(validateLanAddress("http://127.0.0.1:8080")).toBe(true);
    expect(validateLanAddress("http://10.0.0.1:8080")).toBe(true);
    expect(validateLanAddress("http://10.255.255.254:8080")).toBe(true);
    expect(validateLanAddress("http://172.16.0.1:8080")).toBe(true);
    expect(validateLanAddress("http://172.31.255.254:8080")).toBe(true);
    expect(validateLanAddress("http://192.168.1.100:8080")).toBe(true);
    expect(validateLanAddress("http://192.168.0.1:8080")).toBe(true);
  });

  it("rejects non-LAN / public IPs and unauthorized domains", () => {
    expect(validateLanAddress("http://8.8.8.8:8080")).toBe(false);
    expect(validateLanAddress("http://1.1.1.1:8080")).toBe(false);
    expect(validateLanAddress("http://example.com:8080")).toBe(false);
    expect(validateLanAddress("http://172.32.0.1:8080")).toBe(false);
    expect(validateLanAddress("http://192.169.1.1:8080")).toBe(false);
  });
});

describe("EzWinApiClient Protocol Requests & Headers (NET-11, DEV-09)", () => {
  it("attaches Bearer device key in Authorization header for protected requests", async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: async () => ({ revision: 1, states: {} } as StateSnapshotResponse),
    });

    const client = new EzWinApiClient({
      baseUrl: "http://192.168.1.50:8080",
      deviceKey: "test-device-key-123",
      fetchFn: mockFetch as any,
    });

    const state = await client.getState();
    expect(state.revision).toBe(1);

    expect(mockFetch).toHaveBeenCalledTimes(1);
    const [url, init] = mockFetch.mock.calls[0];
    expect(url).toBe("http://192.168.1.50:8080/api/v3/state");
    expect(init.headers["Authorization"]).toBe("Bearer test-device-key-123");
  });

  it("verifies v3 protocol compatibility on getIdentity", async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: async () => ({
        serverId: "srv-001",
        displayName: "Desktop-PC",
        protocolVersion: "v2", // Incompatible version!
      } as ServerIdentityResponse),
    });

    const client = new EzWinApiClient({
      baseUrl: "http://192.168.1.50:8080",
      fetchFn: mockFetch as any,
    });

    await expect(client.getIdentity()).rejects.toThrow(/protocol/i);
  });

  it("supports pairing endpoints, catalog, devices and command execution", async () => {
    const mockFetch = vi.fn().mockImplementation(async (url: string, init?: RequestInit) => {
      const u = url.toString();
      if (u.endsWith("/api/v3/pairing/request")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            pairingId: "pair-1",
            deviceName: "Pixel 8",
            status: "Pending",
            expiresAt: new Date().toISOString(),
          } as PairingRequestResponse),
        };
      }
      if (u.endsWith("/api/v3/pairing/complete")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            deviceId: "dev-1",
            deviceKey: "key-xyz",
            serverId: "srv-1",
            protocolVersion: "v3",
          } as PairingCompleteResponse),
        };
      }
      if (u.endsWith("/api/v3/devices")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            devices: [
              {
                deviceId: "dev-1",
                deviceName: "Pixel 8",
                createdAt: new Date().toISOString(),
                lastSeenAt: new Date().toISOString(),
                isCurrent: true,
              },
            ],
          } as DeviceListResponse),
        };
      }
      if (u.endsWith("/api/v3/commands/ezwin.audio-device/set-volume")) {
        return {
          ok: true,
          status: 200,
          json: async () => ({
            success: true,
            data: { volume: 50 },
          }),
        };
      }
      return { ok: false, status: 404, json: async () => ({ message: "Not found" }) };
    });

    const client = new EzWinApiClient({
      baseUrl: "http://192.168.1.50:8080",
      deviceKey: "key-xyz",
      fetchFn: mockFetch as any,
    });

    const pairReq = await client.requestPairing("Pixel 8");
    expect(pairReq.pairingId).toBe("pair-1");

    const pairComp = await client.completePairing({
      pairingId: "pair-1",
      serverId: "srv-1",
      code: "1234",
    });
    expect(pairComp.deviceKey).toBe("key-xyz");

    const devices = await client.getDevices();
    expect(devices.devices).toHaveLength(1);
    expect(devices.devices[0].isCurrent).toBe(true);

    const cmdRes = await client.executeCommand("ezwin.audio-device", "set-volume", { volume: 50 });
    expect(cmdRes.success).toBe(true);
  });
});
