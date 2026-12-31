# Windows 1.1.0 release checklist

Term Organize is unofficial and is not affiliated with Northeastern University or Sandbox.

**Current state**. No stable tag, signed production build, public release, WinGet submission or Store submission has been made. Only Alex should authorize distribution. No purchase is required to review or test the branch.

| Step | Status | Evidence or next action |
| --- | --- | --- |
| 1. Reuse the installer work | done | Stacked on [PR #44](https://github.com/AlexmChadwick/term-organize-windows/pull/44). The package family remains `TermOrganize_wmazyzrpc95f0`. |
| 2. Check version, license and notices | done | Projects use 1.1.0. MSIX and Win32 use 1.1.0.0. Both downloads carry AGPL-3.0-only, NOTICE.md and dependency notices. The app, README and listing drafts identify the unofficial project. |
| 3. Test the release build | done | [Windows workflow](../.github/workflows/windows.yml) checks Core, MCP, package contents, unsigned fallback, disposable signing, x64 installation and portable smoke tests. ARM64 is built and inspected. |
| 4. Prepare release copy and channels | done | [Changelog](../CHANGELOG.md), [GitHub notes](RELEASE_NOTES_1.1.0.md), [Store copy](MICROSOFT_STORE_LISTING.md) and [WinGet templates](../winget/manifests/a/AlexmChadwick/TermOrganize/1.1.0/). |
| 5. Review source and identity | needs Alex | Review #44 first, then this change against the integrated base. Check final CI, license and attribution, privacy, rights to distribute the bundled course data and the source revision. |
| 6. Configure production signing | needs Alex | Choose the signing provider and package identity first. Publicly trusted code signing keys have had to stay in hardware crypto modules since the June 2023 CA/Browser Forum rules and are usually non-exportable, so an exportable PFX with subject `CN=Term Organize` may be unobtainable. Supply the two protected secrets below only after that choice. The old test secrets are never used for a release. |
| 7. Authorize the stable tag | needs Alex | Only after integration, confirm the reviewed commit and push the exact tag once. |
| 8. Sign and generate a GitHub draft | blocked | Requires step 7 and valid production credentials. The [release workflow](../.github/workflows/release.yml) signs both architectures, checks the files, writes checksums and creates a draft only. |
| 9. Verify final downloads | blocked | Requires the production build. Check signatures, clean installs and upgrade behavior on x64 and ARM64. |
| 10. Approve publication | needs Alex | Inspect the draft after step 9. Only Alex presses **Publish release**. |
| 11. Validate WinGet | blocked | Real hashes require signed files. Public download URLs require step 10. There is no automatic submission. |
| 12. Review Microsoft Store options | needs Alex | Resolve the AGPL question in [NOTICE.md](../NOTICE.md) before any Store work: app-store terms may conflict with the AGPL and only the copyright holders, including SearchNEU's, can grant an exception. Then confirm account, reserved name, identity, privacy policy, support, assets, capability explanation and distribution terms. |
| 13. Certify a Store package | blocked | Requires the Partner Center identity and a separate Store build. No Store upload or enrollment is automated. |

## 1 to 5. Reproduce review checks without releasing

Use the repository root, Python 3.12, .NET 9 SDK, GitHub CLI, actionlint and ShellCheck. In a POSIX shell on the shared build host keep native commands under the shared lock. The live test contacts public Banner endpoints. Windows Actions compiles the real WinUI and XAML on both architectures.

```bash
gh pr view 44 --json state,headRefOid,baseRefName
gh pr view release/windows-readiness --json url,isDraft,headRefOid,baseRefName
gh pr checks release/windows-readiness --watch
git diff --check origin/test/win-msix-packaging-verify...HEAD
python3 -m venv /tmp/term-organize-release
source /tmp/term-organize-release/bin/activate
python -m pip install --only-binary=:all: -r scripts/packaging-requirements.txt ruff mypy
python -B -m unittest discover -s scripts -p 'test_*.py'
python -B scripts/check_dashes.py
python -B scripts/prepare_release.py v1.1.0
ruff check scripts
mypy --check-untyped-defs scripts
actionlint
shellcheck scripts/*.sh
TERMORGANIZE_LIVE_BANNER=1 flock /workspace/.native-build.lock dotnet test TermOrganize.sln -c Release --nologo
flock /workspace/.native-build.lock dotnet build src/TermOrganize.App/TermOrganize.App.csproj -c Release -p:EnableWindowsTargeting=true -p:Platform=x64
```

To inspect a successful branch build without installing it, use a fresh output directory. On Windows the CI jobs also run `scripts/sign-windows.ps1 -TestArchitecture x64` or `arm64` against the staged inputs. The test signer is temporary. CI exports no certificate to the downloads.

```bash
run=$(gh run list --workflow windows.yml --branch release/windows-readiness --event push --commit "$(git rev-parse HEAD)" --status success --limit 1 --json databaseId --jq '.[0].databaseId')
test -n "$run" && gh run download "$run" -p 'term-organize-windows*' -D artifacts/review
python -B scripts/check_package.py x64 artifacts/review/term-organize-windows
python -B scripts/check_package.py arm64 artifacts/review/term-organize-windows-arm64
```

For a visual check of the x64 run, download its diagnostics.

```bash
gh run download "$run" -n ui-sweep -D artifacts/review/screenshots
gh run download "$run" -n selftest -D artifacts/review/selftest
grep -F 'SELFTEST OK' artifacts/review/selftest/selftest.log
```

Use only clean test profiles. Review the `ui-sweep` and `selftest` artifacts. Confirm that the footer, Settings, license, source link and widget give the right attribution. Settings should show Term Organize 1.1.0. Never attach a student PDF, backup or personal screenshot.

## 6. Production signing, Alex only

First choose the signing provider and the package identity, before creating any secret. Since June 1, 2023 the CA/Browser Forum rules require publicly trusted code signing private keys to be generated and held in hardware crypto modules, and providers describe those keys as non-exportable. An exportable, password-protected PFX from a public CA may therefore be unobtainable; treat that as the likely case, not an exception. The current [SignTool](https://learn.microsoft.com/en-us/dotnet/framework/tools/signtool-exe) integration needs one trusted, unexpired code signing certificate and private key in a password-protected PFX, and the subject must match the MSIX publisher `CN=Term Organize` exactly.

If the chosen provider cannot deliver that PFX, or the available signer has a different subject or uses non-exportable keys, stop before tagging. Review the signing provider and package identity, data migration, MCP paths, installer tests and WinGet family name together. Never substitute a test certificate, add a root or bypass trust checks.

In **Settings > Environments** create or review `windows-release`. Restrict deployment to approved release tags and set Alex as a required reviewer. Limit creation of release tags to trusted maintainers. Keep the private key off the checkout.

Use PowerShell with `WINDOWS_SIGNING_PFX_PATH` pointing to Alex's existing PFX outside the repository. The second command prompts for its password. Store only these two environment secrets. Do not put a password in a command, file, log or PR.

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes($env:WINDOWS_SIGNING_PFX_PATH)) | gh secret set WINDOWS_SIGNING_PFX_BASE64 --env windows-release
gh secret set WINDOWS_SIGNING_PFX_PASSWORD --env windows-release
gh secret list --env windows-release
```

CI imports the key into the disposable runner's current-user store, removes the temporary PFX, signs each app MSIX and portable EXE with SHA-256 and an RFC 3161 timestamp from DigiCert's documented HTTP endpoint, checks trust, signer identity and the timestamp, then removes the key. The disposable CI test signature is timestamped with the same endpoint, so the URL is exercised before any tag. The framework stays Microsoft-signed. CI never attaches the test installer, a certificate file or a private key.

## 7 and 8. Future tag and draft, Alex only

These commands are for a later approved release. Do not run them during readiness review. In a POSIX shell, set `APPROVED_SHA` to the full reviewed commit on main. Ensure that no stable tag or draft already exists. The tag is immutable for this procedure. Release candidate tags and mismatched versions fail the version check.

```bash
git fetch origin main
git show --no-patch --format=fuller origin/main
git ls-remote --tags origin refs/tags/v1.1.0
gh release list --limit 30
```

Only after approval and an empty stable tag lookup, run the following from the approved tree.

```bash
test "$(git rev-parse HEAD)" = "$APPROVED_SHA" &&
test "$(git rev-parse origin/main)" = "$APPROVED_SHA" &&
python -B scripts/prepare_release.py v1.1.0 &&
git tag -a v1.1.0 "$APPROVED_SHA" -m "Term Organize for Windows 1.1.0" &&
git push origin refs/tags/v1.1.0
```

Review the `windows-release` environment request against the tag SHA. Approve only the intended run. Use the following in the same shell after it appears in Actions.

```bash
run=$(gh run list --workflow release.yml --event push --commit "$APPROVED_SHA" --limit 1 --json databaseId --jq '.[0].databaseId')
test -n "$run" && gh run watch "$run" --exit-status
gh run view "$run" --web
```

### Unsigned fallback

With both secrets absent, only `unsigned-x64` and `unsigned-arm64` package artifacts are available. There is no GitHub draft or WinGet output. A partial secret pair, invalid signer, failed timestamp or failed verification fails the job. Never distribute unsigned outputs as signed releases. For isolated review, check the hashes and use the extracted portable ZIP only. The unsigned app MSIX is for inspection. The framework must still be signed.

```bash
gh run download "$run" -p 'unsigned-*' -D artifacts/fallback
for arch in x64 arm64; do
  dir="artifacts/fallback/unsigned-$arch"
  (cd "$dir" && sha256sum --check --strict SHA256SUMS) || exit 1
  python -B scripts/check_package.py "$arch" "$dir" --unsigned || exit 1
done
```

If signing was missing, Alex can configure the environment and rerun the original approved workflow with `gh run rerun "$run"` before a draft exists. Never move the tag. If the source needs a fix, stop and plan a new version.

## 9 and 10. Verify and approve the draft, Alex only

In a clean directory under the checkout use the successful signed run ID. Inspect the draft and the eight checksummed attachments plus `SHA256SUMS`. Confirm the GitHub source tree matches the tag and includes the build scripts, LICENSE, NOTICE.md and dependency notices.

```bash
gh release view v1.1.0 --json isDraft,tagName,assets,body
gh release download v1.1.0 --dir artifacts/final
(cd artifacts/final && sha256sum --check --strict SHA256SUMS)
python -B scripts/check_package.py x64 artifacts/final
python -B scripts/check_package.py arm64 artifacts/final
```

On each clean Windows test machine use Windows PowerShell with Windows SDK SignTool on PATH. Check the architecture, signature subjects and timestamps. Match the MSIX and portable signer. Compare the framework signature with Microsoft. Stop on any error.

```powershell
$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
$app = ".\artifacts\final\TermOrganize-v1.1.0-win-$arch"
$runtime = ".\artifacts\final\Microsoft.WindowsAppRuntime.1.8-win-$arch.msix"
Expand-Archive "$app.zip" ".\artifacts\portable-$arch"
$exe = ".\artifacts\portable-$arch\TermOrganize.App.exe"
foreach ($file in @("$app.msix", $exe, $runtime)) {
    signtool verify /pa /v $file
    if ($LASTEXITCODE) { throw "Verification failed for $file" }
}
Add-AppxPackage -Path "$app.msix" -DependencyPath $runtime
Get-AppxPackage -Name TermOrganize | Format-List PackageFamilyName,Version,Architecture,Status
Start-Process $exe -ArgumentList '--selftest', "$env:TEMP\TermOrganizeSmoke" -Wait
Get-Content "$env:TEMP\TermOrganizeSmoke\selftest.log"
```

Expect `TermOrganize_wmazyzrpc95f0`, version `1.1.0.0`, status `Ok` and `SELFTEST OK`. Launch the installed app from Start. Search, save a course, restart, review data, check the tray and quit. Test an upgrade on a disposable profile with a private backup. Older test builds may share this version or have a different signer. Check uninstall and recovery before advising users to remove an old build.

If anything fails, keep the draft private and record the failing run. After all checks, Alex can open `gh release view v1.1.0 --web`, confirm the wording and files, and press **Publish release**.

## 11. WinGet draft

The checked-in template uses explicit hash tokens. The signed workflow fills them from each final MSIX and its embedded signature in a separate `winget-draft` artifact. It targets `AlexmChadwick.TermOrganize` and the matching [Windows App Runtime 1.8.12](https://github.com/microsoft/winget-pkgs/tree/master/manifests/m/Microsoft/WindowsAppRuntime/1/8/1.8.12). Alex must check identifier availability, both URLs and hashes after publication.

In the POSIX shell from steps 7 and 8, run `printf '%s\n' "$run"` to display the approved signed run's `databaseId`. Paste that value at the PowerShell prompt below.

```powershell
$env:RELEASE_RUN_ID = Read-Host 'Paste the databaseId of the approved signed run'
if ($env:RELEASE_RUN_ID -notmatch '^[1-9][0-9]*$') { throw 'Expected a numeric run ID.' }
gh run download $env:RELEASE_RUN_ID -n winget-draft -D artifacts/winget
$manifest = 'artifacts/winget/manifests/a/AlexmChadwick/TermOrganize/1.1.0'
winget show --id AlexmChadwick.TermOrganize --exact --source winget
winget show --id Microsoft.WindowsAppRuntime.1.8 --exact --source winget
winget validate --manifest $manifest
foreach ($arch in 'x64','arm64') {
    $file = "TermOrganize-v1.1.0-win-$arch.msix"
    Invoke-WebRequest "https://github.com/AlexmChadwick/term-organize-windows/releases/download/v1.1.0/$file" -OutFile "$env:TEMP\$file"
    winget hash --file "$env:TEMP\$file" --msix
}
```

Compare both values with the matching installer entry. In a disposable Windows environment with local manifests enabled, run `winget install --manifest $manifest` on each architecture. Follow Microsoft's [validation](https://learn.microsoft.com/en-us/windows/package-manager/winget/validate) and [hash](https://learn.microsoft.com/en-us/windows/package-manager/winget/hash) guidance. Any community submission requires separate approval.

## 12 and 13. Microsoft Store draft

Before any Store work starts, resolve the licensing question in [NOTICE.md](../NOTICE.md): app-store terms may impose restrictions that conflict with the AGPL, and only the copyright holders (including SearchNEU's) can grant an exception for their code. Alex should review the [listing](MICROSOFT_STORE_LISTING.md) and [Microsoft checklist](https://learn.microsoft.com/windows/apps/publish/store-readiness-checklist). In Partner Center confirm the exact package name, publisher and publisher display name. Record the approved public privacy and support URLs, languages, markets, age rating questionnaire, pricing choice, rights and restricted capability justification. Select real screenshots from the reviewed build with no personal information.

```powershell
[xml]$manifest = Get-Content src/TermOrganize.App/Package.appxmanifest -Raw
$manifest.Package.Identity
$manifest.Package.Properties
$manifest.Package.Capabilities
```

Keep the direct-download identity separate. After identity review, prepare a Store-associated build and run the Windows App Certification Kit before considering submission. The Store-specific packaging command depends on that association. There is no Store credential, Store package or upload step in this workflow.
