import { StatePathResolver } from "./statePathResolver";
import type {
  ButtonNode,
  ColumnNode,
  ImageNode,
  InputNode,
  ProgressNode,
  RowNode,
  SectionNode,
  SelectNode,
  SelectOption,
  SliderNode,
  SwitchNode,
  TextNode,
  UiNode,
} from "./uiNodes";

export type CommandExecuteHandler = (
  pluginId: string,
  commandId: string,
  args?: any
) => Promise<any>;

export type ModelChangeListener = () => void;
export type UiElementErrorHandler = (errorMessage: string) => void;

export function resolveErrorMessage(errOrRes: unknown, fallbackMessage: string): string {
  if (!errOrRes) return fallbackMessage;
  if (typeof errOrRes === "string") return errOrRes;
  if (errOrRes instanceof Error) return errOrRes.message || fallbackMessage;
  if (typeof errOrRes === "object") {
    const obj = errOrRes as Record<string, unknown>;
    if (typeof obj.message === "string" && obj.message.trim().length > 0) return obj.message;
    if (typeof obj.errorMessage === "string" && obj.errorMessage.trim().length > 0) return obj.errorMessage;
    if (typeof obj.error === "string" && obj.error.trim().length > 0) return obj.error;
    if (
      typeof obj.error === "object" &&
      obj.error !== null &&
      typeof (obj.error as Record<string, unknown>).message === "string"
    ) {
      return (obj.error as Record<string, unknown>).message as string;
    }
    if (typeof obj.detail === "string" && obj.detail.trim().length > 0) return obj.detail;
    if (typeof obj.title === "string" && obj.title.trim().length > 0) {
      return typeof obj.detail === "string" ? `${obj.title}: ${obj.detail}` : obj.title;
    }
  }
  return fallbackMessage;
}

const SEMANTIC_ICON_MAP: Record<string, string> = {
  play: "▶",
  pause: "⏸",
  "skip-prev": "⏮",
  previous: "⏮",
  "skip-next": "⏭",
  next: "⏭",
  "shield-moon": "🌙",
  display: "🌙",
  moon: "🌙",
  rocket: "🚀",
  launch: "🚀",
  esports: "🎮",
  gamepad: "🎮",
  volume: "🔊",
  audio: "🔊",
  speaker: "🔊",
  music: "🎵",
  media: "🎵",
  image: "🖼️",
  photo: "🖼️",
};

export function formatSemanticIcon(rawIcon?: string | null, fallback: string = ""): string {
  if (!rawIcon) return fallback;
  const trimmed = rawIcon.trim();
  if (!trimmed || trimmed.startsWith("$state")) return fallback;
  const mapped = SEMANTIC_ICON_MAP[trimmed.toLowerCase()];
  if (mapped) return mapped;
  return trimmed;
}

/**
 * Base UI Element Model
 */
export abstract class UiElementModel {
  public id?: string;
  public pluginId: string = "";
  public parentContainer?: UiContainerElementModel;
  public visibleWhen?: string;
  public enabledWhen?: string;
  public disabled?: boolean;

  private _isVisible: boolean = true;
  private _isEnabled: boolean = true;
  protected _lastState: Record<string, any> = {};

  public get isVisible(): boolean {
    return this._isVisible;
  }

  public set isVisible(val: boolean) {
    if (this._isVisible !== val) {
      this._isVisible = val;
      this.notify();
    }
  }

  public get isEnabled(): boolean {
    return this._isEnabled;
  }

  public set isEnabled(val: boolean) {
    if (this._isEnabled !== val) {
      this._isEnabled = val;
      this.notify();
    }
  }

  protected listeners: Set<ModelChangeListener> = new Set();

  public subscribe(listener: ModelChangeListener): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  public notify(): void {
    for (const listener of this.listeners) {
      try {
        listener();
      } catch {
        // ignore listener errors
      }
    }
  }

  public updateVisibility(state: Record<string, any>): void {
    if (this.visibleWhen !== undefined && this.visibleWhen !== null && this.visibleWhen !== "") {
      this.isVisible = StatePathResolver.evaluateCondition(state, this.visibleWhen, true);
    } else {
      this.isVisible = true;
    }
  }

