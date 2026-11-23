import { describe, it, expect } from "vitest";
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
  ColumnElementModel,
  RowElementModel,
  formatSemanticIcon,
} from "../src/renderer/declarativeUiEngine";
import type { UiNode } from "../src/renderer/uiNodes";

describe("officialPluginsMobileIntegration: 5 Official Plugins E2E Mobile Rendering and Interaction", () => {
  const engine = new DeclarativeUiEngine();
  const hostBaseUrl = "http://192.168.1.50:8080";

  describe("1. Audio Device Plugin (ezwin.audio-device)", () => {
    const audioUiDescriptor: UiNode = {
      type: "Column",
      children: [
        {
          type: "Slider",
          field: "volume",
          label: "系统主音量",
          value: "$state.volume",
          min: 0,
          max: 100,
          step: 1,
          unit: "%",
          command: "set_volume",
        },
        {
          type: "Switch",
          field: "isMuted",
          label: "系统静音",
          value: "$state.isMuted",
          command: "set_mute",
        },
        {
          type: "Select",
          field: "endpointId",
          label: "输出设备",
          value: "$state.defaultOutputId",
          optionsBinding: "$state.outputDevices",
          command: "set_default_output",
        },
        {
          type: "Select",
          field: "endpointId",
          label: "输入设备",
          value: "$state.defaultInputId",
          optionsBinding: "$state.inputDevices",
          command: "set_default_input",
        },
      ],
    };

    const initialAudioState = {
      volume: 65,
      isMuted: false,
      defaultOutputId: "dev-speakers",
      defaultInputId: "dev-mic",
      outputDevices: [
        { id: "dev-speakers", name: "Realtek High Definition Audio" },
        { id: "dev-headset", name: "Razer BlackShark V2 Pro" },
      ],
      inputDevices: [
        { id: "dev-mic", name: "Realtek Microphone" },
        { id: "dev-headset-mic", name: "Razer Mic" },
      ],
    };

    it("renders dynamic soundcard dropdown options, controls volume slider, and switches mute state", async () => {
      const dispatched: Array<{ command: string; args: unknown }> = [];

      const root = engine.buildElement(
        audioUiDescriptor,
        "ezwin.audio-device",
        initialAudioState,
        async (_p, command, args) => {
          dispatched.push({ command, args });
          return { success: true };
        },
        hostBaseUrl
      ) as ColumnElementModel;

      expect(root.children).toHaveLength(4);

      // 1. Slider
      const slider = root.children[0] as SliderElementModel;
      expect(slider.currentValue).toBe(65);
      expect(slider.label).toBe("系统主音量");
      expect(slider.unit).toBe("%");

      await slider.onDragEnd(85);
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "set_volume",
        args: { volume: 85 },
      });

      // 2. Mute Switch
      const sw = root.children[1] as SwitchElementModel;
      expect(sw.isChecked).toBe(false);

      await sw.toggle(true);
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "set_mute",
        args: { isMuted: true },
      });

      // 3. Output Device Select
      const outputSelect = root.children[2] as SelectElementModel;
      expect(outputSelect.selectedValue).toBe("dev-speakers");
      expect(outputSelect.options).toHaveLength(2);
      expect(outputSelect.options[1].label).toBe("Razer BlackShark V2 Pro");

      await outputSelect.select("dev-headset");
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "set_default_output",
        args: { endpointId: "dev-headset" },
      });

      // 4. Input Device Select
      const inputSelect = root.children[3] as SelectElementModel;
      expect(inputSelect.selectedValue).toBe("dev-mic");
      expect(inputSelect.options).toHaveLength(2);

      await inputSelect.select("dev-headset-mic");
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "set_default_input",
        args: { endpointId: "dev-headset-mic" },
      });
    });
  });

  describe("2. Media Playback Plugin (ezwin.media-playback)", () => {
    const mediaUiDescriptor: UiNode = {
      type: "Column",
      children: [
        {
          type: "Row",
          children: [
            {
              type: "Image",
              source: "$state.coverHash",
              icon: "music",
              size: "md",
            },
            {
              type: "Column",
              children: [
                {
                  type: "Text",
                  value: "$state.title",
                  variant: "title",
                },
                {
                  type: "Text",
                  value: "$state.artist",
                  variant: "caption",
                },
              ],
            },
          ],
        },
        {
          type: "Row",
          justify: "space-around",
          children: [
            {
              type: "Button",
              icon: "skip-prev",
              command: "previous",
            },
            {
              type: "Button",
              icon: "$state.playPauseIcon",
              command: "play_pause",
              variant: "primary",
            },
            {
              type: "Button",
              icon: "skip-next",
              command: "next",
            },
          ],
        },
      ],
    };

    it("renders empty state gracefully with placeholder music icon when no active media session exists (MEDIA-03, S-002 T27)", () => {
      const emptyState = {
        title: "当前无媒体播放",
        artist: "",
        status: "Stopped",
        coverHash: null,
        playPauseIcon: "play",
      };

      const root = engine.buildElement(
        mediaUiDescriptor,
        "ezwin.media-playback",
        emptyState,
        async () => ({ success: true }),
        hostBaseUrl
      ) as ColumnElementModel;

      const topRow = root.children[0] as RowElementModel;
      const img = topRow.children[0] as ImageElementModel;
      expect(img.resolvedSource).toBeNull();
      expect(img.icon).toBe("music");

      const col = topRow.children[1] as ColumnElementModel;
      const title = col.children[0] as TextElementModel;
      expect(title.resolvedText).toBe("当前无媒体播放");

      const bottomRow = root.children[1] as RowElementModel;
      const playBtn = bottomRow.children[1] as ButtonElementModel;
      expect(playBtn.resolvedIcon).toBe("play");
      expect(formatSemanticIcon(playBtn.resolvedIcon)).toBe("▶");
    });

    it("renders active playback metadata, resolves cover art URL, and dispatches transport commands", async () => {
      const dispatched: string[] = [];

      const activeState = {
        title: "晴天",
        artist: "周杰伦",
        status: "Playing",
        coverHash: "art-hash-jay-chou",
        playPauseIcon: "pause",
      };

      const root = engine.buildElement(
        mediaUiDescriptor,
        "ezwin.media-playback",
        activeState,
        async (_p, command) => {
          dispatched.push(command);
          return { success: true };
        },
        hostBaseUrl
      ) as ColumnElementModel;

      const topRow = root.children[0] as RowElementModel;
      const img = topRow.children[0] as ImageElementModel;
      expect(img.resolvedSource).toBe(
        "http://192.168.1.50:8080/api/v3/resources/art-hash-jay-chou"
      );

      const col = topRow.children[1] as ColumnElementModel;
      const title = col.children[0] as TextElementModel;
      const artist = col.children[1] as TextElementModel;
      expect(title.resolvedText).toBe("晴天");
      expect(artist.resolvedText).toBe("周杰伦");

      const bottomRow = root.children[1] as RowElementModel;
      const prevBtn = bottomRow.children[0] as ButtonElementModel;
      const playBtn = bottomRow.children[1] as ButtonElementModel;
      const nextBtn = bottomRow.children[2] as ButtonElementModel;

      expect(playBtn.resolvedIcon).toBe("pause");
      expect(formatSemanticIcon(playBtn.resolvedIcon)).toBe("⏸");

      await prevBtn.execute();
      expect(dispatched).toContain("previous");

      await playBtn.execute();
      expect(dispatched).toContain("play_pause");

      await nextBtn.execute();
      expect(dispatched).toContain("next");
    });
  });

  describe("3. OLED Screen Saver Plugin (ezwin.oled-screen-saver)", () => {
    const oledUiDescriptor: UiNode = {
      type: "Column",
      children: [
        {
          type: "Row",
          justify: "space-between",
          align: "center",
          children: [
            {
              type: "Text",
              value: "OLED 护屏",
              variant: "title",
            },
            {
              type: "Text",
              value: "$state.statusText",
              variant: "badge",
            },
          ],
        },
        {
          type: "Progress",
          value: "$state.progressPercent",
          max: 100,
          label: "护屏倒计时（秒）",
        },
        {
          type: "Button",
          label: "启动护屏",
          variant: "primary",
          command: "start_protection",
        },
      ],
    };

    it("displays screen protection status, countdown progress, and dispatches start command", async () => {
      let started = false;

      const oledState = {
        statusText: "待机中",
        progressPercent: 0,
      };

      const root = engine.buildElement(
        oledUiDescriptor,
        "ezwin.oled-screen-saver",
        oledState,
        async (_p, command) => {
          if (command === "start_protection") {
            started = true;
          }
          return { success: true };
        },
        hostBaseUrl
      ) as ColumnElementModel;

      const headerRow = root.children[0] as RowElementModel;
      const badge = headerRow.children[1] as TextElementModel;
      expect(badge.resolvedText).toBe("待机中");

      const progress = root.children[1] as ProgressElementModel;
      expect(progress.resolvedValue).toBe(0);

      const btn = root.children[2] as ButtonElementModel;
      await btn.execute();
      expect(started).toBe(true);

      // Simulate protection activating (5-sec countdown)
      root.updateState({
        statusText: "5 秒后关闭显示器...",
        progressPercent: 20,
      });

      expect(badge.resolvedText).toBe("5 秒后关闭显示器...");
      expect(progress.resolvedValue).toBe(20);
    });
  });

  describe("4. Application Launcher Plugin (ezwin.application-launcher)", () => {
    const launcherUiDescriptor: UiNode = {
      type: "Column",
      children: [
        {
          type: "Row",
          align: "center",
          gap: "8px",
          children: [
            {
              type: "Text",
              value: "Steam",
              variant: "subtitle",
            },
            {
              type: "Button",
              label: "启动",
              variant: "primary",
              command: "launch_app",
              args: { entryId: "steam" },
            },
            {
              type: "Button",
              label: "关闭",
              variant: "secondary",
              command: "terminate_process",
              args: { processName: "steam" },
            },
          ],
        },
        {
          type: "Row",
          align: "center",
          gap: "8px",
          children: [
            {
              type: "Text",
              value: "YY 语音",
              variant: "subtitle",
            },
            {
              type: "Button",
              label: "启动",
              variant: "primary",
              command: "launch_app",
              args: { entryId: "yy" },
            },
            {
              type: "Button",
              label: "关闭",
              variant: "secondary",
              command: "terminate_process",
              args: { processName: "yy" },
            },
          ],
        },
      ],
    };

    it("renders app rows and dispatches launch and terminate commands with explicit args", async () => {
      const dispatched: Array<{ command: string; args: unknown }> = [];

      const root = engine.buildElement(
        launcherUiDescriptor,
        "ezwin.application-launcher",
        {},
        async (_p, command, args) => {
          dispatched.push({ command, args });
          return { success: true };
        },
        hostBaseUrl
      ) as ColumnElementModel;

      expect(root.children).toHaveLength(2);

      // Steam row
      const steamRow = root.children[0] as RowElementModel;
      const steamLaunchBtn = steamRow.children[1] as ButtonElementModel;
      const steamKillBtn = steamRow.children[2] as ButtonElementModel;

      await steamLaunchBtn.execute();
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "launch_app",
        args: { entryId: "steam" },
      });

      await steamKillBtn.execute();
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "terminate_process",
        args: { processName: "steam" },
      });

      // YY row
      const yyRow = root.children[1] as RowElementModel;
      const yyLaunchBtn = yyRow.children[1] as ButtonElementModel;

      await yyLaunchBtn.execute();
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "launch_app",
        args: { entryId: "yy" },
      });
    });
  });

  describe("5. Esports Mode Plugin (ezwin.esports-mode)", () => {
    const esportsUiDescriptor: UiNode = {
      type: "Column",
      children: [
        {
          type: "Row",
          align: "center",
          gap: "8px",
          children: [
            {
              type: "Button",
              label: "进入电竞模式",
              variant: "primary",
              command: "enter_esports",
            },
            {
              type: "Button",
              label: "退出电竞模式",
              variant: "secondary",
              command: "exit_esports",
            },
          ],
        },
        {
          type: "Text",
          value: "$state.status",
          variant: "caption",
        },
        {
          type: "Section",
          title: "电竞配置",
          collapsible: true,
          collapsed: true,
          children: [
            {
              type: "Input",
              field: "yyRoomId",
              label: "YY 房间号",
              defaultValue: "$state.yyRoomId",
            },
            {
              type: "Input",
              field: "yyPath",
              label: "YY 路径",
              defaultValue: "$state.yyPath",
            },
            {
              type: "Input",
              field: "steamPath",
              label: "Steam 路径",
              defaultValue: "$state.steamPath",
            },
            {
              type: "Select",
              field: "enterAudioDevice",
              label: "进入音频设备",
              value: "$state.enterAudioDevice",
              optionsBinding: "$state.audioOutputDevices",
            },
            {
              type: "Select",
              field: "exitAudioDevice",
              label: "退出音频设备",
              value: "$state.exitAudioDevice",
              optionsBinding: "$state.audioOutputDevices",
            },
            {
              type: "Button",
              label: "保存设置",
              command: "update_settings",
            },
          ],
        },
      ],
    };

    const initialEsportsState = {
      status: "已就绪",
      yyRoomId: "87362133",
      yyPath: "C:\\Program Files\\YY\\yy.exe",
      steamPath: "C:\\Program Files\\Steam\\steam.exe",
      enterAudioDevice: "dev-headset",
      exitAudioDevice: "dev-speakers",
      audioOutputDevices: [
        { id: "dev-speakers", name: "漫步者音箱" },
        { id: "dev-headset", name: "雷蛇电竞耳机" },
      ],
    };

    it("triggers primary actions, toggles collapsible settings, and packages all fields on saving settings", async () => {
      const dispatched: Array<{ command: string; args: unknown }> = [];

      const root = engine.buildElement(
        esportsUiDescriptor,
        "ezwin.esports-mode",
        initialEsportsState,
        async (_p, command, args) => {
          dispatched.push({ command, args });
          return { success: true };
        },
        hostBaseUrl
      ) as ColumnElementModel;

      // 1. Primary actions
      const btnRow = root.children[0] as RowElementModel;
      const enterBtn = btnRow.children[0] as ButtonElementModel;
      const exitBtn = btnRow.children[1] as ButtonElementModel;

      await enterBtn.execute();
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "enter_esports",
        args: undefined,
      });

      await exitBtn.execute();
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "exit_esports",
        args: undefined,
      });

      // 2. Collapsible Section
      const section = root.children[2] as SectionElementModel;
      expect(section.collapsible).toBe(true);
      expect(section.isCollapsed).toBe(true);

      section.toggleCollapse();
      expect(section.isCollapsed).toBe(false);

      // 3. Form input modification and field aggregation
      const yyRoomInput = section.children[0] as InputElementModel;
      expect(yyRoomInput.currentText).toBe("87362133");

      // User changes room ID
      yyRoomInput.currentText = "99887766";

      // User selects different exit device
      const exitSelect = section.children[4] as SelectElementModel;
      expect(exitSelect.selectedValue).toBe("dev-speakers");

      // Save settings Button
      const saveBtn = section.children[5] as ButtonElementModel;
      await saveBtn.execute();

      // Collects all fields from section!
      expect(dispatched[dispatched.length - 1]).toEqual({
        command: "update_settings",
        args: {
          yyRoomId: "99887766",
          yyPath: "C:\\Program Files\\YY\\yy.exe",
          steamPath: "C:\\Program Files\\Steam\\steam.exe",
          enterAudioDevice: "dev-headset",
          exitAudioDevice: "dev-speakers",
        },
      });
    });
  });
});
