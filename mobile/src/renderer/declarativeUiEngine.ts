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

function resolveBinding(value: unknown, state: Record<string, unknown>): unknown {
  return typeof value === "string" && value.startsWith("$state")
    ? StatePathResolver.resolveValue(value, state)
    : value;
}

function numberValue(value: unknown): number | undefined {
  if (typeof value !== "number" && (typeof value !== "string" || !value.trim())) {
    return undefined;
  }
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : undefined;
}

/** Follow new Host defaults unless the field has an unconfirmed local edit. */
class FieldValue<T> {
  private authoritative: T;

  constructor(public current: T) {
    this.authoritative = current;
  }

  update(next: T): boolean {
    const wasEdited = this.current !== this.authoritative;
    this.authoritative = next;
    return !wasEdited && this.set(next);
  }

  set(next: T): boolean {
    if (this.current === next) return false;
    this.current = next;
    return true;
  }
}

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
  private interactive = true;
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
    this.isVisible = this.parentContainer?.isVisible !== false &&
      StatePathResolver.evaluateCondition(state, this.visibleWhen, true);
  }

  public setInteractive(interactive: boolean): void {
    if (interactive !== this.interactive) {
      this.interactive = interactive;
      this.updateState(this._lastState);
    }
  }

  public updateEnabled(state: Record<string, any>): void {
    this.isEnabled = this.interactive && this.isVisible &&
      this.parentContainer?.isEnabled !== false && !this.disabled &&
      StatePathResolver.evaluateCondition(state, this.enabledWhen, true);
  }

  private get acceptsFeedback(): boolean {
    return this.interactive && this.parentContainer?.acceptsFeedback !== false;
  }

  protected reportError(handler: UiElementErrorHandler | undefined, error: unknown, fallback: string): void {
    if (this.acceptsFeedback) handler?.(resolveErrorMessage(error, fallback));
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
      if (!child.isEnabled) continue;
      if (child instanceof InputElementModel && child.field && !child.command) {
        target[child.field] = child.argumentValue;
      } else if (child instanceof SelectElementModel && child.field && !child.command) {
        target[child.field] = child.selectedValue;
      } else if (child instanceof SwitchElementModel && child.field && !child.command) {
        target[child.field] = child.isChecked;
      } else if (child instanceof SliderElementModel && child.field && !child.command) {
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
    return String(resolveBinding(this.icon, this._lastState) ?? "image");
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
    const oldPlaceholder = this.placeholderSymbol;
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    const source = resolveBinding(this.rawSource, state);
    const resolved = typeof source === "string"
      ? StatePathResolver.resolveResourceUrl(source, this.baseUrl)
      : null;
    if (resolved === this.resolvedSource && this.placeholderSymbol !== oldPlaceholder) this.notify();
    this.resolvedSource = resolved;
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
    this.resolvedValue = numberValue(resolveBinding(this.rawValue, state)) ?? 0;
    this.resolvedLabel = StatePathResolver.resolveTemplate(this.rawLabel ?? "", state);
  }
}

export class ButtonElementModel extends UiElementModel {
  public label?: string;
  public icon?: string;
  public variant?: string;
  public confirmText?: string;
  public command?: string;
  public explicitArgs?: any;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private _resolvedIcon?: string;
  private _isLoading: boolean = false;
  private _isConfirming: boolean = false;

  public get resolvedIcon(): string | undefined {
    return this._resolvedIcon ?? this.icon;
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
    if (!this.isEnabled) this.isConfirming = false;
    const icon = String(resolveBinding(this.icon, state) ?? "");
    if (this._resolvedIcon !== icon) {
      this._resolvedIcon = icon;
      this.notify();
    }
  }

  public cancelConfirm(): void {
    this.isConfirming = false;
  }

  public async execute(): Promise<any> {
    if (this.isLoading || this.isConfirming || !this.isEnabled || !this.command) return;

    if (this.confirmText) {
      this.isConfirming = true;
      return;
    }

    return await this.confirmAndExecute();
  }

