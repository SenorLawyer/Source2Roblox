import { afterEach, expect, test } from "bun:test";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { promoteStaging } from "./outputPromotion";

const roots: string[] = [];
afterEach(() => roots.splice(0).forEach((root) => rmSync(root, { recursive: true, force: true })));

test("staged output replaces matching files without deleting unrelated exports", () => {
  const root = mkdtempSync(path.join(os.tmpdir(), "s2r-promote-"));
  roots.push(root);
  const stage = path.join(root, "stage");
  const output = path.join(root, "output");
  mkdirSync(path.join(stage, "portal", "maps"), { recursive: true });
  mkdirSync(path.join(output, "portal", "maps"), { recursive: true });
  writeFileSync(path.join(stage, "portal", "maps", "new.rbxl"), "complete");
  writeFileSync(path.join(output, "portal", "maps", "new.rbxl"), "old");
  writeFileSync(path.join(output, "portal", "maps", "unrelated.rbxl"), "keep");

  promoteStaging(stage, output, "run-1");

  expect(readFileSync(path.join(output, "portal", "maps", "new.rbxl"), "utf8")).toBe("complete");
  expect(readFileSync(path.join(output, "portal", "maps", "unrelated.rbxl"), "utf8")).toBe("keep");
  expect(readdirSync(path.join(output, "portal", "maps")).some((name) => name.endsWith(".tmp"))).toBe(false);
  expect(existsSync(stage)).toBe(true);
});
