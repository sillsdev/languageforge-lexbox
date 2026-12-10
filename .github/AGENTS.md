# CI/CD and Deployment

GitHub Actions workflows and deployment. Full runs take 30-60+ min across Linux, Windows and macOS runners, so try workflow changes on a branch.

## 🔒 Cluster Access and Privacy (non-negotiable)

- **NEVER access a k8s cluster without explicit permission** for that specific cluster — no `kubectl`, `helm`, `k9s`, port-forwards, or log pulls. Production requires an instruction that explicitly names production. The only exception is a throwaway local cluster (e.g. kind) you started yourself.
- **Never push to the fleet repo** — pushing there IS deploying.
- **Everything from a real environment is private.** Logs, DB contents, project codes, project/language names, user names: none of it goes into GitHub issues/PRs/comments or anywhere else online. Full rules in the root `AGENTS.md` (🔒 Privacy and Production Access).

---

## Workflow Overview

### Build Workflows (Build + Test)

| Workflow | Triggers | What it does | Time |
|----------|----------|--------------|------|
| `pr.yaml` (`PR CI`) | Every PR, whatever its base branch, so stacked PRs too (also `labeled`/`unlabeled`) | The **PR tier**: detects affected projects with nx, then runs only the affected Linux jobs (.NET build + affected tests, viewer checks, viewer Playwright on Chromium, extension lint); escalation tiers add full-tier jobs. See [PR tier](#pr-tier-pryaml) | target < 10 min |
| `fw-lite.yaml` | FwLite code changes | Build .NET, run tests, build viewer, publish apps (the **full tier**, develop only; pull requests run `pr.yaml`) | ~40 min |
| `fw-lite-label.yaml` | PR labelled `ci:fw-lite` (and each push while labelled) | Calls `fw-lite.yaml` without releasing, so a PR gets the signed Mac DMG, Velopack pack and every smoke test that `pr.yaml` skips. Unlike `ci:full`, which only widens `pr.yaml` | ~40 min |
| `lexbox-api.yaml` | Called by others | Build API, run unit tests, build Docker image | ~15 min |
| `lexbox-ui.yaml` | Called by others | Build SvelteKit UI, build Docker image | ~10 min |
| `lexbox-fw-headless.yaml` | Called by others | Build FwHeadless Docker image | ~10 min |
| `lexbox-hgweb.yaml` | Called by others | Build hgweb Docker image | ~5 min |

### Integration & Deploy Workflows

| Workflow | Triggers | What it does |
|----------|----------|--------------|
| `integration-test.yaml` | Called by others | Run integration tests (except hg client tests) against an environment |
| `hg-client-test.yaml` | Called by `release-pipeline.yaml` | Run the hg client tests (`Category=HgIntegration`) from `backend/HgClientTests` with one hg version (3, 6 or 7) and the LibChorus FLEx Bridge shipped with it, against an environment |
| `integration-test-gha.yaml` | API/UI changes | Spin up K8s in GHA, run integration tests |
| `deploy.yaml` | Called by others | Deploy to K8s environment via fleet repo |
| `deploy-branch.yaml` | Manual | Deploy feature branch to develop |
| `release-pipeline.yaml` | Manual dispatch (develop only) | Release LexBox (build → test → deploy, then a `lexbox-v<date>-<sha>` GitHub release) and FW Lite with one shared version; publishes the docs site once the FW Lite release succeeds |
| `docs.yaml` | Docs PRs, release pipeline, manual dispatch | Build the docs site; publish to GitHub Pages when called by the release pipeline or dispatched on develop |

### Development Workflows

| Workflow | Purpose |
|----------|---------|
| `develop-api.yaml` | Quick API build for PRs |
| `develop-ui.yaml` | Quick UI build for PRs (`frontend/**` except the viewer, which `pr.yaml` covers) |
| `develop-fw-headless.yaml` | Quick FwHeadless build for PRs |

---

## Reading CI

Start with `.github/scripts/ci-logs.sh <run-id|run-or-job-url> [job-name-substring]`. It lists the jobs, then per failed job prints the failed steps, the `##[error]` lines and the lines before the first one, and saves the clean full log to a temp file (path printed). It works mid-run, where `gh run view --log-failed` refuses until the whole run ends and pads its output with `UNKNOWN STEP` setup noise. `--artifacts <dir>` downloads the integration tests' `*-k8s-logs` (pod describe + logs, usually the only real cause) and greps them for image-pull, OOM and probe failures.

- **Checks missing on a PR**: a CONFLICTING PR schedules none. Check `gh pr view <n> --json mergeable,statusCheckRollup` before waiting; merge develop first.
- **`startup_failure`** (no jobs, no annotations): the workflow YAML was rejected, e.g. a nested job asking for permissions its caller lacks. Run `actionlint`; the message is only on the run page.
- **Waiting**: one `gh run watch <id> -R sillsdev/languageforge-lexbox --exit-status` in the background (Monitor). Sleep loops hit the 10-minute Bash timeout.
- **Flaky or systemic?** `gh run list -R sillsdev/languageforge-lexbox -w "<workflow name>" -b develop --limit 5 --json databaseId,conclusion`, then run `.github/scripts/ci-logs.sh` on a failed develop run. Only when the same job fails with the same error on develop is it systemic: not your PR, and a re-run won't help. A different job or error on develop proves nothing about yours.

### Known flaky (ask the user to re-run once)

1. **cert-manager webhook CA race** (`GHA integration tests / dotnet`): `ClusterIssuer` apply fails with `x509: certificate signed by unknown authority` ~3 min in, pods still `ContainerCreating`. `setup-k8s` now waits for all cert-manager deployments plus `cmctl check api --wait=2m`; a rare repeat is still a flake.
2. **`MediaFileTests.UploadReplacementFile_TooLarge_ThrowsError`**: `HttpRequestException: Error while copying content to a stream` instead of the validation error (Failed: 1 / Passed: ~146).
3. **Docker Hub 429** (`setup-k8s` pod wait times out; `describe-*.txt` shows `429 Too Many Requests` pulling `postgres`/`busybox`/`maildev`): the kind node now pulls docker.io through `mirror.gcr.io` and falls back to Docker Hub only when the mirror doesn't have the image, so this should be rare.
4. **`SendNewProject_Big` `HTTP Error 502`** with no matching `unbundle` line in hgweb's log: a pooled lexbox→hgweb connection hit Apache's keep-alive close (was 5s). Apache now keeps idle connections 120s, longer than the proxy's 60s pool idle timeout; if it recurs, check the hgweb image under test has that `KeepAliveTimeout` and look for `Forwarder Failed` in lexbox-api's log.

### Known systemic (re-running won't help)

- **`ErrImagePull ... not found` for `lexbox-api`/`lexbox-ui`** in the k8s logs: images publish only for branches on `origin`. A fork PR, or a branch never pushed to origin, can't pass integration tests; ask the user to push the branch to origin.
- Not a failure: on frontend-only PRs `setup-k8s` logs that `lexbox-fw-headless`/`lexbox-hgweb` are unpublished at the PR version and keeps the `develop` tag (path filters skip those builds).


## Gotchas

- Outside a checkout (e.g. a scratch dir), pass `-R sillsdev/languageforge-lexbox` to `gh`; `gh run download` otherwise fails with "not a git repository".
- Workflows mix `.yml` (`codeql.yml`) and `.yaml`; glob `.github/workflows/*.y*ml`.
- `-p:` values containing `,` or `;` split into separate MSBuild switches (MSB1006): quote the whole `"-p:Name=a;b"` or write `;` as `%3B`.
- Multi-RID builds keep `RuntimeIdentifiers` in the csproj; a global `-p:RuntimeIdentifier(s)` leaks into referenced libraries (NETSDK1083). See the Mac Catalyst step in `fw-lite.yaml`.
- Log and artifact upload steps use `if: failure() || cancelled()`; `failure()` alone skips them when a job times out.
- .NET preview container images: use the `11.0` MCR tag; `11.0-preview` stopped tracking new previews.

## PR review feedback

Read freely; reply or resolve only when the user asks (public, see 🔒 above).

- Threads with resolution state: GraphQL `repository.pullRequest.reviewThreads { nodes { id isResolved path comments { nodes { databaseId body } } } }`. REST `gh api repos/sillsdev/languageforge-lexbox/pulls/<n>/comments` has the comments but no thread state.
- Reply: `gh api -X POST repos/sillsdev/languageforge-lexbox/pulls/<n>/comments/<comment-id>/replies -f body=...`.
- Resolve: GraphQL mutation `resolveReviewThread(input: {threadId: "<PRRT_...>"})`.
- PR branch "already used by worktree": `git checkout -B work origin/<branch>`, later `git push origin HEAD:<branch>`.

---

## Workflow Dependencies

```mermaid
flowchart TD
    RP[release-pipeline.yaml] -->|calls| API[lexbox-api.yaml]
    RP -->|calls| UI[lexbox-ui.yaml]
    RP -->|calls| FWH[lexbox-fw-headless.yaml]
    RP -->|calls with release: true| FWL[fw-lite.yaml]
    
    API --> IT[integration-test-gha.yaml]
    UI --> IT
    FWH --> IT
    
    IT --> DEP[deploy.yaml]
```

### FwLite

`fw-lite.yaml` runs on its own for CI (develop pushes and manual dispatch; pull requests run `pr.yaml` instead). Releases call it from `release-pipeline.yaml` with `release: true` and the shared `version`/`semver-version`; that's the only way to publish the GitHub/Play Store release. Its own manual dispatch can't release (it declares no inputs). The LexBox and FW Lite releases run in parallel; neither blocks the other.

- Core .NET build/tests run on Linux (`FwLiteCore.slnf`); MAUI build/tests on Windows only
- Has its own test suite
- Publishes standalone apps, not Docker images
- Does NOT deploy to K8s

### PR tier (`pr.yaml`)

`PR CI` is the trimmed, Linux-only job set every pull request runs; `fw-lite.yaml` and `platform.bible-extension.yaml` are the full tier, on develop pushes only. Its summary job `PR CI result` is the check to require on develop: a job skipped as "not affected" counts as passed.

- **Affected detection** is the nx graph (`nx` + `@nx/dotnet` at the repo root, graph-only: nothing builds or caches through nx). `.github/scripts/affected.sh` prints one JSON object (`projects`, `viewer`, `extension`, `everything`, `tiers`, `fallback`); `task ci:affected` runs the same script locally against `origin/develop` (`AFFECTED_BASE=<ref>` to override) and must give the same answer as the `detect` job. Any detector failure falls back to everything affected with a warning annotation. Rules live in the graph: `nx.json` `sharedGlobals` lists the shared files (props, `global.json`, solution files, lockfiles, nx config) that mark everything affected; `frontend/viewer/project.json` and `platform.bible-extension/project.json` register the two npm projects.
- **.NET**: `dotnet` builds `FwLiteCore.slnf` whole (EF-model and generated-TS drift checks stay unconditional) and tests only the affected test projects through a generated `FwLiteAffectedTests.slnf` (`.github/scripts/write-test-slnf.mjs`) with `--filter "Category!=Slow&Category!=Benchmark"`. `Slow` marks tests over ~20 s (`Sena3SyncTests`, `CanSyncRandomEntries`, `BulkCreateEntriesPerformance`, `GetEntryIndex_LargeList_ReturnsCorrectIndex`); the `slow-tests` tier runs them in a parallel job.
- **Viewer**: two jobs so wall clock is max, not sum: `viewer-checks` (i18n extract drift, viewer-only svelte-check and eslint, prettier, vitest on Chromium only via `VITEST_CHROMIUM_ONLY`, vite build) and `viewer-ui-tests` (Playwright, Chromium; `ci:webkit` adds WebKit). Firefox vitest stays on develop.
- **Escalation tiers** (`.github/ci-tiers/<name>/project.json`, README there): `slow-tests`, `maui-windows`, `e2e` fire by path rule; `webkit` by label only; the app smoke tiers `ios`, `mac`, `android` (build, launch, wait for "Viewer loaded"; the PR's Mac build is unsigned) by label or a change to their own `.github/scripts/smoke-<tier>.sh`; `web-linux` (publish FwLiteWeb linux-x64, launch under headless Chrome, `smoke-linux.sh`) the same way, plus whenever the viewer or `FwLiteWeb` is affected, shared files included; `full` on `pr.yaml` itself or the setup composites it shares with `fw-lite.yaml` (`.github/actions/setup-{frontend,playwright,dotnet-build}`). A `ci:<tier>` label does the same (`ci:full` = all) and re-triggers the run; shared-file changes run the whole PR tier but never escalate. When develop goes red on something the PR tier skipped, the fix is a one-line rule edit.
- **CI calls the script directly**, not `task ci:affected` (Taskfile prefixes output with the task name).
- History: dotnet-affected was prototyped against nx for this role (branch `claude/proto-affected-dotnet-affected-febda6`, commit `978a92bb7`) and lost: it is three files and ~3 s, but it missed a `Directory.Packages.props` bump entirely and cannot see the viewer; nx's MSBuild evaluation inputs attribute shared props to every project and the viewer is a real graph node. Delete that branch once `pr.yaml` is merged.

---

## Key Concepts

### Docker Images

All Docker images go to `ghcr.io/sillsdev/`:
- `lexbox-api`
- `lexbox-ui`
- `lexbox-fw-headless`
- `lexbox-hgweb`

Images are tagged with:
- Branch name (`develop`)
- PR number (`pr-123`)
- Commit SHA
- `latest` (release pipeline)

### Environments

| Environment | Domain | When deployed |
|-------------|--------|---------------|
| `develop` | develop.lexbox.org | Every develop push |
| `staging` | staging.languagedepot.org | Manual |
| `production` | lexbox.org | Manual with approval |

---

## Deployment Architecture

### Fleet Repo Pattern

Deployments work via a **separate fleet repository**:

1. Workflow builds Docker image
2. Workflow runs `kubectl kustomize` to generate `resources.yaml`
3. Workflow clones fleet repo
4. Workflow copies `resources.yaml` and updates image tag
5. Workflow pushes to fleet repo
6. K8s cluster watches fleet repo and applies changes

This separation provides:
- Audit trail of all deployments
- Ability to rollback by reverting fleet repo
- GitOps pattern

### Kustomize Structure

```mermaid
flowchart TD
    subgraph deployment/
        BASE[base/] -->|included by| DEV[develop/]
        BASE -->|included by| STG[staging/]
        BASE -->|included by| PROD[production/]
        BASE -->|included by| GHA[gha/]
        BASE -->|included by| LOCAL[local-dev/]
    end
    
    BASE --- B1[kustomization.yaml]
    BASE --- B2[lexbox-deployment.yaml]
    BASE --- B3[db-deployment.yaml]
    
    DEV --- D1[kustomization.yaml]
    DEV --- D2[patches...]
```

**Folder purposes:**
- `base/` - Shared K8s manifests
- `develop/` - Develop environment overlays
- `staging/` - Staging environment overlays  
- `production/` - Production environment overlays
- `gha/` - GitHub Actions K8s (for integration tests)
- `local-dev/` - Local development

Each environment folder:
- Includes `base/` via kustomization
- Applies environment-specific patches
- Sets environment-specific config

---

## Common Tasks

### "Add a new environment variable"

1. Add to `deployment/base/app-config.yaml` (if shared)
2. Or add to `deployment/<env>/app-config.yaml` (if env-specific)
3. Reference in deployment yaml if needed

### "Add a new service/container"

1. Create deployment yaml in `deployment/base/`
2. Add to `deployment/base/kustomization.yaml`
3. Add any env-specific patches

---

## FwLite CI Details (`fw-lite.yaml`)

This is the most complex workflow because it:
- Builds core .NET on Linux, MAUI on Windows
- Builds viewer (Node.js)
- Runs Playwright tests
- Publishes for 5 platforms (Windows, Mac x64, Mac ARM, Linux x64, Linux ARM)

### Jobs

| Job | Runner | Purpose |
|-----|--------|---------|
| `build-and-test` | ubuntu-latest | Core .NET build + tests (`FwLiteCore.slnf`) |
| `frontend` | ubuntu-latest | Build viewer, Playwright snapshots |
| `frontend-component-unit-tests` | ubuntu-latest | Vitest unit tests |
| `build-apple` | macos-latest | MAUI Release builds for iOS simulator + Mac Catalyst; signs Mac Catalyst with the SIL Developer ID, packs it with Velopack (`vpk`, notarized, with the Mac auto-update packages) and wraps that app in a notarized DMG when the signing secret is present (upstream), else unsigned compile check (fork PRs) |
| `launch-mac` | macos-latest + macos-15-intel | Checks Gatekeeper accepts the notarized DMG, then launches the app on each CPU and waits for its "Viewer loaded" log line (`.github/scripts/smoke-mac.sh`; upstream only; gates `create-release`) |
| `launch-ios` | macos-latest | Boots an iPhone simulator, installs the simulator build and waits for "Viewer loaded" (`.github/scripts/smoke-ios.sh`) |
| `launch-android` | ubuntu-latest | Boots an x86_64 emulator (API 35), installs the published APK and waits for "Viewer loaded" in logcat (`.github/actions/smoke-android`) |
| `publish-linux` | ubuntu-latest | Linux binaries; launches linux-x64 under headless Chrome and waits for its "Viewer loaded" log line (`.github/scripts/smoke-linux.sh`) |
| `publish-win` | windows-latest | MAUI tests, Windows MAUI publish + MSIX; launches the portable exe and waits for its "Viewer loaded" log line |
| `publish-win-web` | windows-latest | Windows FwLiteWeb (win-x64), signed; launches it under headless Chrome and waits for its "Viewer loaded" log line |
| `package-extension` | ubuntu-latest | Platform.Bible extension zip: bundles the `publish-win-web` and `publish-linux` outputs, stamps the build's version into `package.json` and `manifest.json`, packages with the extension's npm tooling |
| `create-release` | ubuntu-latest | Release runs only (`release: true`): GitHub release `v<date>-<sha>` with the installers, the Windows and Linux web zips and the extension zip; notes from `.github/release-fw-lite.yml` via `.github/actions/release-notes`, which also gives the Lexbox release its own range |

### Solution filters

- `FwLiteCore.slnf` — CI fast path (no MAUI projects)
- `FwLiteOnly.slnf` — local full build including MAUI

### Artifacts

The workflow produces:
- `fw-lite-viewer-js` - Built viewer (shared by publish jobs)
- `fw-lite-apple` - iOS simulator .app (zipped) + the universal (Intel + Apple Silicon) notarized Mac Catalyst `FieldWorksLite.dmg` and `velopack/` (the `.nupkg` and `releases.osx.json`/`assets.osx.json` the Mac app updates from, attached to the release) (or an unsigned arm64 Mac Catalyst .app zip on fork PRs)

### Two FW Lite releases on one day

The version comes from the release commit's UTC date (`YYYY.M.D`), so a second release that day gets the same Mac Velopack version as the first, and Macs already on the first don't update to it (older Macs do; other platforms are unaffected). It isn't a build failure. When the Macs need the second release, wait until the UTC date has changed, land a commit on `develop` (an empty commit works) and dispatch the release from it. Re-running the pipeline on the same commit gives the same version.
- `fw-lite-web-linux` - Linux binaries
- `fw-lite-web-win` - Windows FwLiteWeb binaries, signed
- `fw-lite-portable` - Windows portable app
- `fw-lite-msix` - MAUI installer
- `fw-lite-extension` - Platform.Bible extension zip (`lexicon_<YYYY.M.D>.zip`), attached to the FW Lite release

---

## Files Reference

### Deployment

| File | Purpose |
|------|---------|
| `deployment/base/kustomization.yaml` | Base K8s resources |
| `deployment/<env>/kustomization.yaml` | Env overlays |
| `deployment/gha/` | K8s config for GHA tests |

### Docker

| File | Purpose |
|------|---------|
| `backend/Dockerfile` | API image |
| `frontend/Dockerfile` | UI image |
| `backend/FwHeadless/Dockerfile` | FwHeadless image |
| `hgweb/Dockerfile` | hgweb image |
