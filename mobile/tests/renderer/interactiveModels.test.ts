import { describe, it, expect, vi } from "vitest";
import {
  DeclarativeUiEngine,
  ButtonElementModel,
  InputElementModel,
  SwitchElementModel,
  SelectElementModel,
  SectionElementModel,
} from "../../src/renderer/declarativeUiEngine";
import type { UiNode } from "../../src/renderer/uiNodes";

describe("DeclarativeUiEngine Interactive Models (D-003, BTN-01, INPUT-01, SWITCH-01, SELECT-01)", () => {
  it("Button triggers command and enters loading state preventing double clicks", async () => {
    let resolveCommand: (val: any) => void = () => {};
    const mockExecutor = vi.fn().mockImplementation(() => {
      return new Promise((res) => {
        resolveCommand = res;
      });
    });

    const node: UiNode = {
      type: "Button",
      label: "Play",
      command: "media_play",
      args: { speed: 1.0 },
    };

    const engine = new DeclarativeUiEngine();
    const btn = engine.buildElement(
      node,
      "ezwin.media",
      {},
      mockExecutor
    ) as ButtonElementModel;

    expect(btn.isLoading).toBe(false);
    expect(btn.isEnabled).toBe(true);

    // First click starts execution
    const execPromise = btn.execute();
    expect(btn.isLoading).toBe(true);
    expect(btn.isEnabled).toBe(false);

    // Second click during loading is ignored
    await btn.execute();
    expect(mockExecutor).toHaveBeenCalledTimes(1);

    // Complete the first call
    resolveCommand({ success: true });
    await execPromise;

    expect(btn.isLoading).toBe(false);
    expect(btn.isEnabled).toBe(true);
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.media", "media_play", { speed: 1.0 });
  });

  it("Button with confirmText requires secondary confirmation before executing", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Button",
      label: "Delete All",
      confirmText: "Are you sure?",
      command: "delete_all",
    };

    const engine = new DeclarativeUiEngine();
    const btn = engine.buildElement(
      node,
      "test.plugin",
      {},
      mockExecutor
    ) as ButtonElementModel;

    expect(btn.isConfirming).toBe(false);

    // First click enters confirmation state
    await btn.execute();
    expect(btn.isConfirming).toBe(true);
    expect(mockExecutor).not.toHaveBeenCalled();

    // Second click executes command
    await btn.execute();
    expect(btn.isConfirming).toBe(false);
    expect(mockExecutor).toHaveBeenCalledTimes(1);
    expect(mockExecutor).toHaveBeenCalledWith("test.plugin", "delete_all", undefined);
  });

  it("Button gathers composite fields from parent container when args not explicitly set", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const containerNode: UiNode = {
      type: "Section",
      title: "Config Form",
      children: [
        {
          type: "Input",
          field: "roomId",
          defaultValue: "12345",
        },
        {
          type: "Select",
          field: "audioDevice",
          value: "headset-1",
          options: [
            { label: "Headset", value: "headset-1" },
            { label: "Speaker", value: "speaker-1" },
          ],
        },
        {
          type: "Switch",
          field: "enableNoiseSuppression",
          value: true,
        },
        {
          type: "Button",
          label: "Save Settings",
          command: "save_config",
        },
      ],
    };

    const engine = new DeclarativeUiEngine();
    const section = engine.buildElement(
      containerNode,
      "ezwin.esports",
      {},
      mockExecutor
    ) as SectionElementModel;

    const btn = section.children[3] as ButtonElementModel;
    await btn.execute();

    expect(mockExecutor).toHaveBeenCalledTimes(1);
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.esports", "save_config", {
      roomId: "12345",
      audioDevice: "headset-1",
      enableNoiseSuppression: true,
    });
  });

  it("Input supports direct single-field submission with command", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Input",
      field: "message",
      command: "send_text",
    };

    const engine = new DeclarativeUiEngine();
    const input = engine.buildElement(
      node,
      "test.plugin",
      {},
      mockExecutor
    ) as InputElementModel;

    input.currentText = "Hello World";
    await input.submit();

    expect(mockExecutor).toHaveBeenCalledWith("test.plugin", "send_text", {
      message: "Hello World",
    });
  });

  it("Switch toggles boolean state and dispatches command", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Switch",
      field: "mute",
      label: "Mute Mic",
      value: "$state.isMuted",
      command: "set_mute",
    };

    const engine = new DeclarativeUiEngine();
    const sw = engine.buildElement(
      node,
      "ezwin.audio",
      { isMuted: false },
      mockExecutor
    ) as SwitchElementModel;

    expect(sw.isChecked).toBe(false);

    await sw.toggle(true);
    expect(sw.isChecked).toBe(true);
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.audio", "set_mute", {
      mute: true,
    });

    // Update from state
    sw.updateState({ isMuted: false });
    expect(sw.isChecked).toBe(false);
  });

  it("Select binds dynamic options and dispatches selection", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const node: UiNode = {
      type: "Select",
      field: "outputDevice",
      label: "Output Device",
      value: "$state.selectedDeviceId",
      optionsBinding: "$state.devices",
      command: "switch_device",
    };

    const engine = new DeclarativeUiEngine();
    const sel = engine.buildElement(
      node,
      "ezwin.audio",
      {
        selectedDeviceId: "dev-speakers",
        devices: [
          { id: "dev-speakers", name: "Speakers (Realtek)" },
          { id: "dev-headphones", name: "USB Headset" },
        ],
      },
      mockExecutor
    ) as SelectElementModel;

    expect(sel.selectedValue).toBe("dev-speakers");
    expect(sel.options).toHaveLength(2);
    expect(sel.options[0]).toEqual({
      value: "dev-speakers",
      label: "Speakers (Realtek)",
    });

    await sel.select("dev-headphones");
    expect(sel.selectedValue).toBe("dev-headphones");
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.audio", "switch_device", {
      outputDevice: "dev-headphones",
    });
  });
});
