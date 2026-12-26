import React, { createContext, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import {
  ActivityIndicator,
  Image,
  type ImageURISource,
  Modal,
  PanResponder,
  Pressable,
  ScrollView,
  type ViewStyle,
  StyleSheet,
  Switch,
  Text,
  TextInput,
  TouchableOpacity,
  View,
} from "react-native";
import MaterialIcons from "@expo/vector-icons/MaterialIcons";
import {
  computeSliderValueFromOffset,
  ButtonElementModel,
  ColumnElementModel,
  ImageElementModel,
  InputElementModel,
  ProgressElementModel,
  RowElementModel,
  SectionElementModel,
  SelectElementModel,
  SliderElementModel,
  SwitchElementModel,
  TextElementModel,
  UiElementModel,
} from "./declarativeUiEngine";

export interface DeclarativeElementViewProps {
  model: UiElementModel;
}

export const ResourceHeadersContext = createContext<Record<string, string> | undefined>(undefined);

export const DeclarativeElementView: React.FC<DeclarativeElementViewProps> = ({ model }) => {
  const [, setTick] = useState(0);

  useLayoutEffect(() => model.subscribe(() => setTick((t) => t + 1)), [model]);
  if (!model.isVisible) {
    return null;
  }

  if (model instanceof SectionElementModel) {
    return <SectionView model={model} />;
  }
  if (model instanceof RowElementModel) {
    return <RowView model={model} />;
  }
  if (model instanceof ColumnElementModel) {
    return <ColumnView model={model} />;
  }
  if (model instanceof TextElementModel) {
    return <TextView model={model} />;
  }
  if (model instanceof ImageElementModel) {
    return <ImageView model={model} />;
  }
  if (model instanceof ProgressElementModel) {
    return <ProgressView model={model} />;
  }
  if (model instanceof ButtonElementModel) {
    return <ButtonView model={model} />;
  }
  if (model instanceof InputElementModel) {
    return <InputView model={model} />;
  }
  if (model instanceof SwitchElementModel) {
    return <SwitchView model={model} />;
  }
  if (model instanceof SelectElementModel) {
    return <SelectView model={model} />;
  }
  if (model instanceof SliderElementModel) {
    return <SliderView model={model} />;
  }

  return null;
};

const SectionView: React.FC<{ model: SectionElementModel }> = ({ model }) => (
  <View style={styles.sectionContainer}>
    {model.collapsible ? (
      <TouchableOpacity
        accessibilityRole="button"
        accessibilityState={{ expanded: !model.isCollapsed }}
        style={styles.sectionHeader}
        onPress={() => model.toggleCollapse()}
      >
        <Text style={styles.sectionTitle}>{model.title || "设置"}</Text>
        <Text style={styles.sectionCollapseIcon}>{model.isCollapsed ? "展开" : "收起"}</Text>
      </TouchableOpacity>
    ) : model.title ? (
      <View style={styles.sectionHeader}>
        <Text accessibilityRole="header" style={styles.sectionTitle}>{model.title}</Text>
      </View>
    ) : null}
    {!model.isCollapsed && (
      <View style={styles.sectionBody}>
        {model.children.map((child, idx) => (
          <DeclarativeElementView key={child.id || idx} model={child} />
        ))}
      </View>
    )}
  </View>
);

const justify: Record<string, ViewStyle["justifyContent"]> = {
  start: "flex-start",
  center: "center",
  end: "flex-end",
  "space-between": "space-between",
  "space-around": "space-around",
  "space-evenly": "space-evenly",
};
const align: Record<string, ViewStyle["alignItems"]> = {
  start: "flex-start", center: "center", end: "flex-end", stretch: "stretch",
};

function spacing(gap?: string): number {
  if (gap === "sm") return 4;
  if (gap === "lg") return 16;
  if (gap && /^\d+(?:\.\d+)?(?:px)?$/.test(gap)) return parseFloat(gap);
  return 8;
}

const RowView: React.FC<{ model: RowElementModel }> = ({ model }) => (
  <View style={[
    styles.row,
    {
      justifyContent: justify[model.justify ?? "start"],
      alignItems: align[model.align ?? "center"],
      gap: spacing(model.gap),
    },
  ]}>
    {model.children.map((child, idx) => (
      <DeclarativeElementView key={child.id || idx} model={child} />
    ))}
  </View>
);

const ColumnView: React.FC<{ model: ColumnElementModel }> = ({ model }) => (
  <View style={[
    styles.column,
    {
      justifyContent: justify[model.justify ?? "start"],
      alignItems: align[model.align ?? "stretch"],
      gap: spacing(model.gap),
    },
  ]}>
    {model.children.map((child, idx) => (
      <DeclarativeElementView key={child.id || idx} model={child} />
    ))}
  </View>
);

const TextView: React.FC<{ model: TextElementModel }> = ({ model }) => {
  if (model.variant === "badge") {
    return (
      <View style={styles.badgeContainer}>
        <Text style={styles.badgeText}>{model.resolvedText}</Text>
      </View>
    );
  }

  const variantStyle =
    model.variant === "title"
      ? styles.textTitle
      : model.variant === "subtitle"
      ? styles.textSubtitle
      : model.variant === "caption"
      ? styles.textCaption
      : styles.textBody;

  return <Text style={[styles.wrappingText, variantStyle]}>{model.resolvedText}</Text>;
};

const ImageView: React.FC<{ model: ImageElementModel }> = ({ model }) => {
  const headers = useContext(ResourceHeadersContext);
  const uri = headers ? model.resolvedSource : null;
  const source = useMemo(() => uri ? { uri, headers } : undefined, [uri, headers]);
  return <CoverImage key={uri ?? undefined} model={model} source={source} />;
};

const CoverImage: React.FC<{ model: ImageElementModel; source?: ImageURISource }> = ({ model, source }) => {
  const [failedSource, setFailedSource] = useState<ImageURISource>();
  const size = model.size === "sm" ? 32 : model.size === "lg" ? 80 : 54;
  return (
    <View style={[
      styles.imagePlaceholder,
      { width: size, height: size, borderRadius: model.rounded ? size / 2 : 8 },
    ]} accessible={false}>
      <MaterialIcons name={icons[model.placeholderSymbol] ?? "image"} size={22} color="#64748b" importantForAccessibility="no" />
      {source && source !== failedSource && (
        <Image
          source={source}
          style={[StyleSheet.absoluteFill, { width: size, height: size }]}
          accessible={false}
          resizeMode="cover"
          onError={() => setFailedSource(source)}
        />
      )}
    </View>
  );
};

const numberFormat = new Intl.NumberFormat(undefined, { maximumFractionDigits: 12 });

const ProgressView: React.FC<{ model: ProgressElementModel }> = ({ model }) => {
  const max = model.max > 0 ? model.max : 100;
  const now = Math.min(max, Math.max(0, model.resolvedValue));
  const text = `${numberFormat.format(model.resolvedValue)} / ${numberFormat.format(max)}`;

  return (
    <View
      accessible
      accessibilityRole="progressbar"
      accessibilityLabel={model.resolvedLabel || "进度"}
      accessibilityValue={{ min: 0, max, now, text }}
      style={styles.progressContainer}
    >
      <View style={styles.progressHeader}>
        <Text style={styles.progressLabel}>{model.resolvedLabel || "进度"}</Text>
        <Text style={styles.progressValueText}>{text}</Text>
      </View>
      <View style={styles.progressTrack}>
        <View style={[styles.progressFill, { width: `${(now / max) * 100}%` }]} />
      </View>
    </View>
  );
};

const iconLabels: Record<string, string> = {
  play: "播放",
  pause: "暂停",
  "skip-prev": "上一首",
  previous: "上一首",
  "skip-next": "下一首",
  next: "下一首",
};

const icons: Record<string, React.ComponentProps<typeof MaterialIcons>["name"]> = {
  play: "play-arrow", pause: "pause", previous: "skip-previous", "skip-prev": "skip-previous",
  next: "skip-next", "skip-next": "skip-next", moon: "nightlight-round", "shield-moon": "nightlight-round",
  display: "nightlight-round", music: "music-note", media: "music-note", image: "image", photo: "image",
  volume: "volume-up", audio: "volume-up", speaker: "speaker", launch: "launch", rocket: "launch",
  esports: "sports-esports", gamepad: "sports-esports",
};

const ButtonView: React.FC<{ model: ButtonElementModel }> = ({ model }) => {
  const disabled = !model.isEnabled || !model.command || model.isLoading;
  const label = model.label || iconLabels[model.resolvedIcon ?? ""] || model.command || "执行";
  const icon = icons[model.resolvedIcon ?? ""];
  const variantBtnStyle =
    model.variant === "secondary"
      ? styles.btnSecondary
      : model.variant === "danger"
      ? styles.btnDanger
      : styles.btnPrimary;

  const variantTextStyle =
    model.variant === "secondary"
      ? styles.btnSecondaryText
      : model.variant === "danger"
      ? styles.btnDangerText
      : styles.btnPrimaryText;

  if (model.isConfirming) {
    return (
      <View style={styles.confirmPanel}>
        <Text accessibilityLiveRegion="polite" style={styles.textBody}>{model.confirmText}</Text>
        <View style={styles.confirmRow}>
          <TouchableOpacity
            accessibilityRole="button"
            accessibilityLabel={`确认${label}`}
            style={[styles.btnConfirm, styles.btnDanger]}
            onPress={() => void model.confirmAndExecute()}
          >
            <Text style={styles.btnDangerText}>确认</Text>
          </TouchableOpacity>
          <TouchableOpacity
            accessibilityRole="button"
            style={[styles.btnConfirm, styles.btnSecondary]}
            onPress={() => model.cancelConfirm()}
          >
            <Text style={styles.btnSecondaryText}>取消</Text>
          </TouchableOpacity>
        </View>
      </View>
    );
  }

  return (
    <TouchableOpacity
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled, busy: model.isLoading }}
      style={[styles.button, variantBtnStyle, disabled && styles.btnDisabled]}
      onPress={() => void model.execute()}
      disabled={disabled}
    >
      {model.isLoading ? (
        <ActivityIndicator size="small" color="#ffffff" />
      ) : (
        <View style={styles.buttonContent}>
          {icon && <MaterialIcons name={icon} size={22} color={variantTextStyle.color} />}
          {(!icon || model.label) && <Text style={[styles.buttonText, variantTextStyle]}>{label}</Text>}
        </View>
      )}
    </TouchableOpacity>
  );
};

