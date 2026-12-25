# Local Jupyter Runtime & Safety Specification (jupyter)

This document specifies how MuseUnleashed runs and secures local JupyterLab on Windows and how Muse interacts with it through `jupyter/driver.py`, `jupyter/kernel.py`, `jupyter/wmi-run.ps1`, and `jupyter/cleanup-kernels.py`.

## Isolated `JupyterConfig` & server hardening

Tray launches Jupyter with `JUPYTER_CONFIG_DIR=<InstallRoot>\MuseBridge\JupyterConfig` and `JUPYTER_RUNTIME_DIR=<InstallRoot>\MuseBridge\Tray\runtime` so your personal `%USERPROFILE%\.jupyter` is never modified:

- **IPv4-only Tailnet bind:** `--ip=<tailscale-ipv4> --port=8888 --no-browser --ServerApp.port_retries=0` (never `0.0.0.0`, never IPv6 — verified by `scripts/check-all.py`).
- **Terminals disabled:** `ServerApp.terminals_enabled = False`.
- **Token auth disabled:** `IdentityProvider.token = ""` (locked 32+ char password only; no token URL backdoor).
- **XSRF & origin protection kept enabled:** `ServerApp.disable_check_xsrf = False`, `allow_origin = ""`, `allow_origin_pat = ""`. (`ServerApp.allow_remote_access = True` is required because the Muse cloud VM connects from another Tailscale IPv4 inside the WireGuard tunnel.)
- **Sandbox symlink/junction guard:** In `sandbox` mode, `MuseBridge/JupyterConfig/sandbox_contents.py` registers `SandboxContentsManager`, which resolves real paths and checks Windows NTFS reparse points (`FILE_ATTRIBUTE_REPARSE_POINT`) on every path component, blocking any symlink, junction, or `..` traversal escaping `SandboxDir` with HTTP 403. *(Honest boundary: this guards Jupyter's file browser and Contents API; kernel code still runs as your non-elevated Windows user and is not jailed.)*

## Command history (`MuseBridge/JupyterConfig/command_log.py`)

`jupyter_server_config.py` replaces Jupyter's kernel connection class with one that also writes down what it forwards. Muse's own code is not involved and needs no change.

- **What is recorded:** every `execute_request` (including silent ones and `user_expressions`) and debugger `evaluate` requests, with time, kernel ID, sender address, and code. When the reply arrives, a second line adds the status, the error type, and the duration.
- **What is not recorded:** output, error messages, and answers typed into `input()`. `python job.py` is recorded as that one line, not the contents of `job.py`. Files that Muse reads or writes through Jupyter's file API (`driver.api_*`) are not listed; `jupyter.log` notes the files that were written, but not the ones that were read.
- **Order:** the line is written before the kernel receives the command.
- **Masking:** `text_mask.py` masks passwords, tokens, keys, and hashes in the formats it recognizes before writing. A secret in an unknown format stays readable, so commands should never contain secrets. `MuseBridge/TextMask.cs` holds the same rules for the two Windows programs, and `tests/test_command_history.py` compares both.
- **Files:** `MuseBridge\CommandLog\commands.jsonl` (one JSON object per line), then `commands.1.jsonl` and `commands.2.jsonl` at 10 MB each. The oldest file is deleted. Code longer than 256 KB is cut and marked with `truncated_from`. `recorder-status.json` says whether recording works.
- **Permissions:** Setup creates the folder with the same ACL as `JupyterConfig`. If the folder is missing, nothing is recorded, because creating it at run time could make it readable by other accounts.
- **Fail open:** a recorder problem never blocks, delays, or changes a command. It is noted in `recorder-status.json`, the Companion App shows a warning, and `scripts/check-all.py` reports it under `command_history`.
- **Not an audit log:** in Full Mode, code runs as administrator and can change these files. Muse must never edit, clear, or switch off the history; that is up to the owner.

## Driver (`jupyter/driver.py`) & Kernel (`jupyter/kernel.py`) contracts

- **Protocol version guard:** `driver.DRIVER_PROTOCOL_VERSION` (currently `2`) must match `kernel.KERNEL_PROTOCOL_VERSION` (`2`); mismatches fail immediately with a plain update message.
- **Host allowlist & redirect guard:** `driver.py` rejects any `host` outside `100.64.0.0/10` or `*.ts.net` before making any network connection, and refuses cross-host/port/scheme redirects.
- **Schema version check:** `config.json` accepts legacy v1 and current v2 (`schema_version: 2`); unsupported future schema versions fail cleanly.
- **No silent file overwrite:** Use `driver.api_get_with_meta()` followed by `driver.api_put_text_checked()` (`expected_last_modified` / `expected_sha256`). If the user edited the file on their PC in the meantime, `ConflictError` stops the write instead of clobbering their work.
- **Safe large file transfers:** Use `driver.api_download_file()` and `driver.api_upload_file()` with the 50 MiB default limit (`TransferLimitError`) and SHA-256 verification (`IntegrityError`).
- **Stateless per-task kernels & auto-delete:** Always use `with JupyterKernel() as k:` per task (`weakref.finalize` acts as an atexit backstop). Kernel state never carries across unrelated tasks.
- **No automatic command resend on disconnect:** If the websocket drops after `execute_request` was transmitted, `kernel.py` raises `ConnectionLostUncertainError` — the command may already have taken effect on the PC, so callers MUST verify PC state/status files instead of resending blindly.
- **Timeout auto-interrupt:** On timeout, `kernel.py` calls `k.interrupt()` and verifies idle state (`last_timeout_idle_confirmed`); if idle cannot be confirmed, it warns explicitly that code may still be running.
- **Headless-only execution:** Every child process spawned inside a kernel MUST pass `creationflags=subprocess.CREATE_NO_WINDOW` (and `-NoProfile -WindowStyle Hidden` for PowerShell; never `os.system()`).
- **Cloud runtime dependency:** Muse's cloud VM needs `pip install websocket-client` for `jupyter/kernel.py`.

## WMI long tasks (`jupyter/wmi-run.ps1`) & manual kernel cleanup

- Deleting a kernel kills its entire detached process tree. Launch every long-running task via WMI `Win32_Process Create` (`ShowWindow = [uint16]0` + `powershell.exe -NoProfile -WindowStyle Hidden`) invoking `jupyter/wmi-run.ps1 -Wait` with **unique** `-StatusFile` and `-LogFile` paths per chat/task (prevents multi-chat collisions; masks secrets in status files; verifies PID + `started_at_utc` to prevent PID-recycling bugs).
- Monitor long WMI tasks with Muse's built-in 5-minute recurring timer and clear the timer immediately on completion/failure/kill (hung tasks killed with headless `taskkill /PID <PID> /T /F`).
- **Manual kernel cleanup (fallback only):** Normal code auto-deletes its own kernels. When leaked kernels exceed the `check-all` threshold (`> 10`), clean them manually via Tray **Check & Repair -> Clean Idle Kernels...** or `python jupyter/cleanup-kernels.py --dry-run` followed by `--i-confirm-long-tasks-are-wmi`. Keeps all `busy`, `starting`, and connected kernels plus the **newest 5 idle kernels** (`--keep 5`). Never auto-clean kernels without explicit confirmation.
