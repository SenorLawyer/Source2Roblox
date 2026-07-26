import { cpSync, existsSync, mkdirSync, readdirSync, renameSync, statSync } from "node:fs";
import path from "node:path";

export function promoteStaging(source: string, destination: string, runId: string): void {
  if (!existsSync(source)) return;
  const stats = statSync(source);

  if (stats.isDirectory()) {
    mkdirSync(destination, { recursive: true });
    for (const entry of readdirSync(source, { withFileTypes: true })) {
      promoteStaging(path.join(source, entry.name), path.join(destination, entry.name), runId);
    }
    return;
  }

  mkdirSync(path.dirname(destination), { recursive: true });
  const temporary = `${destination}.s2r-${runId}.tmp`;
  cpSync(source, temporary, { force: true });
  renameSync(temporary, destination);
}
