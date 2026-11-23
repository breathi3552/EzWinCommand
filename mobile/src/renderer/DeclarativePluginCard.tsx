import React, { useEffect, useMemo, useRef } from "react";
import { StyleSheet, Text, View } from "react-native";
import type { PluginCatalogItemDto } from "../api/protocol";
import { DeclarativeElementView } from "./DeclarativeElementView";
import {
  DeclarativeUiEngine,
  type CommandExecuteHandler,
  type UiElementModel,
} from "./declarativeUiEngine";

export interface DeclarativePluginCardProps {
  plugin: PluginCatalogItemDto;
  pluginState: any;
  executor: CommandExecuteHandler;
  baseUrl: string;
  onError?: (errorMessage: string) => void;
}

export const DeclarativePluginCard: React.FC<DeclarativePluginCardProps> = ({
  plugin,
  pluginState,
  executor,
  baseUrl,
  onError,
}) => {
  const engine = useMemo(() => new DeclarativeUiEngine(), []);

  const rootModel = useMemo<UiElementModel | null>(() => {
    if (!plugin.ui?.root) {
      return null;
    }
    return engine.buildElement(
      plugin.ui.root,
      plugin.id,
      pluginState || {},
      executor,
      baseUrl,
      onError
    );
  }, [plugin.id, plugin.ui?.root, executor, baseUrl, onError, engine]);

  // When state updates, update model
  const prevPluginStateRef = useRef(pluginState);
  useEffect(() => {
    if (rootModel && pluginState !== prevPluginStateRef.current) {
      prevPluginStateRef.current = pluginState;
      rootModel.updateState(pluginState || {});
    }
  }, [rootModel, pluginState]);

  return (
    <View style={styles.cardContainer}>
      <View style={styles.cardHeader}>
        <View style={styles.titleRow}>
          <Text style={styles.pluginName}>{plugin.name || plugin.id}</Text>
          <View style={styles.versionBadge}>
            <Text style={styles.versionText}>v{plugin.version}</Text>
          </View>
        </View>
        {plugin.description ? (
          <Text style={styles.pluginDesc}>{plugin.description}</Text>
        ) : null}
      </View>

      <View style={styles.cardContent}>
        {rootModel ? (
          <DeclarativeElementView model={rootModel} />
        ) : (
          <Text style={styles.noUiText}>此插件未提供界面定义</Text>
        )}
      </View>
    </View>
  );
};

const styles = StyleSheet.create({
  cardContainer: {
    backgroundColor: "#ffffff",
    borderRadius: 14,
    marginBottom: 16,
    borderWidth: 1,
    borderColor: "#e2e8f0",
    shadowColor: "#000",
    shadowOpacity: 0.04,
    shadowRadius: 6,
    shadowOffset: { width: 0, height: 2 },
    elevation: 2,
    overflow: "hidden",
  },
  cardHeader: {
    paddingHorizontal: 16,
    paddingTop: 14,
    paddingBottom: 10,
    borderBottomWidth: 1,
    borderBottomColor: "#f1f5f9",
    backgroundColor: "#fcfdfe",
  },
  titleRow: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
  },
  pluginName: {
    fontSize: 16,
    fontWeight: "700",
    color: "#0f172a",
  },
  versionBadge: {
    backgroundColor: "#f1f5f9",
    paddingHorizontal: 6,
    paddingVertical: 2,
    borderRadius: 6,
  },
  versionText: {
    fontSize: 11,
    color: "#64748b",
    fontWeight: "600",
  },
  pluginDesc: {
    fontSize: 12,
    color: "#64748b",
    marginTop: 4,
  },
  cardContent: {
    padding: 16,
  },
  noUiText: {
    color: "#94a3b8",
    fontSize: 13,
    fontStyle: "italic",
    textAlign: "center",
    paddingVertical: 8,
  },
});
