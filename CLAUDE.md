@AGENTS.md

# PocketMic LAN — Claude entry point

Use the shared [repository instructions](AGENTS.md). [INTENT.md](INTENT.md) owns product goals, [the roadmap](docs/plans/roadmap.md) owns sequencing, and [OPERATIONS.md](OPERATIONS.md) owns command discovery, staging and recovery. Read the applicable source and component guidance for the current task.

- Keep this adapter thin. Do not copy or import machine-global conductor files, provider catalogs or Wiki-only policy into the repository. User-level Claude configuration remains separate.
- Work in the main session by default. Any authorized delegate must have bounded ownership and follow its actual harness permissions; a Markdown reference does not create tools, grant permissions or change a delegation budget.
- Treat `/code-review` as an owner-invoked PR workflow, not an automatic command for a local diff. Local source inspection and deterministic verification still belong to ordinary implementation.
- Follow the owner's current computer/browser restrictions. Source-only work does not require launching PocketMic, opening Explorer, or changing the installed app.

This file imports `AGENTS.md` in one direction. Do not add a reverse import from `AGENTS.md` or assume another harness automatically loads Claude-specific syntax. Verify actual instruction loading when that is the task; this adapter alone is not a runtime enforcement claim.
