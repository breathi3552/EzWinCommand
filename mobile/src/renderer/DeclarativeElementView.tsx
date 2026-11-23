import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  Image,
  Modal,
  PanResponder,
  StyleSheet,
  Switch,
  Text,
  TextInput,
  TouchableOpacity,
  View,
} from "react-native";
import {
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

export const DeclarativeElementView: React.FC<DeclarativeElementViewProps> = ({ model }) => {
  const [, setTick] = useState(0);

  useEffect(() => {
    const unsub = model.subscribe(() => {
      setTick((t) => t + 1);
    });
    return unsub;
  }, [model]);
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

  return (
    <View style={styles.fallback}>
      <Text style={styles.fallbackText}>[Unknown Element]</Text>
    </View>
  );
};

const SectionView: React.FC<{ model: SectionElementModel }> = ({ model }) => {
  return (
    <View style={styles.sectionContainer}>
      {model.title ? (
        <TouchableOpacity
          style={styles.sectionHeader}
          onPress={() => model.toggleCollapse()}
          disabled={!model.collapsible}
        >
          <Text style={styles.sectionTitle}>{model.title}</Text>
          {model.collapsible && (
            <Text style={styles.sectionCollapseIcon}>
              {model.isCollapsed ? "▼ 展开" : "▲ 收起"}
            </Text>
          )}
        </TouchableOpacity>
      ) : null}

      {!model.isCollapsed && (
        <View style={styles.sectionBody}>
          {model.children.map((child, idx) => (
            <DeclarativeElementView key={child.id || `child-${idx}`} model={child} />
          ))}
        </View>
      )}
    </View>
  );
};

const RowView: React.FC<{ model: RowElementModel }> = ({ model }) => {
  const justifyMap: Record<string, any> = {
    start: "flex-start",
    center: "center",
    end: "flex-end",
    "space-between": "space-between",
    "space-around": "space-around",
    "space-evenly": "space-evenly",
  };
  const alignMap: Record<string, any> = {
    start: "flex-start",
    center: "center",
    end: "flex-end",
    stretch: "stretch",
  };

  const gapValue = model.gap ? parseInt(model.gap, 10) || 8 : 8;

  return (
    <View
      style={[
        styles.row,
        {
          justifyContent: justifyMap[model.justify || ""] || "flex-start",
          alignItems: alignMap[model.align || ""] || "center",
          gap: gapValue,
        },
      ]}
    >
      {model.children.map((child, idx) => (
        <DeclarativeElementView key={child.id || `row-child-${idx}`} model={child} />
      ))}
    </View>
  );
};

const ColumnView: React.FC<{ model: ColumnElementModel }> = ({ model }) => {
  const gapValue = model.gap ? parseInt(model.gap, 10) || 8 : 8;

  return (
    <View style={[styles.column, { gap: gapValue }]}>
      {model.children.map((child, idx) => (
        <DeclarativeElementView key={child.id || `col-child-${idx}`} model={child} />
      ))}
    </View>
  );
};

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

  return <Text style={variantStyle}>{model.resolvedText}</Text>;
};

const ImageView: React.FC<{ model: ImageElementModel }> = ({ model }) => {
  const sizeDim = model.size === "sm" ? 32 : model.size === "lg" ? 80 : 54;
  const borderRadius = model.rounded ? (model.size === "sm" ? 16 : 27) : 8;

  if (model.resolvedSource) {
    return (
      <Image
        source={{ uri: model.resolvedSource }}
        style={[
          styles.image,
          { width: sizeDim, height: sizeDim, borderRadius },
        ]}
        resizeMode="cover"
      />
    );
  }

  return (
    <View
      style={[
        styles.imagePlaceholder,
        { width: sizeDim, height: sizeDim, borderRadius },
      ]}
    >
      <Text style={styles.imagePlaceholderText}>
        {model.placeholderSymbol}
      </Text>
    </View>
  );
};

