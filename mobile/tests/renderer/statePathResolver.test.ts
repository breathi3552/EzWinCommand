import { describe, it, expect } from "vitest";
import { StatePathResolver } from "../../src/renderer/statePathResolver";

describe("StatePathResolver (UI-01, DATA-01)", () => {
  const sampleState = {
    title: "Never Gonna Give You Up",
    artist: "Rick Astley",
    volume: 75,
    isPlaying: true,
    coverHash: "abc123hash",
    stats: {
      cpu: 42.5,
      active: true,
    },
    outputDevices: [
      { id: "dev-1", name: "Headphones" },
      { id: "dev-2", name: "Speakers" },
    ],
  };

  it("resolves direct $state paths and nested paths", () => {
    expect(StatePathResolver.resolveValue("$state.title", sampleState)).toBe(
      "Never Gonna Give You Up"
    );
    expect(StatePathResolver.resolveValue("$state.volume", sampleState)).toBe(75);
    expect(StatePathResolver.resolveValue("$state.isPlaying", sampleState)).toBe(true);
    expect(StatePathResolver.resolveValue("$state.stats.cpu", sampleState)).toBe(42.5);
    expect(StatePathResolver.resolveValue("$state.outputDevices", sampleState)).toHaveLength(2);
  });

  it("returns null for non-existent $state paths", () => {
    expect(StatePathResolver.resolveValue("$state.nonexistent", sampleState)).toBeNull();
    expect(StatePathResolver.resolveValue("$state.stats.deep.missing", sampleState)).toBeNull();
  });

  it("returns literal value if path does not start with $state", () => {
    expect(StatePathResolver.resolveValue("plain text", sampleState)).toBe("plain text");
    expect(StatePathResolver.resolveValue(100, sampleState)).toBe(100);
    expect(StatePathResolver.resolveValue(null, sampleState)).toBeNull();
  });

  it("resolves string template interpolation with multiple $state references", () => {
    const template = "$state.artist - $state.title (Vol: $state.volume%)";
    const resolved = StatePathResolver.resolveTemplate(template, sampleState);
    expect(resolved).toBe("Rick Astley - Never Gonna Give You Up (Vol: 75%)");
  });

  it("returns original string if template has no $state reference", () => {
    expect(StatePathResolver.resolveTemplate("Static Label", sampleState)).toBe("Static Label");
  });

  it("resolves binary resource URLs with cache control anti-flicker URL format", () => {
    const baseUrl = "http://192.168.1.100:8080";
    
    // Direct hash
    expect(StatePathResolver.resolveResourceUrl("abc123hash", baseUrl)).toBe(
      "http://192.168.1.100:8080/api/v3/resources/abc123hash"
    );

    // Full or relative resource path
    expect(
      StatePathResolver.resolveResourceUrl("/api/v3/resources/def456hash", baseUrl)
    ).toBe("http://192.168.1.100:8080/api/v3/resources/def456hash");

    // Null or empty
    expect(StatePathResolver.resolveResourceUrl(null, baseUrl)).toBeNull();
    expect(StatePathResolver.resolveResourceUrl("", baseUrl)).toBeNull();
  });
});
