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

## Phase 2 — Bitbucket Integration — complete

**Goal:** Browse and open Bitbucket Cloud repositories without leaving BranchFox.

Scope:

- [x] Settings: Bitbucket connection (workspace + API token). Atlassian API tokens with scopes replace app passwords (app passwords ended June 9 2026); token stored in Windows Credential Manager via `CredentialStore`, workspace slug in `%AppData%\BranchFox\bitbucket.json`. OAuth consumer flow is deferred (needs a registered Atlassian OAuth app + redirect handling).
- [x] "Open from Bitbucket" (`BitbucketDialog`): connect form (workspace, API token, link to Atlassian token page), then repo list with filter box, refresh, private/public pills, description, updated date.
- [x] Clone selected Bitbucket repo into a chosen folder via the existing `CloneDialog`, opened as a tab on success.
- [x] "Add Bitbucket remote": `RemoteDialog` → "Browse Bitbucket…" opens the picker and fills the clone URL; adding a remote auto-fetches.
- [x] Git HTTPS authentication with the same token: `GitRunner` injects `http.https://bitbucket.org/.extraheader` (Basic, user `x-bitbucket-api-token-auth`) via environment config (`GIT_CONFIG_COUNT`), so clone/fetch/pull/push work without the token ever being written to the remote URL or `.git/config`.
- [x] Rate-limit (429), 401/403/404, offline/network, and unexpected-response handling with clear messages; loading/empty/error states in the picker; cancel support.
- [ ] Bitbucket Server / Data Center base URL + personal access token (deferred; Cloud only for now).

Technical notes:

- `Services/BitbucketService.cs` uses Bitbucket Cloud REST API v2 (`/2.0/repositories/{workspace}?pagelen=100&sort=-updated_on`, follows `next` up to 25 pages) with `Bearer` API-token auth (supported since Aug 2026). `ParseRepository` / `MapError` are pure and unit-testable.
- `Services/BitbucketConfigStore.cs` keeps non-secret workspace config in JSON and the token only in Windows Credential Manager (target `BranchFox:bitbucket`); `Disconnect` deletes both.
- `Services/CredentialStore.cs` wraps `CredWriteW` / `CredReadW` / `CredDeleteW` (generic credential, local machine persistence).
- `BitbucketDialog` supports two modes: Clone (returns `ClonedPath`) and Pick (returns `BitbucketRepo` for adding a remote).
- Future providers (GitHub/GitLab) should follow the same pattern or an `IHostingProvider` abstraction when a second provider is added.

Done when:

- A user can connect a Bitbucket workspace, see their repos, clone one in two clicks, and push a commit to it.
- Disconnecting removes cached secrets.

Verified headlessly: Credential Manager save/read/delete roundtrip, repo JSON parsing (HTTPS + SSH links, fallback clone URL, private/public, dates), error mappings, and XAML instantiation of `BitbucketDialog`, `CloneDialog`, `RemoteDialog`, and `MainWindow`. Live API/clone requires the user's own Bitbucket workspace + API token.

---

## Phase 3 — Everyday Git Operations — complete

**Goal:** Cover the operations developers reach for daily.

Scope:

- [x] Discard changes for a file (unstaged, via right-click menu) and "Discard All" with confirmation; untracked files are deleted, tracked files restored from the index.
- [x] Amend last commit: "Amend last commit" checkbox loads HEAD's message into the commit box (restores your draft when unchecked); works with staged changes and/or message-only edits; button reads "Amend commit".
- [x] Undo last local commit (soft reset) with confirmation; disabled with a reason when HEAD is already on a remote branch or is the initial commit; undone message is placed in the commit box and changes stay staged.
- [x] Stash: "Stash All" (includes untracked), "Stash this file" on unstaged rows, list in sidebar; double-click applies; right-click Apply / Pop / Drop (drop confirms). All stash mutations go through the system `git` CLI; list comes from LibGit2Sharp.
- [x] Tags: sidebar list, "+ Tag" tags the selected commit (or HEAD), double-click a tag jumps to its commit, right-click Delete with confirmation; tags also appear as refs in history.
- [x] Commit details panel above the diff: author + date, SHA, full message, clickable parent SHAs to jump to the parent commit.
- [x] History "Load more commits" footer (+400 per click, up to the limit) with a loading status; header count updates.
- [x] Dark-styled prompt dialog, context menus, and menu items for the new actions.
- [ ] Refresh selected tab when the window regains focus (deferred to Phase 6 settings so it can be toggled).

