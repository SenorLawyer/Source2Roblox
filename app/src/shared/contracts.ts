export type ConversionMode = "map" | "model" | "texture";

export type HealthState = "ok" | "warning" | "missing";

export interface GameInfo {
  id: string;
  name: string;
  gameDir: string;
  gameInfoPath: string;
  source: "steam" | "common" | "manual";
  maps: string[];
  iconPath?: string;
  iconUrl?: string;
}

export interface PathSuggestion {
  path: string;
  name: string;
}

export type SetupCheckId = "modManager" | "sourceGame" | "robloxCredentials";

export interface SetupCheck {
  id: SetupCheckId;
  label: string;
  state: HealthState;
  detail: string;
  actionUrl?: string;
  canInstall?: boolean;
  installLabel?: string;
}

export interface InstallResult {
  ok: boolean;
  method: "winget" | "browser" | "none";
  message: string;
}

export type ConversionInput =
  | { kind: "map"; mapName: string }
  | { kind: "model"; modelPath: string }
  | { kind: "texture"; texturePath: string };

export interface ConversionJob {
  id: string;
  input: ConversionInput;
  gameDir?: string;
  assetProfileId?: string;
  assetRoots: string[];
  outputRoot: string;
  uploadAssets: boolean;
  uploadMeshes: boolean;
}

export interface ConverterEvent {
  type: "start" | "progress" | "output" | "warning" | "error" | "done" | "raw";
  code?: string;
  severity?: "info" | "warning" | "error";
  phase?: string;
  progress?: { current: number; total: number };
  affectedPath?: string;
  recoverable?: boolean;
  message: string;
  timestamp: string;
  data?: Record<string, unknown>;
}

export interface RunResult {
  runId: string;
  status: "completed" | "failed" | "cancelled";
  exitCode: number | null;
  events: ConverterEvent[];
  artifacts: OutputArtifact[];
  counts: {
    artifacts: number;
    uploads: number;
    overlays: number;
    warnings: number;
    missingAssets: number;
  };
}

export interface OutputArtifact {
  path: string;
  name: string;
  kind: string;
}

export interface OutputHistoryItem {
  id: string;
  createdAt: string;
  mode: ConversionMode;
  gameDir: string;
  outputRoot: string;
  status: "completed" | "failed";
}

export interface AppSettings {
  outputRoot: string;
  uploadAssets: boolean;
  uploadMeshes: boolean;
  robloxCreatorType: "user" | "group";
  robloxCreatorId: string;
  hasRobloxApiKey: boolean;
  publicSettingsImported: boolean;
}

export interface AppSettingsUpdate extends Omit<AppSettings, "hasRobloxApiKey"> {
  robloxApiKey?: string;
}

export interface AssetProfile {
  id: string;
  gameId: string;
  name: string;
  roots: string[];
}

export interface BridgeApi {
  scanGames: () => Promise<GameInfo[]>;
  validateGamePath: (gameDir: string) => Promise<GameInfo | null>;
  getSetupChecks: () => Promise<SetupCheck[]>;
  installRequirement: (id: SetupCheckId) => Promise<InstallResult>;
  getSettings: () => Promise<AppSettings>;
  saveSettings: (settings: AppSettingsUpdate) => Promise<AppSettings>;
  runConversion: (job: ConversionJob) => Promise<RunResult>;
  cancelConversion: (jobId: string) => Promise<boolean>;
  exportDiagnostics: (runId: string) => Promise<string | null>;
  loadAssetProfiles: (gameId: string) => Promise<AssetProfile[]>;
  saveAssetProfile: (profile: AssetProfile) => Promise<AssetProfile>;
  importPublicSettings: () => Promise<AppSettings>;
  onConverterEvent: (handler: (event: ConverterEvent) => void) => () => void;
  openExternal: (url: string) => Promise<void>;
  openPath: (path: string) => Promise<void>;
  revealPath: (path: string) => Promise<void>;
  openInStudio: (path: string) => Promise<void>;
  browseForFolder: (defaultPath?: string) => Promise<string | null>;
  browseForFile: (defaultPath?: string) => Promise<string | null>;
  getPathSuggestions: (query: string) => Promise<PathSuggestion[]>;
}