  public updateEnabled(state: Record<string, any>): void {
    if (this.disabled === true) {
      this.isEnabled = false;
      return;
    }
    if (this.enabledWhen !== undefined && this.enabledWhen !== null && this.enabledWhen !== "") {
      this.isEnabled = StatePathResolver.evaluateCondition(state, this.enabledWhen, true);
    } else {
      this.isEnabled = true;
    }
  }

  public abstract updateState(state: Record<string, any>): void;
}

/**
 * Base Container Element Model
 */
export abstract class UiContainerElementModel extends UiElementModel {
  public children: UiElementModel[] = [];

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    for (const child of this.children) {
      child.updateState(state);
    }
  }

  public collectFields(target: Record<string, any>): void {
    for (const child of this.children) {
      if (child instanceof InputElementModel && child.field) {
        target[child.field] = child.currentText;
      } else if (child instanceof SelectElementModel && child.field) {
        target[child.field] = child.selectedValue;
      } else if (child instanceof SwitchElementModel && child.field) {
        target[child.field] = child.isChecked;
      } else if (child instanceof SliderElementModel && child.field) {
        target[child.field] = child.currentValue;
      } else if (child instanceof UiContainerElementModel) {
        child.collectFields(target);
      }
    }
  }
}

export class SectionElementModel extends UiContainerElementModel {
  public title?: string;
  public collapsible: boolean = false;
  private _isCollapsed: boolean = false;

  public get isCollapsed(): boolean {
    return this._isCollapsed;
  }

  public set isCollapsed(val: boolean) {
    if (this._isCollapsed !== val) {
      this._isCollapsed = val;
      this.notify();
    }
  }

  public toggleCollapse(): void {
    if (this.collapsible) {
      this.isCollapsed = !this.isCollapsed;
    }
  }
}

export class RowElementModel extends UiContainerElementModel {
  public justify?: string;
  public align?: string;
  public gap?: string;
}

export class ColumnElementModel extends UiContainerElementModel {
  public justify?: string;
  public align?: string;
  public gap?: string;
}

export class TextElementModel extends UiElementModel {
  public rawTemplate: string = "";
  public variant?: string;
  private _resolvedText: string = "";

  public get resolvedText(): string {
    return this._resolvedText;
  }

  public set resolvedText(val: string) {
    if (this._resolvedText !== val) {
      this._resolvedText = val;
      this.notify();
    }
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    this.resolvedText = StatePathResolver.resolveTemplate(this.rawTemplate, state);
  }
}

export class ImageElementModel extends UiElementModel {
  public rawSource?: string;
  public icon?: string;
  public size?: string;
  public rounded: boolean = false;
  public baseUrl: string = "";
  private _resolvedSource: string | null = null;

  public get placeholderSymbol(): string {
    return formatSemanticIcon(this.icon || "music", "🖼️");
  }

  public get resolvedSource(): string | null {
    return this._resolvedSource;
  }

  public set resolvedSource(val: string | null) {
    if (this._resolvedSource !== val) {
      this._resolvedSource = val;
      this.notify();
    }
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.rawSource && this.rawSource.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.rawSource, state);
      this.resolvedSource = val
        ? StatePathResolver.resolveResourceUrl(String(val), this.baseUrl)
        : null;
    } else if (this.rawSource) {
      this.resolvedSource = StatePathResolver.resolveResourceUrl(this.rawSource, this.baseUrl);
    } else {
      this.resolvedSource = null;
    }
  }
}

export class ProgressElementModel extends UiElementModel {
  public rawValue?: any;
  public max: number = 100;
  public rawLabel?: string;
  private _resolvedValue: number = 0;
  private _resolvedLabel: string = "";

  public get resolvedValue(): number {
    return this._resolvedValue;
  }

  public set resolvedValue(val: number) {
    if (this._resolvedValue !== val) {
      this._resolvedValue = val;
      this.notify();
    }
  }

