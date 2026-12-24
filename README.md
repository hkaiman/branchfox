# BranchFox

A lightweight, native Git desktop client for Windows — a fast alternative to SourceTree and other heavy Electron-based Git GUIs.

Built with **.NET 9 WPF + LibGit2Sharp**, using the system **Git CLI** for network/merge/rebase/stash operations so Git Credential Manager, SSH agent, hooks, and filters work out of the box.

<img src="Assets/logo-128.png" width="96" alt="BranchFox logo"/>

## Features

- **Native & light** — single self-contained exe (~61 MB), no Electron/WebView, dark dense UI, custom scrollbars, dark title bar.
- **Recent repositories** — every opened repo is remembered (up to 20, with last-opened time): click the **+** button next to the tab strip (or palette → "Recent Repositories…", or the list on the welcome screen) to re-open any of them in a tab without browsing folders; dialog marks missing folders and lets you remove entries. Saved-tab restore doesn't reorder recents.
- **Multi-repo tabs** — open as many repositories as you want; each tab keeps its own state; tabs and the active tab are restored on restart, can be drag-reordered, middle-click closed, and show an amber dot when the repo has uncommitted changes. Inactive tabs are **suspended** (repo handle and cached lists released, reloaded on activation) to keep multi-tab memory low; saved tabs start suspended and load only when activated.
- **History** — commit graph with swimlane rendering, ref labels, author/SHA/date, commit details (message, parents, click to jump), incremental commit filter (message / author / SHA) and `path:<dir>` search, load more (+400).
- **Changes & diffs** — staged/unstaged lists, stage/unstage one or all; hunk bars showing line range + git function context with Stage/Unstage; gutter line numbers; word-level intra-line highlighting; multi-select lines (Ctrl/Shift-click) → "Stage selected lines"; "Discard hunk" (confirmed); side-by-side diff; hide whitespace; image diff preview; binary-file placeholder; file history; blame; `F7` / `Shift+F7` change navigation.
- **UI** — icons across toolbar, sidebar headers and sync actions; tab strip without a repeated favicon; on smaller screens (work area under 900 logical px) Stashes/Tags/Remotes start collapsed to leave room for branches (still toggleable), on larger screens they start expanded; Fetch/Pull/Push sit at the left of the History header; prominent toast notifications confirm Fetch/Pull/Push success (with ahead/behind state), in-progress and failure; collapsible sidebar sections with counts (Branches/Stashes/Tags/Remotes), branch filter, ahead/behind badges per branch, commit button states the effect ("Commit 2 files to main"), `?` shortcut cheat sheet, tooltips on actions, command palette with fuzzy matching, categories, recent-command ordering, and shortcut hints.
- **SourceTree-style workspace pages** — sidebar **Workspace** nav switches between two dedicated full pages: **History** (commit graph + filter + sync buttons on the left, commit details and diff on the right) and **File Status** (Staged/Unstaged lists + diff above a full-width bottom commit bar with staged summary, Amend / Recent / Undo last commit, message box and large Commit button). File Status nav shows the total changed-file count.
- **Commit workflow** — commit (Ctrl+Enter), amend last commit, undo last local commit (soft reset, disabled when pushed), commit message history, optional GPG commit signing (`Settings → Sign commits with GPG`, uses `git config user.signingkey`; commits go through the Git CLI with `-S`).
- **Remotes & sync** — clone, add/edit remote, fetch, pull (`--ff-only`), push (sets upstream on first push), remote-tracking branches, ahead/behind indicator, cancelable operations.
- **Git hosting providers** — Bitbucket Cloud, GitHub and GitLab: connect with an API/personal access token (stored in Windows Credential Manager), browse/filter repositories, clone, or add as a remote.
- **Pull requests** — Tools → Pull Requests… (or palette): lists open PRs/MRs for the current origin repo on GitHub, GitLab or Bitbucket Cloud (number, title, author, source → target, updated, draft badge), Refresh, Open in Browser. GitHub/GitLab work without a token for public repos; Bitbucket needs a connected token.
- **Branching** — create, checkout, rename, delete (merged warning), merge, rebase, cherry-pick, revert, set/clear upstream, conflict workflow with an in-progress operation banner (Continue / Abort) and a built-in conflict resolver (ours/theirs/both/editable result, stages the file), interactive rebase from a commit (pick / reword / squash / fixup / drop / reorder), worktree manager (add/list/remove/open in a tab). Slash-prefixed branches (`feature/*`, `bugfix/*`, `deps/*`) are grouped under collapsible chevrons with counts and indented short names; groups with the current branch start expanded, others start collapsed (a filter query expands all matches).
- **Everyday tools** — stash (all, selected file, view diff, apply, pop, drop), tags (create, delete, jump to commit), discard changes (file or all), file history, blame, submodule manager (Tools → Submodules: status per submodule, URL, init/update selected or all recursively), Git LFS pointer placeholder in diffs (with a hint to run `git lfs pull`).
- **Workflow** — command palette (Ctrl+K), keyboard shortcuts, file-watcher auto-refresh, refresh on focus (optional), auto-open last tabs, recent commit messages. The watcher is security/CPU-aware: worktree changes trigger only a light status refresh, while commit history reloads only on `.git` ref/HEAD changes; common build dirs (`node_modules`, `bin`, `obj`, `dist`, `target`, `.vs`, …) are ignored; debounced 900 ms with suppression during BranchFox's own operations.
- **Confirmations** — modifying/destructive actions ask first (stash all/file/apply/pop/drop, discard file/hunk/all, delete branch/tag, merge/rebase/cherry-pick/revert/abort, undo commit, set/clear upstream, submodule/worktree update), controlled by one toggle in Settings (on by default). Checkout, pull/push, fetch, stage/unstage, hunk/line staging, commit/amend, resolve save and prompt-based create/rename remain one-click.
- **Local & private** — no account required, no telemetry, settings in `%AppData%\BranchFox\settings.json`, secrets only in Windows Credential Manager, local log with rotation.

