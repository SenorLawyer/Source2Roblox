# Source2Roblox

Source2Roblox converts supported Source Engine maps, models, and textures into Roblox-ready files.

For maps with custom materials, select the Source game and use **Add folder** under **Extra material folders** to include every additional material directory. Folders can point to a mod root, a `materials` directory, or a nested material folder. They are scanned in the order shown and take priority over the selected game's files.

## Development

Requirements:

- Windows 10 or newer on x64.
- Bun 1.3.14.
- .NET 8 SDK for converter development.

```powershell
bun install
bun run converter:build
bun run dev
```

Run validation before opening a pull request:

```powershell
bun test
bun run typecheck
bun run converter:test
bun run build
```

Create the Windows installer:

```powershell
bun run package
```

The installer is written to `release/`.

## Legal

Only convert and upload content you have permission to use. Do not commit proprietary Source game assets; automated tests use generated fixtures.