  public async confirmAndExecute(): Promise<any> {
    if (this.isLoading || !this.isEnabled || !this.command || !this.executor ||
        (this.confirmText && !this.isConfirming)) return;

    this.isLoading = true;
    this.isConfirming = false;

    try {
      let payload = this.explicitArgs ?? undefined;
      if (this.parentContainer && (payload === undefined || (typeof payload === "object" && !Array.isArray(payload)))) {
        const fields: Record<string, unknown> = Object.create(null);
        this.parentContainer.collectFields(fields);
        let hasFields = false;
        for (const key in fields) {
          hasFields = true;
          const value = fields[key];
          if (typeof value === "number" && !Number.isFinite(value)) {
            this.reportError(this.onError, null, "请输入有效的数字");
            return;
          }
        }
        // 固定参数优先；没有字段时保留原值，避免把无参命令变成空对象。
        if (hasFields) payload = Object.assign(fields, payload);
      }

      const res = await this.executor(this.pluginId, this.command, payload);
      if (res && res.success === false) {
        this.reportError(this.onError, res, "操作执行失败");
      }
      return res;
    } catch (err: unknown) {
      this.reportError(this.onError, err, "操作执行失败");
    } finally {
      this.isLoading = false;
      this.updateEnabled(this._lastState);
    }
  }
}

abstract class FieldElementModel<T> extends UiElementModel {
  public field?: string;
  public label?: string;
  public command?: string;
  public rawValue?: unknown;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;
  private loading = false;

  protected constructor(protected readonly value: FieldValue<T>) {
    super();
  }

  public get isLoading(): boolean {
    return this.loading;
  }

  protected setDraft(value: T): void {
    if (this.value.set(value)) this.notify();
  }

  protected receive(value: T): void {
    if (this.command ? this.value.set(value) : this.value.update(value)) this.notify();
  }

  protected async submitValue(value: unknown, fallback: string): Promise<any> {
    if (!this.isEnabled || this.isLoading || !this.command || !this.executor) return;
    this.loading = true;
    this.notify();
    try {
      const result = await this.executor(this.pluginId, this.command, { [this.field || "value"]: value });
      if (result?.success === false) this.reportError(this.onError, result, fallback);
      return result;
    } catch (err: unknown) {
      this.reportError(this.onError, err, fallback);
    } finally {
      this.loading = false;
      this.notify();
    }
  }
}

export class InputElementModel extends FieldElementModel<string> {
  public inputType: string = "text";
  public placeholder?: string;

  constructor() {
    super(new FieldValue(""));
  }

  public get currentText(): string {
    return this.value.current;
  }

  public set currentText(value: string) {
    this.setDraft(value);
  }

  public get argumentValue(): string | number {
    return this.inputType === "number" ? numberValue(this.currentText) ?? NaN : this.currentText;
  }

  public override updateState(state: Record<string, unknown>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.value.update(String(resolveBinding(this.rawValue, state) ?? ""))) this.notify();
  }

  public async submit(): Promise<any> {
    const value = this.argumentValue;
    if (typeof value === "number" && !Number.isFinite(value)) {
      this.reportError(this.onError, null, "请输入有效的数字");
      return;
    }
    return this.submitValue(value, "输入提交失败");
  }
}

export class SwitchElementModel extends FieldElementModel<boolean> {
  private authoritative = false;
  private lastSeen?: Record<string, unknown>;

  constructor() {
    super(new FieldValue(false));
  }

  public get isChecked(): boolean {
    return this.value.current;
  }

  public override updateState(state: Record<string, unknown>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.lastSeen === state) return;
    this.lastSeen = state;
    this.authoritative = resolveBinding(this.rawValue, state) === true;
    if (!this.isLoading) this.receive(this.authoritative);
  }

  public async toggle(value: boolean): Promise<any> {
    if (!this.isEnabled || this.isLoading) return;
    this.setDraft(value);
    if (!this.command) return;

    const before = this.lastSeen;
    const result = await this.submitValue(value, "开关设置失败");
    if (result?.success === true && this.lastSeen === before) this.authoritative = value;
    this.setDraft(this.authoritative);
    return result;
  }
}

