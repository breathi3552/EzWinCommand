import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  createNativeMdnsScannerAdapter,
  NativeMdnsScannerAdapter,
  type NativeZeroconfLike,
} from "../src/discovery/nativeMdnsAdapter";
import { MdnsDiscoveryClient } from "../src/discovery/mdnsDiscoveryClient";
import type { ServerIdentityResponse } from "../src/api/protocol";

describe("Native mDNS Scanner Adapter (nativeMdnsAdapter)", () => {
  class FakeZeroconf implements NativeZeroconfLike {
    public scanMock = vi.fn();
    public stopMock = vi.fn();
    public removeAllListenersMock = vi.fn();
    public removeListenerMock = vi.fn();
    public listeners: Record<string, ((...args: any[]) => void)[]> = {};

    scan(type?: string, protocol?: string, domain?: string): void {
      this.scanMock(type, protocol, domain);
    }

    stop(): void {
      this.stopMock();
    }

    on(event: string, listener: (...args: any[]) => void): this {
      if (!this.listeners[event]) {
        this.listeners[event] = [];
      }
      this.listeners[event].push(listener);
      return this;
    }

    removeListener(event: string, listener: (...args: any[]) => void): this {
      this.removeListenerMock(event, listener);
      if (this.listeners[event]) {
        this.listeners[event] = this.listeners[event].filter((l) => l !== listener);
      }
      return this;
    }

    removeAllListeners(event?: string): this {
      this.removeAllListenersMock(event);
      if (event) {
        delete this.listeners[event];
      } else {
        this.listeners = {};
      }
      return this;
    }

    emit(event: string, ...args: any[]): void {
      const list = this.listeners[event] || [];
      for (const fn of list) {
        fn(...args);
      }
    }
  }

  it("gracefully degrades when native module is unavailable without throwing", () => {
    // Default factory in Vitest/Node environment resolves to null or catches missing native module
    const adapter = createNativeMdnsScannerAdapter();
    const serviceFoundMock = vi.fn();

    const stopScan = adapter.startScan(serviceFoundMock);
    expect(typeof stopScan).toBe("function");
    // Invoking stop scan should be completely safe
    expect(() => stopScan()).not.toThrow();
    expect(serviceFoundMock).not.toHaveBeenCalled();
  });

  it("gracefully degrades when zeroconf factory throws", () => {
    const adapter = new NativeMdnsScannerAdapter({
      zeroconfFactory: () => {
        throw new Error("Native module not linked");
      },
    });

    const serviceFoundMock = vi.fn();
    const stopScan = adapter.startScan(serviceFoundMock);
    expect(typeof stopScan).toBe("function");
    expect(() => stopScan()).not.toThrow();
    expect(serviceFoundMock).not.toHaveBeenCalled();
  });

  it("initiates scan for _ezwincommand._tcp. and cleans up on stop", () => {
    const fakeZeroconf = new FakeZeroconf();
    const adapter = createNativeMdnsScannerAdapter({
      zeroconfFactory: () => fakeZeroconf,
    });

    const stopScan = adapter.startScan(vi.fn());

    expect(fakeZeroconf.scanMock).toHaveBeenCalledWith("ezwincommand", "tcp", "local.");
    expect(fakeZeroconf.listeners["resolved"]?.length).toBe(1);

    stopScan();
    expect(fakeZeroconf.stopMock).toHaveBeenCalled();
    expect(fakeZeroconf.removeAllListenersMock).toHaveBeenCalled();
  });

  it("handles resolved service and triggers onResolved hook and onServiceFound callback", () => {
    const fakeZeroconf = new FakeZeroconf();
    const onResolvedHook = vi.fn();
    const onServiceFound = vi.fn();

    const adapter = createNativeMdnsScannerAdapter({
      zeroconfFactory: () => fakeZeroconf,
      onResolved: onResolvedHook,
    });

    adapter.startScan(onServiceFound);

    // Emit resolved event with IPv4 addresses
    fakeZeroconf.emit("resolved", {
      name: "EzWinHost-PC",
      host: "Desktop-123.local.",
      port: 8080,
      addresses: ["192.168.1.150", "fe80::1"],
      ipv4: ["192.168.1.150"],
    });

    expect(onResolvedHook).toHaveBeenCalledWith("192.168.1.150", 8080);
    expect(onServiceFound).toHaveBeenCalledWith({
      name: "EzWinHost-PC",
      host: "192.168.1.150",
      port: 8080,
      addresses: ["192.168.1.150", "fe80::1"],
    });
  });

  it("normalizes hostname with trailing dot when no ipv4 is present", () => {
    const fakeZeroconf = new FakeZeroconf();
    const onResolvedHook = vi.fn();
    const onServiceFound = vi.fn();

    const adapter = createNativeMdnsScannerAdapter({
      zeroconfFactory: () => fakeZeroconf,
      onResolved: onResolvedHook,
    });

    adapter.startScan(onServiceFound);

    fakeZeroconf.emit("resolved", {
      name: "EzWinHost-PC",
      host: "192.168.1.200.",
      port: "9000",
      addresses: [],
    });

    expect(onResolvedHook).toHaveBeenCalledWith("192.168.1.200", 9000);
    expect(onServiceFound).toHaveBeenCalledWith({
      name: "EzWinHost-PC",
      host: "192.168.1.200",
      port: 9000,
      addresses: [],
    });
  });

  it("ignores malformed resolved events safely", () => {
    const fakeZeroconf = new FakeZeroconf();
    const onResolvedHook = vi.fn();
    const onServiceFound = vi.fn();

    const adapter = createNativeMdnsScannerAdapter({
      zeroconfFactory: () => fakeZeroconf,
      onResolved: onResolvedHook,
    });

    adapter.startScan(onServiceFound);

    // Null service
    fakeZeroconf.emit("resolved", null);
    // Missing host
    fakeZeroconf.emit("resolved", { host: "", port: 8080 });
    // Zero port
    fakeZeroconf.emit("resolved", { host: "192.168.1.10", port: 0 });

    expect(onResolvedHook).not.toHaveBeenCalled();
    expect(onServiceFound).not.toHaveBeenCalled();
  });

  it("integrates seamlessly with MdnsDiscoveryClient", async () => {
    const fakeZeroconf = new FakeZeroconf();
    const adapter = createNativeMdnsScannerAdapter({
      zeroconfFactory: () => fakeZeroconf,
    });

    const mockFetch = vi.fn().mockImplementation(async (url: string) => {
      if (url.includes("192.168.1.222")) {
        return {
          ok: true,
          status: 200,
          json: async () =>
            ({
              serverId: "srv-zeroconf-1",
              displayName: "ZeroConf Host",
              protocolVersion: "v3",
              port: 8080,
            } as ServerIdentityResponse),
        };
      }
      return { ok: false, status: 500 };
    });

    const client = new MdnsDiscoveryClient({
      scannerAdapter: adapter,
      fetchFn: mockFetch as any,
    });

    client.startDiscovery();
    expect(client.isDiscovering()).toBe(true);

    // Emit resolved
    fakeZeroconf.emit("resolved", {
      name: "ZeroConf Host",
      host: "192.168.1.222",
      port: 8080,
      addresses: ["192.168.1.222"],
    });

    // Wait for async probe in MdnsDiscoveryClient
    await new Promise((r) => setTimeout(r, 20));

    const discovered = client.getDiscoveredServers();
    expect(discovered).toHaveLength(1);
    expect(discovered[0].serverId).toBe("srv-zeroconf-1");
    expect(discovered[0].displayName).toBe("ZeroConf Host");

    client.stopDiscovery();
    expect(client.isDiscovering()).toBe(false);
  });
});
