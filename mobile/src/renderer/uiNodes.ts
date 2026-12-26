/**
 * Declarative UI Node Definitions
 * Strictly aligned with EzWin.PluginAbstractions.Ui (.NET)
 */

export type UiNodeType =
  | "Section"
  | "section"
  | "Row"
  | "row"
  | "Column"
  | "column"
  | "Text"
  | "text"
  | "Image"
  | "image"
  | "Progress"
  | "progress"
  | "Button"
  | "button"
  | "Input"
  | "input"
  | "Switch"
  | "switch"
  | "Select"
  | "select"
  | "Slider"
  | "slider";

export interface BaseUiNode {
  id?: string;
  type: UiNodeType;
  visibleWhen?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export interface SectionNode extends BaseUiNode {
  type: "Section" | "section";
  title?: string;
  collapsible?: boolean;
  collapsed?: boolean;
  children?: UiNode[];
}

export interface RowNode extends BaseUiNode {
  type: "Row" | "row";
  justify?: "start" | "center" | "end" | "space-between" | "space-around" | "space-evenly" | string;
  align?: "start" | "center" | "end" | "stretch" | string;
  gap?: string;
  spacing?: "sm" | "md" | "lg";
  children?: UiNode[];
}

export interface ColumnNode extends BaseUiNode {
  type: "Column" | "column";
  justify?: "start" | "center" | "end" | "space-between" | "space-around" | "space-evenly" | string;
  align?: "start" | "center" | "end" | "stretch" | string;
  gap?: string;
  spacing?: "sm" | "md" | "lg";
  children?: UiNode[];
}

export type TextVariant = "title" | "subtitle" | "body" | "caption" | "badge";

export interface TextNode extends BaseUiNode {
  type: "Text" | "text";
  value: string;
  variant?: TextVariant | string;
}

export interface ImageNode extends BaseUiNode {
  type: "Image" | "image";
  source?: string;
  icon?: string;
  size?: "sm" | "md" | "lg" | string;
  rounded?: boolean;
}

export interface ProgressNode extends BaseUiNode {
  type: "Progress" | "progress";
  value?: number | string | any;
  max?: number;
  label?: string;
}

export interface ButtonNode extends BaseUiNode {
  type: "Button" | "button";
  label?: string;
  icon?: string;
  variant?: "primary" | "secondary" | "danger" | string;
  confirmText?: string;
  command?: string;
  args?: any;
  field?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export interface InputNode extends BaseUiNode {
  type: "Input" | "input";
  field?: string;
  label?: string;
  inputType?: "text" | "number" | "password" | string;
  placeholder?: string;
  defaultValue?: any;
  command?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export interface SwitchNode extends BaseUiNode {
  type: "Switch" | "switch";
  field?: string;
  label?: string;
  value?: boolean | string | any;
  command?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export interface SelectOption {
  label: string;
  value: string;
}

export interface SelectNode extends BaseUiNode {
  type: "Select" | "select";
  field?: string;
  label?: string;
  value?: string | any;
  options?: SelectOption[] | string;
  optionsBinding?: string;
  command?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export interface SliderNode extends BaseUiNode {
  type: "Slider" | "slider";
  field?: string;
  label?: string;
  value?: number | string | any;
  min?: number;
  max?: number;
  step?: number;
  unit?: string;
  command?: string;
  enabledWhen?: string;
  disabled?: boolean;
}

export type UiNode =
  | SectionNode
  | RowNode
  | ColumnNode
  | TextNode
  | ImageNode
  | ProgressNode
  | ButtonNode
  | InputNode
  | SwitchNode
  | SelectNode
  | SliderNode;

export interface UiDescriptor {
  root?: UiNode;
}