export class SelectElementModel extends FieldElementModel<string | undefined> {
  public optionsBinding?: string;
  public staticOptions: SelectOption[] = [];
  public options: SelectOption[] = [];
  private lastBoundOptions: unknown = null;

  constructor() {
    super(new FieldValue<string | undefined>(undefined));
  }

  public get selectedValue(): string | undefined {
    return this.value.current;
  }

  public override updateState(state: Record<string, unknown>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    const source = this.optionsBinding ? resolveBinding(this.optionsBinding, state) : this.staticOptions;
    if (this.lastBoundOptions !== source) {
      this.lastBoundOptions = source;
      if (Array.isArray(source)) {
        const options = new Map<string, SelectOption>();
        for (const item of source) {
          const id = item && typeof item === "object" ? item.value ?? item.id : item;
          if (typeof id !== "string" && typeof id !== "number") continue;
          const value = String(id);
          const label = item && typeof item === "object" ? item.label ?? item.name ?? id : id;
          options.set(value, { value, label: String(label) });
        }
        this.options = [...options.values()];
      } else {
        this.options = source === undefined ? this.staticOptions : [];
      }
      this.notify();
    }

    const value = resolveBinding(this.rawValue, state);
    this.receive(value == null ? undefined : String(value));
  }

  public async select(value: string): Promise<any> {
    if (!this.isEnabled || this.isLoading || !this.options.some((option) => option.value === value)) return;
    if (!this.command) {
      this.setDraft(value);
      return;
    }
    const result = await this.submitValue(value, "选项设置失败");
    if (result?.success === true && this.rawValue == null) this.setDraft(value);
    return result;
  }
}

export function computeSliderValueFromOffset(
  x: number,
  trackWidth: number,
  min: number,
  max: number,
  step: number,
  fallbackCurrentValue: number
): number {
  if (trackWidth <= 0 || !Number.isFinite(x)) return fallbackCurrentValue;
  const ratio = Math.max(0, Math.min(1, x / trackWidth));
  if (ratio === 0) return min;
  if (ratio === 1) return max;
  const stepped = min + Math.round(ratio * (max - min) / step) * step;
  return Number(Math.max(min, Math.min(max, stepped)).toPrecision(15));
}

export class SliderElementModel extends UiElementModel {
  public field?: string;
  public label?: string;
  public command?: string;
  public rawValue?: unknown;
  public min: number = 0;
  public max: number = 100;
  public step: number = 1;
  public unit?: string;
  public executor?: CommandExecuteHandler;
  public onError?: UiElementErrorHandler;

  private value = new FieldValue(0);
  private authoritative = 0;
  private lastSeen?: Record<string, unknown>;
  private lastStartedAt = -Infinity;
  private acceptedPreview?: number;
  private lastAttempted?: number;
  private dragStartValue?: number;
  private pending?: number;
  private inFlight?: number;
  private drained?: Promise<void>;
  private cancelWait?: () => void;
  public isDragging = false;

  public get currentValue(): number {
    return this.value.current;
  }

  private setCurrent(value: number): void {
    if (this.value.set(value)) this.notify();
  }

  public override updateState(state: Record<string, unknown>): void {
    this._lastState = state;
    this.updateVisibility(state);
    this.updateEnabled(state);
    if (this.lastSeen !== state) {
      this.lastSeen = state;
      this.acceptedPreview = undefined;
      this.authoritative = numberValue(resolveBinding(this.rawValue, state)) ?? this.min;
    }

    if (!this.isEnabled) this.cancelDrag();
    if (this.isDragging || this.drained) return;

    if (this.command) {
      this.setCurrent(this.acceptedPreview ?? this.authoritative);
    } else if (this.value.update(this.authoritative)) {
      this.notify();
    }
  }

  public onDragStart(): void {
    if (!this.isEnabled) return;
    this.lastAttempted = undefined;
    this.dragStartValue = this.currentValue;
    this.isDragging = true;
  }

  public onDragDelta(value: number): void {
    if (this.isEnabled && this.isDragging) this.preview(value);
  }

