export function redactDiagnosticText(value: string): string {
  return value
    .replace(/("?(?:robloxApiKey|apiKey|token|password|secret)"?\s*[:=]\s*")([^"]+)(")/gi, "$1[REDACTED]$3")
    .replace(/x-api-key\s*[:=]\s*[^\s,]+/gi, "x-api-key=[REDACTED]");
}