Technical notes:

- `GitService`: `DiscardChange`, `AmendCommit`, `GetHeadState` / `UndoLastCommit` (pushed detection via `ObjectDatabase.FindMergeBase` against remote refs), `GetStashes`, `GetTags` / `CreateTag` / `DeleteTag`, `GetCommitDetails`.
- Context menus live on the ListBoxes (not in `UserControl.Resources` styles) — event handlers inside resource/style templates corrupt generated WPF connection IDs; right-click first selects the item under the cursor.
- `Stash.Ref` comes from LibGit2Sharp's `FriendlyName` (`stash@{0}` = newest) and feeds `git stash apply|pop|drop`.

Done when:

- All above actions are reachable from context-appropriate UI and verified against a scratch repo.

Verified with a scratch-repo integration test: discard tracked+untracked, amend (message + tree), undo (soft reset keeps changes staged), pushed-commit undo disabled, tag create/delete, stash list order + apply/drop + per-file stash, commit details, history limit, and headless XAML load of `RepoView` + `MainWindow`.

---

## Phase 4 — Branching, Merging & Conflicts — complete

**Goal:** Move beyond linear single-branch work.

Scope:

- [x] Delete local branch from the branch context menu (confirmation; unmerged branches get an explicit warning and forced delete only after confirming).
- [x] Rename branch from the branch context menu; set upstream via right-click on a remote branch ("Set as upstream for current branch"); clear upstream from the branch context menu when tracked.
- [x] Merge selected branch into current (`git merge --no-edit`); success reloads the graph; conflicts appear as `U` files with an operation banner.
- [x] Rebase current branch onto selected branch (non-interactive `git rebase`); conflicts show the banner with Continue / Abort.
- [x] Cherry-pick and revert selected commit (right-click a commit; revert uses `--no-edit`); conflicts support Continue / Abort.
- [x] Conflict workflow: conflicted files show `U`; unstaged-file context menu has Open file / Show in folder; double-click (or Stage All) stages resolved files (marks resolved); for merges press Commit (merge-aware commit via `git commit -m`, creates a 2-parent merge commit); rebase/cherry-pick/revert use the banner's Continue/Abort buttons.
- [x] Operation banner in History showing in-progress Merge / Rebase / Cherry-pick / Revert with Continue (not for merge) and Abort (confirmed).
- [x] Graph and status refresh correctly after merges/rebases/cherry-picks/reverts and after aborts; UI reloads on operation errors so conflict state is visible.
- [ ] Built-in visual merge-conflict resolver (deferred; currently resolve in your editor and stage).

Technical notes:

- Branch merge/rebase/cherry-pick/revert/continue/abort and upstream changes run through the system `git` CLI via `GitRunner` (async with busy/progress/cancel and editor guards `GIT_EDITOR=true`, `GIT_SEQUENCE_EDITOR=true`, `GIT_MERGE_AUTOEDIT=no`).
- `GitService`: `GetOperationState` (maps LibGit2Sharp `RepositoryInformation.CurrentOperation` to `RepoOperation`), `RenameBranch` (LibGit2Sharp), `IsBranchMergedIntoHead` (merge-base check), `DeleteBranch` (safe delete or `git branch -D` when confirmed), merge-aware `Commit` (`git commit -m` while MERGE_HEAD is present); `BranchInfo.IsTracking` drives "Clear upstream".
- Context menus choose the item under the cursor via `PreviewMouseRightButtonDown` selection, and stay on ListBoxes (not resource styles) to avoid WPF connection-ID corruption.

Done when:

- A branch can be created, merged into main, conflict resolved, commit made, and pushed without CLI use.

Verified with a scratch-repo integration test: conflicting merge → banner/Merge state → resolve + stage + Commit creates a 2-parent merge commit; rename/merge-check/delete; cherry-pick and revert; non-conflicting rebase; cherry-pick conflict → CherryPick state → abort; plus headless XAML load of `RepoView` + `MainWindow`.

---

