import React, { useEffect, useRef, useState } from "react";
import Constants from "expo-constants";
import {
  ActivityIndicator,
  Keyboard,
  Modal,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  TouchableOpacity,
  View,
} from "react-native";
import type { ConnectionController } from "./ConnectionController";

const config = Constants.expoConfig;
const build = config?.extra;

export interface ConnectionScreenProps {
  controller: ConnectionController;
}

export const ConnectionScreen: React.FC<ConnectionScreenProps> = ({
  controller,
}) => {
  const [, setTick] = useState(0);
  const [isEditingDeviceName, setIsEditingDeviceName] = useState(false);
  const [manualExpanded, setManualExpanded] = useState(false);
  const [deviceInputName, setDeviceInputName] = useState(controller.deviceName);
  const codeInput = useRef<TextInput>(null);
  useEffect(() => controller.subscribe(() => setTick((t) => t + 1)), [controller]);

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
      <Text style={styles.title}>EzWinCommand</Text>
      <Text style={styles.subtitle}>Windows 远程自动化与控制</Text>

      {controller.errorMessage && !controller.isPairingDialogVisible ? (
        <View style={styles.errorBanner}>
          <Text accessibilityLiveRegion="polite" style={styles.errorText}>{controller.errorMessage}</Text>
        </View>
      ) : null}

      {/* Discovered Computers */}
      <View style={styles.section}>
        <View style={styles.sectionHeader}>
          <Text style={styles.sectionTitle}>局域网发现的电脑</Text>
          {controller.isScanning ? (
            <ActivityIndicator size="small" color="#2563eb" />
          ) : (
            <TouchableOpacity onPress={() => controller.startDiscovery()}>
              <Text style={styles.actionText}>扫描</Text>
            </TouchableOpacity>
          )}
        </View>
        {controller.discoveryMessage && <Text style={styles.emptyText}>{controller.discoveryMessage}</Text>}

        {controller.discoveredServers.length === 0 ? (
          <Text style={styles.emptyText}>
            {controller.isScanning
              ? "正在搜索局域网中的电脑..."
              : "未发现电脑，请尝试下方手动连接"}
          </Text>
        ) : (
          controller.discoveredServers.map((srv) => {
            const isPaired = controller.savedSessions.some(
              (s) => s.serverId === srv.serverId
            );
            return (
              <View key={srv.serverId} style={styles.card}>
                <View style={styles.cardInfo}>
                  <Text style={styles.cardTitle}>{srv.displayName}</Text>
                  <Text style={styles.cardSubtitle}>{srv.hostUrl}</Text>
                </View>
                <TouchableOpacity
                  style={styles.btnPrimary}
                  onPress={() => controller.handleSelectDiscoveredServer(srv)}
                  disabled={controller.isLoading}
                >
                  <Text style={styles.btnText}>
                    {isPaired ? "连接" : "配对"}
                  </Text>
                </TouchableOpacity>
              </View>
            );
          })
        )}
      </View>

      {/* Saved Computers */}
      {controller.savedSessions.length > 0 ? (
        <View style={styles.section}>
          <Text style={styles.sectionTitle}>已保存的电脑</Text>
          {controller.savedSessions.map((session) => (
            <View key={session.serverId} style={styles.card}>
              <View style={styles.cardInfo}>
                <Text style={styles.cardTitle}>{session.serverDisplayName}</Text>
                <Text style={styles.cardSubtitle}>{session.hostUrl}</Text>
              </View>
              <View style={styles.row}>
                <TouchableOpacity
                  style={[styles.btnPrimary, styles.spacingRight]}
                  onPress={() => controller.connectSavedSession(session)}
                  disabled={controller.isLoading}
                >
                  <Text style={styles.btnText}>连接</Text>
                </TouchableOpacity>
                <TouchableOpacity
                  style={styles.btnDanger}
                  onPress={() => controller.deleteSavedSession(session.serverId)}
                  accessibilityRole="button"
                  accessibilityLabel={`忘记已保存的电脑“${session.serverDisplayName}”`}
                  accessibilityHint="仅清除手机上的配对信息，不撤销授权"
                >
                  <Text style={styles.btnDangerText}>忘记</Text>
                </TouchableOpacity>
              </View>
            </View>
          ))}
        </View>
      ) : null}

      {/* Manual Connection Section */}
      <View style={styles.section}>
        <TouchableOpacity accessibilityRole="button" accessibilityState={{ expanded: manualExpanded }}
          onPress={() => setManualExpanded((expanded) => !expanded)}>
          <Text style={styles.sectionTitle}>{manualExpanded ? "手动连接（收起）" : "手动连接（展开）"}</Text>
        </TouchableOpacity>
        {manualExpanded && (
          <>
            <TextInput
              style={styles.input}
              placeholder="电脑地址（例如 192.168.1.100:8080）"
              placeholderTextColor="#64748b"
              value={controller.manualHost}
              onChangeText={(val) => controller.setManualHost(val)}
              autoCapitalize="none"
              keyboardType="url"
              autoCorrect={false}
              accessibilityLabel="电脑的局域网地址"
            />
            <TouchableOpacity style={styles.btnPrimaryLarge}
              onPress={() => { Keyboard.dismiss(); void controller.startPairing(); }}
              disabled={controller.isLoading} accessibilityRole="button">
              <Text style={styles.btnTextLarge}>连接电脑</Text>
            </TouchableOpacity>
          </>
        )}

        {/* Device Name Row: Default Read-only with Edit Button (APP-05) */}
        <View style={styles.deviceNameSection}>
          <Text style={styles.deviceNameLabel}>配对名称：</Text>
          {isEditingDeviceName ? (
            <View style={styles.deviceNameEditRow}>
              <TextInput
                style={styles.deviceNameInput}
                value={deviceInputName}
                onChangeText={setDeviceInputName}
                maxLength={64}
                accessibilityLabel="配对名称"
                autoFocus
              />
              <TouchableOpacity
                style={styles.btnSmallPrimary}
                onPress={() => {
                  controller.setDeviceName(deviceInputName);
                  setDeviceInputName(controller.deviceName);
                  setIsEditingDeviceName(false);
                }}
              >
                <Text style={styles.btnTextSmall}>保存</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={styles.btnSmallSecondary}
                onPress={() => {
                  setDeviceInputName(controller.deviceName);
                  setIsEditingDeviceName(false);
                }}
              >
                <Text style={styles.btnSecondaryTextSmall}>取消</Text>
              </TouchableOpacity>
            </View>
          ) : (
            <View style={styles.deviceNameDisplayRow}>
              <Text style={styles.deviceNameText}>{controller.deviceName}</Text>
              <TouchableOpacity
                style={styles.btnEditName}
                accessibilityRole="button"
                accessibilityLabel="编辑配对名称"
                onPress={() => {
                  setDeviceInputName(controller.deviceName);
                  setIsEditingDeviceName(true);
                }}
              >
                <Text style={styles.btnEditNameText}>编辑</Text>
              </TouchableOpacity>
            </View>
          )}
        </View>

        {controller.isLoading || controller.connectionRepo.getState().status === "reconnecting" ? (
          <TouchableOpacity onPress={() => controller.leavePairingFlow()} accessibilityRole="button">
            <Text style={styles.actionText}>取消连接</Text>
          </TouchableOpacity>
        ) : null}
      </View>

      {/* 4-Digit Pairing Dialog Modal */}
      <Modal
        visible={controller.isPairingDialogVisible}
        transparent
        animationType="fade"
        onRequestClose={() => controller.leavePairingFlow()}
        onShow={() => codeInput.current?.focus()}
      >
        <View style={styles.modalOverlay}>
          <View style={styles.modalContent}>
            <Text accessibilityRole="header" style={styles.modalTitle}>
              {controller.canRetrySaving ? "保存配对信息" : "输入配对码"}
            </Text>
            {!controller.canRetrySaving && (
              <>
                <Text style={styles.modalSubtitle}>请输入 Windows 电脑屏幕上显示的 4 位临时配对码。</Text>
                {controller.pairingRequestId ? (
                  <Text style={styles.modalSubtitle}>配对请求 ID：{controller.pairingRequestId}</Text>
                ) : null}
              </>
            )}

            {/* 4 Separate PIN Code Boxes (APP-04) */}
            {!controller.canRetrySaving && (
              <View style={styles.codeBoxesContainer}>
                <View style={styles.codeBoxesRow} importantForAccessibility="no-hide-descendants">
                  {[0, 1, 2, 3].map((idx) => {
                    const digit = controller.pairingCode[idx] || "";
                    const isCurrent = controller.pairingCode.length === idx;
                    return (
                      <View
                        key={idx}
                        style={[
                          styles.codeBox,
                          isCurrent && styles.codeBoxFocused,
                          Boolean(digit) && styles.codeBoxFilled,
                        ]}
                      >
                        <Text style={styles.codeBoxDigit}>{digit}</Text>
                      </View>
                    );
                  })}
                </View>

                {/* Underlying Auto-Focused Numeric TextInput */}
                <TextInput
                  ref={codeInput}
                  style={styles.hiddenCodeInput}
                  maxLength={4}
                  keyboardType="number-pad"
                  value={controller.pairingCode}
                  onChangeText={(val) => controller.setPairingCode(val)}
                  accessibilityLabel="4 位配对码"
                  editable={controller.canEnterPairingCode}
                />
              </View>
            )}

            {/* In-Flight Spinner / Error Text */}
            {controller.isLoading || controller.isSubmittingCode ? (
              <View style={styles.submittingRow}>
                <ActivityIndicator size="small" color="#2563eb" />
                <Text style={styles.submittingText}>{controller.canRetrySaving ? "正在保存配对信息…" : "正在配对…"}</Text>
              </View>
            ) : controller.pairingExpired ? (
              <Text style={styles.modalErrorText} accessibilityLiveRegion="polite">配对码已过期，请重新获取。</Text>
            ) : controller.errorMessage ? (
              <Text style={styles.modalErrorText} accessibilityLiveRegion="polite">{controller.errorMessage}</Text>
            ) : null}

            {controller.canRetrySaving && !controller.isSubmittingCode ? (
              <TouchableOpacity style={styles.btnPrimary} onPress={() => controller.retrySave()} accessibilityRole="button">
                <Text style={styles.btnText}>重试保存</Text>
              </TouchableOpacity>
            ) : controller.pairingExpired && !controller.isSubmittingCode ? (
              <TouchableOpacity style={styles.btnPrimary} onPress={() => controller.retryPairingRequest()} accessibilityRole="button">
                <Text style={styles.btnText}>重新获取配对码</Text>
              </TouchableOpacity>
            ) : controller.canEnterPairingCode && controller.pairingCode.length === 4 ? (
              <TouchableOpacity style={styles.btnPrimary} onPress={() => controller.confirmPairing()} accessibilityRole="button">
                <Text style={styles.btnText}>重新验证</Text>
              </TouchableOpacity>
            ) : null}
            <View style={styles.modalCancelContainer}>
              <Text style={styles.modalSubtitle}>
                {controller.canRetrySaving
                  ? "放弃保存会尝试撤销本次新授权，不影响其他授权。"
                  : "取消仅终止本次配对请求，不影响已有授权。"}
              </Text>
              <TouchableOpacity
                style={styles.btnSecondary}
                disabled={controller.isSubmittingCode}
                accessibilityRole="button"
                accessibilityHint={controller.canRetrySaving
                  ? "尝试撤销本次新授权，不影响其他授权"
                  : "仅终止本次配对请求，不影响已有授权"}
                onPress={() => controller.leavePairingFlow()}
              >
                <Text style={styles.btnSecondaryText}>{controller.canRetrySaving ? "放弃保存" : "取消配对请求"}</Text>
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>
      {build?.builtAt && (
        <Text selectable style={styles.buildInfo}>
          {`版本 ${config?.version}+${build.revision}\n构建于 ${new Date(build.builtAt).toLocaleString("zh-CN")}`}
        </Text>
      )}
    </ScrollView>
  );
};

