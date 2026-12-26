import { vi } from "vitest";

vi.mock("react-native", () => {
  return {
    Platform: {
      constants: {
        Manufacturer: "Xiaomi",
        Model: "22041211AC",
        Brand: "Redmi",
      },
    },
  };
});
