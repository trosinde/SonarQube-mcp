# Design

## Decisions

**Velopack, per user.** `vpk pack --packId SonarMcp` installs to `%LOCALAPPDATA%\SonarMcp\current\` (the
installer root of `CLAUDE.md`); user data stays in `%LOCALAPPDATA%\SonarMcpData\` and survives uninstall.
`VelopackApp.Build().Run()` is the first call in `Main`, so install/update/uninstall hooks run before WPF.
After install the Manager turns on "Start with Windows"; before uninstall it removes the Run entry.

**Updates.** The default feed is `github:trosinde/SonarQube-mcp` (public releases); `update.json` in the
data folder can set another source (folder, UNC, https) or `""` to turn updates off, and `checkOnStart`.
Before applying, the Manager asks the user, then asks all running servers to exit over the pipe (their exe
is replaced); if one stays, the update is aborted with a message. Velopack restarts the Manager with
`--minimized`. A copy not installed by Velopack (portable zip, developer build) shows "Updates: off".

**Portable zip.** Built from the same signed pack folder, without `Update.exe`; Velopack's own portable zip
is deleted because it would contain the updater.

**Signing.** signtool by thumbprint from `Cert:\CurrentUser\My`; the PFX is imported for the build and
removed in `finally`; the password is a `SecureString` and never on a command line. `vpk --signParams` signs
Velopack's copies (setup, update.exe, package). `Test-ReleaseSignatures.ps1` checks what ships: the setup,
every EXE in `lib/app` of the full package and every EXE in the zip; own executables must carry the release
thumbprint. Regular releases fail without a certificate; prereleases may be unsigned. The certificate is
self-signed, so the release runner trusts it for the check only.

**Manual PDF.** `ManualBuilder` takes `docs/manual/README.md` as title page and the chapters in the order of
its links, embeds images, shows missing ones as placeholders and rewrites links between chapters to
anchors. Edge prints it headless with a throwaway profile.

**Screenshots.** `tools/Screenshots` builds a complete Manager context on a temporary profile with
placeholder data (`FakeSonar`, instances on `example.local`, "Max Muster") and two simulated servers on a
private pipe, renders each page of the real `MainWindow` off screen at 2× and replaces the temporary profile
path with `C:\Users\max.muster`. It runs on Windows CI; pictures are committed from the artifact.

## Risks

- A self-signed certificate still triggers SmartScreen; the manual tells users how to check the thumbprint.
- Velopack's GitHub source uses the public API without token (rate limit 60 requests per hour per IP), which
  is enough for a check at start.
