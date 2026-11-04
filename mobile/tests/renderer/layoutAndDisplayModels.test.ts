import { describe, it, expect, vi } from "vitest";
import { DeclarativeUiEngine } from "../../src/renderer/declarativeUiEngine";
import {
  SectionElementModel,
  RowElementModel,
  ColumnElementModel,
  TextElementModel,
  ImageElementModel,
  ProgressElementModel,
} from "../../src/renderer/declarativeUiEngine";
import type { UiNode } from "../../src/renderer/uiNodes";

describe("DeclarativeUiEngine Layout & Display Models (D-003, LAYOUT-01, DISPLAY-01)", () => {
  const dummyExecutor = vi.fn().mockResolvedValue({ success: true });
  const baseUrl = "http://192.168.1.100:8080";

  it("builds Section container with collapsible state and toggle", () => {
    const node: UiNode = {
      type: "Section",
      title: "Advanced Settings",
      collapsible: true,
      collapsed: true,
      children: [
        {
          type: "Text",
          value: "Inside Section",
          variant: "body",
        },
      ],
    };

    const engine = new DeclarativeUiEngine();
    const model = engine.buildElement(node, "test.plugin", {}, dummyExecutor, baseUrl);

    expect(model).toBeInstanceOf(SectionElementModel);
    const section = model as SectionElementModel;
    expect(section.title).toBe("Advanced Settings");
    expect(section.collapsible).toBe(true);
    expect(section.isCollapsed).toBe(true);
    expect(section.children).toHaveLength(1);

    // Toggle collapse
    section.toggleCollapse();
    expect(section.isCollapsed).toBe(false);

    section.toggleCollapse();
    expect(section.isCollapsed).toBe(true);
  });

  it("builds Row and Column containers with alignment and gap properties", () => {
    const node: UiNode = {
      type: "Row",
      justify: "space-between",
      align: "center",
      gap: "12px",
      children: [
        {
          type: "Column",
          justify: "start",
          align: "stretch",
          gap: "4px",
          children: [
            {
              type: "Text",
              value: "Item 1",
            },
          ],
        },
      ],
    };

    const engine = new DeclarativeUiEngine();
    const model = engine.buildElement(node, "test.plugin", {}, dummyExecutor, baseUrl);

    expect(model).toBeInstanceOf(RowElementModel);
    const row = model as RowElementModel;
    expect(row.justify).toBe("space-between");
    expect(row.align).toBe("center");
    expect(row.gap).toBe("12px");
    expect(row.children[0]).toBeInstanceOf(ColumnElementModel);

    const col = row.children[0] as ColumnElementModel;
    expect(col.justify).toBe("start");
    expect(col.align).toBe("stretch");
    expect(col.gap).toBe("4px");
  });

  it("updates TextElementModel with data-bound template", () => {
    const node: UiNode = {
      type: "Text",
      value: "Now Playing: $state.title by $state.artist",
      variant: "title",
    };

    const engine = new DeclarativeUiEngine();
    const model = engine.buildElement(
      node,
      "ezwin.media",
      { title: "Song A", artist: "Artist B" },
      dummyExecutor,
      baseUrl
    ) as TextElementModel;

    expect(model).toBeInstanceOf(TextElementModel);
    expect(model.resolvedText).toBe("Now Playing: Song A by Artist B");
    expect(model.variant).toBe("title");

    // Dynamic state update
    model.updateState({ title: "Song C", artist: "Artist D" });
    expect(model.resolvedText).toBe("Now Playing: Song C by Artist D");
  });

  it("updates ImageElementModel resolving $state cover hash to full resource URL", () => {
    const node: UiNode = {
      type: "Image",
      source: "$state.coverHash",
      size: "md",
      rounded: true,
    };

    const engine = new DeclarativeUiEngine();
    const model = engine.buildElement(
      node,
      "ezwin.media",
      { coverHash: "hash999" },
      dummyExecutor,
      baseUrl
    ) as ImageElementModel;

    expect(model).toBeInstanceOf(ImageElementModel);
    expect(model.resolvedSource).toBe("http://192.168.1.100:8080/api/v3/resources/hash999");
    expect(model.size).toBe("md");
    expect(model.rounded).toBe(true);

    // Update with new cover
    model.updateState({ coverHash: "hash888" });
    expect(model.resolvedSource).toBe("http://192.168.1.100:8080/api/v3/resources/hash888");
  });

  it("updates ProgressElementModel resolving value and templated label", () => {
    const node: UiNode = {
      type: "Progress",
      value: "$state.remainingSeconds",
      max: 60,
      label: "Time left: $state.remainingSeconds s",
    };

    const engine = new DeclarativeUiEngine();
    const model = engine.buildElement(
      node,
      "ezwin.oled",
      { remainingSeconds: 45 },
      dummyExecutor,
      baseUrl
    ) as ProgressElementModel;

    expect(model).toBeInstanceOf(ProgressElementModel);
    expect(model.resolvedValue).toBe(45);
    expect(model.max).toBe(60);
    expect(model.resolvedLabel).toBe("Time left: 45 s");

    // Dynamic state update
    model.updateState({ remainingSeconds: 15 });
    expect(model.resolvedValue).toBe(15);
    expect(model.resolvedLabel).toBe("Time left: 15 s");
  });
});
