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
import type { DeviceDto } from "../api/protocol";
import type { DeviceManagementController } from "./DeviceManagementController";

export interface DeviceManagementScreenProps {
  controller: DeviceManagementController;
  onExit?: () => void;
}

export const DeviceManagementScreen: React.FC<DeviceManagementScreenProps> = ({
  controller,
  onExit,
}) => {
  const [, setTick] = useState(0);
  const [renamingDevice, setRenamingDevice] = useState<DeviceDto | null>(null);
  const [renameInput, setRenameInput] = useState("");
  const [revokingDevice, setRevokingDevice] = useState<DeviceDto | null>(null);

  useEffect(() => {
    controller.loadDevices();
    const unsub = controller.subscribe(() => {
      setTick((t) => t + 1);
    });
    return unsub;
  }, [controller]);

  const handleStartRename = (device: DeviceDto) => {
    setRenamingDevice(device);
    setRenameInput(device.deviceName);
  };

  const handleConfirmRename = async () => {
    if (!renamingDevice) return;
    await controller.renameDevice(renamingDevice.deviceId, renameInput);
    setRenamingDevice(null);
  };

  const handleConfirmRevoke = async () => {
    if (!revokingDevice) return;
    const isCurrent = revokingDevice.isCurrent;
    await controller.revokeDevice(revokingDevice.deviceId);
    setRevokingDevice(null);
    if (isCurrent) {
      onExit?.();
    }
  };

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <View style={styles.header}>
        <TouchableOpacity onPress={onExit} style={styles.backButton}>
          <Text style={styles.backButtonText}>← Back</Text>
        </TouchableOpacity>
        <Text style={styles.title}>Paired Devices</Text>
      </View>

      {controller.errorMessage ? (
        <View style={styles.errorBanner}>
          <Text style={styles.errorText}>{controller.errorMessage}</Text>
        </View>
      ) : null}

      {controller.isLoading && controller.devices.length === 0 ? (
        <ActivityIndicator size="large" color="#2563eb" style={styles.loader} />
      ) : (
        <View style={styles.deviceList}>
          {controller.devices.map((device) => (
            <View key={device.deviceId} style={styles.deviceCard}>
              <View style={styles.deviceHeader}>
                <View style={styles.nameRow}>
                  <Text style={styles.deviceName}>{device.deviceName}</Text>
                  {device.isCurrent ? (
                    <View style={styles.currentBadge}>
                      <Text style={styles.currentBadgeText}>This Device</Text>
                    </View>
                  ) : null}
                </View>
                <Text style={styles.deviceId}>ID: {device.deviceId}</Text>
              </View>

              <View style={styles.actionRow}>
                <TouchableOpacity
                  style={styles.btnSecondary}
                  onPress={() => handleStartRename(device)}
                >
                  <Text style={styles.btnSecondaryText}>Rename</Text>
                </TouchableOpacity>

                <TouchableOpacity
                  style={styles.btnDanger}
                  onPress={() => setRevokingDevice(device)}
                >
                  <Text style={styles.btnDangerText}>Revoke</Text>
                </TouchableOpacity>
              </View>
            </View>
          ))}
        </View>
      )}

      {/* Rename Dialog Modal */}
      <Modal visible={renamingDevice !== null} transparent animationType="fade">
        <View style={styles.modalOverlay}>
          <View style={styles.modalContent}>
            <Text style={styles.modalTitle}>Rename Device</Text>
            <TextInput
              style={styles.input}
              value={renameInput}
              onChangeText={setRenameInput}
              autoFocus
            />
            <View style={styles.modalButtons}>
              <TouchableOpacity
                style={styles.btnSecondary}
                onPress={() => setRenamingDevice(null)}
              >
                <Text style={styles.btnSecondaryText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={styles.btnPrimary}
                onPress={handleConfirmRename}
              >
                <Text style={styles.btnPrimaryText}>Save</Text>
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Revoke Confirmation Dialog Modal */}
      <Modal visible={revokingDevice !== null} transparent animationType="fade">
        <View style={styles.modalOverlay}>
          <View style={styles.modalContent}>
            <Text style={styles.modalTitle}>
              {revokingDevice?.isCurrent ? "Revoke This Device?" : "Revoke Device?"}
            </Text>
            <Text style={styles.modalSubtitle}>
              {revokingDevice?.isCurrent
                ? "This will delete the local key, disconnect the session, and return to the connection page."
                : `Are you sure you want to revoke '${revokingDevice?.deviceName}'? It will no longer be able to control this PC.`}
            </Text>
            <View style={styles.modalButtons}>
              <TouchableOpacity
                style={styles.btnSecondary}
                onPress={() => setRevokingDevice(null)}
              >
                <Text style={styles.btnSecondaryText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={styles.btnDangerModal}
                onPress={handleConfirmRevoke}
              >
                <Text style={styles.btnDangerModalText}>Revoke</Text>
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
  header: {
    marginBottom: 20,
  },
  backButton: {
    marginBottom: 8,
  },
  backButtonText: {
    color: "#2563eb",
    fontSize: 16,
    fontWeight: "600",
  },
  title: {
    fontSize: 24,
    fontWeight: "bold",
    color: "#0f172a",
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
  loader: {
    marginTop: 40,
  },
  deviceList: {
    gap: 12,
  },
  deviceCard: {
    backgroundColor: "#ffffff",
    borderRadius: 12,
    padding: 16,
    shadowColor: "#000",
    shadowOpacity: 0.05,
    shadowRadius: 5,
    elevation: 2,
    marginBottom: 12,
  },
  deviceHeader: {
    marginBottom: 12,
  },
  nameRow: {
    flexDirection: "row",
    alignItems: "center",
    marginBottom: 4,
  },
  deviceName: {
    fontSize: 16,
    fontWeight: "600",
    color: "#0f172a",
    marginRight: 8,
  },
  currentBadge: {
    backgroundColor: "#dbeafe",
    borderRadius: 6,
    paddingHorizontal: 8,
    paddingVertical: 2,
  },
  currentBadgeText: {
    color: "#1d4ed8",
    fontSize: 11,
    fontWeight: "600",
  },
  deviceId: {
    fontSize: 12,
    color: "#94a3b8",
  },
  actionRow: {
    flexDirection: "row",
    justifyContent: "flex-end",
    gap: 10,
    borderTopWidth: 1,
    borderTopColor: "#f1f5f9",
    paddingTop: 10,
  },
  btnSecondary: {
    backgroundColor: "#f1f5f9",
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: 8,
  },
  btnSecondaryText: {
    color: "#475569",
    fontWeight: "600",
    fontSize: 13,
  },
  btnDanger: {
    backgroundColor: "#fee2e2",
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: 8,
  },
  btnDangerText: {
    color: "#dc2626",
    fontWeight: "600",
    fontSize: 13,
  },
  input: {
    backgroundColor: "#f1f5f9",
    borderRadius: 8,
    padding: 12,
    fontSize: 15,
    color: "#0f172a",
    width: "100%",
    marginBottom: 16,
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
  modalButtons: {
    flexDirection: "row",
    justifyContent: "space-between",
    width: "100%",
  },
  btnPrimary: {
    backgroundColor: "#2563eb",
    paddingHorizontal: 18,
    paddingVertical: 10,
    borderRadius: 8,
  },
  btnPrimaryText: {
    color: "#ffffff",
    fontWeight: "600",
  },
  btnDangerModal: {
    backgroundColor: "#dc2626",
    paddingHorizontal: 18,
    paddingVertical: 10,
    borderRadius: 8,
  },
  btnDangerModalText: {
    color: "#ffffff",
    fontWeight: "600",
  },
});
