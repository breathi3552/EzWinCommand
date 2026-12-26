import { afterEach, describe, expect, it, vi } from "vitest";
import {
  ButtonElementModel,
  ColumnElementModel,
  DeclarativeUiEngine,
  ImageElementModel,
  InputElementModel,
  RowElementModel,
  SelectElementModel,
  SliderElementModel,
  SwitchElementModel,
  TextElementModel,
} from "../src/renderer/declarativeUiEngine";

const engine = new DeclarativeUiEngine();

function volume(
  initial: number,
  execute: (plugin: string, action: string, payload: unknown) => Promise<{ success: boolean; message?: string }>,
  onError?: (message: string) => void,
) {
  return engine.buildElement(
    { type: "Slider", value: "$state.volume", field: "volume", command: "set_volume" },
    "ezwin.audio-device", { volume: initial }, execute, "", onError,
  ) as SliderElementModel;
}

afterEach(() => vi.useRealTimers());

describe("declarative controls", () => {
  it("renders live media metadata and only sends a declared transport action when available", async () => {
    const send = vi.fn(async () => ({ success: true }));
    const card = engine.buildElement({
      type: "Column",
      children: [
        { type: "Text", value: "$state.track.artist — $state.track.title" },
        { type: "Button", command: "next_track", args: { direction: "forward" },
          icon: "$state.actionIcon", visibleWhen: "$state.hasMedia", enabledWhen: "$state.canSkip != false" },
      ],
    }, "example.player", { hasMedia: false }, send) as ColumnElementModel;
    const [metadata, next] = card.children as [TextElementModel, ButtonElementModel];
    expect(next.isVisible).toBe(false);
    await next.execute();

    const track = { artist: "The Band", title: "Second Track" };
    card.updateState({ hasMedia: true, canSkip: false, track, actionIcon: "play" });
    expect(next.isVisible).toBe(true);
    expect(next.resolvedIcon).toBe("play");
    await next.execute();
    expect(send.mock.calls).toEqual([]);

    card.updateState({ hasMedia: true, canSkip: true, track, actionIcon: "pause" });
    expect(metadata.resolvedText).toBe("The Band — Second Track");
    expect(next.resolvedIcon).toBe("pause");
    await next.execute();
    expect(send.mock.calls).toEqual([["example.player", "next_track", { direction: "forward" }]]);
  });

  it("never turns an external cover source into an authenticated image request", () => {
    const cover = engine.buildElement(
      { type: "Image", source: "$state.cover", icon: "music" },
      "example.player", { cover: "cover-a1" }, async () => ({ success: true }), "http://192.168.1.50:8080/",
    ) as ImageElementModel;
    expect(cover.resolvedSource).toBe("http://192.168.1.50:8080/api/v3/resources/cover-a1");
    cover.updateState({ cover: "/api/v3/resources/cover-b2" });
    expect(cover.resolvedSource).toBe("http://192.168.1.50:8080/api/v3/resources/cover-b2");

    for (const source of [
      "https://outside.example/cover", "//outside.example/cover", "/api/v3/resources/../other",
      "/api/v3/resources/%2e%2e", "/api/v3/resources/cover?redirect=outside.example", null,
    ]) {
      cover.updateState({ cover: source });
      expect(cover.resolvedSource, String(source)).toBeNull();
    }
    expect(cover.placeholderSymbol).toBe("music");
  });

  it("submits an edited draft with current untouched defaults in one declared command", async () => {
    const send = vi.fn(async () => ({ success: false, message: "无法保存设置" }));
    const showError = vi.fn();
    const card = engine.buildElement({
      type: "Column",
      children: [
        { type: "Row", children: [
          { type: "Input", field: "note", defaultValue: "$state.note" },
          { type: "Input", field: "limit", inputType: "number", defaultValue: "$state.limit" },
          { type: "Select", field: "output", value: "$state.output", optionsBinding: "$state.devices" },
          { type: "Switch", field: "auto", value: "$state.auto" },
        ] },
        { type: "Button", command: "save" },
      ],
    }, "example.profile", { note: "PC default", limit: 0, output: "speaker", auto: true },
    send, "", showError) as ColumnElementModel;
    const [row, save] = card.children as [RowElementModel, ButtonElementModel];
    const [note, , output, auto] = row.children as [InputElementModel, InputElementModel, SelectElementModel, SwitchElementModel];
    const devices = [{ id: "speaker", name: "Speakers" }, { id: "phones", name: "Headphones" }];
    card.updateState({ note: "PC default", limit: 0, output: "speaker", auto: true, devices });
    note.currentText = "";
    await output.select("phones");
    await auto.toggle(false);
    expect(send.mock.calls).toEqual([]);

    card.updateState({ note: "New PC default", limit: 2.5, output: "speaker", auto: true, devices });
    await save.execute();
    expect(send.mock.calls).toEqual([["example.profile", "save", { note: "", limit: 2.5, output: "phones", auto: false }]]);
    expect(showError.mock.calls).toEqual([["无法保存设置"]]);
  });
});

describe("system volume", () => {
  it("previews changes, throttles requests and yields to the next authoritative snapshot", async () => {
    vi.useFakeTimers();
    const send = vi.fn(async () => ({ success: true }));
    const slider = volume(35, send);
    slider.onDragStart();
    slider.onDragDelta(60);
    expect(slider.currentValue).toBe(60);
    await vi.advanceTimersByTimeAsync(0);
    expect(send.mock.calls).toEqual([["ezwin.audio-device", "set_volume", { volume: 60 }]]);

    slider.onDragDelta(70);
    const released = slider.onDragEnd(80);
    await vi.advanceTimersByTimeAsync(80);
    expect(send.mock.calls).toHaveLength(1);
    expect(slider.currentValue).toBe(80);
    await vi.advanceTimersToNextTimerAsync();
    await released;
    expect(send.mock.calls).toEqual([
      ["ezwin.audio-device", "set_volume", { volume: 60 }],
      ["ezwin.audio-device", "set_volume", { volume: 80 }],
    ]);
    expect(slider.currentValue).toBe(80);
    slider.updateState({ volume: 78 });
    expect(slider.currentValue).toBe(78);
  });

  it("serializes drag requests and rolls back a rejected release without retrying it", async () => {
    vi.useFakeTimers();
    const first = Promise.withResolvers<{ success: boolean }>();
    const send = vi.fn(async (): Promise<{ success: boolean; message?: string }> =>
      ({ success: false, message: "音频设备已断开" })).mockReturnValueOnce(first.promise);
    const showError = vi.fn();
    const slider = volume(50, send, showError);
    slider.onDragStart();
    slider.onDragDelta(60);
    await vi.advanceTimersByTimeAsync(0);
    expect(send.mock.calls).toEqual([["ezwin.audio-device", "set_volume", { volume: 60 }]]);

    slider.onDragDelta(70);
    slider.updateState({ volume: 45 });
    expect(slider.currentValue).toBe(70);
    const released = slider.onDragEnd(80);
    await vi.advanceTimersByTimeAsync(150);
    expect(send.mock.calls).toHaveLength(1);
    first.resolve({ success: true });
    await released;
    await vi.advanceTimersByTimeAsync(500);
    expect(send.mock.calls).toEqual([
      ["ezwin.audio-device", "set_volume", { volume: 60 }],
      ["ezwin.audio-device", "set_volume", { volume: 80 }],
    ]);
    expect(slider.currentValue).toBe(45);
    expect(showError.mock.calls).toEqual([["音频设备已断开"]]);
  });
});
