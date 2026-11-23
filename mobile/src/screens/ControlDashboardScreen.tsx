import React, { useEffect, useState } from "react";
import {
  ActivityIndicator,
  RefreshControl,
  ScrollView,
  StyleSheet,
  Text,
  TouchableOpacity,
  View,
} from "react-native";
import { DeclarativePluginCard } from "../renderer/DeclarativePluginCard";
import type { ControlDashboardController } from "./ControlDashboardController";

export interface ControlDashboardScreenProps {
  controller: ControlDashboardController;
  onOpenDevices?: () => void;
  onDisconnect?: () => void;
}

export const ControlDashboardScreen: React.FC<ControlDashboardScreenProps> = ({
  controller,
  onOpenDevices,
  onDisconnect,
}) => {
  const [, setTick] = useState(0);

  useEffect(() => {
    const unsub = controller.subscribe(() => {
      setTick((t) => t + 1);
    });
    return unsub;
  }, [controller]);

  const handleDisconnect = () => {
    controller.disconnect();
    onDisconnect?.();
  };

  const isConnected = controller.status === "connected";
  const isReconnecting = controller.status === "reconnecting";
  const isTerminated = controller.status === "terminated";

  if (isTerminated) {
    return (
      <ScrollView style={styles.container} contentContainerStyle={styles.content}>
        <View style={styles.terminatedContainer}>
          <Text style={styles.terminatedIcon}>⚠️</Text>
          <Text style={styles.terminatedTitle}>访问授权已失效</Text>
          <Text style={styles.terminatedSubtitle}>
            此设备的访问授权已被电脑端移除或已失效。
          </Text>
          <TouchableOpacity
            style={styles.terminatedBtn}
            onPress={async () => {
              await controller.handleAcknowledgeTerminated();
              onDisconnect?.();
            }}
          >
            <Text style={styles.terminatedBtnText}>返回连接页</Text>
          </TouchableOpacity>
        </View>
      </ScrollView>
    );
  }

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={
        <RefreshControl
          refreshing={controller.isRefreshing}
          onRefresh={() => controller.refreshAll()}
        />
      }
    >
      {/* Top Header */}
      <View style={styles.header}>
        <View style={styles.headerLeft}>
          <Text style={styles.serverName}>{controller.serverDisplayName}</Text>
          <View style={styles.statusBadgeRow}>
            <View
              style={[
                styles.statusDot,
                isConnected
                  ? styles.statusDotConnected
                  : isReconnecting
                  ? styles.statusDotReconnecting
                  : styles.statusDotDisconnected,
              ]}
            />
            <Text style={styles.statusText}>
              {isConnected
                ? "已连接"
                : isReconnecting
                ? "正在重新连接..."
                : "已断开"}
            </Text>
          </View>
        </View>

        <View style={styles.headerRight}>
          <TouchableOpacity
            style={styles.headerBtn}
            onPress={() => controller.refreshAll()}
            disabled={controller.isRefreshing}
          >
            <Text style={styles.headerBtnText}>
              {controller.isRefreshing ? "刷新中" : "刷新"}
            </Text>
          </TouchableOpacity>
          {onOpenDevices && (
            <TouchableOpacity
              style={styles.headerBtn}
              onPress={onOpenDevices}
            >
              <Text style={styles.headerBtnText}>设备</Text>
            </TouchableOpacity>
          )}
          <TouchableOpacity
            style={[styles.headerBtn, styles.headerBtnDanger]}
            onPress={handleDisconnect}
          >
            <Text style={styles.headerBtnDangerText}>断开</Text>
          </TouchableOpacity>
        </View>
      </View>
      {/* Error Banner */}
      {controller.errorMessage ? (
        <View style={styles.errorBanner}>
          <Text style={styles.errorText}>{controller.errorMessage}</Text>
          <TouchableOpacity
            style={styles.errorDismissBtn}
            onPress={() => controller.setErrorMessage(null)}
          >
            <Text style={styles.errorDismissText}>关闭</Text>
          </TouchableOpacity>
        </View>
      ) : null}


      {/* Reconnecting Warning */}
      {isReconnecting && (
        <View style={styles.reconnectingBanner}>
          <ActivityIndicator size="small" color="#b45309" />
          <Text style={styles.reconnectingText}>
            与电脑断开连接，后台自动重试中...
          </Text>
        </View>
      )}

      {/* Plugins Dynamic List */}
      {controller.plugins.length === 0 ? (
        <View style={styles.emptyContainer}>
          <Text style={styles.emptyTitle}>暂无可控制的插件</Text>
          <Text style={styles.emptySubtitle}>
            请在 Windows 端 EzWinCommand 桌面管理端启用所需插件，或等待服务端加载就绪。
          </Text>
        </View>
      ) : (
        <View style={styles.pluginList}>
          {controller.plugins.map((plugin) => (
            <DeclarativePluginCard
              key={plugin.id}
              plugin={plugin}
              pluginState={controller.states[plugin.id]}
              executor={(pId, cId, args) => controller.executeCommand(pId, cId, args)}
              baseUrl={controller.hostUrl}
              onError={(msg) => controller.setErrorMessage(msg)}
            />
          ))}
        </View>
      )}
    </ScrollView>
  );
};

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: "#f8fafc",
  },
  content: {
    padding: 16,
    paddingTop: 36,
  },
  header: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    marginBottom: 16,
    backgroundColor: "#ffffff",
    padding: 16,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#e2e8f0",
  },
  headerLeft: {
    flex: 1,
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
    alignItems: "center",
    gap: 8,
  },
  headerBtn: {
    backgroundColor: "#f1f5f9",
    paddingHorizontal: 12,
    paddingVertical: 7,
    borderRadius: 8,
    borderWidth: 1,
    borderColor: "#cbd5e1",
  },
  headerBtnText: {
    fontSize: 13,
    color: "#334155",
    fontWeight: "600",
  },
  headerBtnDanger: {
    backgroundColor: "#fee2e2",
    borderColor: "#fca5a5",
  },
  headerBtnDangerText: {
    fontSize: 13,
    color: "#dc2626",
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
  },
  errorText: {
    flex: 1,
    color: "#b91c1c",
    fontSize: 13,
    marginRight: 8,
  },
  errorDismissBtn: {
    paddingHorizontal: 8,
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
  terminatedIcon: {
    fontSize: 48,
    marginBottom: 16,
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
    marginBottom: 24,
  },
  terminatedBtn: {
    backgroundColor: "#2563eb",
    paddingHorizontal: 24,
    paddingVertical: 12,
    borderRadius: 8,
  },
  terminatedBtnText: {
    color: "#ffffff",
    fontSize: 15,
    fontWeight: "600",
  },
  pluginList: {
    gap: 4,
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
    fontSize: 13,
    color: "#94a3b8",
    textAlign: "center",
    lineHeight: 18,
  },
});
