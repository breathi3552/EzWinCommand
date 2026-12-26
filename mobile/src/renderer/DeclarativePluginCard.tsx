import React, { useState } from "react";
import { StyleSheet, Text, TouchableOpacity, View } from "react-native";
import MaterialIcons from "@expo/vector-icons/MaterialIcons";
import type { PluginCatalogItemDto } from "../api/protocol";
import { DeclarativeElementView } from "./DeclarativeElementView";
import type { UiElementModel } from "./declarativeUiEngine";

export interface DeclarativePluginCardProps {
  plugin: PluginCatalogItemDto;
  model: UiElementModel | null;
}

export const DeclarativePluginCard = React.memo(function DeclarativePluginCard({
  plugin,
  model,
}: DeclarativePluginCardProps) {
  const [showInfo, setShowInfo] = useState(false);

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
        {model ? (
          <DeclarativeElementView model={model} />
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