const InputView: React.FC<{ model: InputElementModel }> = ({ model }) => {
  const disabled = !model.isEnabled || model.isLoading || (!model.field && !model.command);
  const placeholder = model.placeholder || "请输入内容";

  return (
    <View style={[styles.inputWrapper, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.selectLabel}>{model.label}</Text> : null}
      <View style={styles.inputContainer}>
        <TextInput
          accessibilityLabel={model.label || model.placeholder || model.field || "输入"}
          style={[styles.textInput, disabled && styles.inputDisabled]}
          placeholder={placeholder}
          placeholderTextColor="#64748b"
          value={model.currentText}
          onChangeText={(text) => {
            if (!disabled) model.currentText = text;
          }}
          keyboardType={model.inputType === "number" ? "numeric" : "default"}
          secureTextEntry={model.inputType === "password"}
          editable={!disabled}
          returnKeyType={model.command ? "send" : "done"}
          onSubmitEditing={model.command ? () => void model.submit() : undefined}
        />
        {model.command && (
          <TouchableOpacity
            accessibilityRole="button"
            accessibilityLabel={model.label ? `发送${model.label}` : "发送"}
            accessibilityState={{ disabled, busy: model.isLoading }}
            style={[styles.inlineSubmitBtn, disabled && styles.btnDisabled]}
            onPress={() => void model.submit()}
            disabled={disabled}
          >
            {model.isLoading ? <ActivityIndicator size="small" color="#fff" /> : (
              <Text style={styles.inlineSubmitText}>发送</Text>
            )}
          </TouchableOpacity>
        )}
      </View>
    </View>
  );
};

