import { describe, it, expect, vi } from "vitest";
import {
  DeclarativeUiEngine,
  ColumnElementModel,
  RowElementModel,
  SectionElementModel,
  TextElementModel,
  ImageElementModel,
  ButtonElementModel,
  SelectElementModel,
  SliderElementModel,
  ProgressElementModel,
  InputElementModel,
} from "../../src/renderer/declarativeUiEngine";
import type { UiDescriptor } from "../../src/renderer/uiNodes";

describe("Official Plugins UI Descriptors Rendering (SPEC-05, D-003, D-004)", () => {
  const baseUrl = "http://192.168.1.100:8080";

  it("renders ezwin.media-playback and handles transport buttons & cover art", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const mediaUi: UiDescriptor = {
      root: {
        type: "Column",
        children: [
          {
            type: "Row",
            children: [
              {
                type: "Image",
                source: "$state.coverHash",
                size: "md",
              },
              {
                type: "Column",
                children: [
                  { type: "Text", value: "$state.title", variant: "title" },
                  { type: "Text", value: "$state.artist", variant: "caption" },
                ],
              },
            ],
          },
          {
            type: "Row",
            justify: "space-around",
            children: [
              { type: "Button", icon: "skip-prev", command: "previous" },
              {
                type: "Button",
                icon: "$state.playPauseIcon",
                command: "play_pause",
                variant: "primary",
              },
              { type: "Button", icon: "skip-next", command: "next" },
            ],
          },
        ],
      },
    };

    const engine = new DeclarativeUiEngine();
    const root = engine.buildElement(
      mediaUi.root!,
      "ezwin.media-playback",
      {
        title: "Song Title",
        artist: "Artist Name",
        coverHash: "hash-cover-123",
        playPauseIcon: "pause",
      },
      mockExecutor,
      baseUrl
    ) as ColumnElementModel;

    expect(root).toBeInstanceOf(ColumnElementModel);
    expect(root.children).toHaveLength(2);

    // Row 1: Image + Text info
    const row1 = root.children[0] as RowElementModel;
    const img = row1.children[0] as ImageElementModel;
    expect(img.resolvedSource).toBe("http://192.168.1.100:8080/api/v3/resources/hash-cover-123");

    const infoCol = row1.children[1] as ColumnElementModel;
    const titleTxt = infoCol.children[0] as TextElementModel;
    const artistTxt = infoCol.children[1] as TextElementModel;
    expect(titleTxt.resolvedText).toBe("Song Title");
    expect(artistTxt.resolvedText).toBe("Artist Name");

    // Row 2: Controls
    const row2 = root.children[1] as RowElementModel;
    expect(row2.children).toHaveLength(3);
    const prevBtn = row2.children[0] as ButtonElementModel;
    const playPauseBtn = row2.children[1] as ButtonElementModel;
    const nextBtn = row2.children[2] as ButtonElementModel;

    expect(prevBtn.displayContent).toBe("⏮");
    expect(playPauseBtn.displayContent).toBe("⏸");
    expect(nextBtn.displayContent).toBe("⏭");

    // Empty media state fallback
    root.updateState({
      title: "当前无媒体播放",
      artist: "打开音乐或视频应用后将在此同步",
      coverHash: null,
      playPauseIcon: "play",
    });
    expect(img.resolvedSource).toBeNull();
    expect(img.placeholderSymbol).toBe("🎵");
    expect(playPauseBtn.displayContent).toBe("▶");

    await playPauseBtn.execute();
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.media-playback", "play_pause", undefined);
  });

  it("renders ezwin.audio-device with volume slider & endpoint selects", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const audioUi: UiDescriptor = {
      root: {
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
      },
    };

    const engine = new DeclarativeUiEngine();
    const root = engine.buildElement(
      audioUi.root!,
      "ezwin.audio-device",
      {
        volume: 68,
        defaultOutputId: "dev-out-1",
        defaultInputId: "dev-in-1",
        outputDevices: [
          { id: "dev-out-1", name: "Speakers" },
          { id: "dev-out-2", name: "Headphones" },
        ],
        inputDevices: [{ id: "dev-in-1", name: "Microphone Array" }],
      },
      mockExecutor,
      baseUrl
    ) as ColumnElementModel;

    const slider = root.children[0] as SliderElementModel;
    expect(slider.currentValue).toBe(68);
    expect(slider.unit).toBe("%");

    const selectOut = root.children[1] as SelectElementModel;
    expect(selectOut.selectedValue).toBe("dev-out-1");
    expect(selectOut.options).toHaveLength(2);

    await selectOut.select("dev-out-2");
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.audio-device", "set_default_output", {
      endpointId: "dev-out-2",
    });
  });

  it("renders ezwin.oled-screen-saver with badge, progress, and button", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const oledUi: UiDescriptor = {
      root: {
        type: "Column",
        children: [
          {
            type: "Row",
            justify: "space-between",
            align: "center",
            children: [
              { type: "Text", value: "OLED 护屏", variant: "title" },
              { type: "Text", value: "$state.statusText", variant: "badge" },
            ],
          },
          {
            type: "Progress",
            value: "$state.remainingSeconds",
            max: 60,
            label: "倒计时（秒）",
          },
          {
            type: "Row",
            children: [
              {
                type: "Button",
                label: "进入护屏",
                icon: "shield-moon",
                command: "start_protection",
                variant: "primary",
              },
            ],
          },
        ],
      },
    };

    const engine = new DeclarativeUiEngine();
    const root = engine.buildElement(
      oledUi.root!,
      "ezwin.oled-screen-saver",
      {
        statusText: "保护中",
        remainingSeconds: 42,
      },
      mockExecutor,
      baseUrl
    ) as ColumnElementModel;

    const row1 = root.children[0] as RowElementModel;
    const badge = row1.children[1] as TextElementModel;
    expect(badge.resolvedText).toBe("保护中");
    expect(badge.variant).toBe("badge");

    const prog = root.children[1] as ProgressElementModel;
    expect(prog.resolvedValue).toBe(42);
    expect(prog.max).toBe(60);

    const row2 = root.children[2] as RowElementModel;
    const btn = row2.children[0] as ButtonElementModel;
    await btn.execute();
    expect(mockExecutor).toHaveBeenCalledWith(
      "ezwin.oled-screen-saver",
      "start_protection",
      undefined
    );
  });

  it("renders ezwin.application-launcher with explicit launch args", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const appLauncherUi: UiDescriptor = {
      root: {
        type: "Column",
        children: [
          {
            type: "Row",
            gap: "8px",
            align: "center",
            children: [
              { type: "Text", value: "Steam", variant: "subtitle" },
              {
                type: "Button",
                label: "启动",
                variant: "primary",
                command: "launch_app",
                args: { entryId: "steam" },
              },
            ],
          },
        ],
      },
    };

    const engine = new DeclarativeUiEngine();
    const root = engine.buildElement(
      appLauncherUi.root!,
      "ezwin.application-launcher",
      {},
      mockExecutor,
      baseUrl
    ) as ColumnElementModel;

    const row = root.children[0] as RowElementModel;
    const btn = row.children[1] as ButtonElementModel;
    await btn.execute();

    expect(mockExecutor).toHaveBeenCalledWith("ezwin.application-launcher", "launch_app", {
      entryId: "steam",
    });
  });

  it("renders ezwin.esports-mode with collapsible config section and packed form submission", async () => {
    const mockExecutor = vi.fn().mockResolvedValue({ success: true });

    const esportsUi: UiDescriptor = {
      root: {
        type: "Column",
        children: [
          {
            type: "Row",
            gap: "8px",
            align: "center",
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
                placeholder: "YY 房间号（纯数字）",
                defaultValue: "$state.yyRoomId",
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
      },
    };

    const engine = new DeclarativeUiEngine();
    const root = engine.buildElement(
      esportsUi.root!,
      "ezwin.esports-mode",
      {
        status: "已就绪",
        yyRoomId: "98765432",
        enterAudioDevice: "dev-headphones",
        exitAudioDevice: "dev-speakers",
        audioOutputDevices: [
          { id: "dev-headphones", name: "Gaming Headset" },
          { id: "dev-speakers", name: "Desktop Speakers" },
        ],
      },
      mockExecutor,
      baseUrl
    ) as ColumnElementModel;

    // Verify collapsible section
    const section = root.children[2] as SectionElementModel;
    expect(section.collapsible).toBe(true);
    expect(section.isCollapsed).toBe(true);
    section.toggleCollapse();
    expect(section.isCollapsed).toBe(false);

    // Verify fields populated from state
    const inputRoom = section.children[0] as InputElementModel;
    expect(inputRoom.currentText).toBe("98765432");

    // User modifies room id
    inputRoom.currentText = "11223344";

    const selectEnter = section.children[1] as SelectElementModel;
    expect(selectEnter.selectedValue).toBe("dev-headphones");

    const selectExit = section.children[2] as SelectElementModel;
    expect(selectExit.selectedValue).toBe("dev-speakers");

    // Click "保存设置" button -> should collect all 3 fields from section container!
    const saveBtn = section.children[3] as ButtonElementModel;
    await saveBtn.execute();

    expect(mockExecutor).toHaveBeenCalledTimes(1);
    expect(mockExecutor).toHaveBeenCalledWith("ezwin.esports-mode", "update_settings", {
      yyRoomId: "11223344",
      enterAudioDevice: "dev-headphones",
      exitAudioDevice: "dev-speakers",
    });
  });
});
