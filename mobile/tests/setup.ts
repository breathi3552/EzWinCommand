// Vitest setup for mobile test environment
import { vi } from "vitest";

vi.mock("react-native", () => {
  return {
    Platform: {
      OS: "android",
      select: <T>(objs: { android?: T; default?: T }) => objs.android ?? objs.default,
      constants: {
        Manufacturer: "Xiaomi",
        Model: "22041211AC",
        Brand: "Redmi",
      },
    },
    View: "View",
    Text: "Text",
    TextInput: "TextInput",
    TouchableOpacity: "TouchableOpacity",
    Switch: "Switch",
    ActivityIndicator: "ActivityIndicator",
    Image: "Image",
    Modal: "Modal",
    PanResponder: {
      create: (config: unknown) => ({
        panHandlers: {},
        _config: config,
      }),
    },
    StyleSheet: {
      create: <T extends Record<string, unknown>>(styles: T): T => styles,
      flatten: <T>(style: T): T => style,
    },
    AppState: {
      currentState: "active",
      addEventListener: vi.fn(() => ({ remove: vi.fn() })),
    },
    NativeModules: {},
  };
});

vi.mock("react-native-zeroconf", () => {
  return {
    default: class MockZeroconf {
      scan = vi.fn();
      stop = vi.fn();
      on = vi.fn();
      removeListener = vi.fn();
      removeAllListeners = vi.fn();
    },
  };
});

vi.mock("expo-secure-store", () => {
  const store = new Map<string, string>();
  return {
    getItemAsync: vi.fn(async (key: string) => store.get(key) ?? null),
    setItemAsync: vi.fn(async (key: string, val: string) => {
      store.set(key, val);
    }),
    deleteItemAsync: vi.fn(async (key: string) => {
      store.delete(key);
    }),
  };
});
