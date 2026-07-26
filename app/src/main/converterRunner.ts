import { BrowserWindow } from "electron";
import {
  mkdirSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import path from "node:path";
import { spawn, type ChildProcessWithoutNullStreams } from "node:child_process";
import type { ConversionJob, ConverterEvent, RunResult } from "@shared/contracts";
import { conversionJobSchema } from "@shared/validation";
import { getConverterExePath, getRobloxContentPath, getUserDataPath } from "./paths";
import { addHistoryItem, getRobloxApiKey, getSettings } from "./settings";
import { collectOutputArtifacts, translateConverterEventPaths } from "./outputArtifacts";
import { promoteStaging } from "./outputPromotion";

const activeProcesses = new Map<string, ChildProcessWithoutNullStreams>();
const cancelledJobs = new Set<string>();
let queueTail: Promise<void> = Promise.resolve();

function toCliJob(job: ConversionJob, stagingRoot: string): Record<string, string> {
  const settings = getSettings();
  const cliJob: Record<string, string> = {
    output: stagingRoot,
    assetRoots: job.assetRoots.join("|"),
    robloxCreatorType: settings.robloxCreatorType,
    robloxCreatorId: settings.robloxCreatorId,
  };

  if (job.gameDir?.trim()) cliJob.game = job.gameDir;
  if (job.input.kind === "map") cliJob.map = job.input.mapName;
  if (job.input.kind === "model") cliJob.model = job.input.modelPath;
  if (job.input.kind === "texture") cliJob.vtf = job.input.texturePath;
  cliJob.upload = "true";
  return cliJob;
}

function parseLine(line: string): ConverterEvent {
  const trimmed = line.trim();
  if (trimmed.startsWith("S2R_EVENT ")) {
    try {
      const event = JSON.parse(trimmed.slice("S2R_EVENT ".length)) as ConverterEvent;
      return {
        ...event,
        code: event.code ?? `converter.${event.type}`,
        severity: event.severity ?? (event.type === "error" ? "error" : event.type === "warning" ? "warning" : "info"),
        phase: event.phase ?? (typeof event.data?.phase === "string" ? event.data.phase : undefined),
        recoverable: event.recoverable ?? event.type !== "error",
      };
    } catch {
      return {
        type: "raw",
        code: "converter.raw",
        severity: "info",
        recoverable: true,
        message: trimmed,
        timestamp: new Date().toISOString(),
      };
    }
  }

  return {
    type: "raw",
    code: "converter.raw",
    severity: "info",
    recoverable: true,
    message: trimmed,
    timestamp: new Date().toISOString(),
  };
}

function countResult(events: ConverterEvent[], artifacts: RunResult["artifacts"]): RunResult["counts"] {
  let overlays = 0;
  for (const event of events) {
    if (typeof event.data?.overlays === "number") overlays = Math.max(overlays, event.data.overlays);
  }

  return {
    artifacts: artifacts.length,
    uploads: events.filter((event) => /queued .* with roblox/i.test(event.message)).length,
    overlays,
    warnings: events.filter((event) => event.type === "warning" || event.severity === "warning").length,
    missingAssets: events.filter((event) => /not found|missing asset/i.test(event.message)).length,
  };
}

async function terminateProcessTree(child: ChildProcessWithoutNullStreams): Promise<void> {
  if (!child.pid) return;

  if (process.platform !== "win32") {
    child.kill("SIGTERM");
    return;
  }

  await new Promise<void>((resolve) => {
    const killer = spawn("taskkill", ["/pid", String(child.pid), "/T", "/F"], {
      windowsHide: true,
      stdio: "ignore",
    });
    killer.once("close", () => resolve());
    killer.once("error", () => {
      child.kill();
      resolve();
    });
  });
}

export async function cancelConversion(jobId: string): Promise<boolean> {
  cancelledJobs.add(jobId);
  const child = activeProcesses.get(jobId);
  if (!child) return true;
  await terminateProcessTree(child);
  return true;
}

async function executeConversion(jobInput: ConversionJob, window: BrowserWindow): Promise<RunResult> {
  const job = conversionJobSchema.parse(jobInput);
  const runId = job.id;
  const runDir = getUserDataPath("runs", runId);
  const stagingRoot = path.join(runDir, "staging");
  const jobPath = path.join(runDir, "job.json");
  const events: ConverterEvent[] = [];
  const converterEvents: ConverterEvent[] = [];

  rmSync(stagingRoot, { recursive: true, force: true });
  mkdirSync(stagingRoot, { recursive: true });
  mkdirSync(job.outputRoot, { recursive: true });
  writeFileSync(jobPath, JSON.stringify(toCliJob(job, stagingRoot), null, 2), "utf8");

  const emit = (event: ConverterEvent, fromConverter = false): void => {
    if (fromConverter) converterEvents.push(event);
    const visible = fromConverter
      ? translateConverterEventPaths(event, stagingRoot, job.outputRoot)
      : event;
    events.push(visible);
    window.webContents.send("converter:event", visible);
  };

  if (cancelledJobs.delete(job.id)) {
    rmSync(stagingRoot, { recursive: true, force: true });
    return {
      runId,
      status: "cancelled",
      exitCode: null,
      events,
      artifacts: [],
      counts: countResult(events, []),
    };
  }

  return new Promise((resolve) => {
    const child = spawn(getConverterExePath(), ["-job", jobPath], {
      windowsHide: true,
      cwd: path.dirname(getConverterExePath()),
      env: { ...process.env, S2R_ROBLOX_API_KEY: getRobloxApiKey() },
    });
    activeProcesses.set(job.id, child);

    const handleOutput = (chunk: Buffer): void => {
      for (const line of chunk.toString("utf8").split(/\r?\n/)) {
        if (line.trim()) emit(parseLine(line), true);
      }
    };
    child.stdout.on("data", handleOutput);
    child.stderr.on("data", handleOutput);
    child.on("error", (error) => emit({
      type: "error",
      code: "converter.launch_failed",
      severity: "error",
      recoverable: true,
      message: error.message,
      timestamp: new Date().toISOString(),
    }));

    child.on("close", (exitCode) => {
      activeProcesses.delete(job.id);
      const wasCancelled = cancelledJobs.delete(job.id);
      let status: RunResult["status"] = wasCancelled ? "cancelled" : exitCode === 0 ? "completed" : "failed";
      let artifacts: RunResult["artifacts"] = [];

      if (status === "completed") {
        try {
          promoteStaging(stagingRoot, job.outputRoot, runId);
          promoteStaging(stagingRoot, path.join(getRobloxContentPath(), "source2roblox"), runId);
          artifacts = collectOutputArtifacts(job, converterEvents, stagingRoot, job.outputRoot);
          emit({
            type: "output",
            code: "output.promoted",
            severity: "info",
            recoverable: true,
            message: `Completed export in ${job.outputRoot}`,
            timestamp: new Date().toISOString(),
            data: { path: job.outputRoot },
          });
        } catch (error) {
          status = "failed";
          emit({
            type: "error",
            code: "output.promote_failed",
            severity: "error",
            recoverable: true,
            message: `Conversion succeeded, but output promotion failed: ${error instanceof Error ? error.message : String(error)}`,
            timestamp: new Date().toISOString(),
          });
        }
      }

      rmSync(stagingRoot, { recursive: true, force: true });
      addHistoryItem({
        id: runId,
        createdAt: new Date().toISOString(),
        mode: job.input.kind,
        gameDir: job.gameDir ?? "",
        outputRoot: job.outputRoot,
        status: status === "cancelled" ? "failed" : status,
      });
      writeFileSync(path.join(runDir, "events.json"), JSON.stringify(events, null, 2), "utf8");

      resolve({
        runId,
        status,
        exitCode: status === "cancelled" ? null : exitCode,
        events,
        artifacts,
        counts: countResult(events, artifacts),
      });
    });
  });
}

export function runConversion(job: ConversionJob, window: BrowserWindow): Promise<RunResult> {
  const result = queueTail.then(() => executeConversion(job, window));
  queueTail = result.then(() => undefined, () => undefined);
  return result;
}
