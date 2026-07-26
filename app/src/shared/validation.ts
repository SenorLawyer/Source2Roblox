import { z } from "zod";

export const appSettingsSchema = z.object({
  outputRoot: z.string().min(1),
  uploadAssets: z.boolean().default(true),
  uploadMeshes: z.boolean().default(false),
  robloxCreatorType: z.enum(["user", "group"]).default("user"),
  robloxCreatorId: z.string().default(""),
  hasRobloxApiKey: z.boolean().default(false),
  publicSettingsImported: z.boolean().default(false),
});

export const conversionJobSchema = z.object({
  id: z.string().regex(/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,127}$/),
  input: z.discriminatedUnion("kind", [
    z.object({ kind: z.literal("map"), mapName: z.string().min(1) }),
    z.object({ kind: z.literal("model"), modelPath: z.string().min(1) }),
    z.object({ kind: z.literal("texture"), texturePath: z.string().min(1) }),
  ]),
  gameDir: z.string().optional(),
  assetProfileId: z.string().optional(),
  assetRoots: z.array(z.string()).default([]),
  outputRoot: z.string().min(1),
  uploadAssets: z.literal(true).default(true),
  uploadMeshes: z.literal(true).default(true),
}).superRefine((job, context) => {
  const textureIsAbsolute = job.input.kind === "texture" && /^[a-zA-Z]:[\\/]/.test(job.input.texturePath);
  if (!textureIsAbsolute && !job.gameDir?.trim()) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: "A Source game folder is required for this conversion mode.",
      path: ["gameDir"],
    });
  }
});
