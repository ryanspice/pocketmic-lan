# PocketMic LAN operations

Status: current repository procedures, adapted on 2026-10-23 from the owner's AI-Wiki guidance review. Applies to this checkout. It does not activate proposed Wiki policy or modify global agent/tool configuration.

## Document ownership

- [AGENTS.md](AGENTS.md): shared working instructions and preservation/authorization boundaries.
- [CLAUDE.md](CLAUDE.md): one-way Claude adapter importing the shared instructions.
- [INTENT.md](INTENT.md): product outcomes and non-goals; [the roadmap](docs/plans/roadmap.md): current sequencing.
- [Development](docs/development.md): actual build/package commands and tool requirements; [testing](docs/testing.md): checks and acceptance boundaries.
- [Documentation map](docs/README.md): current guides and evidence owners. Release/verification records identify exact candidates; generated inventories and [.thoughts/current.md](.thoughts/current.md) do not supersede those owners.

The code and inspected scripts establish implementation. Plans establish intended work only when accepted for the current scope. External project notes, historical research and proposed governance are reference material until reconciled and accepted here.

## Begin in the actual checkout

Use PowerShell for Windows work. Confirm the working directory, Git status, branch/HEAD and relevant current files before editing. Preserve unfamiliar dirty work and read nested instructions only for affected paths. Record the baseline commit or hashes before instruction/configuration changes; a Git snapshot and durable task-local backup provide recovery without reorganizing the project.

Typical read-only baseline:

```powershell
Get-Location
git status --short
git branch --show-current
git log -1 --oneline
```

Use targeted `rg`/`rg --files` searches. Discover optional commands before declaring them absent or choosing a fallback. Do not scan a whole knowledge vault or install an index/tool merely to complete a bounded repository task.

## Discover tools, then use established commands

Check commands in the current shell and inspect the specific script to be run:

```powershell
Get-Command python,node,dotnet -All -ErrorAction SilentlyContinue |
    Select-Object Name,CommandType,Source
```

Command presence is not execution proof. A `dotnet` runtime without an SDK cannot build; use `--list-sdks` to check a selected launcher. The Windows publisher already discovers a suitable installed SDK. A missing optional helper does not authorize machine-wide PATH changes, new SDK installation, provider reconfiguration or a different account/model.

Follow [development.md](docs/development.md) and the relevant committed script/CI job. Preserve the Android Gradle wrapper, pinned native Opus input, full modern/classic Windows package and platform-specific Apple workflows. Keep the Windows ZIP/install format; a generic preference for source TAR.GZ handoffs does not replace its package contract. Do not hand-invent equivalent build commands or regenerate unrelated assets.

Use the [testing guide](docs/testing.md#choose-checks-by-change) to choose deterministic checks before optional model review. A documentation-only change needs documentation/whitespace checks; it does not require rebuilding, reinstalling or activating the desktop app. Reuse exact unchanged-candidate evidence and disclose its boundary.

## Authored files, generated outputs and private state

Keep authored source, instructions, plans, fixtures and useful redacted evidence in their existing tracked locations. [INTENT.md](INTENT.md) and the roadmap do not hold raw task transcripts or machine inventories.

Generated `release/`, `publish/`, `build-opus/`, platform build directories and downloaded Opus sources are ignored. `release/` also holds retained receipts and rollback material: never clean it wholesale. Use ignored `workspaces/<purpose>/` for temporary isolated work when needed. Inspect dirty state, unique commits, active use and backups before any authorized worktree removal.

Installed application state remains in its documented user locations; see [Windows lifecycle/settings](docs/windows-ui.md#activation-tray-and-settings). Do not move pairing/settings into the checkout or a synced knowledge folder. Raw sessions, model/provider runtime data and credentials stay under their existing authorized runtime owners. Keep them out of tracked documentation, source archives, review packets and logs.

If a task authorizes a settings backup, restrict access and keep its private contents separate from a public/redacted receipt. Compare preservation without printing keys. If a suspected leak is found, report only its location/type and stop before an unapproved exposure, migration or rotation.

## Source-package staging and recovery

Before extracting an external source package, inspect its filename/version, provenance, size/hash, entries, destination boundary, links, collisions and existing source baseline. Reject traversal and unexpected links. Preserve the original package and review the proposed changes before applying them.

PocketMic has no established source `INBOX`/`OUTBOX` contract. Use its existing ignored `workspaces/<purpose>/` staging and a named `release/<purpose>/` receipt/backup directory when needed; do not create another project's folder scheme by inference. Keep reviewed diffs and accepted source hashes. Do not delete transient duplicates unless their preservation and the current task's cleanup authority have been established.

Record exact affected files, before/after hashes where useful, commands actually run, results, unresolved gates and a recovery location. For an install/update, follow the existing installer and preserve settings, exact-process ownership and the previous installation. Instructions/configuration changes should have a reviewable baseline; recovery must preserve any later unrelated edits.

## Side effects and evidence

The current task determines authorized actions. A prior install or source review does not authorize a later push, deployment, account change, post, credential migration or provider switch. Continue work already authorized without adding a duplicate approval loop. For an unapproved sensitive/destructive step, prepare the reviewable result, identify the actual boundary and ask only for the missing authority.

Honour current restrictions on computer/browser use. Do not activate, restart or stop the installed app during repository-only work. Mark any dependent UI/device checks as deferred instead of claiming them from source or unit results.

Report source/build/unit, package, installed execution, visual, physical audio, measured latency and live deployment as distinct evidence. Receiver readiness or packet counts are not audible destination-app acceptance. A configured/imported tool or model entry is not a working route. Redact pairing credentials, private diagnostics and user details in every handoff.

Published tags stay immutable and app version changes belong to candidate preparation. [The release record](docs/releases/0.1.7/release.md) and dated verification records retain acceptance for their exact artifacts, rather than transferring it to later binaries with the same version label.
