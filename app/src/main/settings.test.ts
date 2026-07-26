import { afterAll, expect, mock, test } from "bun:test";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";

const root = mkdtempSync(path.join(os.tmpdir(), "s2r-settings-"));
mock.module("electron", () => ({
  app: {
    getPath: (name: string) => name === "documents" ? path.join(root, "Documents") : root,
  },
  safeStorage: {
    isEncryptionAvailable: () => true,
    encryptString: (value: string) => Buffer.from(`encrypted:${value}`, "utf8"),
    decryptString: (value: Buffer) => value.toString("utf8").replace(/^encrypted:/, ""),
  },
}));

afterAll(() => {
  mock.restore();
  rmSync(root, { recursive: true, force: true });
});

test("API keys are encrypted separately and never returned to the renderer", async () => {
  const { getSettings, saveSettings } = await import("./settings");
  const saved = saveSettings({
    outputRoot: path.join(root, "Exports"),
    uploadAssets: true,
    uploadMeshes: false,
    robloxCreatorType: "user",
    robloxCreatorId: "123",
    robloxApiKey: "plain-secret",
    publicSettingsImported: false,
  });

  expect(saved.hasRobloxApiKey).toBe(true);
  expect(saved).not.toHaveProperty("robloxApiKey");
  expect(readFileSync(path.join(root, "settings.json"), "utf8")).not.toContain("plain-secret");
  expect(readFileSync(path.join(root, "credentials.bin"), "utf8")).toContain("encrypted:");
  expect(getSettings()).not.toHaveProperty("robloxApiKey");
});

test("public preferences import once and re-encrypts imported credentials", async () => {
  const publicDir = path.join(root, "Source2Roblox Studio");
  mkdirSync(publicDir, { recursive: true });
  writeFileSync(path.join(publicDir, "settings.json"), JSON.stringify({ settings: {
    uploadMeshes: true,
    robloxCreatorType: "group",
    robloxCreatorId: "987",
    robloxApiKey: "public-plain-key",
  } }));

  const { getRobloxApiKey, importPublicSettings } = await import("./settings");
  const imported = importPublicSettings();
  expect(imported.publicSettingsImported).toBe(true);
  expect(imported.robloxCreatorId).toBe("987");
  expect(getRobloxApiKey()).toBe("public-plain-key");
  expect(readFileSync(path.join(root, "settings.json"), "utf8")).not.toContain("public-plain-key");

  writeFileSync(path.join(publicDir, "settings.json"), JSON.stringify({ settings: { robloxCreatorId: "changed" } }));
  expect(importPublicSettings().robloxCreatorId).toBe("987");
});