  public get resolvedLabel(): string {
    return this._resolvedLabel;
  }

  public set resolvedLabel(val: string) {
    if (this._resolvedLabel !== val) {
      this._resolvedLabel = val;
      this.notify();
    }
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (typeof this.rawValue === "string" && this.rawValue.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.rawValue, state);
      const parsed = parseFloat(String(val));
      this.resolvedValue = isNaN(parsed) ? 0 : parsed;
    } else if (this.rawValue !== undefined && this.rawValue !== null) {
      const parsed = parseFloat(String(this.rawValue));
      this.resolvedValue = isNaN(parsed) ? 0 : parsed;
    }

    if (this.rawLabel) {
      this.resolvedLabel = StatePathResolver.resolveTemplate(this.rawLabel, state);
    }
  }
}

export class ButtonElementModel extends UiElementModel {
  public label?: string;
  public icon?: string;
  public rawIconBinding?: string;
  public variant?: string;
  public confirmText?: string;
  public command?: string;
  public explicitArgs?: any;
  public field?: string;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _resolvedIcon?: string;
  private _isLoading: boolean = false;
  private _isConfirming: boolean = false;

  public get resolvedIcon(): string | undefined {
    return this._resolvedIcon ?? this.icon;
  }

  public get displayContent(): string {
    const iconSym = formatSemanticIcon(this.resolvedIcon);
    const lbl = this.label?.trim() || "";
    if (iconSym && lbl) return `${iconSym} ${lbl}`;
    if (iconSym) return iconSym;
    if (lbl) return lbl;
    return "Action";
  }

  public get isLoading(): boolean {
    return this._isLoading;
  }
  public set isLoading(val: boolean) {
    if (this._isLoading !== val) {
      this._isLoading = val;
      this.notify();
    }
  }
  public get isConfirming(): boolean {
    return this._isConfirming;
  }
  public set isConfirming(val: boolean) {
    if (this._isConfirming !== val) {
      this._isConfirming = val;
      this.notify();
    }
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    const raw = this.rawIconBinding ?? this.icon;
    if (raw && raw.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(raw, state);
      const nextIcon = val !== null && val !== undefined ? String(val) : "";
      if (this._resolvedIcon !== nextIcon) {
        this._resolvedIcon = nextIcon;
        this.notify();
      }
    } else if (raw) {
      if (this._resolvedIcon !== raw) {
        this._resolvedIcon = raw;
        this.notify();
      }
    }
  }

  public cancelConfirm(): void {
    this.isConfirming = false;
  }

  public async execute(): Promise<any> {
    if (this.isLoading || !this.isEnabled) return;

    if (this.confirmText && !this.isConfirming) {
      this.isConfirming = true;
      return;
    }

    return await this.confirmAndExecute();
  }

  public async confirmAndExecute(): Promise<any> {
    if (this.isLoading || !this.isEnabled || !this.command || !this.executor) return;

    this.isLoading = true;
    this.isConfirming = false;

    try {
      let payload = this.explicitArgs;
      if (payload === undefined || payload === null) {
        const container = this.parentContainer;
        if (container) {
          const dict: Record<string, any> = {};
          container.collectFields(dict);
          if (Object.keys(dict).length > 0) {
            payload = dict;
          }
        }
      }

      const res = await this.executor(this.pluginId, this.command, payload);
      if (res && res.success === false) {
        const msg = resolveErrorMessage(res, "操作执行失败");
        this.onError?.(msg);
      }
      return res;
    } catch (err: unknown) {
      const msg = resolveErrorMessage(err, "操作执行失败");
      this.onError?.(msg);
      throw err;
    } finally {
      this.isLoading = false;
      this.updateEnabled(this._lastState);
    }
  }
}

export class InputElementModel extends UiElementModel {
  public field?: string;
  public label?: string;
  public inputType: string = "text";
  public placeholder?: string;
  public command?: string;
  public rawDefaultValue?: any;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _currentText: string = "";

