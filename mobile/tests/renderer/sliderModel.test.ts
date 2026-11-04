import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { DeclarativeUiEngine, SliderElementModel } from "../../src/renderer/declarativeUiEngine";
import type { UiNode } from "../../src/renderer/uiNodes";

describe("SliderElementModel (D-003, AUDIO-03, AUDIO-04, AUDIO-05, AUDIO-06)", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("provides continuous local real-time preview and throttles commands to at most once per 100ms", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Slider",
      field: "volume",
      label: "Volume",
      value: "$state.volume",
      min: 0,
      max: 100,
      step: 1,
      unit: "%",
      command: "set_volume",
    };

    const engine = new DeclarativeUiEngine();
    const slider = engine.buildElement(
      node,
      "ezwin.audio",
      { volume: 50 },
      mockExecutor
    ) as SliderElementModel;

    expect(slider.currentValue).toBe(50);
    expect(slider.authoritativeValue).toBe(50);

    // Start dragging
    slider.onDragStart();
    expect(slider.isDragging).toBe(true);

    // Rapid drag movements within 100ms
    slider.onDragDelta(55);
    expect(slider.currentValue).toBe(55);
    // First drag event dispatches immediately
    expect(mockExecutor).toHaveBeenCalledTimes(1);
    expect(mockExecutor).toHaveBeenLastCalledWith("ezwin.audio", "set_volume", { volume: 55 });

    // Drag further at +20ms: throttled
    vi.advanceTimersByTime(20);
    slider.onDragDelta(60);
    expect(slider.currentValue).toBe(60);
    expect(mockExecutor).toHaveBeenCalledTimes(1); // Still 1

    // Drag further at +50ms: throttled
    vi.advanceTimersByTime(30);
    slider.onDragDelta(65);
    expect(slider.currentValue).toBe(65);
    expect(mockExecutor).toHaveBeenCalledTimes(1); // Still 1

    // Advance to 100ms window: pending send is flushed
    vi.advanceTimersByTime(60);
    expect(mockExecutor).toHaveBeenCalledTimes(2);
    expect(mockExecutor).toHaveBeenLastCalledWith("ezwin.audio", "set_volume", { volume: 65 });

    // End drag with final value
    await slider.onDragEnd(70);
    expect(slider.isDragging).toBe(false);
    expect(slider.currentValue).toBe(70);
    expect(mockExecutor).toHaveBeenCalledTimes(3);
    expect(mockExecutor).toHaveBeenLastCalledWith("ezwin.audio", "set_volume", { volume: 70 });
  });

  it("suppresses external push jumps during active dragging (AUDIO-06)", () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Slider",
      field: "volume",
      value: "$state.volume",
      command: "set_volume",
    };

    const engine = new DeclarativeUiEngine();
    const slider = engine.buildElement(
      node,
      "ezwin.audio",
      { volume: 30 },
      mockExecutor
    ) as SliderElementModel;

    slider.onDragStart();
    slider.onDragDelta(45);
    expect(slider.currentValue).toBe(45);

    // External SSE state update arrives while dragging (e.g. from another client or background)
    slider.updateState({ volume: 80 });

    // Authoritative value is recorded, but currentValue is NOT jumped/interrupted
    expect(slider.authoritativeValue).toBe(80);
    expect(slider.currentValue).toBe(45);

    // After drag finishes and not dragging, state updates are respected
    slider.onDragEnd(45);
    expect(slider.isDragging).toBe(false);

    slider.updateState({ volume: 85 });
    expect(slider.currentValue).toBe(85);
  });

  it("automatically rolls back to authoritative value on command failure (AUDIO-05)", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({
      success: false,
      errorCode: "DEVICE_BUSY",
      message: "Audio device error",
    });

    const node: UiNode = {
      type: "Slider",
      field: "volume",
      value: "$state.volume",
      command: "set_volume",
    };

    const engine = new DeclarativeUiEngine();
    const slider = engine.buildElement(
      node,
      "ezwin.audio",
      { volume: 50 },
      mockExecutor
    ) as SliderElementModel;

    expect(slider.currentValue).toBe(50);
    expect(slider.authoritativeValue).toBe(50);

    slider.onDragStart();
    slider.onDragDelta(90);
    expect(slider.currentValue).toBe(90);

    // End drag -> command returns success: false -> rollback
    await slider.onDragEnd(90);
    expect(slider.currentValue).toBe(50);
  });

  it("automatically rolls back to authoritative value on network exception (AUDIO-05)", async () => {
    const mockExecutor = vi.fn().mockRejectedValue(new Error("Network timeout"));

    const node: UiNode = {
      type: "Slider",
      field: "volume",
      value: "$state.volume",
      command: "set_volume",
    };

    const engine = new DeclarativeUiEngine();
    const slider = engine.buildElement(
      node,
      "ezwin.audio",
      { volume: 40 },
      mockExecutor
    ) as SliderElementModel;

    slider.onDragStart();
    slider.onDragDelta(75);

    await slider.onDragEnd(75);
    expect(slider.currentValue).toBe(40);
  });
});