const styles = StyleSheet.create({
  buildInfo: {
    marginTop: 20,
    fontSize: 13,
    lineHeight: 20,
    color: "#475569",
  },
  container: {
    flex: 1,
    backgroundColor: "#f8fafc",
  },
  content: {
    padding: 20,
    paddingTop: 40,
  },
  title: {
    fontSize: 26,
    fontWeight: "bold",
    color: "#0f172a",
  },
  subtitle: {
    fontSize: 14,
    color: "#64748b",
    marginBottom: 20,
  },
  errorBanner: {
    backgroundColor: "#fee2e2",
    borderWidth: 1,
    borderColor: "#f87171",
    padding: 12,
    borderRadius: 8,
    marginBottom: 16,
  },
  errorText: {
    color: "#b91c1c",
    fontSize: 14,
  },
  section: {
    backgroundColor: "#ffffff",
    borderRadius: 12,
    padding: 16,
    marginBottom: 20,
    shadowColor: "#000",
    shadowOpacity: 0.05,
    shadowRadius: 5,
    elevation: 2,
  },
  sectionHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    marginBottom: 12,
  },
  sectionTitle: {
    fontSize: 16,
    fontWeight: "600",
    color: "#1e293b",
    marginBottom: 8,
  },
  actionText: {
    color: "#2563eb",
    fontWeight: "600",
  },
  emptyText: {
    color: "#94a3b8",
    fontSize: 14,
    fontStyle: "italic",
    paddingVertical: 8,
  },
  card: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    paddingVertical: 12,
    borderBottomWidth: 1,
    borderBottomColor: "#f1f5f9",
  },
  cardInfo: {
    flex: 1,
    marginRight: 10,
  },
  cardTitle: {
    fontSize: 15,
    fontWeight: "600",
    color: "#0f172a",
  },
  cardSubtitle: {
    fontSize: 13,
    color: "#64748b",
  },
  row: {
    flexDirection: "row",
    alignItems: "center",
  },
  spacingRight: {
    marginRight: 8,
  },
  input: {
    backgroundColor: "#f1f5f9",
    borderRadius: 8,
    padding: 12,
    fontSize: 14,
    color: "#0f172a",
    marginBottom: 12,
  },
  btnPrimary: {
    backgroundColor: "#2563eb",
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: 8,
    alignItems: "center",
  },
  btnPrimaryLarge: {
    backgroundColor: "#2563eb",
    paddingVertical: 12,
    borderRadius: 8,
    alignItems: "center",
    marginTop: 4,
  },
  btnText: {
    color: "#ffffff",
    fontWeight: "600",
    fontSize: 14,
  },
  btnTextLarge: {
    color: "#ffffff",
    fontWeight: "600",
    fontSize: 16,
  },
  btnDanger: {
    backgroundColor: "#fee2e2",
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: 8,
  },
  btnDangerText: {
    color: "#dc2626",
    fontSize: 13,
    fontWeight: "500",
  },
  btnDisabled: {
    backgroundColor: "#94a3b8",
  },
  modalOverlay: {
    flex: 1,
    backgroundColor: "rgba(0,0,0,0.5)",
    justifyContent: "center",
    alignItems: "center",
    padding: 20,
  },
  modalContent: {
    width: "100%",
    maxWidth: 360,
    backgroundColor: "#ffffff",
    borderRadius: 16,
    padding: 24,
    alignItems: "center",
  },
  modalTitle: {
    fontSize: 18,
    fontWeight: "bold",
    color: "#0f172a",
    marginBottom: 8,
  },
  modalSubtitle: {
    fontSize: 13,
    color: "#64748b",
    textAlign: "center",
    marginBottom: 16,
  },
  codeInput: {
    backgroundColor: "#f8fafc",
    borderWidth: 2,
    borderColor: "#2563eb",
    borderRadius: 8,
    width: 140,
    height: 52,
    fontSize: 26,
    fontWeight: "bold",
    textAlign: "center",
    letterSpacing: 8,
    marginBottom: 20,
  },
  modalButtons: {
    flexDirection: "row",
    justifyContent: "space-between",
    width: "100%",
  },
  btnSecondary: {
    paddingHorizontal: 16,
    paddingVertical: 10,
    borderRadius: 8,
  },
  btnSecondaryText: {
    color: "#64748b",
    fontWeight: "600",
  },
  deviceNameSection: {
    marginBottom: 12,
  },
  deviceNameLabel: {
    fontSize: 13,
    color: "#64748b",
    marginBottom: 4,
  },
  deviceNameDisplayRow: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    backgroundColor: "#f1f5f9",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 10,
  },
  deviceNameText: {
    fontSize: 14,
    color: "#0f172a",
    fontWeight: "500",
  },
  btnEditName: {
    paddingHorizontal: 8,
    paddingVertical: 2,
  },
  btnEditNameText: {
    color: "#2563eb",
    fontSize: 13,
    fontWeight: "600",
  },
  deviceNameEditRow: {
    flexDirection: "row",
    alignItems: "center",
    gap: 8,
  },
  deviceNameInput: {
    flex: 1,
    backgroundColor: "#f1f5f9",
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 8,
    fontSize: 14,
    color: "#0f172a",
    borderWidth: 1,
    borderColor: "#2563eb",
  },
  btnSmallPrimary: {
    backgroundColor: "#2563eb",
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: 6,
  },
  btnTextSmall: {
    color: "#ffffff",
    fontSize: 12,
    fontWeight: "600",
  },
  btnSmallSecondary: {
    backgroundColor: "#e2e8f0",
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: 6,
  },
  btnSecondaryTextSmall: {
    color: "#475569",
    fontSize: 12,
    fontWeight: "600",
  },
  codeBoxesContainer: {
    width: "100%",
    alignItems: "center",
    marginVertical: 16,
    position: "relative",
  },
  codeBoxesRow: {
    flexDirection: "row",
    justifyContent: "center",
    gap: 12,
  },
  codeBox: {
    width: 52,
    height: 56,
    borderRadius: 10,
    borderWidth: 2,
    borderColor: "#cbd5e1",
    backgroundColor: "#f8fafc",
    justifyContent: "center",
    alignItems: "center",
  },
  codeBoxFocused: {
    borderColor: "#2563eb",
    backgroundColor: "#ffffff",
  },
  codeBoxFilled: {
    borderColor: "#3b82f6",
    backgroundColor: "#eff6ff",
  },
  codeBoxDigit: {
    fontSize: 26,
    fontWeight: "bold",
    color: "#0f172a",
  },
  hiddenCodeInput: {
    position: "absolute",
    top: 0,
    left: 0,
    right: 0,
    bottom: 0,
    opacity: 0.01,
    color: "transparent",
  },
  submittingRow: {
    flexDirection: "row",
    alignItems: "center",
    gap: 8,
    marginVertical: 8,
  },
  submittingText: {
    fontSize: 13,
    color: "#2563eb",
  },
  modalErrorText: {
    color: "#dc2626",
    fontSize: 13,
    marginVertical: 8,
    textAlign: "center",
  },
  modalCancelContainer: {
    marginTop: 8,
    width: "100%",
    alignItems: "center",
  },
});
