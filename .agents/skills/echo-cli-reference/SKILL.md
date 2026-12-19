---
name: echo-cli-reference
description: Keep the Echo command-line reference current when adding, changing, removing or reviewing CLI commands, actions, flags, help, defaults, output, exit codes or launcher behavior in Echo.
---

# Maintain the Echo CLI reference

Update [the single CLI reference](../../../source/engine/Echo.Cli/README.md) in the same change as any user-visible CLI behavior. Keep the root README short and link to the reference. For a review-only request, report discrepancies without editing.

1. Inspect the working tree, including new commands. Check registration in CliServiceCollectionExtensions.cs, parsing in ArgumentParser.cs and CommandApplication.cs, and the affected handler's Usage and execution paths. Check scripts/echo for launcher changes.
2. Reconcile help and implementation. Update the affected syntax, purpose, defaults, allowed values, platform requirements and examples. Cover changes to stdout, stderr, events, exit codes and destructive confirmations where relevant. Remove obsolete forms and check the index links. Preserve unrelated edits.
3. Build with `dotnet build source/engine/Echo.Cli/Echo.Cli.csproj -c Release` before checking help. The launcher can reuse a stale binary. Compare `./scripts/echo --help` and affected command and action help with the reference. Use disposable inputs for behavioral checks. Keep diagnostic files outside the repo.
4. Check the diff and report what you verified. If behavior is unchanged, leave accurate documentation intact.
