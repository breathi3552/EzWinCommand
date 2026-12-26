import React, { useEffect, useMemo, useState } from "react";
import { AppState, BackHandler, SafeAreaView, StatusBar, StyleSheet } from "react-native";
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
    () => propConnectionRepo ?? new ConnectionRepository({ sessionStore, discoveryClient }),
    [propConnectionRepo, sessionStore, discoveryClient]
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
    void connController.init();
    const appStateSub = AppState.addEventListener("change", (nextState) => {
      if (nextState === "active" || nextState === "background") {
        void connectionRepo.setBackgrounded(nextState === "background");
      }
    });
    void connectionRepo.setBackgrounded(AppState.currentState === "background");

    let autoScan = false;
    const unsub = connectionRepo.subscribe((state) => {
      const shouldScan = !state.isBackgrounded && (state.status === "idle" || state.status === "reconnecting");
      if (shouldScan !== autoScan) {
        autoScan = shouldScan;
        if (shouldScan) connController.startDiscovery();
        else connController.stopDiscovery();
      }

      if (state.status === "terminated") setCurrentView("dashboard");
      else if (state.status === "connected" || (state.status === "reconnecting" && state.catalog !== null)) {
        setCurrentView((prev) => (prev === "devices" ? prev : "dashboard"));
      } else if (state.status === "idle" || state.status === "pairing" || state.catalog === null) {
        setCurrentView("connection");
      }
    });
    void connectionRepo.restoreActiveSession();

    return () => {
      appStateSub.remove();
      unsub();
      connController.destroy();
      dashController.destroy();
      connectionRepo.destroy();
    };
  }, [connectionRepo, connController, dashController]);

  useEffect(() => {
    const subscription = BackHandler.addEventListener("hardwareBackPress", () => {
      if (currentView === "devices") {
        setCurrentView("dashboard");
      } else if (currentView === "dashboard") {
        connectionRepo.disconnect();
      } else if (connectionRepo.getState().status === "connecting") {
        connectionRepo.disconnect();
      } else {
        return false;
      }
      return true;
    });
    return () => subscription.remove();
  }, [connectionRepo, currentView]);

  return (
    <SafeAreaView style={styles.container}>
      <StatusBar barStyle="dark-content" backgroundColor="#f8fafc" />

      {currentView === "connection" && (
        <ConnectionScreen controller={connController} />
      )}

      {currentView === "dashboard" && (
        <ControlDashboardScreen
          controller={dashController}
          onOpenDevices={() => setCurrentView("devices")}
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
