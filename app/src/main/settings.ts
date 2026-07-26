import { app, safeStorage } from "electron";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import type {
  AppSettings,
  AppSettingsUpdate,
  AssetProfile,
  OutputHistoryItem,
} from "@shared/contracts";
import { appSettingsSchema } from "@shared/validation";
import {
  getDefaultOutputRoot,
  getLegacyLocalOutputRoot,
  getLegacyRoamingOutputRoot,
  getUserDataPath,
} from "./paths";

interface StoredSettings extends Omit<AppSettings, "hasRobloxApiKey"> {}

interface StoreShape {
  settings: StoredSettings;
  history: OutputHistoryItem[];
  assetProfiles: AssetProfile[];
}

const defaultStore: StoreShape = {
  settings: {
    outputRoot: "",
    uploadAssets: true,
    uploadMeshes: true,
    robloxCreatorType: "user",
    robloxCreatorId: "",
    publicSettingsImported: false,
  },
  history: [],
  assetProfiles: [],
};

function getStorePath(): string {
  return getUserDataPath("settings.json");
}

function getCredentialPath(): string {
  return getUserDataPath("credentials.bin");
}

function readStore(): StoreShape {
  if (!existsSync(getStorePath())) return structuredClone(defaultStore);

  try {
    const parsed = JSON.parse(readFileSync(getStorePath(), "utf8")) as Partial<StoreShape>;
    return {
      settings: { ...defaultStore.settings, ...parsed.settings },
      history: parsed.history ?? [],
      assetProfiles: parsed.assetProfiles ?? [],
    };
  } catch {
    return structuredClone(defaultStore);
  }
}

function writeStore(store: StoreShape): void {
  mkdirSync(getUserDataPath(), { recursive: true });
  writeFileSync(getStorePath(), JSON.stringify(store, null, 2), "utf8");
}

function saveApiKey(apiKey: string): void {
  if (!safeStorage.isEncryptionAvailable()) {
    throw new Error("Windows credential encryption is not available on this system.");
  }

  mkdirSync(getUserDataPath(), { recursive: true });
  writeFileSync(getCredentialPath(), safeStorage.encryptString(apiKey));
}

export function getRobloxApiKey(): string {
  if (!existsSync(getCredentialPath()) || !safeStorage.isEncryptionAvailable()) return "";

  try {
    return safeStorage.decryptString(readFileSync(getCredentialPath()));
  } catch {
    return "";
  }
}

export function getSettings(): AppSettings {
  const saved = readStore().settings;
  const outputRoot =
    !saved.outputRoot ||
    saved.outputRoot === getLegacyRoamingOutputRoot() ||
    saved.outputRoot === getLegacyLocalOutputRoot()
      ? getDefaultOutputRoot()
      : saved.outputRoot;

  mkdirSync(outputRoot, { recursive: true });
  return appSettingsSchema.parse({
    ...saved,
    outputRoot,
    hasRobloxApiKey: getRobloxApiKey().length > 0,
  });
}

export function saveSettings(settings: AppSettingsUpdate): AppSettings {
  const current = getSettings();
  const parsed = appSettingsSchema.parse({
    ...current,
    ...settings,
    hasRobloxApiKey: current.hasRobloxApiKey || Boolean(settings.robloxApiKey?.trim()),
  });

  if (settings.robloxApiKey?.trim()) saveApiKey(settings.robloxApiKey.trim());
  mkdirSync(parsed.outputRoot, { recursive: true });

  const store = readStore();
  writeStore({
    ...store,
    settings: {
      outputRoot: parsed.outputRoot,
      uploadAssets: parsed.uploadAssets,
      uploadMeshes: parsed.uploadMeshes,
      robloxCreatorType: parsed.robloxCreatorType,
      robloxCreatorId: parsed.robloxCreatorId,
      publicSettingsImported: parsed.publicSettingsImported,
    },
  });

  return getSettings();
}

export function importPublicSettings(): AppSettings {
  const current = getSettings();
  if (current.publicSettingsImported) return current;

  const candidates = [
    path.join(app.getPath("appData"), "Source2Roblox Studio", "settings.json"),
    path.join(app.getPath("appData"), "source2roblox-revamp", "settings.json"),
  ];
  const source = candidates.find(existsSync);
  if (!source) return saveSettings({ ...current, publicSettingsImported: true });

  const parsed = JSON.parse(readFileSync(source, "utf8")) as {
    settings?: Partial<AppSettingsUpdate> & { robloxApiKey?: string };
  };
  const imported = parsed.settings ?? {};
  return saveSettings({
    ...current,
    outputRoot: current.outputRoot,
    uploadAssets: imported.uploadAssets ?? current.uploadAssets,
    uploadMeshes: imported.uploadMeshes ?? current.uploadMeshes,
    robloxCreatorType: imported.robloxCreatorType ?? current.robloxCreatorType,
    robloxCreatorId: imported.robloxCreatorId ?? current.robloxCreatorId,
    robloxApiKey: imported.robloxApiKey,
    publicSettingsImported: true,
  });
}

export function getAssetProfiles(gameId: string): AssetProfile[] {
  return readStore().assetProfiles.filter((profile) => profile.gameId === gameId);
}

export function saveAssetProfile(profile: AssetProfile): AssetProfile {
  const store = readStore();
  const index = store.assetProfiles.findIndex((item) => item.id === profile.id);
  if (index >= 0) store.assetProfiles[index] = profile;
  else store.assetProfiles.push(profile);
  writeStore(store);
  return profile;
}

export function getHistory(): OutputHistoryItem[] {
  return readStore().history;
}

export function addHistoryItem(item: OutputHistoryItem): void {
  const store = readStore();
  writeStore({ ...store, history: [item, ...store.history].slice(0, 30) });
}
