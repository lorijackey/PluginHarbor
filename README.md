# PluginHarbor · Plugin Uninstaller & Backup Tool

**PluginHarbor is a standalone Windows app for managing third-party OBS Studio plugins.** It lists installed plugins, shows where they are installed, and previews the files and OBS records that will be removed.

Before uninstalling a plugin, PluginHarbor creates and verifies a local backup. You can restore the plugin later from **Backups**. Plugin settings are kept by default.

[简体中文](README.zh-CN.md) · [Changes](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

**Public preview · v0.2.0-beta.1** · Windows 10/11 x64 · .NET Framework 4.8 or 4.8.1 · English / 简体中文 · [MIT](LICENSE)

![PluginHarbor showing an example plugin library](docs/preview-en.png)

*The preview uses fictional plugin data. No plugins are bundled.*

## Try it

1. In **Releases**, open the **v0.2.0-beta.1** pre-release and download `PluginHarbor-0.2.0-beta.1-win-x64.zip`. GitHub's automatic source archives require a build.
2. Verify the ZIP against `SHA256SUMS.txt`, extract the entire archive to a separate folder and run `PluginHarbor.exe`. This build is unsigned. Keep the adjacent configuration file with the executable.
3. Confirm the OBS Studio installation root. Select **Portable mode** if appropriate and scan again. Scanning does not require elevation.
4. Choose a third-party plugin. Review **Preview uninstall**, including all paths and the number of OBS manager records affected. Leave plugin settings unchecked to keep them. Make an independent backup of important settings before testing.
5. Exit OBS Studio, then confirm **Back up and uninstall**. If a protected location denies access, review the executable and paths before retrying with administrator privileges.
6. Open **Backups** to inspect or restore a backup for the selected installation. A conflicting file or manager record blocks restoration. Permanently deleting a backup removes that recovery option.

## What changes on disk

- Discovery reads PE exports without loading plugin code. A matching file may still be disabled or incompatible. Built-in modules are protected by core location and a list of known names.
- A dedicated plugin folder under ProgramData or a portable installation is removed **with all its contents**. Review any custom files in that folder. Legacy installations group 32-bit and 64-bit DLLs, matching PDBs and the matching resource folder.
- Plugin settings are optional. Removing the final detected copy also clears matching OBS 33 entries from `plugin_manager/modules.json`. Restore merges the removed records without replacing unrelated entries.
- Backups and language preferences use `%LOCALAPPDATA%\ObsPluginManager\` for compatibility. Backups may contain credentials. Keep them private. The application works locally.
- The tool verifies file contents with SHA-256 and attempts rollback on failure. Recovery restores file contents, with no guarantee for ACLs, alternate data streams or all metadata. Keep OBS closed during file operations.

## Limits and test coverage

Legacy shared DLLs, installer registrations, services, external files and nonstandard settings can remain. Scripts, VST libraries and custom directories set through `OBS_PLUGINS_PATH` are outside the supported scan scope. The tool does not remove settings embedded in scenes. Multiple installations, inaccessible folders and external changes can affect detection.

Read-only scanning and preview were checked with OBS Studio 33.0.3 on Windows. File operations and record merging were tested with isolated fixtures. Compatibility with every plugin, OBS release and Windows build has not been verified.

## Build from source

Run in PowerShell at the repository root on Windows x64. The script uses the .NET Framework compiler and WPF assemblies. No NuGet download is needed.

```powershell
.\build.ps1
.\build.ps1 -Test
.\package.ps1
```

The executable is written to `bin`. Tests use disposable fixtures under `artifacts/tests` and require permission to create directory junctions there. The packaging script builds the application, writes source and Windows ZIPs under `dist` and generates SHA-256 checksums. For Visual Studio, open `PluginHarbor.csproj` with the .NET Framework 4.8 targeting pack installed.

## Project information

Use this repository's **Issues** for reproducible bugs and feature requests. Follow the [security reporting instructions](SECURITY.md) for sensitive issues.

The maintainer directed the requirements and tried earlier builds. OpenAI Codex generated most of the implementation, UI, tests and documentation. This independent utility is not affiliated with or endorsed by the OBS Project. No OBS Studio binaries or third-party plugins are distributed here.
