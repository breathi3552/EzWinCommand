import { vi } from "vitest";

// Mock react-native globally for headless node environment tests
vi.mock("react-native", () => ({
  View: "View",
  Text: "Text",
  TextInput: "TextInput",
  TouchableOpacity: "TouchableOpacity",
  ScrollView: "ScrollView",
  Modal: "Modal",
  ActivityIndicator: "ActivityIndicator",
  Image: "Image",
  Switch: "Switch",
  StyleSheet: {
    create: (styles: any) => styles,
  },
  Alert: {
    alert: vi.fn(),
  },
}));
