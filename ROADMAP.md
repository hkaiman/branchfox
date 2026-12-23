# BranchFox Roadmap — Phase by Phase

BranchFox is a lightweight, native Windows Git client (SourceTree alternative) built with .NET 9 WPF + LibGit2Sharp. This document defines what gets built in each phase, in order, and how each phase is considered done.

**Product rules (apply to every phase)**

- Native and light: WPF + LibGit2Sharp only. No Electron, no WebView, no bundled browser.
- Startup stays fast; do not load data until a repo tab is active.
- Dark-first UI using the existing design tokens in `App.xaml`; dense 28px rows, 1px dividers, monospace for paths/SHAs, color only for status/diff signals.
- No account required for local work. Network and account features are always opt-in.
- Never store tokens or passwords in plaintext on disk. Use Git Credential Manager / Windows Credential Manager (or DPAPI if a local secret cache is ever needed).
- Every phase ends with: `dotnet build` clean, manual smoke test on a real repo, and `ROADMAP.md` checkboxes updated.

---

## Phase 0 — Foundation (complete)

**Goal:** A usable local Git client with a modern dark UI.

Done:

- [x] WPF project, LibGit2Sharp 0.30, dark DWM title bar, custom dark scrollbars.
- [x] Open local repo via folder picker (also accepts repo path(s) as CLI args).
- [x] Multi-repo tabs with per-tab state, close button, persisted tab list + active tab.
- [x] Branch list (local), HEAD badge, checkout by double-click, create + checkout new branch.
- [x] Commit history (topological, up to 400 commits) with swimlane graph, ref labels, author, short SHA, date.
- [x] Diff viewer for commits, staged files, unstaged files, and untracked file preview.
- [x] Staged / unstaged file lists, stage/unstage one file or all, commit with Ctrl+Enter.
- [x] Branding: fox logo (SVG + PNG + multi-size ICO), toolbar/welcome/tab branding.
- [x] Error handling via message boxes, last-tab restore, adaptive window size.

Known gaps/deferred: no network operations, commit limit 400, no search, no hunk/line staging, no conflict resolution, no settings screen.

---

## Phase 1 — Remotes & Sync (generic Git) — complete

**Goal:** Work with any remote (GitHub, GitLab, Bitbucket, self-hosted) over HTTPS or SSH.

Scope:

- [x] **Clone repository** dialog: URL + parent folder + target preview; clone with live progress and cancel; open as a new tab on success; errors shown inline.
- [x] **Add / edit remote** for the active tab: name (default `origin`), URL; existing remotes listed in the sidebar under a "Remotes" section (double-click edits URL).
- [x] **Fetch** button with live progress, cancel, and error reporting.
- [x] **Pull** (`--ff-only`; clear message when branches have diverged and a merge/rebase is needed).
- [x] **Push** current branch (sets upstream on first push; rejected non-fast-forward shows a readable error — force-with-lease is deferred).
- [x] Remote-tracking branches in the sidebar (`origin/*`), double-click creates/checks out a local tracking branch; remote refs shown in history; ahead/behind counts (`↑n ↓m` / `in sync`) next to the current branch.
- [x] History header actions (Fetch / Pull / Push) and status bar operation text with Cancel.
- [x] Authentication via Git Credential Manager / SSH agent by running network commands through the system `git` CLI (`GIT_TERMINAL_PROMPT=0`, `LC_ALL=C`); local operations stay on LibGit2Sharp. No custom token storage.
- [x] UI stays responsive: network operations run asynchronously off the UI thread with cancellation; mutating actions are guarded while busy.

Technical notes:

- `Services/GitRunner.cs` spawns `git` with `ArgumentList` (no shell quoting), streams output for progress, supports cancellation via process kill, and maps common failures (auth, SSH key, non-ff, no upstream, not found, network, conflicts) to readable messages.
- `Services/NetworkService.cs` wraps clone/fetch/pull/push. `GitService` gained remotes, remote-branch listing, sync status (`TrackingDetails`), push target resolution, add/update remote, checkout of remote branches, and `RefreshRepository()` (reopen after CLI operations).
- `CloneDialog` remembers the last clone destination (`%AppData%\BranchFox\clone-parent.txt`); `RemoteDialog` handles add/edit.

Done when:

- A repo can be cloned from a remote URL using Windows credentials, edited, committed, pushed, and pulled from inside BranchFox.
- Adding a remote to an existing local repo works and survives app restart.
- A failed network/auth operation shows a clear error and leaves the repo untouched.

Verified with an integration smoke test against a bare remote: clone, tracking, ahead/behind, push (first push sets upstream), fetch, remote-branch checkout, add/update remote, and fast-forward pull.

---

## Phase 2 — Bitbucket Integration

**Goal:** Browse and open Bitbucket Cloud repositories without leaving BranchFox.

Scope:

- [ ] Settings: Bitbucket connection (workspace + auth). Prefer Bitbucket OAuth consumer flow for Cloud; support app password as a fallback. Store secrets only in Windows Credential Manager.
- [ ] "Open from Bitbucket" picker: list repos in the workspace (name, slug, private/public, updated), filter box, refresh.
- [ ] Clone selected Bitbucket repo into a chosen folder and open it as a tab.
- [ ] "Add Bitbucket remote" on an existing repo: pick one of the workspace repos and add it as `origin` (or named remote).
- [ ] Rate-limit and offline handling; clear message when not connected.
- [ ] Optional in this phase: Bitbucket Server/Data Center base URL + personal access token (defer if Cloud-only is enough).