const ProgressView: React.FC<{ model: ProgressElementModel }> = ({ model }) => {
  const percentage = Math.min(
    100,
    Math.max(0, (model.resolvedValue / (model.max || 100)) * 100)
  );

  return (
    <View style={styles.progressContainer}>
      {model.resolvedLabel ? (
        <View style={styles.progressHeader}>
          <Text style={styles.progressLabel}>{model.resolvedLabel}</Text>
          <Text style={styles.progressValueText}>
            {Math.round(model.resolvedValue)} / {Math.round(model.max || 100)}
          </Text>
        </View>
      ) : null}
      <View style={styles.progressTrack}>
        <View style={[styles.progressFill, { width: `${percentage}%` }]} />
      </View>
    </View>
  );
};

const ButtonView: React.FC<{ model: ButtonElementModel }> = ({ model }) => {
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
      <View style={styles.confirmRow}>
        <TouchableOpacity
          style={[styles.btnConfirm, styles.btnDanger, (!model.isEnabled || model.isLoading) && styles.btnDisabled]}
          onPress={() => model.confirmAndExecute()}
          disabled={!model.isEnabled || model.isLoading}
        >
          {model.isLoading ? (
            <ActivityIndicator size="small" color="#fff" />
          ) : (
            <Text style={styles.btnDangerText}>
              {model.confirmText || "确认执行?"}
            </Text>
          )}
        </TouchableOpacity>
        <TouchableOpacity
          style={[styles.btnConfirm, styles.btnSecondary, !model.isEnabled && styles.btnDisabled]}
          onPress={() => model.cancelConfirm()}
          disabled={!model.isEnabled}
        >
          <Text style={styles.btnSecondaryText}>取消</Text>
        </TouchableOpacity>
      </View>
    );
  }

  return (
    <TouchableOpacity
      style={[
        styles.button,
        variantBtnStyle,
        (!model.isEnabled || model.isLoading) && styles.btnDisabled,
      ]}
      onPress={() => model.execute()}
      disabled={!model.isEnabled || model.isLoading}
    >
      {model.isLoading ? (
        <ActivityIndicator size="small" color="#ffffff" />
      ) : (
        <Text style={[styles.buttonText, variantTextStyle]}>
          {model.displayContent}
        </Text>
      )}
    </TouchableOpacity>
  );
};

const InputView: React.FC<{ model: InputElementModel }> = ({ model }) => {
  return (
    <View style={[styles.inputWrapper, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.selectLabel}>{model.label}</Text> : null}
      <View style={styles.inputContainer}>
      <TextInput
        style={[styles.textInput, !model.isEnabled && styles.inputDisabled]}
        placeholder={model.placeholder || "请输入内容..."}
        placeholderTextColor="#94a3b8"
        value={model.currentText}
        onChangeText={(text) => {
          if (!model.isEnabled) return;
          model.currentText = text;
        }}
        keyboardType={model.inputType === "number" ? "numeric" : "default"}
        secureTextEntry={model.inputType === "password"}
        editable={model.isEnabled}
        onSubmitEditing={() => {
          if (model.command && model.isEnabled) {
            model.submit();
          }
        }}
      />
      {model.command && (
        <TouchableOpacity
          style={[styles.inlineSubmitBtn, !model.isEnabled && styles.btnDisabled]}
          onPress={() => model.submit()}
          disabled={!model.isEnabled}
        >
          <Text style={styles.inlineSubmitText}>发送</Text>
        </TouchableOpacity>
      )}
      </View>
    </View>
  );
};

const SwitchView: React.FC<{ model: SwitchElementModel }> = ({ model }) => {
  return (
    <View style={[styles.switchRow, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.switchLabel}>{model.label}</Text> : null}
      <Switch
        value={model.isChecked}
        onValueChange={(val) => {
          if (!model.isEnabled) return;
          model.toggle(val);
        }}
        trackColor={{ false: "#cbd5e1", true: "#3b82f6" }}
        thumbColor={model.isChecked ? "#ffffff" : "#f1f5f9"}
        disabled={!model.isEnabled}
      />
    </View>
  );
};