## Requirements

- Windows 10/11 (x64)
- [Git for Windows](https://git-scm.com/download/win) installed and on `PATH` (used for clone/fetch/pull/push, merge/rebase/cherry-pick/revert, stash, blame/file history, patch staging)
- For running from source: **.NET 10 SDK (LTS)** (SDK 10.0.405 used; installed in this workspace's machine per-user at `%LOCALAPPDATA%\Microsoft\dotnet` — `scripts/build-release.ps1` picks it up automatically; otherwise use that `dotnet.exe` or add it to PATH)

## Download / Run

- Use a release build from GitHub Releases, or build both artifacts:
  ```powershell
  .\scripts\build-release.ps1          # standalone + lite zips in dist\
  ```
  - `BranchFox-v<version>-win-x64.zip` — standalone self-contained single exe (~56 MB), no runtime needed.
  - `BranchFox-v<version>-win-x64-lite.zip` — framework-dependent + ReadyToRun single exe (~1 MB); **requires the .NET 10 Desktop Runtime (LTS)**. On this machine the .NET 10 SDK is per-user at `%LOCALAPPDATA%\Microsoft\dotnet`, so either install the system-wide .NET 10 Desktop Runtime or launch the lite exe with `DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet`.
  - The running build flavor is shown in **Settings** ("BranchFox 1.5.0 · Lite (framework-dependent + ReadyToRun)" or "· Standalone (self-contained)") and in the startup log line.
- Performance benchmark (synthetic repo via `git fast-import`):
  ```powershell
  .\scripts\benchmark.ps1 -Commits 20000 -Runs 2 -Exe dist\win-x64\BranchFox.exe
  ```
  Measured on the dev machine (20k commits): v1.4.1 (.NET 9) standalone startup 0.8–1.3 s, 235–254 MB working set / 136–149 MB private; lite startup 632–662 ms, 138 MB working set / 81 MB private. v1.5.0 (.NET 10 LTS) lite run: 891 ms startup, 130 MB working set / 74 MB private, 1.27 s CPU. SourceTree 3.4.30: 411 ms window, 272 MB working set / 235 MB private, 7.9 s CPU.
- Optional installer (requires [Inno Setup](https://jrsoftware.org/isinfo.php)):
  ```powershell
  iscc .\installer\BranchFox.iss       # -> dist\BranchFox-Setup-<version>.exe
  ```
- Run from source:
  ```powershell
  dotnet run
  dotnet run -- "C:\path\to\repo" "C:\path\to\other-repo"   # open tabs from CLI
  ```

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+K` | Command palette |
| `Ctrl+O` | Open repository |
| `Ctrl+R` | Refresh active repository |
| `Ctrl+F` | Focus commit filter |
| `Ctrl+Enter` | Commit (in the commit message box) |
| `F7` / `Shift+F7` | Next / previous change in the diff |
| `?` | Keyboard shortcut cheat sheet |

Palette commands include: Open/Clone/Bitbucket, Settings, New Branch, Fetch, Pull, Push, Stage All, Unstage All, Stash All, Add Remote, Add Tag, Search Commits, Write Commit Message, Clear Filter, Toggle Side-by-Side, Toggle Hide Whitespace.

Mouse: double-click a branch to checkout, a remote branch to create/checkout a local tracking branch, a staged/unstaged file to stage/unstage it, a stash to apply it, a tag to jump to its commit. Right-click for context actions (discard, stash file, file history, blame, branch ops, cherry-pick/revert, commit diff actions).

## Hosting provider setup (Bitbucket / GitHub / GitLab)

Open **Hosting** in the toolbar (or "Open from Hosting…" on the welcome screen, or "Browse hosting…" in Add Remote) and pick a provider:

- **Bitbucket Cloud** — enter the workspace slug and an Atlassian API token with `read:repository:bitbucket` (add `write:repository:bitbucket` to push).
- **GitHub** — enter a personal access token (classic `repo` scope; or fine-grained with read access to repository contents, add write to push).
- **GitLab** — enter a personal access token with `read_api` + `read_repository` (add `write_repository` to push).

Tokens are stored in **Windows Credential Manager** (targets `BranchFox:bitbucket`, `BranchFox:github`, `BranchFox:gitlab`); only the selected provider and Bitbucket workspace slug go into `settings.json`. Bitbucket and GitHub tokens are also passed to Git for HTTPS clone/fetch/push via environment-based `http.extraheader` — never written to the remote URL or `.git/config`. GitLab Git operations rely on Git Credential Manager / SSH keys.

## Settings & data locations

- Settings: `%AppData%\BranchFox\settings.json` (open tabs/active tab, clone folder, Bitbucket workspace, confirmations, refresh-on-focus, file-watcher toggle, recent commit messages)
- Logs: `%AppData%\BranchFox\logs\branchfox.log` (local only, rotates at 2 MB)
- Bitbucket API token: Windows Credential Manager (`BranchFox:bitbucket`)
- Existing legacy files (`tabs.txt`, `clone-parent.txt`, `bitbucket.json`, `last-repo.txt`) are migrated automatically on first load.

## Architecture

```
App.xaml              shared dark theme, styles, templates, context menu styles
MainWindow.xaml/.cs   window chrome, repo tabs (persisted), welcome, command palette, settings
RepoView.xaml/.cs     per-repository UI: branches/stashes/tags/remotes, history, changes, diff, status bar
SettingsDialog        general settings, clone destination, recent messages
CloneDialog           clone URL + destination with progress/cancel
RemoteDialog          add/edit remote, Browse hosting
HostingDialog         Bitbucket / GitHub / GitLab connect + repo picker (clone or pick for remote)
WorktreesDialog       list, add, remove and open worktrees
SubmodulesDialog      submodule status, URL, init/update selected or all
PullRequestsDialog    open PRs/MRs for the origin repo (GitHub/GitLab/Bitbucket)
ConflictResolverDialog  ours/theirs/both + editable result, writes and stages the file
InteractiveRebaseDialog pick/squash/fixup/drop/reorder plan editor
FileHistoryDialog     per-file history + diffs
BlameDialog           read-only blame view
Services/
  GitService.cs       LibGit2Sharp local operations (status, staging, commit, amend, undo, diff,
                      branches, tags, stash list, remotes, sync status, blame, image blobs, patches, worktrees)
  GitRunner.cs        spawns system git (ArgumentList, streaming output, cancel, friendly errors)
  NetworkService.cs   clone / fetch / pull / push
  PatchBuilder.cs     unified-diff parsing, hunk/line patch rebuilding
  DiffParser.cs       diff line tagging, split rows, hide-whitespace collapsing
  BitbucketService.cs / GitHubService.cs / GitLabService.cs  hosting REST clients
  HostingConfigStore.cs / CredentialStore.cs / SettingsStore.cs / Log.cs
  AppPaths.cs
Controls/GraphCell.cs commit swimlane renderer
Models.cs             UI/service models
tests/BranchFox.Tests integration test runner
installer/BranchFox.iss Inno Setup script
scripts/build-release.ps1  publish + zip script
ROADMAP.md            phase-by-phase plan
```

## Tests

```powershell
dotnet run --project tests\BranchFox.Tests\BranchFox.Tests.csproj
```

Covers staging/unstaging/commit/diff, branches, merge conflicts, clone/push/fetch against a bare remote, hunk/line staging, diff parser split/hide-whitespace, Bitbucket parsing/error mapping, tags/stashes, and headless XAML instantiation of views and dialogs.

## Status & known limitations (v1.0.0 — settled)

BranchFox is feature-complete for its lightweight scope. Known limitations / deferred backlog (tracked in [ROADMAP.md](ROADMAP.md)):

- Dark theme only (no Light/System theme or high-contrast mode yet).
- Pull requests are listed read-only with "Open in Browser" (no in-app diff, comments, or merge actions).
- Git LFS: pointer files are detected and explained, but no LFS fetch/pull UI.
- Installed setup exe requires compiling `installer/BranchFox.iss` with Inno Setup (the portable self-contained exe/zip is provided).
- No multi-window mode; no Mica/Fluent custom title bar.
- Large diffs are capped at 4000 lines (no paging), unchanged context is not collapsible.
- Interactive rebase supports pick/reword/squash/fixup/drop/reorder for linear ranges (no merge-preserving rebase).
- Self-hosted Git hosting providers (Bitbucket Server, GitHub Enterprise, GitLab self-managed) are not supported in Hosting.
- No AI commit messages; no operation-history undo/redo beyond undo-last-commit.
- 50k-commit performance benchmark has not been run; lazy loading + virtualization + background load-more are in place.

## Roadmap

See [ROADMAP.md](ROADMAP.md).
