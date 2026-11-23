import React, { useEffect, useMemo, useState } from "react";
import { AppState, SafeAreaView, StatusBar, StyleSheet } from "react-native";
import { MdnsDiscoveryClient } from "./src/discovery/mdnsDiscoveryClient";
import { createNativeMdnsScannerAdapter } from "./src/discovery/nativeMdnsAdapter";
import { ConnectionController } from "./src/screens/ConnectionController";
import { ConnectionScreen } from "./src/screens/ConnectionScreen";
import { ControlDashboardController } from "./src/screens/ControlDashboardController";
import { ControlDashboardScreen } from "./src/screens/ControlDashboardScreen";
import { DeviceManagementController } from "./src/screens/DeviceManagementController";
import { DeviceManagementScreen } from "./src/screens/DeviceManagementScreen";
import { ConnectionRepository } from "./src/state/connectionRepository";
import { ExpoSecureKeyValueStore, SessionStore } from "./src/storage/sessionStore";

export interface AppProps {
  sessionStore?: SessionStore;
  connectionRepo?: ConnectionRepository;
  discoveryClient?: MdnsDiscoveryClient;
}

export const App: React.FC<AppProps> = ({
  sessionStore: propSessionStore,
  connectionRepo: propConnectionRepo,
  discoveryClient: propDiscoveryClient,
}) => {
  const sessionStore = useMemo(
    () => propSessionStore ?? new SessionStore(new ExpoSecureKeyValueStore()),
    [propSessionStore]
  );

  const discoveryClient = useMemo(
    () =>
      propDiscoveryClient ??
      new MdnsDiscoveryClient({
        scannerAdapter: createNativeMdnsScannerAdapter(),
      }),
    [propDiscoveryClient]
  );

  const connectionRepo = useMemo(
    () => propConnectionRepo ?? new ConnectionRepository({ sessionStore }),
    [propConnectionRepo, sessionStore]
  );

  const [currentView, setCurrentView] = useState<"connection" | "dashboard" | "devices">(
    "connection"
  );

  // Initialize controllers
  const connController = useMemo(
    () =>
      new ConnectionController({
        connectionRepo,
        discoveryClient,
        sessionStore,
      }),
    [connectionRepo, discoveryClient, sessionStore]
  );

  const dashController = useMemo(
    () => new ControlDashboardController(connectionRepo),
    [connectionRepo]
  );

  const deviceController = useMemo(
    () => new DeviceManagementController(connectionRepo),
    [connectionRepo]
  );

  useEffect(() => {
    // App foreground / background lifecycle handling (APP-15)
    // Only transition to backgrounded when AppState is explicitly "background",
    // avoiding spurious disconnects on transient "inactive" events (e.g. system volume HUD, notification tray, permission dialogs).
    const appStateSub = AppState.addEventListener("change", (nextState) => {
      const isBg = nextState === "background";
      connectionRepo.setBackgrounded(isBg);
    });

    // Attempt restoring active session on launch
    connectionRepo.restoreActiveSession();

    const unsub = connectionRepo.subscribe((state) => {
      if (state.status === "connected" || state.status === "reconnecting") {
        setCurrentView((prev) => (prev === "devices" ? "devices" : "dashboard"));
      } else if (state.status === "terminated") {
        // Retain on dashboard view to render terminated explanation view (DEV-14)
        setCurrentView("dashboard");
      } else if (state.status === "idle") {
        setCurrentView("connection");
      }
    });

    return () => {
      appStateSub.remove();
      unsub();
      connController.destroy();
      dashController.destroy();
    };
  }, [connectionRepo, connController, dashController]);

  return (
    <SafeAreaView style={styles.container}>
      <StatusBar barStyle="dark-content" backgroundColor="#f8fafc" />

      {currentView === "connection" && (
        <ConnectionScreen
          controller={connController}
          onConnected={() => setCurrentView("dashboard")}
        />
      )}

      {currentView === "dashboard" && (
        <ControlDashboardScreen
          controller={dashController}
          onOpenDevices={() => setCurrentView("devices")}
          onDisconnect={async () => {
            const currentSession = connectionRepo.getState().session;
            if (connectionRepo.getState().status === "terminated" && currentSession) {
              await sessionStore.removeSession(currentSession.serverId);
            }
            await sessionStore.setActiveServerId(null);
            connectionRepo.disconnect();
            setCurrentView("connection");
          }}
        />
      )}

      {currentView === "devices" && (
        <DeviceManagementScreen
          controller={deviceController}
          onExit={() => setCurrentView("dashboard")}
        />
      )}
    </SafeAreaView>
  );
};

export default App;

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: "#f8fafc",
  },
});