const SwitchView: React.FC<{ model: SwitchElementModel }> = ({ model }) => {
  const disabled = !model.isEnabled || model.isLoading || (!model.field && !model.command);
  return (
    <View style={[styles.switchRow, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.switchLabel}>{model.label}</Text> : null}
      <Switch
        accessibilityLabel={model.label || model.field || "开关"}
        accessibilityState={{ checked: model.isChecked, disabled, busy: model.isLoading }}
        value={model.isChecked}
        onValueChange={(val) => void model.toggle(val)}
        trackColor={{ false: "#cbd5e1", true: "#3b82f6" }}
        thumbColor={model.isChecked ? "#ffffff" : "#f1f5f9"}
        disabled={disabled}
      />
    </View>
  );
};

const SelectView: React.FC<{ model: SelectElementModel }> = ({ model }) => {
  const [open, setOpen] = useState(false);
  const disabled = !model.isEnabled || model.isLoading || (!model.field && !model.command);
  const canOpen = !disabled && model.options.length > 0;
  const close = () => setOpen(false);
  useEffect(() => {
    if (!canOpen || !model.isVisible) setOpen(false);
  }, [canOpen, model.isVisible]);

  const label = model.label || "选择选项";
  const selectedOpt = model.options.find((option) => option.value === model.selectedValue);
  const displayText = selectedOpt?.label || model.selectedValue ||
    (model.options.length ? "请选择" : "暂无可选项");

  return (
    <View style={[styles.selectContainer, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.selectLabel}>{model.label}</Text> : null}
      <TouchableOpacity
        accessibilityRole="combobox"
        accessibilityLabel={label}
        accessibilityState={{ disabled: !canOpen, busy: model.isLoading, expanded: open && canOpen }}
        accessibilityValue={{ text: displayText }}
        style={[styles.selectButton, !canOpen && styles.btnDisabled]}
        onPress={() => setOpen(true)}
        disabled={!canOpen}
      >
        <Text style={styles.selectButtonText}>{displayText}</Text>
        {model.isLoading ? <ActivityIndicator size="small" /> : <Text style={styles.selectArrow}>▼</Text>}
      </TouchableOpacity>
      {open && canOpen && (
        <Modal visible transparent animationType="fade" onRequestClose={close}>
          <View style={styles.modalOverlay}>
            <Pressable style={StyleSheet.absoluteFill} onPress={close} importantForAccessibility="no" />
            <View style={styles.modalCard} accessibilityViewIsModal>
              <Text accessibilityRole="header" style={styles.modalHeaderTitle}>{label}</Text>
              <ScrollView keyboardShouldPersistTaps="handled">
                {model.options.map((opt) => {
                  const selected = opt.value === model.selectedValue;
                  return (
                    <TouchableOpacity
                      key={opt.value}
                      accessibilityRole="radio"
                      accessibilityState={{ checked: selected }}
                      style={[styles.optionItem, selected && styles.optionItemSelected]}
                      onPress={() => {
                        close();
                        void model.select(opt.value);
                      }}
                    >
                      <Text style={[styles.optionLabel, selected && styles.optionLabelSelected]}>
                        {opt.label}
                      </Text>
                    </TouchableOpacity>
                  );
                })}
              </ScrollView>
              <TouchableOpacity accessibilityRole="button" onPress={close} style={styles.optionItem}>
                <Text style={styles.btnSecondaryText}>取消</Text>
              </TouchableOpacity>
            </View>
          </View>
        </Modal>
      )}
    </View>
  );
};
export const SliderView: React.FC<{ model: SliderElementModel }> = ({ model }) => {
  const width = useRef(0);
  const startX = useRef(0);
  const disabled = !model.isEnabled || (!model.field && !model.command);
  const { currentValue: current, min, max, step } = model;
  const label = model.label || "数值";
  const valueText = `${numberFormat.format(current)}${model.unit || ""}`;

  useLayoutEffect(() => () => {
    if (model.isDragging) model.cancelDrag();
  }, [model]);

  const adjust = (direction: number) => {
    if (disabled || model.isDragging) return;
    const next = Math.max(min, Math.min(max, Number((model.currentValue + direction * step).toPrecision(15))));
    void model.onDragEnd(next);
  };

  const responder = useMemo(() => {
    const readValue = (x: number) =>
      computeSliderValueFromOffset(x, width.current, model.min, model.max, model.step, model.currentValue);
    return PanResponder.create({
      onStartShouldSetPanResponder: (_event, gesture) =>
        model.isEnabled && Boolean(model.command || model.field) &&
        width.current > 0 && gesture.numberActiveTouches <= 1,
      onPanResponderGrant: (event) => {
        startX.current = event.nativeEvent.locationX;
        model.onDragStart();
        model.onDragDelta(readValue(startX.current));
      },
      onPanResponderStart: (_event, gesture) => {
        if (gesture.numberActiveTouches > 1 && model.isDragging) model.cancelDrag();
      },
      onPanResponderMove: (_event, gesture) => {
        if (!model.isDragging) return;
        if (gesture.numberActiveTouches > 1) model.cancelDrag();
        else model.onDragDelta(readValue(startX.current + gesture.dx));
      },
      onPanResponderRelease: () => {
        if (model.isDragging) void model.onDragEnd();
      },
      onPanResponderTerminate: () => model.cancelDrag(),
    });
  }, [model]);

  const percentage = Math.min(
    100,
    Math.max(0, ((current - model.min) / (model.max - model.min || 1)) * 100)
  );

  return (
    <View style={[styles.sliderContainer, !model.isEnabled && styles.viewDisabled]}>
      <View style={styles.sliderHeader}>
        <Text style={styles.sliderLabel}>{label}</Text>
        <Text style={styles.sliderValue}>{valueText}</Text>
      </View>

      <View style={styles.sliderRow}>
        <TouchableOpacity
          accessibilityRole="button"
          accessibilityLabel={`降低${label}`}
          style={[styles.stepBtn, (disabled || current <= min) && styles.btnDisabled]}
          onPress={() => adjust(-1)}
          disabled={disabled || current <= min}
        >
          <Text style={styles.stepBtnText}>-</Text>
        </TouchableOpacity>

        <View
          style={styles.sliderTrackWrapper}
          accessible
          accessibilityRole="adjustable"
          accessibilityLabel={label}
          accessibilityState={{ disabled }}
          accessibilityValue={{ min, max, now: current, text: valueText }}
          accessibilityActions={[{ name: "increment" }, { name: "decrement" }]}
          onAccessibilityAction={({ nativeEvent }) => {
            if (nativeEvent.actionName === "increment") adjust(1);
            if (nativeEvent.actionName === "decrement") adjust(-1);
          }}
          onLayout={(event) => { width.current = event.nativeEvent.layout.width; }}
          {...responder.panHandlers}
        >
          <View style={styles.sliderTrack} pointerEvents="none">
            <View style={[styles.sliderFill, { width: `${percentage}%` }]} pointerEvents="none" />
          </View>
          <View
            style={[
              styles.sliderThumb,
              { left: `${percentage}%` },
            ]}
            pointerEvents="none"
          />
        </View>

        <TouchableOpacity
          accessibilityRole="button"
          accessibilityLabel={`提高${label}`}
          style={[styles.stepBtn, (disabled || current >= max) && styles.btnDisabled]}
          onPress={() => adjust(1)}
          disabled={disabled || current >= max}
        >
          <Text style={styles.stepBtnText}>+</Text>
        </TouchableOpacity>
      </View>
    </View>
  );
};