  public get currentText(): string {
    return this._currentText;
  }
  public set currentText(val: string) {
    if (this._currentText !== val) {
      this._currentText = val;
      this.notify();
    }
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (
      this.rawDefaultValue &&
      typeof this.rawDefaultValue === "string" &&
      this.rawDefaultValue.startsWith("$state") &&
      !this._currentText
    ) {
      const val = StatePathResolver.resolveValue(this.rawDefaultValue, state);
      if (val !== null && val !== undefined) {
        this.currentText = String(val);
      }
    }
  }

  public async submit(): Promise<any> {
    if (!this.isEnabled || !this.command || !this.executor) return;
    const payload = {
      [this.field || "value"]: this.currentText,
    };
    try {
      const res = await this.executor(this.pluginId, this.command, payload);
      if (res && res.success === false) {
        const msg = resolveErrorMessage(res, "输入提交失败");
        this.onError?.(msg);
      }
      return res;
    } catch (err: unknown) {
      const msg = resolveErrorMessage(err, "输入提交失败");
      this.onError?.(msg);
      throw err;
    }
  }
}

export class SwitchElementModel extends UiElementModel {
  public field?: string;
  public label?: string;
  public command?: string;
  public rawValueBinding?: string;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _isChecked: boolean = false;
  private _authoritativeChecked: boolean = false;

  public get isChecked(): boolean {
    return this._isChecked;
  }
  public set isChecked(val: boolean) {
    if (this._isChecked !== val) {
      this._isChecked = val;
      this.notify();
    }
  }

  public get authoritativeChecked(): boolean {
    return this._authoritativeChecked;
  }
  public set authoritativeChecked(val: boolean) {
    this._authoritativeChecked = val;
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.rawValueBinding && this.rawValueBinding.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.rawValueBinding, state);
      this.authoritativeChecked = Boolean(val);
      this.isChecked = Boolean(val);
    }
  }

  public async toggle(newValue: boolean): Promise<any> {
    if (!this.isEnabled) return;
    const previous = this.authoritativeChecked;
    this.isChecked = newValue;
    if (this.command && this.executor) {
      try {
        const payload = {
          [this.field || "value"]: newValue,
        };
        const res = await this.executor(this.pluginId, this.command, payload);
        if (res && res.success === false) {
          this.isChecked = previous;
          const msg = resolveErrorMessage(res, "开关设置失败");
          this.onError?.(msg);
          return res;
        }
        this.authoritativeChecked = newValue;
        return res;
      } catch (err: unknown) {
        this.isChecked = previous;
        const msg = resolveErrorMessage(err, "开关设置失败");
        this.onError?.(msg);
        throw err;
      }
    }
  }
}

export class SelectElementModel extends UiElementModel {
  public field?: string;
  public label?: string;
  public command?: string;
  public optionsBinding?: string;
  public rawValueBinding?: string;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _options: SelectOption[] = [];
  private _selectedValue?: string;
  private _authoritativeValue?: string;

  public get options(): SelectOption[] {
    return this._options;
  }
  public set options(opts: SelectOption[]) {
    this._options = opts;
    this.notify();
  }

  public get selectedValue(): string | undefined {
    return this._selectedValue;
  }
  public set selectedValue(val: string | undefined) {
    if (this._selectedValue !== val) {
      this._selectedValue = val;
      this.notify();
    }
  }

