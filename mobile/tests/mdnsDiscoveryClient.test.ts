import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  MdnsDiscoveryClient,
  type IMdnsScannerAdapter,
  type DiscoveredServiceRaw,
} from "../src/discovery/mdnsDiscoveryClient";
import type { ServerIdentityResponse } from "../src/api/protocol";

describe("mDNS Discovery & Identity Verification (NET-07, NET-08, NET-15)", () => {
  let mockAdapter: IMdnsScannerAdapter;
  let serviceCallback: (service: DiscoveredServiceRaw) => void;
  let stopScanMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    stopScanMock = vi.fn();
    mockAdapter = {
      startScan: (onFound) => {
        serviceCallback = onFound;
        return stopScanMock;
      },
    };
  });

  it("verifies identity via HTTP before accepting discovered PC (NET-08)", async () => {
    const mockFetch = vi.fn().mockImplementation(async (url: string) => {
      if (url.includes("192.168.1.100")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              serverId: "srv-real-uuid",
              displayName: "My-Gaming-Rig",
              protocolVersion: "v3",
              port: 8080,
            } as ServerIdentityResponse),
        };
      }
      return { ok: false, status: 500 };
    });

    const client = new MdnsDiscoveryClient({
      scannerAdapter: mockAdapter,
      fetchFn: mockFetch as any,
    });

    const serversListListener = vi.fn();
    client.onServersChanged(serversListListener);

    client.startDiscovery();
    expect(client.isDiscovering()).toBe(true);

    // Simulate mDNS broadcast finding a service
    await serviceCallback({
      name: "Fake Broadcast Name",
      host: "192.168.1.100",
      port: 8080,
    });

    const discovered = client.getDiscoveredServers();
    expect(discovered).toHaveLength(1);
    expect(discovered[0].serverId).toBe("srv-real-uuid");
    expect(discovered[0].displayName).toBe("My-Gaming-Rig");
    expect(discovered[0].hostUrl).toBe("http://192.168.1.100:8080");
    expect(serversListListener).toHaveBeenCalledWith(discovered);
  });

  it("discards late callbacks and cancelled scan results to prevent stale pollution (NET-15)", async () => {
    let slowResolve: (val: any) => void;
    const slowIdentityPromise = new Promise((resolve) => {
      slowResolve = resolve;
    });

    const mockFetch = vi.fn().mockImplementation(async () => {
      return slowIdentityPromise;
    });

    const client = new MdnsDiscoveryClient({
      scannerAdapter: mockAdapter,
      fetchFn: mockFetch as any,
    });

    client.startDiscovery();

    // Trigger service found in scan 1
    const probePromise = serviceCallback({
      name: "Slow PC",
      host: "192.168.1.120",
      port: 8080,
    });

    // User stops discovery before slow probe completes (NET-15)
    client.stopDiscovery();
    expect(client.isDiscovering()).toBe(false);
    expect(stopScanMock).toHaveBeenCalledTimes(1);

    // Now slow probe finishes late
    slowResolve!({
      ok: true,
      status: 200,
      json: async () =>
        ({
          serverId: "srv-late",
          displayName: "Late PC",
          protocolVersion: "v3",
        } as ServerIdentityResponse),
    });

    await probePromise;

    // Must NOT contain the late discovered server!
    expect(client.getDiscoveredServers()).toHaveLength(0);
  });

  it("rejects discovered addresses with invalid LAN or incompatible protocol (NET-10, NET-11)", async () => {
    const mockFetch = vi.fn().mockImplementation(async (url: string) => {
      if (url.includes("192.168.1.88")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              serverId: "srv-v2",
              displayName: "Old PC",
              protocolVersion: "v2", // Incompatible!
            } as ServerIdentityResponse),
        };
      }
      return { ok: true, status: 200, json: async () => ({}) };
    });

    const client = new MdnsDiscoveryClient({
      scannerAdapter: mockAdapter,
      fetchFn: mockFetch as any,
    });

    client.startDiscovery();

    // 1. Non-LAN public IP broadcast
    await serviceCallback({
      name: "Public Spoof",
      host: "8.8.8.8",
      port: 8080,
    });
    expect(client.getDiscoveredServers()).toHaveLength(0);

    // 2. Incompatible v2 protocol PC
    await serviceCallback({
      name: "Old PC",
      host: "192.168.1.88",
      port: 8080,
    });
    expect(client.getDiscoveredServers()).toHaveLength(0);
  });
});
