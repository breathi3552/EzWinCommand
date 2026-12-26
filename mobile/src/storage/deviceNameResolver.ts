import { Platform } from "react-native";

const DEFAULT_DEVICE_NAME_FALLBACK = "Android 设备";

/**
 * Resolves a friendly, non-sensitive default device name for pairing (APP-05).
 * Uses public hardware model constants (e.g. Manufacturer + Model / Brand),
 * strictly excluding serial number, Android ID, IMEI, MAC address, device key, etc.
 */
export function resolveDefaultDeviceName(customName?: string | null): string {
  if (customName && customName.trim().length > 0) {
    return customName.trim();
  }

  try {
    const constants = (Platform.constants ?? {}) as Record<string, unknown>;
    const manufacturer =
      typeof constants.Manufacturer === "string"
        ? constants.Manufacturer.trim()
        : typeof constants.Brand === "string"
        ? constants.Brand.trim()
        : "";

    const model = typeof constants.Model === "string" ? constants.Model.trim() : "";

    if (manufacturer && model) {
      if (model.toLowerCase().startsWith(manufacturer.toLowerCase())) {
        return model;
      }
      return `${manufacturer} ${model}`;
    }

    if (model) {
      return model;
    }

    if (manufacturer) {
      return `${manufacturer} 设备`;
    }
  } catch {
    // Fallback if Platform.constants is unavailable
  }

  return DEFAULT_DEVICE_NAME_FALLBACK;
}

/**
 * Validates and updates device name, protecting against empty/whitespace input (APP-05).
 * If newName is blank after trimming, returns the previous valid name unchanged.
 */
export function sanitizeDeviceNameUpdate(
  previousName: string,
  newName: string | null | undefined
): string {
  if (!newName) {
    return previousName;
  }
  const trimmed = newName.trim();
  if (trimmed.length === 0) {
    return previousName;
  }
  return trimmed.slice(0, 64);
}
