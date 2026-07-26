import { expect, test } from "bun:test";
import { conversionJobSchema } from "./validation";

test("conversion jobs use discriminated inputs and never accept renderer credentials", () => {
  const parsed = conversionJobSchema.parse({
    id: "job-1",
    input: { kind: "map", mapName: "background2" },
    gameDir: "D:/Portal/portal",
    assetRoots: ["D:/custom"],
    outputRoot: "D:/Exports",
    uploadAssets: true,
    uploadMeshes: true,
    robloxApiKey: "must-be-stripped",
  });

  expect(parsed.input).toEqual({ kind: "map", mapName: "background2" });
  expect(parsed).not.toHaveProperty("robloxApiKey");
});

test("relative textures still require a Source game", () => {
  const result = conversionJobSchema.safeParse({
    id: "job-2",
    input: { kind: "texture", texturePath: "materials/test.vtf" },
    assetRoots: [],
    outputRoot: "D:/Exports",
  });

  expect(result.success).toBe(false);
});
