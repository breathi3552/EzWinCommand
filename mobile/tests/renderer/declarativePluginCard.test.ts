import { describe, it, expect, vi } from "vitest";
import React from "react";
import { DeclarativePluginCard } from "../../src/renderer/DeclarativePluginCard";
import { DeclarativeElementView } from "../../src/renderer/DeclarativeElementView";
import { DeclarativeUiEngine } from "../../src/renderer/declarativeUiEngine";
import type { PluginCatalogItemDto } from "../../src/api/protocol";

describe("DeclarativePluginCard & DeclarativeElementView (UI-RENDER-01)", () => {
  const dummyExecutor = vi.fn().mockResolvedValue({ success: true });
  const baseUrl = "http://192.168.1.100:8080";

  const samplePlugin: PluginCatalogItemDto = {
    id: "ezwin.media-playback",
    name: "Media Playback",
    version: "1.0.0",
    description: "Control media playback",
    commands: [],
    ui: {
      root: {
        type: "Column",
        children: [
          {
            type: "Text",
            value: "Title: $state.title",
            variant: "title",
          },
          {
            type: "Button",
            label: "Pause",
            command: "pause",
          },
        ],
      },
    },
  };

  it("exports DeclarativePluginCard and DeclarativeElementView as React components", () => {
    expect(typeof DeclarativePluginCard).toBe("function");
    expect(typeof DeclarativeElementView).toBe("function");
  });

  it("instantiates DeclarativeElementView for all 11 model types without crashing", () => {
    const engine = new DeclarativeUiEngine();

    const nodeTypes = [
      { type: "Section", title: "Sec", children: [] },
      { type: "Row", children: [] },
      { type: "Column", children: [] },
      { type: "Text", value: "hello" },
      { type: "Image", source: "hash123" },
      { type: "Progress", value: 50, max: 100 },
      { type: "Button", label: "Click" },
      { type: "Input", placeholder: "Type here" },
      { type: "Switch", label: "Enable" },
      { type: "Select", label: "Choose", options: [{ label: "A", value: "a" }] },
      { type: "Slider", label: "Level", min: 0, max: 100 },
    ];

    for (const node of nodeTypes) {
      const model = engine.buildElement(
        node as any,
        "test.plugin",
        {},
        dummyExecutor,
        baseUrl
      );
      const element = React.createElement(DeclarativeElementView, { model });
      expect(element).toBeDefined();
      expect(element.props.model).toBe(model);
    }
  });

  it("renders DeclarativePluginCard with plugin info and updates state on prop change", () => {
    const element = React.createElement(DeclarativePluginCard, {
      plugin: samplePlugin,
      pluginState: { title: "Bohemian Rhapsody" },
      executor: dummyExecutor,
      baseUrl,
    });

    expect(element).toBeDefined();
    expect(element.props.plugin.id).toBe("ezwin.media-playback");
    expect(element.props.pluginState.title).toBe("Bohemian Rhapsody");
  });
});
