import { expect, test } from "bun:test";
import { redactDiagnosticText } from "./redaction";

test("diagnostic redaction removes credentials while retaining useful context", () => {
  const redacted = redactDiagnosticText(JSON.stringify({
    robloxApiKey: "top-secret-key",
    outputRoot: "C:/Exports",
    message: "x-api-key=also-secret request failed",
  }));

  expect(redacted).not.toContain("top-secret-key");
  expect(redacted).not.toContain("also-secret");
  expect(redacted).toContain("[REDACTED]");
  expect(redacted).toContain("C:/Exports");
});
