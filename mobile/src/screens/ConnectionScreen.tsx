import React, { useEffect, useState } from "react";
import {
  ActivityIndicator,
  Modal,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  TouchableOpacity,
  View,
} from "react-native";
import type { ConnectionController } from "./ConnectionController";

export interface ConnectionScreenProps {
  controller: ConnectionController;
  onConnected?: () => void;
}

export const ConnectionScreen: React.FC<ConnectionScreenProps> = ({
  controller,
  onConnected,
}) => {
  const [, setTick] = useState(0);

  useEffect(() => {
    controller.init();
    const unsub = controller.subscribe(() => {
      setTick((t) => t + 1);
      if (controller.connectionRepo.getState().status === "connected") {
        onConnected?.();
      }
    });

    // Start auto scanning on mount
    controller.startDiscovery();

    return () => {
      unsub();
      controller.destroy();
    };
  }, [controller, onConnected]);

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <Text style={styles.title}>EzWinCommand</Text>
      <Text style={styles.subtitle}>Windows Automation & Remote Control</Text>

      {controller.errorMessage ? (
        <View style={styles.errorBanner}>
          <Text style={styles.errorText}>{controller.errorMessage}</Text>
        </View>
      ) : null}

      {/* Discovered Computers */}
      <View style={styles.section}>
        <View style={styles.sectionHeader}>
          <Text style={styles.sectionTitle}>Discovered on Local Network</Text>
          {controller.isScanning ? (
            <ActivityIndicator size="small" color="#2563eb" />
          ) : (
            <TouchableOpacity onPress={() => controller.startDiscovery()}>
              <Text style={styles.actionText}>Scan</Text>
            </TouchableOpacity>
          )}
        </View>

        {controller.discoveredServers.length === 0 ? (
          <Text style={styles.emptyText}>
            {controller.isScanning
              ? "Scanning for EzWinCommand PCs on LAN..."
              : "No computers found. Try manual connection below."}
          </Text>
        ) : (
          controller.discoveredServers.map((srv) => (
            <View key={srv.serverId} style={styles.card}>
              <View style={styles.cardInfo}>
                <Text style={styles.cardTitle}>{srv.displayName}</Text>
                <Text style={styles.cardSubtitle}>{srv.hostUrl}</Text>
              </View>
              <TouchableOpacity
                style={styles.btnPrimary}
                onPress={() => controller.startPairing(srv.hostUrl)}
                disabled={controller.isLoading}
              >
                <Text style={styles.btnText}>Pair / Connect</Text>
              </TouchableOpacity>
            </View>
          ))
        )}
      </View>

      {/* Saved Computers */}
      {controller.savedSessions.length > 0 ? (
        <View style={styles.section}>
          <Text style={styles.sectionTitle}>Saved Computers</Text>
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
                  <Text style={styles.btnText}>Connect</Text>
                </TouchableOpacity>
                <TouchableOpacity
                  style={styles.btnDanger}
                  onPress={() => controller.deleteSavedSession(session.serverId)}
                >
                  <Text style={styles.btnDangerText}>Forget</Text>
                </TouchableOpacity>
              </View>
            </View>
          ))}
        </View>
      ) : null}

      {/* Manual Connection Section */}
      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Manual Connection</Text>
        <TextInput
          style={styles.input}
          placeholder="PC Address (e.g. 192.168.1.100:8080)"
          value={controller.manualHost}
          onChangeText={(val) => controller.setManualHost(val)}
          autoCapitalize="none"
          keyboardType="url"
        />
        <TextInput
          style={styles.input}
          placeholder="Device Name (e.g. My Phone)"
          value={controller.deviceName}
          onChangeText={(val) => controller.setDeviceName(val)}
        />
        <TouchableOpacity
          style={styles.btnPrimaryLarge}
          onPress={() => controller.startPairing()}
          disabled={controller.isLoading}
        >
          {controller.isLoading ? (
            <ActivityIndicator color="#fff" />
          ) : (
            <Text style={styles.btnTextLarge}>Initiate Pairing</Text>
          )}
        </TouchableOpacity>
      </View>

      {/* 4-Digit Pairing Dialog Modal */}
      <Modal
        visible={controller.isPairingDialogVisible}
        transparent
        animationType="fade"
      >
        <View style={styles.modalOverlay}>
          <View style={styles.modalContent}>
            <Text style={styles.modalTitle}>Enter Pairing Code</Text>
            <Text style={styles.modalSubtitle}>
              Check the 4-digit temporary code displayed on your Windows Desktop:
            </Text>

            <TextInput
              style={styles.codeInput}
              placeholder="0000"
              maxLength={4}
              keyboardType="number-pad"
              value={controller.pairingCode}
              onChangeText={(val) => controller.setPairingCode(val)}
              autoFocus
            />

            <View style={styles.modalButtons}>
              <TouchableOpacity
                style={styles.btnSecondary}
                onPress={() => controller.cancelPairing()}
              >
                <Text style={styles.btnSecondaryText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[
                  styles.btnPrimary,
                  controller.pairingCode.length !== 4 && styles.btnDisabled,
                ]}
                onPress={() => controller.confirmPairing()}
                disabled={controller.pairingCode.length !== 4 || controller.isLoading}
              >
                {controller.isLoading ? (
                  <ActivityIndicator color="#fff" />
                ) : (
                  <Text style={styles.btnText}>Confirm</Text>
                )}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>
    </ScrollView>
  );
};

const styles = StyleSheet.create({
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
});
