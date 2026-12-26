import React, { useLayoutEffect, useMemo, useState } from "react";
import { StyleSheet, Text, TouchableOpacity, View } from "react-native";
import MaterialIcons from "@expo/vector-icons/MaterialIcons";
import type { PluginCatalogItemDto } from "../api/protocol";
import { DeclarativeElementView } from "./DeclarativeElementView";
import {
  DeclarativeUiEngine,
  type CommandExecuteHandler,
  type UiElementModel,
} from "./declarativeUiEngine";
import type { UiNode } from "./uiNodes";

const engine = new DeclarativeUiEngine();
const emptyState = {};

export interface DeclarativePluginCardProps {
  plugin: PluginCatalogItemDto;
  pluginState: Record<string, unknown> | undefined;
  executor: CommandExecuteHandler;
  baseUrl: string;
  interactive: boolean;
  onError?: (errorMessage: string) => void;
}

export const DeclarativePluginCard = React.memo(function DeclarativePluginCard({
  plugin,
  pluginState,
  executor,
  baseUrl,
  interactive,
  onError,
}: DeclarativePluginCardProps) {
  const [showInfo, setShowInfo] = useState(false);
  const root = plugin.ui?.root;
  const definition = useMemo(() => root && JSON.stringify(root), [root]);
  const rootModel = useMemo<UiElementModel | null>(() => definition
    ? engine.buildElement(JSON.parse(definition) as UiNode, plugin.id, emptyState, executor, baseUrl, onError)
    : null,
  [definition, plugin.id, executor, baseUrl, onError]);

  useLayoutEffect(() => () => rootModel?.setInteractive(false), [rootModel]);
  useLayoutEffect(() => {
    rootModel?.setInteractive(interactive);
    rootModel?.updateState(pluginState ?? emptyState);
  }, [rootModel, pluginState, interactive]);

  return (
    <View style={styles.cardContainer}>
      <View style={styles.cardHeader}>
        <View style={styles.titleRow}>
          <Text accessibilityRole="header" style={styles.pluginName}>{plugin.name || plugin.id}</Text>
          <TouchableOpacity
            accessibilityRole="button"
            accessibilityLabel={`查看${plugin.name || plugin.id}的简介和版本`}
            accessibilityState={{ expanded: showInfo }}
            onPress={() => setShowInfo((open) => !open)}
            hitSlop={12}
          >
            <MaterialIcons name="info-outline" color="#475569" size={21} />
          </TouchableOpacity>
        </View>
        {showInfo && <Text style={styles.pluginDesc}>v{plugin.version}  {plugin.description}</Text>}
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
});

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
    gap: 8,
    justifyContent: "space-between",
  },
  pluginName: {
    flexShrink: 1,
    fontSize: 16,
    fontWeight: "700",
    color: "#0f172a",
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
    color: "#64748b",
    fontSize: 13,
    fontStyle: "italic",
    textAlign: "center",
    paddingVertical: 8,
  },
});
