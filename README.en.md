# Oxygen Launcher Core (**No longer updated**; serious bug fixes only. For new features, see OxygenRustCore.)

English | [简体中文](README.md)

Minecraft Java Edition + Bedrock Edition (MCBE) launcher core library (.NET Framework 4.8). The goal is simple: **the client only needs to build the UI and make a few calls into the core**.

Installation, launching, memory allocation, crash diagnosis, mod/shader/resource pack/modpack fetching, instance management, mod preflight checks, automatic Java downloads, and the whole Bedrock download/login/launch chain are all handled by the core, and every result is a structured object that can be serialized to JSON and handed straight to the UI.

User asset protection is also the core's job: file integrity verification and automatic repair, world and game-directory backups (including incremental backups), `servers.dat` server list read/write with batch status queries, and multi-account management with switching.

---

## Features

| Capability | Description |
|---|---|
| Vanilla install | Version manifest parsing, inheritance-chain merging, libraries/natives/assets downloads, BMCLAPI mirror and concurrent chunked downloads |
| Account login | Microsoft device-code OAuth → XBL → XSTS → Minecraft token exchange; remote connect (aka.ms/remoteconnect) paste-back login; offline login; external login (LittleSkin and other standard Yggdrasil services); `refresh_token` encrypted at rest with DPAPI |
| Multi-account | Account list + switch + remove, compatible with the legacy single-account file; `{ active, accounts[] }` layout |
| Loaders | One-click install for Fabric / Quilt / Forge / NeoForge / OptiFine, producing a launchable version |
| Launch | Rule evaluation, argument template substitution, `${...}` placeholders, log config injection, version isolation |
| Automatic memory | Recommends `-Xms/-Xmx` from physical RAM + Java 32/64-bit + game version + mod count |
| Crash diagnosis | Regex rule library over logs/crash reports, returning cause + solutions + log evidence + confidence |
| Launch logs | Live `game-*.log` while running, plus structured `launch-*.json` (command line / Java / memory / exit code / diagnosis), listable, replayable, prunable |
| Content fetching | Modrinth search/details/versions/download, CurseForge search/download |
| Modpacks | `.mrpack` (Modrinth) and `.zip` (CurseForge) unpack-and-install, auto-detecting loader and game version |
| Configuration | `<mc>/Oxygen/config.json`: Java selection, version isolation, download source, memory caps, etc. |
| Network proxy | Auto-read system proxy / off / custom HTTP proxy, applied uniformly to downloader and auth chain |
| Auth relay | Microsoft auth endpoints can be rewritten to a domestic relay (path or query mode) to cope with timeouts |
| Instance model | Each instance has its own directory and config: Java path, JVM args, game args, environment variables, memory, preflight policy, integrity-check switches |
| Instance export/import | The whole instance is packed into a zip (config / mods / config dir / saves / resourcepacks); import never overwrites an existing instance |
| Mod preflight | Scans `mods` before launch, parses Fabric/Quilt/Forge/NeoForge metadata, detects missing dependencies and Mod ID conflicts |
| Mod updates | Advisory only, never forced; looks up ModId on Modrinth matching the current loader + game version and auto-fills missing dependencies into `mods/`; "don't ask again" persists to config |
| Integrity check | Verifies SHA1 of libraries / assets / client jar against the version manifest, re-downloading missing or corrupted files |
| Backup | Pack-and-backup worlds and the whole game directory, with incremental backups, chained restore, delete; restore always renames existing data to `(original).backup{N}`, never overwrites |
| Server list | `servers.dat` (NBT) read/write, add/remove/rename/icon, batch concurrent ping of multiple servers |
| Resumable downloads | Failures keep `.part` / `.partstate`; the next run continues with `Range` from the existing length; chunked mode skips completed chunks across sessions |
| Automatic Java | Parses the official Mojang runtime manifest, downloads the matching component into `runtime/`, verifies after install |
| Bedrock MCBE | Appx package detection (UWP / GDK), core-owned version manifest (remote + local cache + built-in offline manifest + local synthesis), isolated portable builds and standalone instances, loader injection (LeviLamina / BLoader, transactional), device-code account tickets, dual-branch launching with crash log parsing, RakNet server ping |

The core **hardcodes no secrets**: the CurseForge API key is only read from the config file or the `CURSEFORGE_API_KEY` environment variable; Microsoft login only uses the public Azure app `client_id` (see below), there is no client_secret anywhere, and all user tokens are produced at runtime. Apart from `client_id` / third-party API keys / user tokens, manifest and loader URLs are all built into the core, so users never need to fill them in.

---

## 2.3.1 release notes

This release focuses on the **account system**, **user asset protection** and **fine-grained instance / mod management**; everything is additive and breaks no existing interfaces.

- **External login**: standard Yggdrasil (`authenticate` / `refresh` / `validate`), compatible with LittleSkin and other third-party skin sites, returning a unified `MinecraftAccount` (`IsExternal = true`).
- **Multi-account management**: `AccountStore` upgraded from a single account to an account list, with `GetAccounts / SwitchAccount / RemoveAccount / RestoreAccount`; legacy `accounts.json` is migrated automatically.
- **Mod updates are advisory**: a report is printed before launch and files are never replaced automatically; `modUpdatePrompt` / `skipModUpdatePrompt` control prompting and "don't ask again".
- **Automatic missing-dependency fill**: parse the dependency tree → look up the ModId on Modrinth matching the current loader + game version → download into `mods/` → re-run preflight afterwards.
- **Integrity check and repair**: `integrity check|repair`, comparing SHA1 file by file and re-downloading missing/corrupted files; can be enabled per instance.
- **World / game-directory backup**: `<gameDir>/Oxygen/backup/world/<version>/saves.zip` and `.../game/<version>/game.zip`; version settings (version JSON / `instance.json` / global config) can optionally be included.
- **Incremental backup**: each backup records file SHA1 plus a `base` pointing at the previous one, so unchanged files are not re-compressed; restore expands the chain automatically.
- **Restore never overwrites**: world → `WorldA.backup1`; game directory → `<dir>.backup1`; the backup file itself → `saves.backup1.zip`, with increasing indices.
- **Server list**: `servers.dat` read/write (NBT, fully compatible with the in-game list) + batch concurrent ping.
- **Instance export / import**: the instance is packed into a zip (`instance.json` / `mods` / `config` / `saves` / `resourcepacks`); import unpacks into a temporary directory and validates before moving into place, never overwriting an existing instance.
- **Launch logs written to disk**: live `game-*.log` while running, plus a structured `launch-*.json` (full command line, Java, memory, exit code, diagnosis), listable / replayable / prunable.
- **Bedrock server ping**: RakNet UDP connectionless ping returning online players / latency / version / MOTD, alongside the Java TCP ping.
- **Resumable downloads**: failures no longer delete `.part`; the next run (including the next app start) continues with `Range` from the existing length; chunked downloads record completed chunks in `.partstate` and continue across sessions.
- **Cycle detection for missing dependencies**: dependency filling became a multi-round loop — re-scan after every round until no new missing entry appears; already-attempted ModIds are not retried, and mutually-referencing dependencies terminate safely.
- **authlib-injector injection**: when launching an external account the core downloads the injector automatically and injects `-javaagent`, making external login work out of the box.
- **Instance trash**: `instance delete` moves the instance into `<mc>/Oxygen/trash/<id>-<time>` by default, and `instance trash list|restore|empty|purge` lists / restores / empties / purges by age; only `--permanent` truly deletes.
- **Mod enable / disable**: `mod list|enable|disable|enable-all|disable-all`, implemented by renaming `.jar` ↔ `.jar.disabled`, inherently compatible with preflight, memory advice and game loading, with no extra state file.
- **Bedrock multi-account**: the same `{ active, accounts[] }` layout as Java Edition, with `bedrock accounts list|switch|remove|clear`; a legacy single-account file is migrated automatically on first read.
- **Bedrock server list**: persisted to `<bedrock>/servers.json`, with `bedrock servers list|add|remove|rename|ping` and batch RakNet ping of saved servers.
- **Instance rename**: CLI `instance rename <id> <new name>`.
- **Reverse modpack export**: `instance export-mrpack <id>` produces a standard `.mrpack` (`modrinth.index.json` + `overrides/`); mods found on Modrinth are recorded as download URLs only, so the pack can be shared and installed directly.
- **English README**: `README.en.md` mirrors the Chinese document section by section.