  public get authoritativeValue(): string | undefined {
    return this._authoritativeValue;
  }
  public set authoritativeValue(val: string | undefined) {
    this._authoritativeValue = val;
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.optionsBinding && this.optionsBinding.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.optionsBinding, state);
      if (Array.isArray(val)) {
        const list: SelectOption[] = [];
        for (const item of val) {
          if (item && typeof item === "object") {
            const optVal = item.id ?? item.value ?? JSON.stringify(item);
            const optLabel = item.name ?? item.label ?? optVal;
            list.push({ value: String(optVal), label: String(optLabel) });
          } else if (item !== null && item !== undefined) {
            const s = String(item);
            list.push({ value: s, label: s });
          }
        }
        this.options = list;
      }
    }

    if (this.rawValueBinding && this.rawValueBinding.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.rawValueBinding, state);
      if (val !== null && val !== undefined) {
        this.authoritativeValue = String(val);
        this.selectedValue = String(val);
      }
    }
  }

  public async select(val: string): Promise<any> {
    if (!this.isEnabled) return;
    const previous = this.authoritativeValue;
    this.selectedValue = val;
    if (this.command && this.executor) {
      try {
        const payload = {
          [this.field || "value"]: val,
        };
        const res = await this.executor(this.pluginId, this.command, payload);
        if (res && res.success === false) {
          this.selectedValue = previous;
          const msg = resolveErrorMessage(res, "选项设置失败");
          this.onError?.(msg);
          return res;
        }
        this.authoritativeValue = val;
        return res;
      } catch (err: unknown) {
        this.selectedValue = previous;
        const msg = resolveErrorMessage(err, "选项设置失败");
        this.onError?.(msg);
        throw err;
      }
    }
  }
}

export class SliderElementModel extends UiElementModel {
  public field?: string;
  public label?: string;
  public command?: string;
  public rawValueBinding?: string;
  public min: number = 0;
  public max: number = 100;
  public step: number = 1;
  public unit?: string;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _currentValue: number = 0;
  private _authoritativeValue: number = 0;
  private _isDragging: boolean = false;
  private _lastSentAt: number = 0;
  private _pendingThrottledValue: number | null = null;
  private _throttleTimer: any = null;
  private _inFlight: boolean = false;
  private _queuedValue: number | null = null;
  private _activePromise: Promise<unknown> | null = null;

  public get currentValue(): number {
    return this._currentValue;
  }
  public set currentValue(val: number) {
    if (this._currentValue !== val) {
      this._currentValue = val;
      this.notify();
    }
  }

  public get authoritativeValue(): number {
    return this._authoritativeValue;
  }
  public set authoritativeValue(val: number) {
    this._authoritativeValue = val;
  }

  public get isDragging(): boolean {
    return this._isDragging;
  }
  public set isDragging(val: boolean) {
    this._isDragging = val;
  }

  public override updateState(state: Record<string, any>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.rawValueBinding && this.rawValueBinding.startsWith("$state")) {
      const val = StatePathResolver.resolveValue(this.rawValueBinding, state);
      const parsed = parseFloat(String(val));
      if (!isNaN(parsed)) {
        this.authoritativeValue = parsed;
        // Suppress external push jump during dragging (AUDIO-06)
        if (!this.isDragging) {
          this.currentValue = parsed;
        }
      }
    }
  }

  public onDragStart(): void {
    if (!this.isEnabled) return;
    this.isDragging = true;
  }

  public onDragDelta(newValue: number): void {
    if (!this.isEnabled) return;
    this.currentValue = newValue;

    const now = Date.now();
    if (now - this._lastSentAt >= 100) {
      this._lastSentAt = now;
      if (this._inFlight) {
        this._queuedValue = newValue;
      } else {
        this.sendValueCommand(newValue);
      }
    } else {
      this._pendingThrottledValue = newValue;
      this.schedulePendingSend();
    }
  }

  private schedulePendingSend(): void {
    if (this._throttleTimer) {
      return;
    }

    const elapsed = Date.now() - this._lastSentAt;
    const delay = Math.max(0, 100 - elapsed);

    this._throttleTimer = setTimeout(() => {
      this._throttleTimer = null;
      if (this._pendingThrottledValue !== null) {
        const val = this._pendingThrottledValue;
        this._pendingThrottledValue = null;
        this._lastSentAt = Date.now();
        this.sendValueCommand(val);
      }
    }, delay);
  }

  public async onDragEnd(finalValue?: number): Promise<void> {
    if (!this.isEnabled) return;
    if (this._throttleTimer) {
      clearTimeout(this._throttleTimer);
      this._throttleTimer = null;
    }
    this.isDragging = false;

    if (finalValue !== undefined) {
      this.currentValue = finalValue;
    }

    const val = finalValue ?? this._pendingThrottledValue ?? this.currentValue;
    this._pendingThrottledValue = null;
    this._lastSentAt = Date.now();

    if (this._inFlight) {
      this._queuedValue = val;
      await this._activePromise;
    } else {
      await this.sendValueCommand(val);
    }
  }

  private sendValueCommand(val: number): Promise<any> {
    if (!this.isEnabled || !this.command || !this.executor) return Promise.resolve(null);
    const isInteger = Number.isInteger(this.step) && Number.isInteger(this.min);
    const formatted = isInteger ? Math.round(val) : val;

    const payload = {
      [this.field || "value"]: formatted,
    };

    this._inFlight = true;
    const promise = Promise.resolve(this.executor(this.pluginId, this.command, payload))
      .then((res) => {
        if (res && res.success === false) {
          this.currentValue = this.authoritativeValue;
          const msg = resolveErrorMessage(res, "滑动条设置失败");
          this.onError?.(msg);
        } else {
          this.authoritativeValue = formatted;
        }
        return res;
      })
      .catch((err: unknown) => {
        this.currentValue = this.authoritativeValue;
        const msg = resolveErrorMessage(err, "滑动条设置失败");
        this.onError?.(msg);
        return { success: false, errorMessage: msg };
      })
      .finally(() => {
        this._inFlight = false;
        this._activePromise = null;
        if (this._queuedValue !== null) {
          const next = this._queuedValue;
          this._queuedValue = null;
          this.sendValueCommand(next);
        }
      });

    this._activePromise = promise;
    return promise;
  }
}

