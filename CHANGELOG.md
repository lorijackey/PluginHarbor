# Changelog

## 0.2.0-beta.1

First public preview of the standalone Windows x64 utility.

- Identify plugin modules by inspecting DLL exports without loading plugin code.
- Preview files, keep plugin settings by default and verify backups before removal.
- Remove matching OBS 33 manager records for the last detected copy. Restore records by merging them with current settings.
- Browse backups, restore a previous installation or permanently delete a completed backup.
- Switch between English and Simplified Chinese.
- Keep settings and backup paths compatible with the earlier local builds.

The executable is unsigned. Installer registrations, shared dependencies in legacy folders and nonstandard settings can remain after removal.
