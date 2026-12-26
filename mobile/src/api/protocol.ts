import type { UiDescriptor } from "../renderer/uiNodes";

/**
 * EzWinCommand v3 Protocol DTOs
 * Strictly aligned with EzWin.Protocol (.NET)
 */

export interface ServerIdentityResponse {
  serverId: string;
  displayName: string;
  protocolVersion: string;
  port?: number | null;
  addresses?: string[];
}

export interface PairingRequest {
  deviceName: string;
}

export interface PairingRequestResponse {
  pairingId: string;
  deviceName: string;
  status: string;
  expiresAt: string;
}

export interface PairingCompleteRequest {
  pairingId: string;
  serverId: string;
  code: string;
}

export interface PairingCompleteResponse {
  deviceId: string;
  deviceKey: string;
  serverId: string;
  protocolVersion: string;
}

export interface DeviceDto {
  deviceId: string;
  deviceName: string;
  createdAt: string;
  lastSeenAt: string;
  isCurrent: boolean;
}

export interface DeviceListResponse {
  devices: DeviceDto[];
}

export interface UpdateDeviceRequest {
  deviceName: string;
}

export interface CommandCatalogItemDto {
  id: string;
  title: string;
  description?: string | null;
  parametersSchema?: string | null;
  timeoutSeconds: number;
  allowConcurrent: boolean;
}

export interface PluginCatalogItemDto {
  id: string;
  name: string;
  version: string;
  description?: string | null;
  commands: CommandCatalogItemDto[];
  isBundled?: boolean;
  ui?: UiDescriptor | null;
}

export interface CatalogResponse {
  plugins: PluginCatalogItemDto[];
}

export interface StateSnapshotResponse {
  revision: number;
  states: Record<string, any>;
}

export interface StateChangedEvent {
  revision: number;
  pluginId: string;
  state: any;
}

export interface CatalogChangedEvent {
  timestamp: number;
}

export interface CommandExecutionResponse {
  success: boolean;
  message?: string | null;
  data?: any;
  errorCode?: string | null;
}