const SelectView: React.FC<{ model: SelectElementModel }> = ({ model }) => {
  const [modalVisible, setModalVisible] = useState(false);

  const selectedOpt = model.options.find((o) => o.value === model.selectedValue);
  const displayText = selectedOpt?.label || model.selectedValue || "请选择...";

  return (
    <View style={[styles.selectContainer, !model.isEnabled && styles.viewDisabled]}>
      {model.label ? <Text style={styles.selectLabel}>{model.label}</Text> : null}
      <TouchableOpacity
        style={[styles.selectButton, !model.isEnabled && styles.btnDisabled]}
        onPress={() => {
          if (model.isEnabled) {
            setModalVisible(true);
          }
        }}
        disabled={!model.isEnabled}
      >
        <Text style={styles.selectButtonText}>{displayText}</Text>
        <Text style={styles.selectArrow}>▼</Text>
      </TouchableOpacity>
      <Modal visible={modalVisible} transparent animationType="fade">
        <TouchableOpacity
          style={styles.modalOverlay}
          activeOpacity={1}
          onPress={() => setModalVisible(false)}
        >
          <View style={styles.modalCard}>
            <Text style={styles.modalHeaderTitle}>{model.label || "选择选项"}</Text>
            {model.options.map((opt) => (
              <TouchableOpacity
                key={opt.value}
                style={[
                  styles.optionItem,
                  opt.value === model.selectedValue && styles.optionItemSelected,
                ]}
                onPress={() => {
                  model.select(opt.value);
                  setModalVisible(false);
                }}
              >
                <Text
                  style={[
                    styles.optionLabel,
                    opt.value === model.selectedValue && styles.optionLabelSelected,
                  ]}
                >
                  {opt.label}
                </Text>
              </TouchableOpacity>
            ))}
          </View>
        </TouchableOpacity>
      </Modal>
    </View>
  );
};
export function computeSliderValueFromOffset(
  x: number,
  trackWidth: number,
  min: number,
  max: number,
  step: number,
  fallbackCurrentValue: number
): number {
  if (trackWidth <= 0) return fallbackCurrentValue;
  const ratio = Math.max(0, Math.min(1, x / trackWidth));
  const raw = min + ratio * (max - min);
  const stepped = Math.round((raw - min) / step) * step + min;
  const clamped = Math.max(min, Math.min(max, stepped));
  const isInteger = Number.isInteger(step) && Number.isInteger(min);
  return isInteger ? Math.round(clamped) : clamped;
}

