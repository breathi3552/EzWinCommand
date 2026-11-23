import { describe, it, expect, vi } from "vitest";
import {
  DeclarativeUiEngine,
  ButtonElementModel,
  SliderElementModel,
  SwitchElementModel,
  SelectElementModel,
  InputElementModel,
  TextElementModel,
  ImageElementModel,
  ProgressElementModel,
  SectionElementModel,
  RowElementModel,
  ColumnElementModel,
  formatSemanticIcon,
} from "../src/renderer/declarativeUiEngine";
import { computeSliderValueFromOffset } from "../src/renderer/DeclarativeElementView";
import { StatePathResolver } from "../src/renderer/statePathResolver";
import type { UiNode } from "../src/renderer/uiNodes";

describe("declarativeUiAndControls (MOB-07, MOB-08, MOB-09, D-003)", () => {
  const engine = new DeclarativeUiEngine();

  describe("Declarative components parsing and dynamic $state bindings", () => {
    it("parses full hierarchy of 11 declarative component primitives from raw JSON payload", () => {
      const rawTree: UiNode = {
        type: "Column",
        children: [
          {
            type: "Section",
            title: "控制卡片",
            collapsible: true,
            collapsed: false,
            children: [
              {
                type: "Row",
                justify: "space-between",
                children: [
                  {
                    type: "Image",
                    source: "$state.cover",
                    icon: "music",
                    size: "md",
                  },
                  {
                    type: "Text",
                    value: "$state.artist - $state.title",
                    variant: "title",
                  },
                ],
              },
              {
                type: "Progress",
                value: "$state.progress",
                max: 100,
                label: "播放进度",
              },
              {
                type: "Slider",
                command: "set_volume",
                field: "volume",
                value: "$state.volume",
                min: 0,
                max: 100,
                step: 1,
                unit: "%",
                label: "音量",
              },
              {
                type: "Switch",
                command: "set_mute",
                field: "isMuted",
                value: "$state.isMuted",
                label: "静音",
              },
              {
                type: "Select",
                command: "set_device",
                field: "device",
                value: "$state.selectedDevice",
                optionsBinding: "$state.devices",
                label: "音频设备",
              },
              {
                type: "Input",
                field: "keyword",
                placeholder: "搜索曲目",
                defaultValue: "$state.defaultKeyword",
              },
              {
                type: "Button",
                command: "play_pause",
                label: "播放",
                icon: "$state.playIcon",
                variant: "primary",
              },
            ],
          },
        ],
      };

      const initialState = {
        cover: "hash-artwork-123",
        artist: "周杰伦",
        title: "晴天",
        progress: 45,
        volume: 70,
        isMuted: false,
        selectedDevice: "dev-speaker",
        devices: [
          { id: "dev-speaker", name: "扬声器" },
          { id: "dev-headphones", name: "耳机" },
        ],
        defaultKeyword: "Jay",
        playIcon: "pause",
      };

      const root = engine.buildElement(
        rawTree,
        "ezwin.media-playback",
        initialState,
        async () => ({ success: true }),
        "http://192.168.1.50:8080"
      ) as ColumnElementModel;

      expect(root).toBeInstanceOf(ColumnElementModel);
      const section = root.children[0] as SectionElementModel;
      expect(section).toBeInstanceOf(SectionElementModel);
      expect(section.title).toBe("控制卡片");

      // Check Text template interpolation
      const row = section.children[0] as RowElementModel;
      const text = row.children[1] as TextElementModel;
      expect(text.resolvedText).toBe("周杰伦 - 晴天");

      // Check Image resolved URL
      const img = row.children[0] as ImageElementModel;
      expect(img.resolvedSource).toBe(
        "http://192.168.1.50:8080/api/v3/resources/hash-artwork-123"
      );

      // Check Progress
      const progress = section.children[1] as ProgressElementModel;
      expect(progress.resolvedValue).toBe(45);

      // Check Slider
      const slider = section.children[2] as SliderElementModel;
      expect(slider.currentValue).toBe(70);

      // Check Switch
      const sw = section.children[3] as SwitchElementModel;
      expect(sw.isChecked).toBe(false);

      // Check Select options binding
      const select = section.children[4] as SelectElementModel;
      expect(select.selectedValue).toBe("dev-speaker");
      expect(select.options).toHaveLength(2);
      expect(select.options[0].label).toBe("扬声器");

      // Check Input
      const input = section.children[5] as InputElementModel;
      expect(input.currentText).toBe("Jay");

      // Check Button icon dynamic binding
      const button = section.children[6] as ButtonElementModel;
      expect(button.resolvedIcon).toBe("pause");
      expect(formatSemanticIcon(button.resolvedIcon)).toBe("⏸");
    });

    it("dynamically switches Button icon in real-time when $state updates (S-002 T24)", () => {
      const btnNode: UiNode = {
        type: "Button",
        command: "play_pause",
        icon: "$state.playPauseIcon",
        label: "播放/暂停",
      };

      const btn = engine.buildElement(
        btnNode,
        "ezwin.media-playback",
        { playPauseIcon: "play" },
        async () => ({ success: true })
      ) as ButtonElementModel;

      expect(btn.resolvedIcon).toBe("play");
      expect(formatSemanticIcon(btn.resolvedIcon)).toBe("▶");
      expect(btn.displayContent).toContain("▶");

      // Push state change: paused -> playing (icon becomes pause)
      btn.updateState({ playPauseIcon: "pause" });
      expect(btn.resolvedIcon).toBe("pause");
      expect(formatSemanticIcon(btn.resolvedIcon)).toBe("⏸");
      expect(btn.displayContent).toContain("⏸");
    });

    it("resolves Image resource URLs: preserves absolute URLs, constructs hash paths, and falls back to placeholder", () => {
      // 1. Direct hash
      expect(
        StatePathResolver.resolveResourceUrl("img-hash-1", "http://192.168.1.50:8080/")
      ).toBe("http://192.168.1.50:8080/api/v3/resources/img-hash-1");

      // 2. Relative resource path
      expect(
        StatePathResolver.resolveResourceUrl(
          "/api/v3/resources/img-hash-2",
          "http://192.168.1.50:8080"
        )
      ).toBe("http://192.168.1.50:8080/api/v3/resources/img-hash-2");

      // 3. Absolute URL
      expect(
        StatePathResolver.resolveResourceUrl(
          "https://cdn.example.com/art.png",
          "http://192.168.1.50:8080"
        )
      ).toBe("https://cdn.example.com/art.png");

      // 4. Null / empty fallback
      expect(StatePathResolver.resolveResourceUrl("", "http://192.168.1.50:8080")).toBeNull();
      expect(StatePathResolver.resolveResourceUrl(null, "http://192.168.1.50:8080")).toBeNull();
    });
  });

  describe("Slider gesture coordinates, 100ms throttle, and rollback (MOB-07, AUDIO-03~06)", () => {
    it("computes slider value from coordinate offset safely, eliminating initial width 0 closure trap", () => {
      // Fallback when trackWidth is 0 or negative
      expect(computeSliderValueFromOffset(100, 0, 0, 100, 1, 50)).toBe(50);
      expect(computeSliderValueFromOffset(50, -10, 0, 100, 1, 40)).toBe(40);

      // Normal range: min 0, max 100, trackWidth 200, x = 150 -> 75%
      expect(computeSliderValueFromOffset(150, 200, 0, 100, 1, 0)).toBe(75);

      // Clamping at ends
      expect(computeSliderValueFromOffset(-20, 200, 0, 100, 1, 0)).toBe(0);
      expect(computeSliderValueFromOffset(250, 200, 0, 100, 1, 0)).toBe(100);

      // Stepped integer rounding: min 0, max 100, step 5
      expect(computeSliderValueFromOffset(47, 200, 0, 100, 5, 0)).toBe(25);
    });

    it("provides instant drag feedback, suppresses external SSE state during drag, and sends final gesture value", async () => {
      const dispatchedCommands: Array<{ command: string; args: unknown }> = [];

      const node: UiNode = {
        type: "Slider",
        command: "set_volume",
        field: "volume",
        value: "$state.volume",
        min: 0,
        max: 100,
        step: 1,
      };

      const slider = engine.buildElement(
        node,
        "ezwin.audio-device",
        { volume: 50 },
        async (_p, command, args) => {
          dispatchedCommands.push({ command, args });
          return { success: true };
        }
      ) as SliderElementModel;

      expect(slider.currentValue).toBe(50);

      // User starts dragging
      slider.onDragStart();
      expect(slider.isDragging).toBe(true);

      // External SSE arrives while user is dragging: must NOT jump/interrupt drag (AUDIO-06)
      slider.updateState({ volume: 90 });
      expect(slider.currentValue).toBe(50); // Still 50, external push jump suppressed

      // User drags to 65 -> immediate local preview (AUDIO-03)
      slider.onDragDelta(65);
      expect(slider.currentValue).toBe(65);

      // User releases at 80
      await slider.onDragEnd(80);
      expect(slider.currentValue).toBe(80);
      expect(slider.isDragging).toBe(false);

      expect(dispatchedCommands.length).toBeGreaterThanOrEqual(1);
      const lastCmd = dispatchedCommands[dispatchedCommands.length - 1];
      expect(lastCmd.args).toEqual({ volume: 80 });
    });

    it("automatically rolls back slider to authoritative value and triggers onError banner on command failure (AUDIO-05)", async () => {
      let capturedError = "";

      const node: UiNode = {
        type: "Slider",
        command: "set_volume",
        field: "volume",
        value: "$state.volume",
        min: 0,
        max: 100,
      };

      const slider = engine.buildElement(
        node,
        "ezwin.audio-device",
        { volume: 40 },
        async () => {
          // Command returns failure
          return { success: false, message: "Windows Core Audio 服务无响应" };
        },
        "",
        (err) => {
          capturedError = err;
        }
      ) as SliderElementModel;

      expect(slider.currentValue).toBe(40);
      expect(slider.authoritativeValue).toBe(40);

      // Drag to 75 and release
      slider.onDragStart();
      slider.onDragDelta(75);
      expect(slider.currentValue).toBe(75);

      await slider.onDragEnd(75);

      // Rolled back to 40!
      expect(slider.currentValue).toBe(40);
      expect(capturedError).toBe("Windows Core Audio 服务无响应");
    });
  });

  describe("Interactive controls: Switch, Select, Button, and collectFields (MOB-09)", () => {
    it("Switch toggles boolean, calls command with field payload, and rolls back on failure", async () => {
      let switchError = "";
      let succeed = true;

      const node: UiNode = {
        type: "Switch",
        command: "set_mute",
        field: "isMuted",
        value: "$state.isMuted",
      };

      const sw = engine.buildElement(
        node,
        "ezwin.audio-device",
        { isMuted: false },
        async (_p, _c, _args) => {
          if (!succeed) {
            return { success: false, message: "切换静音失败" };
          }
          return { success: true };
        },
        "",
        (err) => {
          switchError = err;
        }
      ) as SwitchElementModel;

      expect(sw.isChecked).toBe(false);

      // Toggle to true
      await sw.toggle(true);
      expect(sw.isChecked).toBe(true);

      // Toggle again with failure -> rolls back
      succeed = false;
      await sw.toggle(false);
      expect(sw.isChecked).toBe(true); // Rolled back
      expect(switchError).toBe("切换静音失败");
    });

    it("Button with confirmText requires two-step confirmation before executing command", async () => {
      let executed = false;

      const node: UiNode = {
        type: "Button",
        command: "reboot_system",
        label: "重启电脑",
        confirmText: "确定要重启电脑吗？",
      };

      const btn = engine.buildElement(
        node,
        "ezwin.system",
        {},
        async () => {
          executed = true;
          return { success: true };
        }
      ) as ButtonElementModel;

      expect(btn.isConfirming).toBe(false);

      // Click 1: enters confirming state, does NOT execute
      await btn.execute();
      expect(btn.isConfirming).toBe(true);
      expect(executed).toBe(false);

      // User cancels
      btn.cancelConfirm();
      expect(btn.isConfirming).toBe(false);

      // Click 1 again
      await btn.execute();
      expect(btn.isConfirming).toBe(true);

      // Click 2 (confirm): executes command
      await btn.confirmAndExecute();
      expect(executed).toBe(true);
      expect(btn.isConfirming).toBe(false);
    });

    it("collects all fields in container into single payload on Button submission and retains unmodified $state defaults (MOB-09)", async () => {
      let submittedArgs: unknown = null;

      const formTree: UiNode = {
        type: "Section",
        children: [
          {
            type: "Input",
            field: "yyRoomId",
            defaultValue: "$state.yyRoomId",
          },
          {
            type: "Input",
            field: "customNote",
            defaultValue: "Default Note",
          },
          {
            type: "Select",
            field: "audioDevice",
            value: "$state.defaultAudio",
            optionsBinding: "$state.devices",
          },
          {
            type: "Switch",
            field: "autoLaunch",
            value: "$state.autoLaunch",
          },
          {
            type: "Button",
            command: "update_esports_config",
            label: "保存配置",
          },
        ],
      };

      const state = {
        yyRoomId: "87362133",
        defaultAudio: "headphones-1",
        devices: [
          { id: "headphones-1", name: "雷蛇耳机" },
          { id: "speaker-1", name: "漫步者音箱" },
        ],
        autoLaunch: true,
      };

      const section = engine.buildElement(
        formTree,
        "ezwin.esports-mode",
        state,
        async (_p, _c, args) => {
          submittedArgs = args;
          return { success: true };
        }
      ) as SectionElementModel;

      const btn = section.children[4] as ButtonElementModel;

      // Submit without modifying yyRoomId -> yyRoomId retains original $state value "87362133"
      await btn.execute();

      expect(submittedArgs).toEqual({
        yyRoomId: "87362133",
        customNote: "Default Note",
        audioDevice: "headphones-1",
        autoLaunch: true,
      });

      // Now user edits customNote and autoLaunch
      const customInput = section.children[1] as InputElementModel;
      customInput.currentText = "CS2 专用配置";

      const autoSw = section.children[3] as SwitchElementModel;
      await autoSw.toggle(false);

      await btn.execute();

      expect(submittedArgs).toEqual({
        yyRoomId: "87362133",
        customNote: "CS2 专用配置",
        audioDevice: "headphones-1",
        autoLaunch: false,
      });
    });
  });

  describe("Requirement Conformance Gaps: Conditional evaluation (D-003, it.fails strict xfail)", () => {
    it.fails(
      "[GAP-MOB-01] DeclarativeUiEngine lacks visibleWhen conditional visibility evaluation (D-003)",
      async () => {
        // D-003 specifies visibleWhen conditions, e.g. "$state.hasMedia == true"
        const node: UiNode & { visibleWhen?: string } = {
          type: "Button",
          command: "stop_playback",
          label: "停止播放",
          visibleWhen: "$state.hasMedia == true",
        };

        const btn = engine.buildElement(
          node,
          "ezwin.media-playback",
          { hasMedia: false },
          async () => ({ success: true })
        );

        // When hasMedia is false, element should evaluate visibleWhen and be hidden
        const isVisible = "isVisible" in btn && typeof btn.isVisible === "boolean" ? btn.isVisible : true;
        expect(isVisible).toBe(false);
      }
    );

    it.fails(
      "[GAP-MOB-02] DeclarativeUiEngine lacks enabledWhen conditional enabled state evaluation (D-003)",
      async () => {
        // D-003 specifies enabledWhen conditions, e.g. "$state.canSkip != false"
        const node: UiNode & { enabledWhen?: string } = {
          type: "Button",
          command: "next_track",
          label: "下一首",
          enabledWhen: "$state.canSkip != false",
        };

        const btn = engine.buildElement(
          node,
          "ezwin.media-playback",
          { canSkip: false },
          async () => ({ success: true })
        ) as ButtonElementModel;

        // When canSkip is false, button should evaluate enabledWhen and be disabled
        expect(btn.isEnabled).toBe(false);
      }
    );

    it(
      "DeclarativeUiEngine correctly binds defaultValue property on InputNode (D-003, MOB-09)",
      async () => {
        // D-003 specifies: defaultValue binds default text value
        const node: UiNode = {
          type: "Input",
          field: "roomId",
          defaultValue: "12345",
        };

        const inp = engine.buildElement(
          node,
          "ezwin.esports-mode",
          {},
          async () => ({ success: true })
        ) as InputElementModel;

        expect(inp.currentText).toBe("12345");
      }
    );
  });
});