Technical notes:

- Bitbucket Cloud REST API v2 (`https://api.bitbucket.org/2.0/...`); clone URL: `https://bitbucket.org/{workspace}/{slug}.git`.
- Keep the integration behind an interface (e.g., `IHostingProvider`) so GitHub/GitLab can be added later without touching `RepoView`.
- Do not embed OAuth secrets in the repo; use a local config file outside source control or DPAPI.

Done when:

- A user can connect a Bitbucket workspace, see their repos, clone one in two clicks, and push a commit to it.
- Disconnecting removes cached secrets.

---

## Phase 3 — Everyday Git Operations

**Goal:** Cover the operations developers reach for daily.

Scope:

- [ ] Discard changes for a file (unstaged) with confirmation; discard all.
- [ ] Amend last commit (with staged changes and/or message edit).
- [ ] Undo last local commit (soft reset) when it has not been pushed.
- [ ] Stash: create (all or selected paths), list stashes, apply, pop, drop; show stashes in the sidebar.
- [ ] Tags: list, create on selected commit, delete; show tags in history (already shown as refs).
- [ ] Commit details panel: full message, author/committer, parent SHAs (click to jump).
- [ ] Commit history "load more" / raise limit beyond 400; show loading state.
- [ ] Refresh selected tab when window regains focus (optional setting).

Technical notes:

- Keep destructive actions behind confirmations; prefer safe forms (`--force-with-lease`, soft reset, stash instead of hard reset).
- Extend `GitService` with small focused methods and add smoke tests to a test project.

Done when:

- All above actions are reachable from context-appropriate UI and verified against a scratch repo.

---

## Phase 4 — Branching, Merging & Conflicts

**Goal:** Move beyond linear single-branch work.

Scope:

- [ ] Delete local branch (confirmation; show unmerged warning from LibGit2Sharp).
- [ ] Rename branch; set/clear upstream from UI.
- [ ] Merge selected branch into current; show result/conflicts clearly.
- [ ] Rebase current branch onto selected branch (simple, non-interactive first).
- [ ] Cherry-pick and revert selected commit.
- [ ] Conflict state: detect conflicted files (already surfaced as `U`), guide the user to resolve externally (open in editor) and mark resolved / stage; optionally a basic built-in 2-way resolver later.
- [ ] Refresh graph and status correctly after merges/rebases.

Done when:

- A branch can be created, merged into main, conflict resolved, commit made, and pushed without CLI use.

---

## Phase 5 — History, Search & Diff Depth

**Goal:** Make large repositories easy to navigate.

Scope:

- [ ] Commit search/filter: message, author, path; incremental filtering.
- [ ] File history for a path and blame view (read-only first).
- [ ] Hunk staging and line staging in the diff view.
- [ ] Side-by-side diff toggle and hide-whitespace option.
- [ ] Image diff preview for common formats.
- [ ] Performance pass for large repos: virtualization audit, background commit loading, cap graph work, lazy diffs.
- [ ] Keyboard shortcuts and a command palette (open repo, new branch, fetch/pull/push, stage all, commit, search commits).

Done when:

- Opening a 50k-commit repo remains responsive (no UI freeze > 200ms per interaction, initial load < 1s on the target machine).

---

## Phase 6 — Quality, Packaging & Polish

**Goal:** Ship-ready desktop app.

Scope:

- [ ] Integration test project for `GitService` (scratch repos: init, branches, merge, stage/unstage, commit, diff, clone/fetch/push to a local bare remote).
- [ ] Settings screen: theme (dark default; light optional), default clone folder, commit message history, confirmations.
- [ ] File watching: auto-refresh active tab when the working tree changes (debounced).
- [ ] Settings/persistence moved to a single JSON file under `%AppData%\BranchFox`.
- [ ] Crash/error logging to a local log file (no telemetry).
- [ ] App icon polish, installer (MSIX or Inno Setup), portable build, versioning.
- [ ] Docs: README with features, screenshots, shortcuts, and build instructions.

Done when:

- Tests pass on CI, an installer is produced, and a fresh machine/user can install, open a repo, and complete a full commit/push flow.

---

## Phase 7 — Later / Ideas (not committed)

- GitHub/GitLab providers on the same `IHostingProvider` abstraction.
- Pull request list/review (Bitbucket, GitHub, GitLab).
- Worktrees, submodules, Git LFS, GPG signing.
- Interactive rebase UI.
- Multi-window per repo and drag-reorder tabs.
- AI-assisted commit messages (opt-in, local/provider key).

---

## Summary

| Phase | Outcome | Status |
|---|---|---|
| 0 | Local Git client, dark UI, tabs, branding | Complete |
| 1 | Clone, remotes, fetch/pull/push, auth via GCM | Complete |
| 2 | Bitbucket Cloud connect + repo picker + clone | Next |
| 3 | Discard, amend, undo, stash, tags, commit details | Planned |
| 4 | Branch delete/rename, merge, rebase, cherry-pick, conflicts | Planned |
| 5 | Search, blame, hunk/line staging, side-by-side, shortcuts | Planned |
| 6 | Tests, settings, file watching, logging, installer | Planned |
| 7 | Extra providers, PRs, worktrees, interactive rebase | Ideas |

**Immediate next step:** Phase 2 — Bitbucket Cloud connection (OAuth / app password stored in Windows Credential Manager), workspace repo picker, clone from Bitbucket, and "add Bitbucket remote" on existing repos, behind an `IHostingProvider` abstraction.