export const SliderView: React.FC<{ model: SliderElementModel }> = ({ model }) => {
  const [, setTick] = useState(0);
  const [trackWidth, setTrackWidth] = useState(0);

  useEffect(() => {
    return model.subscribe(() => setTick((t) => t + 1));
  }, [model]);

  const step = model.step || 1;
  const current = model.currentValue;

  const trackWidthRef = useRef(trackWidth);
  trackWidthRef.current = trackWidth;

  const modelRef = useRef(model);
  modelRef.current = model;

  const stepRef = useRef(step);
  stepRef.current = step;

  // Start position for delta-based move calculation
  const startXRef = useRef(0);

  const handleStepChange = (delta: number) => {
    const m = modelRef.current;
    if (!m.isEnabled) return;
    const cur = m.currentValue;
    const nextVal = Math.min(m.max, Math.max(m.min, cur + delta));
    const isInteger = Number.isInteger(m.step) && Number.isInteger(m.min);
    const finalVal = isInteger ? Math.round(nextVal) : nextVal;
    m.onDragStart();
    m.onDragDelta(finalVal);
    m.onDragEnd(finalVal);
  };

  const calculateValueFromAbsoluteX = (x: number) => {
    return computeSliderValueFromOffset(
      x,
      trackWidthRef.current,
      modelRef.current.min,
      modelRef.current.max,
      stepRef.current || 1,
      modelRef.current.currentValue
    );
  };

  const panResponder = useRef(
    PanResponder.create({
      onStartShouldSetPanResponder: () => Boolean(modelRef.current?.isEnabled),
      onMoveShouldSetPanResponder: () => Boolean(modelRef.current?.isEnabled),
      onPanResponderGrant: (evt) => {
        const m = modelRef.current;
        if (!m.isEnabled) return;
        const locX = evt.nativeEvent.locationX;
        startXRef.current = locX;
        m.onDragStart();
        const val = calculateValueFromAbsoluteX(locX);
        m.onDragDelta(val);
      },
      onPanResponderMove: (_evt, gestureState) => {
        const m = modelRef.current;
        if (!m.isEnabled) return;
        const currentX = startXRef.current + gestureState.dx;
        const val = calculateValueFromAbsoluteX(currentX);
        m.onDragDelta(val);
      },
      onPanResponderRelease: (_evt, gestureState) => {
        const m = modelRef.current;
        if (!m.isEnabled) return;
        const currentX = startXRef.current + gestureState.dx;
        const val = calculateValueFromAbsoluteX(currentX);
        m.onDragEnd(val);
      },
      onPanResponderTerminate: (_evt, gestureState) => {
        const m = modelRef.current;
        if (!m.isEnabled) return;
        const currentX = startXRef.current + gestureState.dx;
        const val = calculateValueFromAbsoluteX(currentX);
        m.onDragEnd(val);
      },
    })
  ).current;

  const percentage = Math.min(
    100,
    Math.max(0, ((current - model.min) / (model.max - model.min || 1)) * 100)
  );

  return (
    <View style={[styles.sliderContainer, !model.isEnabled && styles.viewDisabled]}>
      <View style={styles.sliderHeader}>
        <Text style={styles.sliderLabel}>{model.label || "数值"}</Text>
        <Text style={styles.sliderValue}>
          {Math.round(current)}
          {model.unit || ""}
        </Text>
      </View>

      <View style={styles.sliderRow}>
        <TouchableOpacity
          style={[styles.stepBtn, !model.isEnabled && styles.btnDisabled]}
          onPress={() => handleStepChange(-step)}
          disabled={!model.isEnabled}
        >
          <Text style={styles.stepBtnText}>-</Text>
        </TouchableOpacity>

        <View
          style={styles.sliderTrackWrapper}
          onLayout={(e) => setTrackWidth(e.nativeEvent.layout.width)}
          {...panResponder.panHandlers}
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
          style={[styles.stepBtn, !model.isEnabled && styles.btnDisabled]}
          onPress={() => handleStepChange(step)}
          disabled={!model.isEnabled}
        >
          <Text style={styles.stepBtnText}>+</Text>
        </TouchableOpacity>
      </View>
    </View>
  );
};

const styles = StyleSheet.create({
  fallback: {
    padding: 8,
    backgroundColor: "#fee2e2",
    borderRadius: 6,
  },
  fallbackText: {
    color: "#dc2626",
    fontSize: 12,
  },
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
    padding: 12,
    backgroundColor: "#f8fafc",
  },
  sectionTitle: {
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
    flexDirection: "row",
    marginVertical: 4,
  },
  column: {
    flexDirection: "column",
    marginVertical: 4,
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
    fontSize: 14,
    color: "#475569",
  },
  textCaption: {
    fontSize: 12,
    color: "#94a3b8",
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
  image: {
    backgroundColor: "#f1f5f9",
  },
  imagePlaceholder: {
    backgroundColor: "#e2e8f0",
    justifyContent: "center",
    alignItems: "center",
  },
  imagePlaceholderText: {
    color: "#64748b",
    fontSize: 12,
    fontWeight: "bold",
  },
  progressContainer: {
    width: "100%",
    marginVertical: 4,
  },
  progressHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    marginBottom: 4,
  },
  progressLabel: {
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
  confirmRow: {
    flexDirection: "row",
    gap: 8,
  },
  btnConfirm: {
    flex: 1,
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
    backgroundColor: "#f8fafc",
    borderWidth: 1,
    borderColor: "#cbd5e1",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 8,
    fontSize: 14,
    color: "#0f172a",
  },
  inlineSubmitBtn: {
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
    alignItems: "center",
    backgroundColor: "#f8fafc",
    borderWidth: 1,
    borderColor: "#cbd5e1",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 10,
  },
  selectButtonText: {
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
    height: 36,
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
    top: 8,
    shadowColor: "#000",
    shadowOpacity: 0.15,
    shadowRadius: 3,
    elevation: 3,
  },
  stepBtn: {
    width: 32,
    height: 32,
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
