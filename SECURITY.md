# Security

To report a security issue, open a GitHub issue that describes the problem without exploit details and asks for a private contact, or contact the maintainer, Aakash Singh Mutum, through the GitHub profile [@AakashMutum](https://github.com/AakashMutum). Please do not publish details until a fix is available.

## What convi does with your files and your PC

* **Files stay on your PC.** convi has no account, no telemetry and no upload. The only network requests are the update check, which asks GitHub for the latest convi release and sends nothing about you or your files, and the optional FFmpeg download in source builds, from the [BtbN FFmpeg builds](https://github.com/BtbN/FFmpeg-Builds) release on GitHub.
* **Updates are checked before they run.** convi downloads `convi-setup.exe` only from the release on GitHub and compares it with the release's `SHA256SUMS.txt`. A file that does not match is deleted and nothing is installed.
* **Originals are never changed.** Results are written to a temp file in the target folder and renamed into place when complete. An existing file is never overwritten; a new name such as `photo (2).webp` is used instead.
* **Untrusted files are opened in a separate process.** Every conversion runs in `convi-worker.exe` inside a Windows Job Object with a memory limit. A file that crashes a decoder ends that one job, not the app.
* **Per-user install.** The installer and the app write only under your user account (`%LOCALAPPDATA%\Programs\convi`, `%APPDATA%\convi`, `HKCU`).
* **One administrator prompt, for the right-click menu only.** Windows 11 shows top-level right-click entries only for packaged apps, so convi registers a small package (`ConviMenu.msix`) that points at its install folder. Registering it needs administrator rights once. The package holds only a manifest and a logo; the menu code is `ConviMenu.dll` from the install folder, which reads one registry value and starts `convi.exe` with the selected paths. Its publisher carries the OID Windows reserves for unsigned packages, so it can never pass for a signed one. Uninstalling convi removes it.

## Supported versions

Only the latest release gets fixes. Releases are built by GitHub Actions from a tag on `main`; each release lists SHA-256 checksums in `SHA256SUMS.txt`.

The installer, the portable ZIP and the package are not code-signed yet, so Windows SmartScreen may warn the first time.
