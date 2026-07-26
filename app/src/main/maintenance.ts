import { app } from "electron";
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { spawn } from "node:child_process";
import { getUserDataPath } from "./paths";
import { redactDiagnosticText } from "./redaction";

export async function exportDiagnostics(runId: string, destination: string): Promise<string> {
  if (!/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,127}$/.test(runId)) throw new Error("Invalid run identifier.");
  const runDir = getUserDataPath("runs", runId);
  if (!existsSync(runDir)) throw new Error(`Run ${runId} was not found.`);

  const source = getUserDataPath("diagnostics", runId);
  rmSync(source, { recursive: true, force: true });
  mkdirSync(source, { recursive: true });

  for (const name of ["job.json", "events.json"]) {
    const input = path.join(runDir, name);
    if (existsSync(input)) writeFileSync(path.join(source, name), redactDiagnosticText(readFileSync(input, "utf8")), "utf8");
  }

  writeFileSync(path.join(source, "versions.json"), JSON.stringify({
    application: app.getVersion(),
    electron: process.versions.electron,
    node: process.versions.node,
    platform: process.platform,
    architecture: process.arch,
  }, null, 2));

  mkdirSync(path.dirname(destination), { recursive: true });
  rmSync(destination, { force: true });

  await new Promise<void>((resolve, reject) => {
    const child = spawn("powershell", [
      "-NoProfile",
      "-NonInteractive",
      "-Command",
      "Compress-Archive -Path (Join-Path $env:S2R_DIAG_SOURCE '*') -DestinationPath $env:S2R_DIAG_DEST -Force",
    ], {
      windowsHide: true,
      env: { ...process.env, S2R_DIAG_SOURCE: source, S2R_DIAG_DEST: destination },
    });
    child.once("error", reject);
    child.once("close", (code) => code === 0 ? resolve() : reject(new Error(`Diagnostic export failed with code ${code}.`)));
  });

  rmSync(source, { recursive: true, force: true });
  return destination;
}