const styles = StyleSheet.create({
  sectionContainer: {
    marginVertical: 4,
    borderWidth: 1,
    borderColor: "#e2e8f0",
    borderRadius: 10,
    backgroundColor: "#ffffff",
    overflow: "hidden",
  },
  sectionHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    gap: 8,
    minHeight: 48,
    padding: 12,
    backgroundColor: "#f8fafc",
  },
  sectionTitle: {
    flexShrink: 1,
    fontSize: 15,
    fontWeight: "700",
    color: "#1e293b",
  },
  sectionCollapseIcon: {
    fontSize: 12,
    color: "#64748b",
  },
  sectionBody: {
    padding: 12,
    gap: 10,
  },
  row: {
    flexShrink: 1,
    flexDirection: "row",
    flexWrap: "wrap",
    marginVertical: 4,
  },
  column: {
    flexDirection: "column",
    flexShrink: 1,
    minWidth: 0,
    marginVertical: 4,
  },
  buttonContent: {
    flexDirection: "row",
    alignItems: "center",
    gap: 6,
  },
  wrappingText: {
    flexShrink: 1,
  },
  textTitle: {
    fontSize: 18,
    fontWeight: "bold",
    color: "#0f172a",
  },
  textSubtitle: {
    fontSize: 15,
    fontWeight: "600",
    color: "#334155",
  },
  textBody: {
    fontSize: 16,
    color: "#475569",
  },
  textCaption: {
    fontSize: 12,
    color: "#64748b",
  },
  badgeContainer: {
    alignSelf: "flex-start",
    backgroundColor: "#dbeafe",
    paddingHorizontal: 8,
    paddingVertical: 3,
    borderRadius: 12,
  },
  badgeText: {
    color: "#1d4ed8",
    fontSize: 11,
    fontWeight: "700",
  },
  imagePlaceholder: {
    overflow: "hidden",
    backgroundColor: "#e2e8f0",
    justifyContent: "center",
    alignItems: "center",
  },
  progressContainer: {
    width: "100%",
    marginVertical: 4,
  },
  progressHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    gap: 8,
    marginBottom: 4,
  },
  progressLabel: {
    flexShrink: 1,
    fontSize: 12,
    color: "#64748b",
  },
  progressValueText: {
    fontSize: 12,
    fontWeight: "600",
    color: "#334155",
  },
  progressTrack: {
    height: 8,
    backgroundColor: "#e2e8f0",
    borderRadius: 4,
    overflow: "hidden",
  },
  progressFill: {
    height: "100%",
    backgroundColor: "#3b82f6",
    borderRadius: 4,
  },
  button: {
    paddingHorizontal: 14,
    paddingVertical: 10,
    borderRadius: 8,
    alignItems: "center",
    justifyContent: "center",
    minWidth: 64,
    minHeight: 48,
    flexShrink: 1,
  },
  btnPrimary: {
    backgroundColor: "#2563eb",
  },
  btnPrimaryText: {
    color: "#ffffff",
    fontSize: 14,
    fontWeight: "600",
  },
  btnSecondary: {
    backgroundColor: "#f1f5f9",
    borderWidth: 1,
    borderColor: "#cbd5e1",
  },
  btnSecondaryText: {
    color: "#334155",
    fontSize: 14,
    fontWeight: "600",
  },
  btnDanger: {
    backgroundColor: "#dc2626",
  },
  btnDangerText: {
    color: "#ffffff",
    fontSize: 14,
    fontWeight: "600",
  },
  btnDisabled: {
    opacity: 0.5,
  },
  viewDisabled: {
    opacity: 0.5,
  },
  inputDisabled: {
    backgroundColor: "#f1f5f9",
    color: "#94a3b8",
  },
  buttonText: {
    textAlign: "center",
  },
  confirmPanel: {
    flexShrink: 1,
    gap: 8,
  },
  confirmRow: {
    flexDirection: "row",
    gap: 8,
  },
  btnConfirm: {
    flex: 1,
    minHeight: 48,
    justifyContent: "center",
    paddingVertical: 8,
    borderRadius: 6,
    alignItems: "center",
  },
  inputWrapper: {
    width: "100%",
    gap: 4,
  },
  inputContainer: {
    flexDirection: "row",
    alignItems: "center",
    marginVertical: 4,
    gap: 8,
  },
  textInput: {
    flex: 1,
    minHeight: 48,
    backgroundColor: "#f8fafc",
    borderWidth: 1,
    borderColor: "#cbd5e1",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 8,
    fontSize: 16,
    color: "#0f172a",
  },
  inlineSubmitBtn: {
    minHeight: 48,
    justifyContent: "center",
    backgroundColor: "#2563eb",
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: 8,
  },
  inlineSubmitText: {
    color: "#ffffff",
    fontWeight: "600",
    fontSize: 13,
  },
  switchRow: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    marginVertical: 4,
  },
  switchLabel: {
    fontSize: 14,
    color: "#334155",
    fontWeight: "500",
  },
  selectContainer: {
    flexShrink: 1,
    marginVertical: 4,
  },
  selectLabel: {
    fontSize: 12,
    color: "#64748b",
    marginBottom: 4,
  },
  selectButton: {
    flexDirection: "row",
    justifyContent: "space-between",
    gap: 8,
    minHeight: 48,
    alignItems: "center",
    backgroundColor: "#f8fafc",
    borderWidth: 1,
    borderColor: "#cbd5e1",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 10,
  },
  selectButtonText: {
    flexShrink: 1,
    fontSize: 14,
    color: "#0f172a",
  },
  selectArrow: {
    fontSize: 10,
    color: "#64748b",
  },
  modalOverlay: {
    flex: 1,
    backgroundColor: "rgba(0,0,0,0.5)",
    justifyContent: "center",
    alignItems: "center",
    padding: 20,
  },
  modalCard: {
    width: "100%",
    maxWidth: 320,
    maxHeight: "85%",
    backgroundColor: "#ffffff",
    borderRadius: 12,
    padding: 16,
  },
  modalHeaderTitle: {
    fontSize: 16,
    fontWeight: "bold",
    marginBottom: 12,
    color: "#0f172a",
  },
  optionItem: {
    minHeight: 48,
    justifyContent: "center",
    paddingVertical: 10,
    borderBottomWidth: 1,
    borderBottomColor: "#f1f5f9",
  },
  optionItemSelected: {
    backgroundColor: "#eff6ff",
    borderRadius: 6,
    paddingHorizontal: 6,
  },
  optionLabel: {
    fontSize: 14,
    color: "#334155",
  },
  optionLabelSelected: {
    color: "#2563eb",
    fontWeight: "700",
  },
  sliderContainer: {
    marginVertical: 4,
  },
  sliderHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    marginBottom: 6,
  },
  sliderLabel: {
    fontSize: 13,
    color: "#334155",
    fontWeight: "500",
  },
  sliderValue: {
    fontSize: 13,
    fontWeight: "700",
    color: "#2563eb",
  },
  sliderRow: {
    flexDirection: "row",
    alignItems: "center",
    gap: 10,
  },
  sliderTrackWrapper: {
    flex: 1,
    height: 48,
    justifyContent: "center",
    position: "relative",
  },
  sliderTrack: {
    height: 8,
    backgroundColor: "#e2e8f0",
    borderRadius: 4,
    overflow: "hidden",
  },
  sliderFill: {
    height: "100%",
    backgroundColor: "#2563eb",
    borderRadius: 4,
  },
  sliderThumb: {
    position: "absolute",
    width: 20,
    height: 20,
    borderRadius: 10,
    backgroundColor: "#ffffff",
    borderWidth: 3,
    borderColor: "#2563eb",
    marginLeft: -10,
    top: 14,
    shadowColor: "#000",
    shadowOpacity: 0.15,
    shadowRadius: 3,
    elevation: 3,
  },
  stepBtn: {
    width: 48,
    height: 48,
    backgroundColor: "#f1f5f9",
    borderWidth: 1,
    borderColor: "#cbd5e1",
    borderRadius: 16,
    justifyContent: "center",
    alignItems: "center",
  },
  stepBtnText: {
    fontSize: 18,
    fontWeight: "bold",
    color: "#334155",
  },
});