/**
 * DeclarativeUiEngine builds the model hierarchy from UiNode
 */
export class DeclarativeUiEngine {
  public buildElement(
    node: UiNode,
    pluginId: string,
    initialState: Record<string, any>,
    executor: CommandExecuteHandler,
    baseUrl: string = "",
    onError?: UiElementErrorHandler
  ): UiElementModel {
    const model = this.convertNode(node, pluginId, executor, baseUrl, onError);
    model.updateState(initialState);
    return model;
  }

  private convertNode(
    node: UiNode,
    pluginId: string,
    executor: CommandExecuteHandler,
    baseUrl: string,
    onError?: UiElementErrorHandler
  ): UiElementModel {
    const model = this.convertNodeRaw(node, pluginId, executor, baseUrl, onError);
    model.visibleWhen = node.visibleWhen;
    model.enabledWhen = node.enabledWhen;
    model.disabled = node.disabled;
    return model;
  }
  private convertNodeRaw(
    node: UiNode,
    pluginId: string,
    executor: CommandExecuteHandler,
    baseUrl: string,
    onError?: UiElementErrorHandler
  ): UiElementModel {
    const type = (node.type || "").toLowerCase();

    switch (type) {
      case "section": {
        const sec = node as SectionNode;
        const m = new SectionElementModel();
        m.id = sec.id;
        m.pluginId = pluginId;
        m.title = sec.title;
        m.collapsible = Boolean(sec.collapsible);
        m.isCollapsed = Boolean(sec.collapsed);

        if (Array.isArray(sec.children)) {
          for (const child of sec.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl);
            childModel.parentContainer = m;
            m.children.push(childModel);
          }
        }
        return m;
      }

      case "row": {
        const row = node as RowNode;
        const m = new RowElementModel();
        m.id = row.id;
        m.pluginId = pluginId;
        m.justify = row.justify;
        m.align = row.align;
        m.gap = row.gap;

        if (Array.isArray(row.children)) {
          for (const child of row.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl);
            childModel.parentContainer = m;
            m.children.push(childModel);
          }
        }
        return m;
      }

