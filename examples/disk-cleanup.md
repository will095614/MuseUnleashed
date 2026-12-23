# Disk Cleanup (Example)

> **This is an optional example only, not a core module.** It demonstrates how to run a C: drive cleanup via MuseUnleashed local Jupyter. It is not required during installation.

## Prerequisites / inputs

- The local Jupyter bridge is working (see [docs/jupyter.md](../docs/jupyter.md) and [skills/muse-pc/SKILL.md](../skills/muse-pc/SKILL.md)).
- You know what targets to clean up (for example, temp files, the Recycle Bin, or old log files).
- **Confirm targets before cleaning up:** Show the user the exact paths and total size and get their confirmation of that list. Accidental deletions cannot be recovered; emptying the Recycle Bin is irreversible and needs its own explicit confirmation.

## Steps / rules / outputs

0. **Run everything headless:** Execute all inspection and cleanup commands strictly headless via local Jupyter (prefer pure Python stdlib; pass `creationflags=subprocess.CREATE_NO_WINDOW` if spawning any subprocess) so PowerShell/console windows never flash on the user's desktop.
1. List the target files and their sizes in read-only mode, and confirm the list is accurate.
2. Delete only files confirmed to be unneeded (such as temp files or expired logs).
3. Do not delete system files, files currently in use, or files whose purpose is uncertain.
4. Afterward, report how much space was freed and which files were deleted.

## Never delete

Windows and Program Files folders, the user profile root, OneDrive cloud placeholder files (not downloaded locally), and anything reached through a junction/symlink whose real target you have not verified. Report partial failures item by item (locked file, permission denied) instead of claiming the whole cleanup succeeded.
