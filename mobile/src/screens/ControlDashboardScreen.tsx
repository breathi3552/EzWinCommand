import React, { useCallback, useLayoutEffect, useMemo, useState } from "react";
import {
  ActivityIndicator,
  RefreshControl,
  ScrollView,
  StyleSheet,
  Text,
  TouchableOpacity,
  View,
} from "react-native";
import MaterialIcons from "@expo/vector-icons/MaterialIcons";
import { ResourceHeadersContext } from "../renderer/DeclarativeElementView";
import { DeclarativePluginCard } from "../renderer/DeclarativePluginCard";
import type { ControlDashboardController } from "./ControlDashboardController";

export interface ControlDashboardScreenProps {
  controller: ControlDashboardController;
  onOpenDevices?: () => void;
}

export const ControlDashboardScreen: React.FC<ControlDashboardScreenProps> = ({
  controller,
  onOpenDevices,
}) => {
  const [, setTick] = useState(0);

  useLayoutEffect(() => controller.subscribe(() => setTick((t) => t + 1)), [controller]);
  const executeCommand = useCallback(
    (pluginId: string, commandId: string, args?: unknown) => controller.executeCommand(pluginId, commandId, args),
    [controller]
  );
  const showError = useCallback((message: string) => controller.setErrorMessage(message), [controller]);

  const isConnected = controller.status === "connected";
  const isReconnecting = controller.status === "reconnecting";
  const isTerminated = controller.status === "terminated";
  const canControl = isConnected && !controller.isBackgrounded;
  const deviceKey = canControl ? controller.connectionRepo.getState().session?.deviceKey : undefined;
  const resourceHeaders = useMemo(
    () => deviceKey ? { Authorization: `Bearer ${deviceKey}` } : undefined,
    [deviceKey]
  );
  const canRefresh = canControl && !controller.isRefreshing;
  const isLoading = !controller.hasCatalog && !controller.errorMessage &&
    (controller.status === "connecting" || isReconnecting || controller.isRefreshing);

  if (isTerminated) {
    return (
      <ScrollView style={styles.container} contentContainerStyle={styles.content}>
        <TouchableOpacity
          accessibilityRole="button"
          style={[styles.headerBtn, styles.backButton]}
          onPress={() => controller.handleAcknowledgeTerminated()}
        >
          <Text style={styles.headerBtnText}>返回连接页</Text>
        </TouchableOpacity>
        <View style={styles.terminatedContainer}>
          <Text accessibilityRole="header" style={styles.terminatedTitle}>访问授权已失效</Text>
          <Text accessibilityLiveRegion="polite" style={styles.terminatedSubtitle}>
            {controller.errorMessage}
          </Text>
        </View>
      </ScrollView>
    );
  }

  return (
    <View style={styles.container}>
      {controller.errorMessage && (
        <View style={styles.errorBanner}>
          <Text accessibilityLiveRegion="polite" style={styles.errorText}>{controller.errorMessage}</Text>
          <TouchableOpacity
            accessibilityRole="button"
            accessibilityLabel="关闭错误提示"
            style={styles.errorDismissBtn}
            onPress={() => controller.setErrorMessage(null)}
          >
            <Text style={styles.errorDismissText}>关闭</Text>
          </TouchableOpacity>
        </View>
      )}
      <ScrollView
        keyboardShouldPersistTaps="handled"
        contentContainerStyle={styles.content}
        refreshControl={canControl ? (
          <RefreshControl refreshing={controller.isRefreshing} onRefresh={() => void controller.refreshAll()} />
        ) : undefined}
      >
        <View style={styles.header}>
          <View style={styles.headerActions}>
            <TouchableOpacity
              accessibilityRole="button"
              accessibilityLabel="返回连接页"
              style={styles.headerBtn}
              onPress={() => controller.disconnect()}
            >
              <MaterialIcons name="arrow-back" size={24} color="#334155" />
            </TouchableOpacity>
            <View style={styles.headerRight}>
              <TouchableOpacity
                accessibilityRole="button"
                accessibilityLabel="刷新控制面板"
                accessibilityState={{ disabled: !canRefresh, busy: controller.isRefreshing }}
                style={[styles.headerBtn, !canRefresh && styles.headerBtnDisabled]}
                onPress={() => void controller.refreshAll()}
                disabled={!canRefresh}
              >
                {controller.isRefreshing ? <ActivityIndicator /> : <MaterialIcons name="refresh" size={24} color="#334155" />}
              </TouchableOpacity>
              {onOpenDevices && (
                <TouchableOpacity
                  accessibilityRole="button"
                  accessibilityLabel="管理已配对设备"
                  style={styles.headerBtn}
                  onPress={onOpenDevices}
                >
                  <MaterialIcons name="devices" size={24} color="#334155" />
                </TouchableOpacity>
              )}
            </View>
          </View>
          <Text accessibilityRole="header" style={styles.serverName}>{controller.serverDisplayName}</Text>
          <View style={styles.statusBadgeRow}>
            <View style={[
              styles.statusDot,
              isConnected ? styles.statusDotConnected
                : isReconnecting ? styles.statusDotReconnecting : styles.statusDotDisconnected,
            ]} />
            <Text accessibilityLiveRegion="polite" style={styles.statusText}>
              {isConnected ? "已连接"
                : isReconnecting ? "正在重新连接"
                : controller.status === "connecting" ? "正在连接" : "已断开"}
            </Text>
          </View>
        </View>
        {isReconnecting && (
          <View style={styles.reconnectingBanner}>
            <ActivityIndicator size="small" color="#b45309" />
            <Text style={styles.reconnectingText}>与电脑断开连接，正在自动重试。</Text>
          </View>
        )}
        {isLoading ? (
          <View style={styles.emptyContainer}>
            <ActivityIndicator size="small" />
            <Text accessibilityLiveRegion="polite" style={styles.emptyTitle}>正在加载控制面板…</Text>
          </View>
        ) : !controller.hasCatalog && controller.errorMessage ? (
          <View style={styles.emptyContainer}>
            <Text style={styles.emptyTitle}>未能加载控制面板</Text>
            <Text style={styles.emptySubtitle}>
              {isReconnecting ? "连接恢复后将自动重新加载。" : "请刷新重试，或返回连接页重新连接。"}
            </Text>
          </View>
        ) : controller.plugins.length === 0 ? (
          <View style={styles.emptyContainer}>
            <Text style={styles.emptyTitle}>暂无可控制的插件</Text>
            <Text style={styles.emptySubtitle}>请在电脑端 EzWinCommand 中启用所需插件。</Text>
          </View>
        ) : (
          <ResourceHeadersContext.Provider value={resourceHeaders}>
            {controller.plugins.map((plugin) => (
              <DeclarativePluginCard
                key={`${controller.sessionKey}/${plugin.id}`}
                plugin={plugin}
                pluginState={controller.states[plugin.id]}
                executor={executeCommand}
                baseUrl={controller.hostUrl}
                interactive={canControl}
                onError={showError}
              />
            ))}
          </ResourceHeadersContext.Provider>
        )}
      </ScrollView>
    </View>
  );
};

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: "#f8fafc",
  },
  content: {
    padding: 16,
    paddingTop: 12,
  },
  header: {
    marginBottom: 16,
    gap: 8,
    backgroundColor: "#ffffff",
    padding: 16,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#e2e8f0",
  },
  headerActions: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    flexWrap: "wrap",
    gap: 8,
  },
  backButton: {
    alignSelf: "flex-start",
  },
  serverName: {
    fontSize: 18,
    fontWeight: "bold",
    color: "#0f172a",
  },
  statusBadgeRow: {
    flexDirection: "row",
    alignItems: "center",
    marginTop: 4,
  },
  statusDot: {
    width: 8,
    height: 8,
    borderRadius: 4,
    marginRight: 6,
  },
  statusDotConnected: {
    backgroundColor: "#22c55e",
  },
  statusDotReconnecting: {
    backgroundColor: "#eab308",
  },
  statusDotDisconnected: {
    backgroundColor: "#ef4444",
  },
  statusText: {
    fontSize: 12,
    color: "#64748b",
  },
  headerRight: {
    flexDirection: "row",
    flexWrap: "wrap",
    alignItems: "center",
    gap: 8,
  },
  headerBtn: {
    minWidth: 48,
    minHeight: 48,
    alignItems: "center",
    justifyContent: "center",
  },
  headerBtnDisabled: {
    opacity: 0.55,
  },
  headerBtnText: {
    fontSize: 13,
    color: "#334155",
    fontWeight: "600",
  },
  reconnectingBanner: {
    flexDirection: "row",
    alignItems: "center",
    backgroundColor: "#fef3c7",
    borderWidth: 1,
    borderColor: "#fde68a",
    padding: 10,
    borderRadius: 8,
    marginBottom: 16,
    gap: 8,
  },
  reconnectingText: {
    color: "#92400e",
    fontSize: 13,
  },
  errorBanner: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    backgroundColor: "#fee2e2",
    borderWidth: 1,
    borderColor: "#fca5a5",
    padding: 12,
    borderRadius: 8,
    marginBottom: 16,
    marginHorizontal: 16,
    marginTop: 12,
  },
  errorText: {
    flex: 1,
    color: "#b91c1c",
    fontSize: 13,
    marginRight: 8,
  },
  errorDismissBtn: {
    minHeight: 48,
    justifyContent: "center",
    paddingVertical: 4,
  },
  errorDismissText: {
    color: "#b91c1c",
    fontSize: 13,
    fontWeight: "600",
  },
  terminatedContainer: {
    padding: 32,
    alignItems: "center",
    justifyContent: "center",
    backgroundColor: "#ffffff",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#fca5a5",
    marginTop: 40,
  },
  terminatedTitle: {
    fontSize: 20,
    fontWeight: "bold",
    color: "#b91c1c",
    marginBottom: 8,
  },
  terminatedSubtitle: {
    fontSize: 14,
    color: "#64748b",
    textAlign: "center",
    lineHeight: 20,
  },
  emptyContainer: {
    padding: 32,
    alignItems: "center",
    justifyContent: "center",
    backgroundColor: "#ffffff",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#e2e8f0",
    marginTop: 20,
  },
  emptyTitle: {
    fontSize: 16,
    fontWeight: "bold",
    color: "#334155",
    marginBottom: 8,
  },
  emptySubtitle: {
    color: "#64748b",
    textAlign: "center",
    lineHeight: 18,
  },
});