      case "column": {
        const col = node as ColumnNode;
        const m = new ColumnElementModel();
        m.id = col.id;
        m.pluginId = pluginId;
        m.justify = col.justify;
        m.align = col.align;
        m.gap = col.gap;

        if (Array.isArray(col.children)) {
          for (const child of col.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl);
            childModel.parentContainer = m;
            m.children.push(childModel);
          }
        }
        return m;
      }

      case "text": {
        const txt = node as TextNode;
        const m = new TextElementModel();
        m.id = txt.id;
        m.pluginId = pluginId;
        m.rawTemplate = txt.value;
        m.variant = txt.variant;
        return m;
      }

      case "image": {
        const img = node as ImageNode;
        const m = new ImageElementModel();
        m.id = img.id;
        m.pluginId = pluginId;
        m.rawSource = img.source;
        m.icon = img.icon;
        m.size = img.size;
        m.rounded = Boolean(img.rounded);
        m.baseUrl = baseUrl;
        return m;
      }

      case "progress": {
        const prog = node as ProgressNode;
        const m = new ProgressElementModel();
        m.id = prog.id;
        m.pluginId = pluginId;
        m.rawValue = prog.value;
        m.max = prog.max ?? 100;
        m.rawLabel = prog.label;
        return m;
      }

      case "button": {
        const btn = node as ButtonNode;
        const m = new ButtonElementModel();
        m.id = btn.id;
        m.pluginId = pluginId;
        m.label = btn.label;
        m.icon = btn.icon;
        m.rawIconBinding = btn.icon;
        m.variant = btn.variant;
        m.confirmText = btn.confirmText;
        m.command = btn.command;
        m.explicitArgs = btn.args;
        m.field = btn.field;
        m.executor = executor;
        m.onError = onError;
        return m;
      }

      case "input": {
        const inp = node as InputNode;
        const m = new InputElementModel();
        m.id = inp.id;
        m.pluginId = pluginId;
        m.field = inp.field;
        m.label = inp.label;
        m.inputType = inp.inputType || "text";
        m.placeholder = inp.placeholder;
        m.rawDefaultValue = inp.defaultValue;
        m.currentText =
          inp.defaultValue && !String(inp.defaultValue).startsWith("$state")
            ? String(inp.defaultValue)
            : "";
        m.command = inp.command;
        m.executor = executor;
        m.onError = onError;
        return m;
      }

      case "switch": {
        const sw = node as SwitchNode;
        const m = new SwitchElementModel();
        m.id = sw.id;
        m.pluginId = pluginId;
        m.field = sw.field;
        m.label = sw.label;
        m.command = sw.command;
        m.executor = executor;
        m.onError = onError;
        if (typeof sw.value === "string" && sw.value.startsWith("$state")) {
          m.rawValueBinding = sw.value;
        } else if (typeof sw.value === "boolean") {
          m.isChecked = sw.value;
        }
        return m;
      }

      case "select": {
        const sel = node as SelectNode;
        const m = new SelectElementModel();
        m.id = sel.id;
        m.pluginId = pluginId;
        m.field = sel.field;
        m.label = sel.label;
        m.command = sel.command;
        m.optionsBinding = sel.optionsBinding;
        m.options = Array.isArray(sel.options) ? [...sel.options] : [];
        m.executor = executor;
        m.onError = onError;
        if (typeof sel.value === "string" && sel.value.startsWith("$state")) {
          m.rawValueBinding = sel.value;
        } else if (sel.value !== undefined && sel.value !== null) {
          m.selectedValue = String(sel.value);
        }
        return m;
      }

      case "slider": {
        const sl = node as SliderNode;
        const m = new SliderElementModel();
        m.id = sl.id;
        m.pluginId = pluginId;
        m.field = sl.field;
        m.label = sl.label;
        m.command = sl.command;
        m.min = sl.min ?? 0;
        m.max = sl.max ?? 100;
        m.step = sl.step ?? 1;
        m.unit = sl.unit;
        m.executor = executor;
        m.onError = onError;
        if (typeof sl.value === "string" && sl.value.startsWith("$state")) {
          m.rawValueBinding = sl.value;
        } else if (sl.value !== undefined && sl.value !== null) {
          const num = parseFloat(String(sl.value));
          if (!isNaN(num)) {
            m.currentValue = num;
            m.authoritativeValue = num;
          }
        }
        return m;
      }

      default: {
        const m = new TextElementModel();
        m.pluginId = pluginId;
        m.rawTemplate = `[Unsupported component '${(node as any)?.type}']`;
        return m;
      }
    }
  }
}