## Phase 5 — History, Search & Diff Depth — complete (perf benchmark deferred)

**Goal:** Make large repositories easy to navigate.

Scope:

- [x] Commit filter in the History header: incremental message / author / SHA search over loaded commits (debounced), plus `path:<dir>` search that finds commits touching a path (async via `git log`) and intersects them with the loaded graph.
- [x] File history dialog (right-click a staged/unstaged file → File history): list of commits touching the path with per-commit diff for that file.
- [x] Read-only blame dialog (right-click a file → Blame): working-tree lines annotated with short SHA, author, date, line number.
- [x] Hunk staging: "Stage hunk" button on hunk headers in unstaged file diffs; "Unstage hunk" on staged file diffs (via `git apply --cached` / `--reverse`).
- [x] Line staging: right-click an added/removed line in an unstaged diff → "Stage line" (rebuilt hunk with recalculated counts; a simple 1-line replacement stages both sides together; disabled while Hide whitespace is on).
- [x] Side-by-side diff toggle ("Split" checkbox) and "Hide whitespace" toggle (collapses whitespace-only +/- pairs into context for display).
- [x] Image diff preview: before/after preview for png/jpg/jpeg/gif/bmp/ico/tif in staged or unstaged diffs (WPF-decodable formats; otherwise falls back to the text diff).
- [x] Command palette (Ctrl+K): Open/Clone/Bitbucket, New Branch, Fetch/Pull/Push, Stage All, Unstage All, Stash All, Add Remote, Add Tag, Search Commits, Write Commit Message, Clear Filter, Toggle Split / Hide Whitespace; keyboard shortcuts Ctrl+K, Ctrl+O, Ctrl+R, Ctrl+F, Ctrl+Enter.
- [x] Performance work: list virtualization (commits, file history, blame), diff output capped at 4000 lines, path search and Load more run off the UI thread, graph lanes clamped to the cell width, diffs loaded only on selection.
- [ ] Measure startup/idle-memory and a 50k-commit repository; move initial commit loading fully off the UI thread if needed (deferred to Phase 6 performance/quality pass).

Technical notes:

- `DiffParser.Parse(text, DiffActionMode)` tags hunk headers with `CanStageHunk` / label and body lines with `HunkIndex` / `BodyIndex`; `DiffParser.ToSplitRows` builds side-by-side rows; `DiffParser.HideWhitespaceOnlyChanges` collapses whitespace-only edits.
- `Services/PatchBuilder.cs` parses LibGit2Sharp file patches, builds single-hunk patches, rebuilds hunk headers/counts for line subsets, and pairs simple 1:1 replacements in `ExpandSelection`.
- `GitService`: `StageHunk` / `UnstageHunk` / `StageLine` (temp patch file + `git apply --cached [--reverse]`, then `RefreshRepository`), `GetCommitsTouchingPath`, `GetFileHistory`, `GetFileCommitDiff`, `GetBlame` (LibGit2Sharp `Blame`), `GetImageVersions` (HEAD/index blobs + working file bytes).
- New dialogs `FileHistoryDialog`, `BlameDialog`; RepoView diff header toggles render unified/split/image views; line menu chooses the line under the cursor from the visual tree.

Done when:

- Large repositories can be searched and navigated comfortably; hunk/line staging and split diffs work on real repos.

Verified with a scratch-repo integration test: hunk stage/unstage round-trip, line staging (pure addition + paired replacement producing a clean `git apply` patch and empty unstaged diff), file history + per-file commit diff, blame line numbering, path filter, whitespace hiding, split row construction, image version loading (untracked/staged), and headless XAML load of all new dialogs and main views.

Deferred: 50k-commit benchmark; WebP image preview (not decodable by WPF natively); line-level unstaging; file history from commit file lists (currently from staged/unstaged files).

---

## Phase 6 — Quality, Packaging & Polish — complete (light theme + 50k benchmark deferred)

**Goal:** Ship-ready desktop app.

Scope:

- [x] Integration test project `tests/BranchFox.Tests` (console runner, no external test framework): staging/commit/diff, branches, merge conflict → merge commit, clone/push/fetch vs bare remote, hunk+line staging, diff parser split/hide-whitespace, Bitbucket parse/error mapping, tags/stashes, headless XAML instantiation. Run with `dotnet run --project tests\BranchFox.Tests\BranchFox.Tests.csproj` (9 tests).
- [x] Settings screen (`SettingsDialog`, toolbar "Settings" + palette "Settings…"): confirm destructive actions (discard, delete branch, undo, drop stash, abort), refresh active revision on window focus, file-watcher auto-refresh toggle, default clone folder, clear recent commit messages, version label. Theme remains dark; light theme deferred.
- [x] Recent commit messages: stored in settings (max 12, deduped); "Recent" link in the commit box opens a menu to reuse a message.
- [x] File watching: `FileSystemWatcher` per repo view, debounced 700 ms, only refreshes visible/non-busy views; ignores `.git` noise except `refs/`, `index`, `HEAD`, and in-progress operation heads; starts/stops via settings.
- [x] Settings/persistence unified in `%AppData%\BranchFox\settings.json` (open tabs + active tab, clone parent, Bitbucket workspace, confirmations, refresh-on-focus, watcher, recent commit messages). Legacy `tabs.txt` / `clone-parent.txt` / `bitbucket.json` are migrated automatically; Bitbucket token stays in Windows Credential Manager.
- [x] Logging: `Services/Log.cs` writes to `%AppData%\BranchFox\logs\branchfox.log` with 2 MB rotation; app start, repository open failures, UI errors, and unhandled UI/domain exceptions are logged and shown to the user. No telemetry.
- [x] Versioning 0.2.0 (`Version`, `AssemblyTitle`, `Product`), release build script `scripts/build-release.ps1` (self-contained single-file win-x64 exe + zip; verified: `dist\BranchFox-v0.2.0-win-x64.zip`, 55.9 MB), Inno Setup script `installer/BranchFox.iss` (compiling the installer requires Inno Setup, not installed on the build machine).
- [x] README with features, requirements, download/build/run, shortcuts, Bitbucket setup, data locations, architecture map, tests, and roadmap link.
- [ ] Light theme (deferred; UI is dark-first) and 50k-commit benchmark (deferred from Phase 5).

Technical notes:

- Tests project is excluded from the app project's default compile globs (`Compile Remove="tests\**"` etc.).
- Destructive-action confirmations route through `RepoView.ConfirmAction`, which respects `SettingsStore.Current.ConfirmDestructiveActions`. Merge/rebase/cherry-pick/revert confirmations remain always-on.
- `SettingsStore` is a static JSON store with legacy migration; `AppPaths` now delegates clone-folder persistence to it; `BitbucketConfigStore` stores only the workspace there.

Done when:

- Tests pass on CI, an installer is produced, and a fresh machine/user can install, open a repo, and complete a full commit/push flow.

Status: tests pass (9/9), portable release artifact produced; installer script ready but needs Inno Setup installed to compile; CI, light theme, and 50k benchmark remain for a later pass.

---

## Phase 7 — Expansion (partially complete)

**Done in v0.3.0:**

- [x] GitHub and GitLab repository providers alongside Bitbucket Cloud in a unified `HostingDialog` (provider chips, per-provider token setup, repo filter, clone, add remote). `HostingConfigStore` stores tokens per provider in Windows Credential Manager (`BranchFox:bitbucket`, `BranchFox:github`, `BranchFox:gitlab`); the selected provider and Bitbucket workspace live in `settings.json`.
- [x] GitHub and GitLab REST clients (`GitHubService`, `GitLabService`) with pagination, JSON parsing, and error mapping; shared `HostingException`. GitHub token is also injected for `github.com` HTTPS Git operations (Basic `x-access-token` via env `http.extraheader`); Bitbucket keeps the existing header injection; GitLab relies on Git Credential Manager / SSH for Git operations.
- [x] Worktrees: `WorktreesDialog` (Branches header "Worktrees" link + palette "Worktrees…"): list worktrees, add with new or existing branch, remove (confirmation respects settings), open a worktree in a new tab.
- [x] Tests extended to 10 (GitHub/GitLab parsing + error mapping, worktrees add/list/remove).

**Deferred (future work):**

