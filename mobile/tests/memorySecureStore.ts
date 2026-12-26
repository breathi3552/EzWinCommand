import type { ISecureKeyValueStore } from "../src/storage/sessionStore";

export class InMemorySecureKeyValueStore implements ISecureKeyValueStore {
  private readonly items = new Map<string, string>();

  async getItemAsync(key: string): Promise<string | null> {
    return this.items.get(key) ?? null;
  }

  async setItemAsync(key: string, value: string): Promise<void> {
    this.items.set(key, value);
  }

  async deleteItemAsync(key: string): Promise<void> {
    this.items.delete(key);
  }
}