  public async onDragEnd(value = this.currentValue): Promise<void> {
    if (!this.isEnabled) return;
    if (!this.isDragging && !this.drained) this.lastAttempted = undefined;
    this.isDragging = false;
    this.dragStartValue = undefined;
    this.preview(value);
    await this.drained;
    if (!this.isDragging && this.command && !this.drained) {
      this.setCurrent(this.acceptedPreview ?? this.authoritative);
    }
  }

  public cancelDrag(): void {
    this.isDragging = false;
    this.pending = undefined;
    this.cancelWait?.();
    if (this.command) {
      this.acceptedPreview = undefined;
      this.setCurrent(this.authoritative);
    } else if (this.dragStartValue !== undefined) {
      this.setCurrent(this.dragStartValue);
    }
    this.dragStartValue = undefined;
  }

  private preview(value: number): void {
    this.setCurrent(value);
    if (!this.command || !this.executor) return;
    // Releasing at the last attempted target never retries a failed request.
    const activeTarget = this.inFlight ?? this.lastAttempted ?? this.acceptedPreview ?? this.authoritative;
    this.pending = value === activeTarget ? undefined : value;
    if (!this.drained && this.pending !== undefined) {
      const { command, executor } = this;
      this.drained = Promise.resolve().then(() => this.drain(command, executor));
    }
  }

  private async drain(command: string, executor: CommandExecuteHandler): Promise<void> {
    try {
      while (this.isEnabled && this.pending !== undefined) {
        const remaining = 100 - (Date.now() - this.lastStartedAt);
        if (remaining > 0) {
          // Expo's Hermes version predates Promise.withResolvers.
          await new Promise<void>((resolve) => {
            const timer = setTimeout(resolve, remaining);
            this.cancelWait = () => {
              clearTimeout(timer);
              resolve();
            };
          });
          this.cancelWait = undefined;
          continue;
        }

        const value = this.pending;
        this.pending = undefined;
        this.inFlight = value;
        this.lastAttempted = value;
        this.lastStartedAt = Date.now();
        const before = this.lastSeen;
        try {
          const result = await executor(this.pluginId, command, { [this.field || "value"]: value });
          if (result?.success === false) {
            this.acceptedPreview = undefined;
            this.reportError(this.onError, result, "滑动条设置失败");
          } else if (this.lastSeen === before) {
            this.acceptedPreview = value;
          }
        } catch (err: unknown) {
          this.acceptedPreview = undefined;
          this.reportError(this.onError, err, "滑动条设置失败");
        } finally {
          this.inFlight = undefined;
        }
      }
    } finally {
      this.drained = undefined;
      if (!this.isDragging) this.setCurrent(this.acceptedPreview ?? this.authoritative);
    }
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
        m.isCollapsed = m.collapsible && Boolean(sec.collapsed);

        if (Array.isArray(sec.children)) {
          for (const child of sec.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl, onError);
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
        m.gap = row.gap ?? row.spacing;

        if (Array.isArray(row.children)) {
          for (const child of row.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl, onError);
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
        m.gap = col.gap ?? col.spacing;

        if (Array.isArray(col.children)) {
          for (const child of col.children) {
            const childModel = this.convertNode(child, pluginId, executor, baseUrl, onError);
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
        m.variant = btn.variant;
        m.confirmText = btn.confirmText;
        m.command = btn.command;
        m.explicitArgs = btn.args;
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
        m.rawValue = inp.defaultValue;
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
        m.rawValue = sw.value;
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
        m.optionsBinding = sel.optionsBinding ?? (typeof sel.options === "string" ? sel.options : undefined);
        m.staticOptions = Array.isArray(sel.options) ? sel.options : [];
        m.executor = executor;
        m.onError = onError;
        m.rawValue = sel.value;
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
        m.step = sl.step && sl.step > 0 ? sl.step : 1;
        m.unit = sl.unit;
        m.executor = executor;
        m.onError = onError;
        m.rawValue = sl.value;
        return m;
      }

      default: {
        const m = new TextElementModel();
        m.pluginId = pluginId;
        m.rawTemplate = `不支持的控件：${node.type}`;
        return m;
      }
    }
  }
}