- Pull request list/review (Bitbucket, GitHub, GitLab).
- Submodules, Git LFS, GPG signing.
- Interactive rebase UI.
- Multi-window per repository and drag-reorder tabs.
- Built-in visual conflict resolver.
- Light theme.
- 50k-commit benchmark and further background initial loading.
- Inno Setup compile (script ready; install Inno Setup to build the setup exe).
- AI-assisted commit messages (opt-in, local/provider key).

---

## UI pass 2026 (v0.4.0) — P0 complete

Research round 2 against 2026 Git-client/diff UX (GitClear, hideGit UI spec, GitFourchette, GitTree, Zed, Fork, VS Code 2026, Windows Fluent guidance) produced a prioritized UI pass. P0 delivered:

- [x] Hunk bars: label shows line range + git function context (`Lines 40–48 · func()` / `Removed lines …` / `Line 40`), Stage/Unstage action on the bar.
- [x] Unified diff gutters with old/new line numbers; split view line numbers per side.
- [x] Word-level intra-line highlighting for paired removed/added lines (via `InlineBinder` runs with brightened emphasis).
- [x] Multi-line staging: diff list supports Ctrl/Shift multi-select with brightened row selection; right-click → "Stage selected lines" (lines must be in one hunk; 1:1 replacements pair automatically).
- [x] "Discard hunk" via diff right-click (confirmed, reverse-applies only that hunk to the working tree).
- [x] Binary-file placeholder instead of an empty diff; truncated-diff note improved.
- [x] Commit button states the effect ("Commit N files to main"), updates on stage/unstage/hunk actions.
- [x] Sidebar: collapsible Stashes/Tags/Remotes sections with counts, branch filter box, ahead/behind badges per branch, tooltips on section actions.
- [x] Keyboard discoverability: `?` shortcut cheat sheet, `F7`/`Shift+F7` change navigation, shortcut hints across palette commands, "Keyboard Shortcuts" palette entry, tooltips on key actions.

## UI pass 2026 — P1 (v0.5.0 → v0.6.0) — partial

- [x] Tabs: drag-reorder (drop before/after based on pointer side), middle-click close, amber dirty dot driven by repo changes, tabs persisted in new order.
- [x] Command palette: fuzzy subsequence matching with scoring, category labels (Repo / Git / View), recent-command ordering persisted in settings, F7 / Shift+F7 commands.
- [x] Built-in conflict resolver (`ConflictResolverDialog`): per conflicted file shows Ours (HEAD) vs Theirs (incoming) side-by-side, "Take ours / theirs / both / theirs-then-ours" actions, editable resolved result, Save writes the file and stages it (marking resolved); right-click a `U` file → "Resolve conflict…"; works with merge / rebase / cherry-pick / revert flows.
- [x] Interactive rebase (`InteractiveRebaseDialog`, right-click a commit → "Interactive rebase from here…"): oldest-first todo list with click-to-cycle actions Pick / Reword / Squash / Fixup / Drop, ↑/↓ reorder, validation (first remaining must be Pick or Reword, at least one commit remains); runs `git rebase -i <base>` with a generated sequence editor (system Git); conflicts reuse the operation banner Continue/Abort + conflict resolver; merge commits in the range and dirty worktrees are rejected with clear messages.
- [x] Reword (v0.7.0): cycling to Reword opens a multiline message editor (`Prompt.ShowMultiline`); rebase executes a generated `exec git commit --amend -F '<message-file>'` line after picking that commit, so no interactive editor is needed and message files survive conflict pauses for Continue.
- [x] Selected diff lines get a left accent margin marker in addition to the brightened row highlight.
- [x] Tests: 13/13 passing — merge-conflict versions + write-resolved, interactive rebase (reorder + fixup + drop → 2 commits, C dropped, B folded), reword message (summary + body kept), headless XAML for the new dialogs.

## P2 slice — Submodules (v0.8.0)

- [x] "Tools ▾" menu in the Branches header (Worktrees… / Submodules…) + palette commands "Worktrees…" and "Submodules…".
- [x] `SubmodulesDialog`: lists submodules from `git submodule status --recursive` with per-row path, short SHA, URL parsed from `.gitmodules`, and status pill (In sync / Not initialized / Different commit / Conflict).
- [x] "Init / Update selected" (`git submodule update --init -- <path>`) and "Update all" (`git submodule update --init --recursive`), refresh after update, double-click row to update; errors shown inline.
- [x] `GitService.GetSubmodules` / `UpdateSubmodule`; test `SubmodulesFlow` (add → list in sync → deinit → not initialized → update → in sync); tests now 14/14.