---

## 2.1.0 release notes

- **Two independent Bedrock paths**: Store UWP vanilla (activated via Windows App Activation) and GDK / unpacked portable isolated build (runs the exe directly), branched automatically by `BedrockVersion.Kind` — callers never need to decide.
- **Package detection**: `Get-AppxPackage` first, `WindowsApps` scan as fallback, distinguishing legacy UWP from GDK by `TargetDeviceFamily`, returning structured info such as `CanActivate`.
- **Core-owned manifest**: remote manifest (this repo's `bedrock-manifest.json`) → local cache → manifest compiled into the assembly → synthesis from locally installed versions; four-level fallback never throws and works offline.
- **Standalone instances**: an `msixbundle` can be unpacked straight into `<bedrock>/instances/<name>`; multiple instances may share the same version, each with its own `mods/config/logs`, independent of the Store build.
- **Account tickets**: device-code login → Entra → XBL → XSTS → multiplayer certificate chain; refresh_token and XSTS tickets are encrypted with DPAPI at rest, and `EnsureCredentialsAsync` guarantees validity before launch.
- **Loader injection**: transactional LeviLamina / BLoader deployment — verify → backup → install → commit/rollback; `mods/config` are outside the transaction; URLs and lip package identifiers are all built in.
- **New config keys**: `bedrockLipUrl` / `bedrockBLoaderUrl` (overrides; leave empty to use the core defaults).

---

## Build

```powershell
dotnet build src/Oxygen.Cli/Oxygen.Cli.csproj -c Release
```

Outputs:

- `src/Oxygen/bin/Release/net48/Oxygen.dll` — the core library
- `src/Oxygen.Cli/bin/Release/net48/Oxygen.Cli.exe` — the CLI (also usable as a debugging / acceptance tool)

The only dependency is `Newtonsoft.Json`.

---

## Quick start (C#)

```csharp
using Oxygen;

var client = new OxygenClient(new LauncherOptions
{
    MinecraftDirectory = @"D:\Game\.minecraft",
    // JavaExecutable = @"C:\Java\jdk17\bin\javaw.exe", // auto-detected when omitted
});

// 1. Install vanilla
await client.InstallAsync("1.20.1", downloadAssets: true, progress);

// 2. Install a loader (optional)
var versionId = await client.Loaders.InstallAsync(LoaderType.Forge, "1.20.1", "47.2.0", progress);

// 3. Get a memory recommendation (for the settings-page slider)
var mem = client.RecommendMemory(versionId);   // mem.MinMb / mem.MaxMb / mem.JvmArgs / mem.Explanation

// 4. Launch and get a monitorable session
var session = await client.LaunchGameAsync(new LaunchSettings
{
    VersionId = versionId,
    PlayerName = "Steve",
    MinMemoryMb = mem.MinMb,
    MaxMemoryMb = mem.MaxMb,
});

session.OutputReceived += line => Console.WriteLine(line);
var report = await session.ExitTask;          // diagnosed automatically after exit
if (report.Crashed) Console.WriteLine(report.Diagnosis.ToText());
```

### Diagnosis even when launch fails

```csharp
try
{
    await client.LaunchAsync(settings, true, progress);
}
catch (Exception ex)
{
    var diag = client.Explain(ex, settings.VersionId);  // converted into a uniform DiagnosisResult
    Console.WriteLine(diag.ToText());
}
```

---

## Network proxy and auth relay (2.0.0)

Proxies all go through `ProxySettings`; the downloader and the auth chain share the same handler, so "downloads work" implies "login works" too.

```csharp
var options = new LauncherOptions
{
    // Pick one:
    Proxy = ProxySettings.System(),                       // read the system proxy (default)
    // Proxy = ProxySettings.None(),                      // direct connection
    // Proxy = ProxySettings.Custom("http://127.0.0.1:7890"),  // custom, may include credentials

    // Auth relay: rewrite Microsoft/Xbox endpoints to your relay address
    AuthEndpoints = AuthEndpoints.Default().WithRelay("https://relay.example.com", "path"),
};
```

`AuthEndpoints` only substitutes addresses and carries no secrets; the relay service is deployed by the user. The CLI supports it too: `--proxy http://127.0.0.1:7890`, `--relay https://relay.example.com`.

---

## Instance model (2.0.0)

Every instance has its own directory, Java path, JVM/game arguments, environment variables and memory settings, fully independent of each other.

```csharp
var inst = client.Instances.Create("1.20.1 Survival", "1.20.1", loader: "fabric");

inst.Config.JavaPath = @"C:\Java\jdk21\bin\javaw.exe";
inst.Config.JvmArgs = "-XX:+UseG1GC -XX:+ParallelRefProcEnabled";
inst.Config.GameArgs = "--fullscreen";
inst.Config.MaxMemoryMb = 8192;
inst.Config.Environment["JAVA_TOOL_OPTIONS"] = "-Dfile.encoding=UTF-8";
inst.Config.Preflight = "block";      // off / warn / block
inst.Config.IntegrityCheck = true;     // verify SHA1 of libraries/assets/jar before launch
inst.Config.IntegrityRepair = true;    // re-download automatically when verification fails
inst.Config.ModUpdateCheck = true;     // check mod updates before launch (advisory only)
inst.Config.AutoInstallDependencies = true;  // auto-download missing dependencies into mods/
inst.Save();

var session = await client.LaunchInstanceAsync(inst.Id, account);
```

Instance directory layout: `<instances>/<id>/` contains `instance.json`, `mods/`, `config/`, `saves/`, `resourcepacks/`, etc. `client.Instances` exposes `List / Create / Delete / Duplicate / Get`.

The pre-launch sequence of `LaunchInstanceAsync` (each step is independently switchable): integrity check → automatic repair → mod preflight → automatic missing-dependency fill → mod update notice (advisory only).

### Instance export / import (2.3.1)

Export packs the whole instance directory into a zip (skipping the runtime `logs/`), defaulting to `<mc>/Oxygen/exports/<id>-<time>.zip`, and never overwrites a same-named file. Import first unpacks into a temporary `.import-*` directory and validates `instance.json`, moving everything into the instances directory only after it is confirmed valid, so a corrupted package never leaves a half-built instance behind:

```csharp
var exported = client.ExportInstance("1.20.1-survival");           // optional second argument for the zip path
Console.WriteLine(exported.ToText());

var imported = client.ImportInstance(exported.FilePath);           // optional second argument to override the display name
Console.WriteLine(imported.Id + " " + imported.Name);
```

```powershell
Oxygen.Cli instance export 1.20.1-survival
Oxygen.Cli instance export 1.20.1-survival D:\backup\survival.zip
Oxygen.Cli instance import D:\backup\survival.zip MyModpack
```

### Instance trash and rename (2.3.1)

`Delete` **does not destroy data by default**: the whole instance directory is moved to `<mc>/Oxygen/trash/<id>-<timestamp>` and a `trash.json` marker records the original id / name / deletion time. Only an explicit `permanent = true` (CLI `--permanent`) really deletes:

```csharp
client.Instances.Delete("1.20.1-survival");            // move to trash
client.Instances.Delete("1.20.1-survival", true);      // delete permanently

foreach (var e in client.Instances.ListTrash()) Console.WriteLine(e.ToText());

var restored = client.Instances.RestoreFromTrash("1.20.1-survival");  // trash dir name / original id / original name all work
Console.WriteLine(restored.Id + " " + restored.Name);

client.Instances.EmptyTrash();          // empty the whole trash
client.Instances.PurgeTrash(30);        // only purge entries older than 30 days
```

- Restoring when a same-named instance exists appends a suffix to the new id and never overwrites
- The restored id prefers the original id, and the display name in `instance.json` is preserved
- Rename only changes the display name, never the instance directory id: `inst.Rename("Survival")`

```powershell
Oxygen.Cli instance rename 1.20.1-survival Survival
Oxygen.Cli instance delete 1.20.1-survival
Oxygen.Cli instance delete 1.20.1-survival --permanent
Oxygen.Cli instance trash list
Oxygen.Cli instance trash restore 1.20.1-survival
Oxygen.Cli instance trash empty
Oxygen.Cli instance trash purge 30
```

### Export as a standard .mrpack (2.3.1)

`ExportInstanceAsMrpackAsync` turns an instance back into a Modrinth pack that can be uploaded, shared, and installed by any launcher supporting `.mrpack`:

```csharp
var pack = await client.ExportInstanceAsMrpackAsync("1.20.1-survival", @"D:\packs\survival.mrpack");
Console.WriteLine(pack.ToText());
```

What it produces:

- `modrinth.index.json`: `formatVersion` / `game` / `name` / `files[]` / `dependencies` (`minecraft` plus `fabric-loader` / `quilt-loader` / `forge` / `neoforge`)
- `mods/*.jar` are looked up on Modrinth by SHA1; a hit is recorded as `downloads` / `hashes` / `fileSize` only (small and reproducible)
- Unrecognised custom jars plus `config` / `resourcepacks` / `shaderpacks` / `defaultconfigs` go into `overrides/`
- An existing destination file causes an error — never overwritten

Round-trip check: `Oxygen.Cli modpack <file.mrpack> --instance <dir>` mirrors the export logic exactly.

```powershell
Oxygen.Cli instance export-mrpack 1.20.1-survival D:\packs\survival.mrpack
Oxygen.Cli instance export-mrpack 1.20.1-survival --summary "Lightweight survival pack"
```

---

## Mod preflight (2.0.0)

Before launch, the `mods` directory is scanned fully offline, parsing `fabric.mod.json` / `quilt.mod.json` / `mods.toml` / `mcmod.info`, to detect:

- **Missing dependencies**: a dependency on a Mod ID that does not exist in `mods`;
- **ID conflicts**: several files declaring the same Mod ID (usually duplicate installs or mixed versions).

```csharp
var result = client.PreflightMods(settings);   // or ModPreflight.Run(options, modsDir, loader)
if (result.HasErrors) Console.WriteLine(result.ToText());
```

When `LaunchSettings.PreflightMode` is `Block`, errors abort the launch by throwing; `Warn` only reports them.

## Mod enable / disable (2.3.1)

Toggling is purely filename-based, `.jar` ↔ `.jar.disabled`, with no state file, so it stays consistent with game loading, mod preflight and memory advice: a disabled mod is never loaded, and preflight no longer reports its missing dependencies.

```csharp
var mods = client.ListMods("1.20.1-survival");        // ModFileInfo: FileName / Enabled / Size
client.SetModEnabled("1.20.1-survival", "sodium.jar", false);   // → sodium.jar.disabled
client.SetModEnabled("1.20.1-survival", "sodium.jar.disabled", true);

client.SetInstanceModEnabled("1.20.1-survival", false);   // disable all
client.SetInstanceModEnabled("1.20.1-survival", true);    // enable all
```

- Passing an already-disabled name (`xxx.jar.disabled`) also matches, so callers never build the suffix themselves
- A missing target file returns `false` instead of silently creating one
- The directory argument may be an instance id or a plain `mods` directory

```powershell
Oxygen.Cli mod list 1.20.1-survival
Oxygen.Cli mod disable 1.20.1-survival sodium.jar
Oxygen.Cli mod enable 1.20.1-survival sodium.jar
Oxygen.Cli mod disable-all 1.20.1-survival
Oxygen.Cli mod enable-all 1.20.1-survival
```

---

## Automatic Java download (2.0.0)

Hooked into the official Mojang runtime manifest, selecting the component by target major version (e.g. `java-runtime-gamma`), downloading per file, unpacking into `runtime/`, and verifying the installation.

```csharp
var result = await client.Java.EnsureAsync(21, progress);   // reused directly if already present
Console.WriteLine(result.ToText());                          // includes install path and version
```

CLI: `Oxygen.Cli java-download 21`.

---

## Bedrock MCBE (2.0.0 → 2.1.0 full chain)

A chain fully independent of Java Edition, entered via `client.Bedrock`.

```csharp
// 1. Detection: query system Appx packages, distinguishing legacy UWP (Microsoft.MinecraftUWP) from GDK packages
foreach (var pkg in client.Bedrock.DetectPackages())
    Console.WriteLine(pkg.ToText());   // version  Kind(Uwp/Gdk)  package name  install directory

// 2. Version manifest (configurable remote → local cache <bedrock>/manifest.json → synthesis of locally installed versions; works offline)
var manifest = await client.Bedrock.RefreshManifestAsync(progress);

// 3. Isolated portable build: download and unpack, or unpack a local msixbundle into a standalone instance directory (independent of the Store build)
var version = await client.Bedrock.InstallByVersionAsync("1.21.50.07", progress);
var instance = client.Bedrock.ImportPackageToInstance(@"D:\pkg\Minecraft-1.21.50.msixbundle", "Survival");

// Or import an already-installed Store build (registers the path only, copies no files)
var store = client.Bedrock.ImportStore(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_...");

// 4. Account auth: device-code login → Entra → XBL → XSTS → multiplayer certificate chain; tickets cached encrypted and refreshed automatically
var cred = await client.Bedrock.Accounts.LoginAsync(progress);
var valid = await client.Bedrock.Accounts.EnsureCredentialsAsync();   // guarantee a valid ticket before launch

// 5. Loader injection (isolated builds only): LeviLamina (auto-installed via lip) or BLoader, transactional install + rollback on failure
var result = client.Bedrock.DeployLoader(instance,
    new BedrockLoaderOptions { Kind = BedrockLoaderKind.LeviLamina });

// 6. Launch by package kind and monitor; parse logs automatically after exit
var session = client.Bedrock.Launch(instance, new BedrockLaunchSettings { Silent = false });
var diagnosis = await session.ExitTask;
Console.WriteLine(diagnosis.ToText());
```

The two launch branches are chosen automatically by `BedrockVersion.Kind`; callers never re-check:

- **Store UWP build**: the exe is not run directly; it goes through Windows App Activation (`explorer.exe shell:AppsFolder\<AppUserModelId>`), with environment and permissions managed by the Store runtime; mod injection is hard, so `DeployLoader` refuses outright.
- **Isolated GDK / unpacked portable build**: runs the game's main executable directly (after loader deployment it prefers `bedrock_server_mod.exe`).

Crash parsing reads the Store build log directory (`%LOCALAPPDATA%\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe\LocalState\logs`), matching features such as out-of-memory, assertion failure, add-on errors, graphics device and network, and proposes solutions.

### Loader deployment (transactional)

`BedrockLoaderManager.Deploy` flow: verify the directory (must contain `Minecraft.Windows.exe` and be writable) → prepare tooling (`lip.exe` or the BLoader package) → back up the game root files to `<bedrock>/backup/<version-time>` → deploy → commit on success (at most 3 backups per version) → restore the backup and delete newly added files on failure.

Directories such as `mods` / `config` / `resource_packs` are outside the transaction, so user data is never destroyed under any circumstances. Loader tool URLs are built into the core (lip / LeviLamina / BLoader); `bedrockLipUrl` / `bedrockBLoaderUrl` are overrides only; `--no-network` forces offline mode (in which case you must supply `lip.exe` or a local BLoader package).

### Accounts and tickets

`BedrockAccountService` handles device-code login, ticket exchange, caching and refresh:

- `login-device` runs the full device-code flow (client_id comes from `authClientId`; the core ships no credentials);
- refresh_token and XSTS tickets are encrypted with Windows DPAPI (CurrentUser) at rest, under `<bedrock>/auth/`;
- `EnsureCredentialsAsync` tries in-memory cache → silent refresh via refresh_token → unexpired access_token, throwing `reauth_required` when all fail;
- call it once before launch to guarantee a valid account ticket; entitlement checks are done by the game itself — the core never fakes permissions.

### Bedrock multi-account (2.3.1)

Account storage was upgraded from a single account to the same `{ active, accounts[] }` layout as Java Edition, stored at `<bedrock>/auth/accounts.json`; a legacy single-account `account.json` is migrated to the new layout on first read and then removed:

```csharp
foreach (var acc in client.Bedrock.Accounts.LoadAllAccounts())
    Console.WriteLine(acc.ToText());

client.Bedrock.Accounts.SwitchAccount("Steve");   // Gamertag or XUID
client.Bedrock.Accounts.RemoveAccount("Alex");    // removing the active one switches to the next
client.Bedrock.Accounts.LogoutAll();              // clear every account and ticket
```

- Each account's `refresh_token` is encrypted independently with DPAPI (CurrentUser) and the file is marked hidden
- Ticket caches are stored per XUID (`ticket-<xuid>.json`), so switching accounts never mixes tickets
- `SaveAccount` upserts by XUID / Gamertag, so signing in twice never creates duplicates

```powershell
Oxygen.Cli bedrock accounts list
Oxygen.Cli bedrock accounts switch Steve
Oxygen.Cli bedrock accounts remove Alex
Oxygen.Cli bedrock accounts clear
```

### Server status ping (2.3.1)

Bedrock uses the RakNet UDP protocol (Unconnected Ping / Pong), completely different from the Java TCP ping, and the core ships an independent implementation:

```csharp
var one = await client.PingBedrockServerAsync("play.example.com", 19132, timeoutMs: 3000);
Console.WriteLine(one.ToText());     // online / version / players / MOTD / latency

var many = await client.PingBedrockServersAsync(new[] { "a.example.com", "b.example.com:19132" });
foreach (var s in many) Console.WriteLine(s.ToText());
```

- Addresses support `host`, `host:port` and `[IPv6]:port`; the default port is 19132
- Returns `Online`, `Version`, `Players/MaxPlayers`, `Motd` (`MotdLine1` / `MotdLine2`), `LatencyMs`
- An offline server returns `Online = false` with the failure reason and never throws; batch queries run concurrently and preserve input order

```powershell
Oxygen.Cli bedrock ping play.example.com 1.2.3.4:19132
```

### Bedrock server list (2.3.1)

Mirroring Java Edition's `servers.dat` management, Bedrock persists its own JSON list at `<bedrock>/servers.json`, wired straight into the RakNet ping above:

```csharp
var servers = client.Bedrock.Servers;                     // BedrockServerList
servers.Add("Survival", "play.example.com:19132", "Main city");
servers.Rename("Survival", "Main");
servers.Remove("play.example.com:19132");                 // name or address both work
servers.Save();

var results = await client.Bedrock.PingSavedServersAsync(3000);
foreach (var r in results) Console.WriteLine(r.ToText());  // name + online/players/latency/version
```

- Entries carry `Name` / `Address` / `Notes` / `Hidden`; `DisplayName` falls back to the address when the name is blank
- Ports may be omitted (default 19132) and `[IPv6]:port` is supported
- Batch ping runs concurrently while preserving list order, and an offline server never aborts the whole batch

```powershell
Oxygen.Cli bedrock servers list
Oxygen.Cli bedrock servers add play.example.com:19132 Survival
Oxygen.Cli bedrock servers rename Survival Main
Oxygen.Cli bedrock servers remove Main
Oxygen.Cli bedrock servers ping
```

### No Microsoft Store? No problem

The Bedrock Windows client is officially distributed only through the Microsoft Store, with no public download manifest API. The core therefore offers three paths that **all avoid the Store**:

| Method | Usage | Notes |
|---|---|---|
| Local package | `bedrock install-package <file> [version]` / `bedrock import-instance <file> <name>` | Supports `.msix` / `.appx` / `.msixbundle` / `.appxbundle` / `.zip`; bundles pick the sub-package for the current architecture automatically; the version is read from `AppxManifest.xml` first |
| Direct URL | `bedrock install-url <url> [version] [--sha256]` | Downloads into `<bedrock>/cache` first, then unpacks by the rules above |
| Existing install | `bedrock detect` / `bedrock detect-packages` / `bedrock import-store <dir>` | `Get-AppxPackage` first, falling back to a `WindowsApps` directory scan; registers the path without copying files |

Packages can be obtained from `.msixbundle` links scraped off the official Store page, or from packages you legitimately acquired yourself; the core ships no Store signatures and does nothing to bypass licensing.

### Built-in manifest (provided by the core)

Manifests and loader URLs are all provided by the core; **users never need to enter any URL**:

| Source | Provided by | Notes |
|---|---|---|
| Remote manifest | The core (this repo's `bedrock-manifest.json`) | The default URL is compiled into the core and updated with repo releases |
| Built-in manifest | The core (compiled into the assembly) | Used when the remote is unavailable and no cache exists, so known versions can be listed offline |
| Local synthesis | The core | Automatically merges locally installed/imported versions |
| lip / LeviLamina / BLoader | The core (`BedrockManifestDefaults`) | lip downloads automatically; LeviLamina and BLoader install via lip package identifiers |

Resolution order: remote manifest → local cache `<bedrock>/manifest.json` → built-in manifest → locally installed versions, never throwing. The `bedrockManifestUrl` / `bedrockLipUrl` / `bedrockBLoaderUrl` config keys are **overrides only**; leaving them empty uses the core defaults and changes nothing about usability.

When a manifest entry has no download URL, `bedrock install <version>` automatically checks whether a locally installed Store build has the same version and registers it directly; only when that fails too does it suggest `install-url` / `install-package` (that is a fallback, not a prerequisite).

CLI: `Oxygen.Cli bedrock list|install|install-package|install-url|import-instance|detect|detect-packages|manifest-refresh|import-store|installed|deploy-loader|login|login-device|account|logout|launch|crash`.

---

## Login

The core **contains no credentials**. The only thing login needs from outside is the **public Azure app `client_id`** — it is not a password and not a secret, so it is safe to embed in client code or config; all user tokens are obtained via OAuth at runtime, and neither this repo nor the binaries contain any token or secret.

### One-time setup: register an Azure app

1. Open <https://portal.azure.com> → Microsoft Entra ID → App registrations → New registration
2. Choose "Personal Microsoft accounts and accounts in any organizational directory"
3. Note the "Application (client) ID" and put it into `<mc>/Oxygen/config.json`:

```json
{ "authClientId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" }
```

You can also set it via the CLI or a one-off argument:

```powershell
Oxygen.Cli config set authClientId <client_id>
Oxygen.Cli login --client-id <client_id>
```

4. The app only needs to allow the "public client flow" (the device-code flow needs neither client_secret nor a redirect URI)

### Device-code login (recommended: no callback, the program never touches your password)

```csharp
var challenge = await client.StartMicrosoftLoginAsync();
// Show challenge.ToText() in the UI: UserCode (e.g. ABCD-EFGH) + VerificationUri
Console.WriteLine(challenge.ToText());

var account = await client.CompleteMicrosoftLoginAsync(challenge, progress);
// account.Name / Uuid / AccessToken / Xuid / SkinUrl / ExpiresAtUtc
```

The one-call version is `await client.LoginAsync(progress)`; the UI only needs to display the text reported through `progress`.

### Remote connect login (second method: aka.ms/remoteconnect)

No polling, no waiting — after finishing the browser login, paste the contents of the address bar back. Suited to cases where the device-code flow is blocked by the network/proxy, or users prefer web login.

```csharp
var session = client.StartRemoteConnectLogin();   // opens the browser automatically
// session.LandingUri  = https://aka.ms/remoteconnect
// session.AuthorizeUri = authorization URL (the address bar carries code=… after login)
Console.WriteLine(session.ToText());

var account = await client.CompleteRemoteConnectLoginAsync(pastedUrlOrCode);
```

`CompleteRemoteConnectLoginAsync` accepts three paste-back forms and parses all of them:

- A full callback URL `https://login.live.com/oauth20_desktop.srf?code=M.R3_BAY.xxx&lc=1033`
- A parameter fragment only `code=M.R3_BAY.xxx&lc=1033`
- A bare authorization code `M.R3_BAY.xxx`

Command line:

```powershell
Oxygen.Cli login --remote                      # print the URL + open the browser + paste back
Oxygen.Cli login --remote --code "<url>"       # non-interactive
Oxygen.Cli login --remote --no-browser         # print the URL only, do not open the browser
```

Both methods share the same public `client_id`, and after success both go through the same XBL/XSTS/Minecraft token exchange chain, with identical at-rest storage and silent renewal behavior.

### Silent login (no login needed next time)

```csharp
var account = await client.LoginSilentAsync();  // exchange the local refresh_token for a new access_token
account.ApplyTo(settings, versionId);           // fills PlayerName / Uuid / AccessToken automatically
```

When the token is revoked or expired, `AuthException` is thrown; just run the device-code flow again.

### Offline login

```csharp
var account = client.LoginOffline("Steve");  // UUID = MD5("OfflinePlayer:" + name), matching official offline mode
```

### External login (LittleSkin and other Yggdrasil services)

Standard Yggdrasil protocol (`authenticate` / `refresh` / `validate`), compatible with LittleSkin, Blessing Skin and other third-party skin sites. The base URL can be fixed in config or passed per call:

```csharp
var account = await client.LoginExternalAsync(
    username: "Steve",
    password: "••••••",
    baseUrl: "https://littleskin.cn/api/yggdrasil");   // defaults to config's externalAuthBase

// account.IsExternal == true; AccessToken / ClientToken / Uuid are filled
// Later logins to the same site prefer refresh and only re-authenticate on failure
```

Command line:

```powershell
Oxygen.Cli config set externalAuthBase https://littleskin.cn/api/yggdrasil
Oxygen.Cli login --external Steve --password "••••••"
Oxygen.Cli login --external Steve            # password read from the OXYGEN_EXTERNAL_PASSWORD env var
```

External accounts are unified with Microsoft / offline accounts as `MinecraftAccount`, `ApplyTo(settings, versionId)` works the same way, and the launch chain needs no source distinction.

**authlib-injector auto-injection**: when launching an external account the core downloads `authlib-injector.jar` automatically (cached in `<mc>/Oxygen/authlib-injector/`) and appends `-javaagent:<jar>=<auth base>` to the JVM arguments in `BuildPlan`, while prefetching the auth server metadata (`-Dauthlibinjector.yggdrasil.prefetched`). Users never download it manually or write JVM arguments:

```csharp
await client.EnsureAuthlibInjectorAsync();     // manual pre-install/update (force: true to refresh)
await client.LaunchGameAsync(settings);        // injected automatically when launching an external account
```

```powershell
Oxygen.Cli authlib                 # download/update the injector and print the injected arguments
Oxygen.Cli authlib --force         # force refresh to the latest version
Oxygen.Cli config set authlibInjectorUrl https://example.com/latest.json   # custom metadata URL
```


### Multi-account management and switching

The account file layout is `{ active, accounts[] }`; a legacy single-account file is migrated automatically on first read.

```csharp
foreach (var acc in client.GetAccounts())          // all saved accounts
    Console.WriteLine(acc.Name + "  " + acc.Uuid);

var current = client.SwitchAccount("Steve");        // switch by name or UUID, returns the current account
client.RemoveAccount("Steve");                      // remove the given account (removing the current one switches to the next)
var restored = client.RestoreAccount();             // restore the last used account
```

Command line:

```powershell
Oxygen.Cli accounts list
Oxygen.Cli accounts switch Steve
Oxygen.Cli accounts remove Steve
```

### Storage and security

- Account file `<mc>/Oxygen/accounts.json`, marked hidden on Windows
- All accounts live in the same file, each `refresh_token` encrypted with **DPAPI (CurrentUser)**; falls back to plaintext when unavailable (the file stays hidden)
- `client.Logout()` deletes the account file and clears `CurrentAccount`
- `client.CurrentAccount` / `client.AccountChanged` for UI binding
- Without `authClientId`, login APIs throw an explicit error instead of failing silently

Command-line acceptance:

```powershell
Oxygen.Cli login                    # device-code flow
Oxygen.Cli login --remote           # remote connect flow (aka.ms/remoteconnect)
Oxygen.Cli login --offline Steve    # offline
Oxygen.Cli login --external Steve --password xxx   # external login (LittleSkin etc.)
Oxygen.Cli login --silent           # silent renewal
Oxygen.Cli whoami [--json]
Oxygen.Cli accounts list            # multi-account
Oxygen.Cli logout
Oxygen.Cli launch 1.20.1 --account  # launch with the saved account
```

---

## Downloads and resumable transfer (2.3.1)

All downloads in [Downloader.cs](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Downloader.cs) (versions, libraries, assets, mods, modpacks, Java, Bedrock packages) share the same resume logic:

- Downloads write to `<target>.part` first, verify SHA1 on success, then rename to the final file;
- On interruption (network loss, app exit, cancellation) **`.part` is kept**; the next download sees existing partial content and appends with `Range: bytes=<existing length>-` instead of restarting;
- The chunked concurrent mode records "completed chunks" in `<target>.partstate`, skipping them across sessions and only fetching the remaining ones;
- Only when the final verification fails (content genuinely corrupted) are `.part` and `.partstate` cleared and the download restarted;
- When the server does not support Range (returns 200 instead of 206) it degrades to a full re-download; the logic never gets stuck.

So large files (resource packs, modpacks, Java runtimes) can continue after network hiccups or app restarts, with no manual temp-file cleanup.

---

## Integrity check and repair (2.3.1)

Beyond install-time verification, there is a remedy for corruption during use: compare SHA1 file by file against the version manifest and re-download anything missing or mismatched.

```csharp
var report = await client.CheckIntegrityAsync("1.20.1", progress);   // check only
if (!report.Ok)
{
    Console.WriteLine(report.ToText());                              // list missing / corrupted files
    report = await client.RepairIntegrityAsync("1.20.1", progress);  // re-download automatically
}
```

Coverage: `libraries/`, `assets/` (index and objects), and the client jar. Can be switched independently per instance and runs automatically before launch:

```csharp
inst.Config.IntegrityCheck = true;   // verify before launch
inst.Config.IntegrityRepair = true;  // repair automatically when verification fails
```

Command line:

```powershell
Oxygen.Cli integrity check 1.20.1
Oxygen.Cli integrity repair 1.20.1
Oxygen.Cli instance set Survival integrity true
Oxygen.Cli instance set Survival integrity-repair true
```

---

## Backup and restore (2.3.1)

### Directory layout

```
<gameDir>/Oxygen/backup/
  world/<version>/saves.zip        # world backup
  world/<version>/saves.backup1.zip
  game/<version>/game.zip          # whole game directory backup
  game/<version>/game.backup1.zip
```

Each backup carries an `oxygen-backup.json` manifest: backup type, version, time, included world/directory names, whether version settings are included, plus **the SHA1 of every file** and `base` (the previous backup).

### Backing up

```csharp
var world = client.BackupWorlds(gameDir, "1.20.1");                    // all worlds
var one   = client.BackupWorlds(gameDir, "1.20.1", new[] { "WorldA" }); // specific worlds
var game  = client.BackupGame(gameDir, "1.20.1", includeVersionSettings: true);
Console.WriteLine(game.ToText());   // backed up game: 1.20.1 → ... (incremental, based on game.backup1.zip, skipped N unchanged files)
```

When `includeVersionSettings` is `true`, the version JSON, `instance.json` and global config are packed as well and restored together.

### Incremental

A subsequent backup compares file hashes against the previous one (the whole chain), **re-compressing no unchanged files**, writing only added/modified files and recording `base` pointing at the previous one. Restore expands the chain automatically, applying the base backup first and then the current one, yielding a result identical to a full backup.

### Restore: never overwrite

| Object | When a same-named item exists |
|---|---|
| World | Rename `WorldA` to `WorldA.backup1` first, then unpack the backup back into `WorldA` |
| Game directory | Rename `<dir>` to `<dir>.backup1` first, then unpack back to the original path |
| Backup file | Rename the old `saves.zip` to `saves.backup1.zip`, and use the original name for the new backup |
| Version settings | Rename an existing target file to `xxx.backupN.json` |

Indices increase automatically (`backup1` → `backup2` → …), never replacing in place. If the original directory is locked by a game process and cannot be renamed, it degrades to unpacking into a `.backupN` directory, still without damaging existing data.

```csharp
var result = client.RestoreWorldBackup(zipPath, gameDir);
Console.WriteLine(result.ToText());   // restored world backup: WorldA → ...\saves
var gameResult = client.RestoreGameBackup(gameZipPath, gameDir);
Console.WriteLine(gameResult.ToText()); // restored game backup: 1.20.1 → ...
```

### Listing and deletion

```csharp
foreach (var b in client.ListBackups(gameDir)) Console.WriteLine(b.ToText());

string reason;
client.DeleteBackup(zipPath, out reason);   // if this backup is the base of another incremental backup, deletion is refused with the reason
```

Command line:

```powershell
Oxygen.Cli backup world 1.20.1
Oxygen.Cli backup world 1.20.1 --world WorldA
Oxygen.Cli backup game 1.20.1 --settings
Oxygen.Cli backup list --version 1.20.1
Oxygen.Cli backup restore "<...>\saves.zip" --version 1.20.1
Oxygen.Cli backup delete "<...>\saves.zip"
```

---

## Server list (2.3.1)

Reads and writes the game's `servers.dat` directly (NBT format, fully compatible with the in-game list), with no need to add servers by hand in-game.

```csharp
var list = client.LoadServers(gameDir);
list.Add("Survival", "mc.example.com:25565", acceptTextures: true);
list.Rename("Survival", "NewName");
list.Remove("mc.example.com");
list.SetIcon("Survival", "data:image/png;base64,...");
list.Save();
Console.WriteLine(list.ToText());
```

Batch status (concurrent, all servers' MOTD / players / latency / icon in one go):

```csharp
var statuses = await client.PingServerListAsync(gameDir);          // ping every server in servers.dat
var custom   = await client.PingServersAsync(new[] { "a.com", "b.com:25566" });
foreach (var s in statuses) Console.WriteLine(s.ToText());          // online / offline / players / latency
```

Command line:

```powershell
Oxygen.Cli server list --version 1.20.1
Oxygen.Cli server add Survival mc.example.com:25565 --version 1.20.1
Oxygen.Cli server rename Survival NewName --version 1.20.1
Oxygen.Cli server remove Survival --version 1.20.1
Oxygen.Cli server ping --version 1.20.1
```

---

## Mod updates and dependency filling (2.3.1)

### Advisory only, never forced

Before launch the `mods` directory is scanned, each ModId is looked up on Modrinth matching the current loader and game version, and an "updates available" report is printed; **no file is ever replaced automatically**.

```csharp
var report = await client.CheckModUpdatesAsync(modsDir, "fabric", "1.20.1", progress);
Console.WriteLine(report.ToText());
```

Whether to prompt is controlled by config, and "don't ask again" persists:

```csharp
client.SetModUpdatePrompt(enabled: true, skip: false);   // ask before every launch
client.SetModUpdatePrompt(enabled: false, skip: true);   // don't ask again
```

Config keys: `modUpdatePrompt` (`true` / `false` / empty = default prompt), `skipModUpdatePrompt` (`true` = don't ask again).

### Automatic missing-dependency fill

When preflight finds missing dependencies, the core looks up versions on Modrinth **matching the current loader and game version** by ModId, downloads them into `mods/`, and re-runs preflight afterwards.

**Cycle detection (2.3.1)**: a newly downloaded dependency may itself miss dependencies, so filling became a multi-round loop — after every round the `mods` directory is re-scanned and newly appearing gaps are merged into the next round; already-attempted ModIds are not downloaded again, and it stops after at most 6 rounds (mutually-referencing and circular dependencies never loop forever). The result includes the download records of every round and the final remaining gaps:

```csharp
inst.Config.AutoInstallDependencies = true;   // instance-level switch
var result = await client.InstallMissingModDependenciesAsync(modsDir, "fabric", "1.20.1", progress);
Console.WriteLine(result.ToText());           // includes rounds and the list still unresolved at the end
```

Command line:

```powershell
Oxygen.Cli mod-update check 1.20.1 --loader fabric
Oxygen.Cli mod-update install-deps 1.20.1 --loader fabric
Oxygen.Cli mod-update check --instance Survival
Oxygen.Cli instance set Survival auto-deps true
Oxygen.Cli config set skipModUpdatePrompt true
```

---

## Automatic memory allocation

`MemoryAdvisor` considers:

- Total and available physical memory (Windows `GlobalMemoryStatusEx` / Linux `/proc/meminfo`)
- Java bitness (a 32-bit heap is capped around 1G; only 64-bit is unrestricted)
- The Java major version required by the game version
- The mod count (the more mods, the higher the allocation)

It returns [MemoryRecommendation](file:///d:/新建文件夹/net48launchercore/src/Oxygen/MemoryAdvisor.cs#L12-L30):

```json
{
  "MinMb": 2048,
  "MaxMb": 6144,
  "TotalPhysicalMb": 16384,
  "AvailablePhysicalMb": 9000,
  "JavaBitness": 64,
  "ModCount": 120,
  "RequiredJava": 17,
  "JvmArgs": "-Xms2048M -Xmx6144M",
  "Explanation": "...",
  "Notes": ["..."]
}
```

With `autoMemory=false` in the config file a conservative cap is used; `minMemoryMb` / `maxMemoryMb` can force-override the automatic result.

---

## Crash diagnosis

[CrashAnalyzer](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Diagnostics/CrashAnalyzer.cs) is based on a regex rule library over log lines, matched by priority, covering:

- Java version mismatch (`UnsupportedClassVersionError`, `requires Java 17`, etc.)
- Out of memory (`OutOfMemoryError`, `Java heap space`, `GC overhead`)
- Mod conflicts (`Duplicate mods`, `Mod file ... is missing`, mixin conflicts)
- Missing dependencies (`Missing or unsupported mandatory dependencies`, `requires ... which is missing`)
- Graphics driver / OpenGL, resource pack errors, corrupted Forge/NeoForge installs, etc.

It returns [DiagnosisResult](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Diagnostics/DiagnosisResult.cs#L8-L46), directly serializable:

```json
{
  "RuleId": "java_mismatch",
  "Category": "java_mismatch",
  "Title": "Java version mismatch",
  "Cause": "The game requires Java 17 but the current version is Java 8",
  "Solutions": ["Install and select Java 17", "Set javaMajor=17 in the config"],
  "Evidence": ["java.lang.UnsupportedClassVersionError: ..."],
  "Confidence": "high",
  "Matched": true,
  "LogPath": "...\\logs\\oxygen-2026-12-02.log",
  "ReportPath": "...\\Oxygen\\reports\\crash-....txt",
  "ShareHint": "When asking for help, please send the game log file (the Oxygen report contains the full log), not just a screenshot of the window — a screenshot cannot locate the problem."
}
```

**When nothing matches**, an actionable troubleshooting path is still produced (`Title` becomes "Unknown cause of crash", but `Cause`, `Solutions` and evidence are still present), and **every result carries `ShareHint`**: asking for help requires sending logs; window screenshots alone are not accepted.

Supporting APIs:

- `client.AnalyzeLastCrash(versionId)` — analyze the `latest.log` / `crash-reports` left by the last run
- `client.ExportLastCrashReport(versionId)` — export a fully shareable diagnostic report, returning the file path
- `client.Explain(ex, versionId)` — convert a pre-launch exception into a uniform diagnosis result

### Launch logs on disk (2.3.1)

Every launch writes two files under `<gameDir>/Oxygen/logs/`:

- `game-<time>.log`: the full output appended live while running (pre-existing capability)
- `launch-<time>.json`: a structured launch record, written with basic info at launch (version, account, Java, memory, JVM arguments) and completed after process exit with the exit code and diagnosis (crash title / solutions)

```csharp
foreach (var r in client.ListLaunchLogs(gameDir, max: 20))
    Console.WriteLine(r.StartedAt + " " + r.VersionId + " exit code " + r.ExitCode + " " + r.DiagnosisTitle);

var record = client.ReadLaunchLog(path);       // deserialize a single record
client.PruneLaunchLogs(gameDir, keep: 50);     // keep only the latest 50, run automatically on exit
```

```powershell
Oxygen.Cli launch-log list 10
Oxygen.Cli launch-log show <json path>
Oxygen.Cli launch-log prune 50
```

---

## Mods / shaders / resource packs / modpacks

[ModrinthClient](file:///d:/新建文件夹/net48launchercore/src/Oxygen/Mods/ModrinthClient.cs) requires no API key.

### Search

```csharp
var hits = await client.Modrinth.SearchAsync(
    query: "sodium",
    projectType: "mod",                        // mod | shader | resourcepack | modpack | datapack
    loaders: new[] { "fabric" },               // fabric/forge/neoforge/quilt/iris/optifine
    gameVersions: new[] { "1.20.1" },
    sortBy: "downloads",                       // relevance | downloads | follows | newest | updated
    offset: 0, limit: 20, ct);
```

Every `ModrinthProject` carries the full display fields: `Title`, `Description` (summary), `VersionRangeShort`, `Loaders`, `IconUrl`, `PublishedText`, `Downloads`.

### Details (everything in one call for the details page)

```csharp
var info = await client.Modrinth.GetProjectInfoAsync("sodium", loader: "fabric", gameVersion: "1.20.1", ct);
// info.Description / info.Body / info.Gallery / info.VersionRange / info.Loaders
// info.PublishedText / info.Versions (version list with loaders and release dates)
Console.WriteLine(info.ToText());
```

### Version range rules

`VersionRanges.Format` produces the three shapes users expect:

| Case | Output |
|---|---|
| Single version only | `1.21.4` |
| Multiple patches in the same series | `1.20.x` |
| Contiguous coverage up to the latest release | `1.16.3+` |
| Non-contiguous across series | `1.16.3-26.3` |

Snapshots (`-pre1` / `-rc-2`) are filtered out and never pollute the range text.

### Loader normalization

`LoaderNames` unifies aliases and casing, displaying as `Fabric` / `Forge` / `NeoForge` / `Quilt` / `Iris` / `OptiFine`;
loaders missing from search results (e.g. for modpacks) are filled in automatically through the batch API.

### Download and install

```csharp
await client.Modrinth.InstallAsync("sodium", "fabric", "1.20.1", versionId: null, progress, ct);
```

The target directory is derived from `project_type`: `mods` / `shaderpacks` / `resourcepacks` / `modpacks` / `datapacks`, with sha1 verification after download.

### Modpacks

```csharp
var pack = await client.Modpacks.InstallAsync(@"D:\pack.mrpack", @"D:\instances\mypack", progress, ct);
// pack.Name / pack.MinecraftVersion / pack.Loader / pack.LoaderVersion / pack.InstanceDir
```

---

## Configuration

Path: `<mc>/Oxygen/config.json`

| Key | Description |
|---|---|
| `downloadSource` | `official` / `bmclapi` (default) / `custom` |
| `customMirror` | Custom prefix replacement table |
| `versionIsolation` | Version isolation: each version gets its own game directory |
| `javaPath` | Global Java path |
| `javaByVersion` | Per-version Java |
| `javaMajor` | Force a Java major version (8/11/17/21…) |
| `curseForgeApiKey` | Filled in by the user; the core hardcodes nothing |
| `authClientId` | Azure app client_id for Microsoft login (public identifier; the core hardcodes nothing) |
| `maxDownloadThreads` / `maxParallelDownloads` | Concurrency control |
| `versionManifestUrl` | Version manifest URL |
| `autoMemory` | Whether to compute memory automatically |
| `minMemoryMb` / `maxMemoryMb` | Manual memory caps |
| `proxyMode` | `system` (default) / `none` / `custom` |
| `proxyUrl` / `proxyUsername` / `proxyBypassList` | Custom proxy address, username, bypass list |
| `authRelayBase` / `authRelayMode` | Auth relay base URL and mode (`path` / `query`) |
| `bedrockManifestUrl` / `bedrockDirectory` | Bedrock manifest URL (empty = core default) and install root |
| `bedrockLipUrl` / `bedrockBLoaderUrl` | Loader tool URL overrides (empty = core default) |
| `externalAuthBase` | External login (Yggdrasil) base URL, e.g. `https://littleskin.cn/api/yggdrasil` |
| `modUpdatePrompt` | Whether to prompt about mod updates before launch (empty = prompt) |
| `skipModUpdatePrompt` | `true` = don't ask again about mod updates |
| `autoInstallModDependencies` | Whether to auto-fill missing dependencies (instance-level `autoInstallDependencies` overrides) |

```csharp
client.Config;                 // current config
client.SaveConfig();           // write back
client.ResetConfig();          // restore defaults
```

---

## CLI

```powershell
Oxygen.Cli list-versions release
Oxygen.Cli install 1.20.1
Oxygen.Cli launch 1.20.1-forge-47.2.0 --ram 0 --xms 0 --json
Oxygen.Cli memory 1.20.1
Oxygen.Cli crash 1.20.1 --log D:\...\latest.log
Oxygen.Cli install-loader neoforge 1.20.1 20.4.237
Oxygen.Cli modrinth search sodium --type mod --loader fabric --game 1.20.1 --limit 5
Oxygen.Cli modrinth info sodium
Oxygen.Cli modrinth versions sodium --loader fabric --game 1.20.1
Oxygen.Cli modrinth install sodium --game 1.20.1
Oxygen.Cli curseforge search jei --game 1.20.1
Oxygen.Cli modpack pack.mrpack --instance D:\instances\pack
Oxygen.Cli java 1.20.1
Oxygen.Cli config show

# Added in 2.0.0 / 2.1.0
Oxygen.Cli instance create "Survival" 1.20.1 --loader fabric
Oxygen.Cli instance set Survival jvmargs "-XX:+UseG1GC"
Oxygen.Cli instance launch Survival
Oxygen.Cli preflight Survival
Oxygen.Cli java-download 21
Oxygen.Cli bedrock list
Oxygen.Cli bedrock install 1.21.50.07
Oxygen.Cli bedrock import-store "C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.50.0_x64__8wekyb3d8bbwe"
Oxygen.Cli bedrock launch 1.21.50.07
Oxygen.Cli bedrock detect-packages
Oxygen.Cli bedrock manifest-refresh
Oxygen.Cli bedrock import-instance "D:\pkg\Minecraft-1.21.50.msixbundle" "Survival"
Oxygen.Cli bedrock login-device
Oxygen.Cli bedrock deploy-loader Survival --loader levi
Oxygen.Cli proxy

# Added in 2.3.1
Oxygen.Cli login --external Steve --password xxx --auth-base https://littleskin.cn/api/yggdrasil
Oxygen.Cli accounts list
Oxygen.Cli accounts switch Steve
Oxygen.Cli accounts remove Steve
Oxygen.Cli integrity check 1.20.1
Oxygen.Cli integrity repair 1.20.1
Oxygen.Cli backup world 1.20.1 --world WorldA
Oxygen.Cli backup game 1.20.1 --settings
Oxygen.Cli backup list --version 1.20.1
Oxygen.Cli backup restore "<...>\Oxygen\backup\world\1.20.1\saves.zip" --version 1.20.1
Oxygen.Cli backup delete "<...>\saves.zip"
Oxygen.Cli server add Survival mc.example.com:25565 --version 1.20.1
Oxygen.Cli server ping --version 1.20.1
Oxygen.Cli mod-update check 1.20.1 --loader fabric
Oxygen.Cli mod-update install-deps 1.20.1 --loader fabric
Oxygen.Cli config set skipModUpdatePrompt true
# Added in 2.3.1 (follow-up)
Oxygen.Cli instance export 1.20.1-survival
Oxygen.Cli instance import D:\backup\survival.zip MyModpack
Oxygen.Cli launch-log list 10
Oxygen.Cli launch-log show "<...>\Oxygen\logs\launch-....json"
Oxygen.Cli launch-log prune 50
Oxygen.Cli bedrock ping play.example.com 1.2.3.4:19132
Oxygen.Cli authlib
Oxygen.Cli config set authlibInjectorUrl https://example.com/latest.json
# Added in 2.3.1 (trash / mod toggle / bedrock accounts & servers / mrpack export)
Oxygen.Cli instance rename 1.20.1-survival Survival
Oxygen.Cli instance delete 1.20.1-survival
Oxygen.Cli instance trash list
Oxygen.Cli instance trash restore 1.20.1-survival
Oxygen.Cli instance trash purge 30
Oxygen.Cli instance export-mrpack 1.20.1-survival D:\packs\survival.mrpack
Oxygen.Cli mod list Survival
Oxygen.Cli mod disable Survival sodium.jar
Oxygen.Cli mod disable-all Survival
Oxygen.Cli bedrock accounts list
Oxygen.Cli bedrock accounts switch Steve
Oxygen.Cli bedrock servers add play.example.com:19132 Survival
Oxygen.Cli bedrock servers ping
```

Common global options: `--dir` (.minecraft directory), `--java`, `--mirror`, `--threads`, `--parallel`, `--isolate`, `--no-config`, `--proxy`, `--relay`.

---

## Directory structure

```
src/Oxygen/
  OxygenClient.cs        Facade: install/launch/memory/diagnostics/content fetching
  LauncherOptions.cs     Options and directory layout (version isolation)
  OxygenConfig.cs        User config read/write and restore defaults
  VersionResolver.cs     Version manifest and inheritance chain
  MinecraftInstaller.cs  libraries / natives / assets
  Downloader.cs          HTTP chunked concurrent downloads + sha1 + resume (.part / .partstate)
  Launcher.cs            Launch plan construction and process start (incl. authlib-injector injection)
  GameSession.cs         Runtime session, live output, exit diagnosis, launch record persistence
  MemoryAdvisor.cs       Automatic memory allocation
  Diagnostics/           Log reading, crash rule library, diagnosis results, launch-*.json launch records
  Loaders/               Fabric/Quilt/Forge/NeoForge/OptiFine
  Mods/                  Modrinth / CurseForge / modpacks / ModPreflight checks / ModToggle / ModpackExporter
  Net/                   Proxy settings (ProxySettings), auth endpoints and relay (AuthEndpoints)
  Instances/             Instance model, manager, export/import, trash
  Java/                  Automatic Java runtime download
  Authentication/        Microsoft / remote connect / offline / external login, multi-account store, authlib-injector
  Integrity/             SHA1 verification and repair of libraries / assets / client jar
  Backup/                World and game-directory backups (incremental, chained restore, never overwrite)
  Servers/               servers.dat (NBT) read/write and batch server ping
  Bedrock/               Package detection/manifest/instances/loaders/multi-account tickets/server list/launch/crash parsing/RakNet ping
src/Oxygen.Cli/          Command-line entry point
```

---

## Runtime directory layout

| Path | Contents |
|---|---|
| `<mc>/Oxygen/instances/<id>/` | Instance directory (`instance.json` / `mods` / `config` / `saves`) |
| `<mc>/Oxygen/exports/` | Instance export zips and `.mrpack` output |
| `<mc>/Oxygen/trash/<id>-<time>/` | Trash entries (with the `trash.json` marker) |
| `<mc>/Oxygen/backup/` | World / game-directory backups |
| `<mc>/Oxygen/logs/` | `game-*.log` and `launch-*.json` |
| `<mc>/Oxygen/reports/` | Crash diagnosis reports |
| `<bedrock>/auth/accounts.json` | Bedrock multi-account store (`{ active, accounts[] }`) |
| `<bedrock>/auth/ticket-<xuid>.json` | Per-account ticket cache |
| `<bedrock>/servers.json` | Bedrock server list |

---

## Notes

- This project provides launcher core capabilities: both account login (Microsoft device code / remote connect / offline) and externally supplied `LaunchSettings` are supported.
- Downloaded content comes from third parties such as Mojang, Modrinth and CurseForge; please comply with their respective terms of service.
- Not affiliated with Mojang / Microsoft in any way.

## License

[MIT](LICENSE.md)