## P2 slice — Pull Requests (v0.9.0)

- [x] Origin remote host detection (`PullRequestService.ParseRemoteHost`) for GitHub / GitLab (nested groups) / Bitbucket Cloud over HTTPS or SSH; local/self-hosted hosts rejected clearly.
- [x] `PullRequestsDialog` (Tools → Pull Requests… or palette): open PR/MR list per host with number pill (#N / !N for GitLab), title, author, source → target branch, updated date, draft badge; Refresh, loading/empty/error states, double-click or "Open in Browser".
- [x] GitHub / GitLab / Bitbucket REST parsing + error mapping; uses tokens from `HostingConfigStore` (Bitbucket requires token; GitHub/GitLab attempt unauthenticated for public repos).
- [x] Tests: `PullRequestFlow` (host detection incl. nested GitLab group + ssh + unsupported/local, JSON parsing for all three providers, error mapping); tests now 15/15.

**Backlog from research (not yet implemented):**

- P1 remaining: Light/Dark/System theme + focus rings + high contrast; sidebar section layout consolidation.
- P2: PR in-app diff/comments/merge actions (browser-open only today); Git LFS / GPG panels; operation history/undo-redo toasts; multi-window; Mica/Fluent title bar; AI commit messages; large-diff paging; collapsible unchanged context.

## Settled — v1.0.0

Final polish for the lightweight scope:

- [x] Optional GPG commit signing in Settings (`Sign commits with GPG`): Commit / Amend / merge-resolution commits run through the Git CLI with `-S`, using the user's `user.signingkey` and gpg; errors surface through the existing error messages.
- [x] Git LFS pointer placeholder in diffs (`DiffParser.IsLfsPointerPatch`): shows a clear explanation hinting at `git lfs pull`/`git lfs smudge` instead of a misleading text diff.
- [x] README "Status & known limitations" section documenting the settled scope and deferred backlog.
- [x] Tests: 15/15 passing (added LFS pointer detection assertions).

Remaining backlog is explicitly deferred (not blocking settlement): light/system theme + high contrast; sidebar section consolidation; PR in-app diff/comments/merge; operation-history undo/redo; multi-window + Mica/Fluent title bar; AI commit messages; large-diff paging; collapsible unchanged context; compiling the Inno Setup installer; 50k-commit benchmark.

## UI polish — v1.1.0

- [x] Fetch/Pull/Push moved to the left of the History header (next to History count), each with an icon; right side keeps "On branch" + ahead/behind status.
- [x] Toast notifications (bottom-right overlay in each repo view): blue info while an operation starts, green check on success ("Fetch complete · ↓2" / "· in sync" / "· no upstream configured"), red failure notice, auto-dismiss (4–5 s); plus the existing status-bar text and error dialog.
- [x] SourceTree-style iconography (Segoe MDL2 Assets glyphs): toolbar Settings/Refresh/Hosting/Clone/Open Repo, History header + Fetch/Pull/Push, sidebar Branches/Stashes/Tags/Remotes headers.
- [x] (v1.1.1) Taller header strip (44px), larger Fetch/Pull/Push buttons, filter boxes and sidebar section headers.
- [x] (v1.2.0) Left panel split into **Changes** and **Commit** pages (tabs + counts) — superseded by v1.3.0 SourceTree-style workspace pages.
- [x] (v1.3.0) SourceTree-style **Workspace** navigation in the sidebar with two dedicated full pages: **History** (history list + filter + sync buttons left, commit details + diff right, full height) and **File Status** (Staged/Unstaged lists + diff above a full-width bottom commit bar with staged summary, Amend / Recent / Undo, message box and large Commit button); File Status nav shows the changed-file count; Ctrl+K "Write Commit Message" switches to File Status; palette commands "Open File Status Page" / "Open History Page".

## Runtime upgrade — v1.5.0

- [x] Retargeted app + tests from .NET 9 (out of support) to **.NET 10 LTS** (`net10.0-windows`), using locally installed SDK 10.0.405.
- [x] Lite artifact now requires **.NET 10 Desktop Runtime (LTS)** instead of .NET 9; `scripts/build-release.ps1` auto-detects the per-user SDK (`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`).
- [x] Tests 15/15 passing on .NET 10.

## Performance pass — v1.4.0

- [x] **Inactive tab suspension**: switching tabs disposes the hidden tab's `Repository`, clears cached commits/changes/diff/image state and stops its watcher; activating re-opens the repo and reloads. Saved/CLI non-selected tabs start suspended (`LoadRepoSuspended`) and only load on activation.
- [x] **Ref-aware watcher**: worktree events only trigger `RefreshWorkingTree` (LoadChanges + head actions + banner + sync status), commit history reloads only for `.git/refs`, `HEAD`, `MERGE_HEAD`, `CHERRY_PICK_HEAD`, `REBASE_HEAD`, `REVERT_HEAD`; `.git/index` triggers working-tree refresh; build dirs (`node_modules`, `.vs`, `.idea`, `bin`, `obj`, `dist`, `build`, `target`, `__pycache__`, `.next`, `.gradle`, `coverage`, `.venv`, `venv`) are ignored; 900 ms debounce with retry while busy/suppressed.
- [x] **Lite distribution**: `scripts/build-release.ps1` now also produces `BranchFox-v<version>-win-x64-lite.zip` (framework-dependent + ReadyToRun, disk 0.97 MB) alongside the standalone self-contained zip (55.9 MB).
- [x] **Benchmark harness**: `scripts/benchmark.ps1` generates a synthetic repo via `git fast-import` (numeric marks), runs the app, and reports startup / working set / private bytes / CPU / threads + git CLI baseline.
- [x] Baseline comparison measured against installed SourceTree 3.4.30 (see README): BranchFox ~2× lower private memory and ~3–4× lower startup CPU.
- [x] After changes (20k-commit synthetic repo, 1 run): standalone startup 1,148 ms / 242 MB WS / 141 MB private; lite startup **686 ms** / **163 MB WS** / **93 MB private**; 15/15 tests pass.

## Summary

| Phase | Outcome | Status |
|---|---|---|
| 0 | Local Git client, dark UI, tabs, branding | Complete |
| 1 | Clone, remotes, fetch/pull/push, auth via GCM | Complete |
| 2 | Bitbucket Cloud connect + repo picker + clone | Complete |
| 3 | Discard, amend, undo, stash, tags, commit details | Complete |
| 4 | Branch delete/rename, merge, rebase, cherry-pick, conflicts | Complete |
| 5 | Search, blame, hunk/line staging, side-by-side, shortcuts | Complete (perf benchmark deferred) |
| 6 | Tests, settings, file watching, logging, installer | Complete (light theme deferred) |
| 7 | GitHub/GitLab providers, worktrees | Partial (v0.3.0) |
| UI P0 | Diff hunk bars, word diff, gutters, multi-line staging, discard hunk, sidebar/shortcut polish | Complete (v0.4.0) |
| UI P1 | Drag/middle-click tabs + dirty dot, fuzzy palette, built-in conflict resolver, interactive rebase (pick/reword/squash/fixup/drop/reorder), line markers | Partial (v0.7.0) |
| P2 slice | Submodule manager (status, init/update) | Complete (v0.8.0) |
| P2 slice | Pull requests list + open in browser (GitHub/GitLab/Bitbucket) | Complete (v0.9.0) |
| Polish | GPG signing option, LFS pointer placeholder, settled docs | Complete (v1.0.0) |
| UI polish | Sync buttons left + icons, operation toasts, SourceTree-style icons | Complete (v1.1.0) |
| Performance | Inactive-tab suspension, ref-aware watcher, lite R2R build, benchmark script | Complete (v1.4.0) |
| Runtime | Retarget to .NET 10 LTS (supported) | Complete (v1.5.0) |
| 7+ | PR review, submodules/LFS/signing, interactive rebase, multi-window, light theme, conflict resolver | Deferred |

**Current backlog (not scheduled):** PR review across hosts, submodules / Git LFS / GPG signing, interactive rebase UI, multi-window + drag-reorder tabs, built-in conflict resolver, light theme, 50k-commit benchmark, compiling the Inno Setup installer, AI-assisted commit messages.
