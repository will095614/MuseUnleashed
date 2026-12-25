#!/usr/bin/env python3
"""Command history for MuseUnleashed: records what Muse runs so the PC owner can read it.

``jupyter_server_config.py`` calls :func:`install`. Every request to run code passes through the
Jupyter server on this PC, so nothing on the cloud side has to cooperate, and each command is
written down *before* the kernel receives it.

What is stored: time, kernel, sender address, the code (secrets masked), and how it ended.
What is never stored: output, error messages, and answers typed into ``input()``.

Two promises that matter more than the record itself:

- **Fail open.** A recorder problem never blocks, delays, or changes a command. It is noted in
  ``recorder-status.json``, and the Companion App shows a warning.
- **Private folder only.** Setup creates ``MuseBridge\\CommandLog`` with a restricted ACL. If the
  folder is missing, nothing is recorded; creating it here could make it readable by other accounts.

Limits, stated plainly: this is not an audit log. In Full Mode a command runs as administrator and
could edit these files. A command such as ``python job.py`` is recorded as that one line; the
contents of ``job.py`` are not.
"""
import datetime
import json
import os
import sys
import time

from text_mask import mask_secrets

SCHEMA_VERSION = 1
LOG_NAME = "commands.jsonl"
STATUS_NAME = "recorder-status.json"
MAX_CODE_CHARS = 256 * 1024
MAX_FILE_BYTES = 10 * 1024 * 1024
KEEP_ROTATED = 2  # current file + 2 older ones = about 30 MB at most
_MASK_MARGIN = 4096
_PROBLEM_REPEAT_SECONDS = 60


def _utc_now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="milliseconds").replace("+00:00", "Z")


class CommandLogWriter:
    """Appends one JSON object per line and keeps the total size bounded."""

    def __init__(self, directory):
        self.directory = directory
        self.path = os.path.join(directory, LOG_NAME)
        self.started_at = _utc_now()
        self._last_problem = None
        self._last_problem_time = -_PROBLEM_REPEAT_SECONDS

    def begin(self):
        """Check that writing works and announce that recording is on. Raises on failure."""
        if not os.path.isdir(self.directory):
            raise FileNotFoundError("command history folder is missing: %s" % self.directory)
        with open(self.path, "ab"):
            pass
        self._write_status("recording", "")

    def command_started(self, msg_id, kernel_id, client, code, expressions=None):
        code = code if isinstance(code, str) else str(code)
        kept = mask_secrets(code[:MAX_CODE_CHARS + _MASK_MARGIN])[:MAX_CODE_CHARS]
        record = {
            "v": SCHEMA_VERSION, "event": "start", "id": msg_id, "time": _utc_now(),
            "kernel": kernel_id, "client": client, "code": kept,
        }
        if len(code) > MAX_CODE_CHARS:
            record["truncated_from"] = len(code)
        if expressions:
            text = json.dumps(expressions, ensure_ascii=False, sort_keys=True)
            record["expressions"] = mask_secrets(text[:MAX_CODE_CHARS])
        self._append(record)

    def command_finished(self, msg_id, status, error_name, seconds):
        record = {"v": SCHEMA_VERSION, "event": "end", "id": msg_id, "time": _utc_now(), "status": status}
        if error_name:
            record["error"] = str(error_name)[:120]
        if seconds is not None:
            record["ms"] = int(round(seconds * 1000))
        self._append(record)

    def problem(self, error):
        """Note a recorder failure without ever raising."""
        text = "%s: %s" % (type(error).__name__, error)
        now = time.monotonic()
        if text == self._last_problem and now - self._last_problem_time < _PROBLEM_REPEAT_SECONDS:
            return
        self._last_problem, self._last_problem_time = text, now
        try:
            print("MuseUnleashed: command history problem: %s" % mask_secrets(text), file=sys.stderr)
        except Exception:
            pass
        try:
            self._write_status("error", mask_secrets(text)[:500])
        except Exception:
            # A full disk still allows deleting. Without a status file the Companion App warns as well.
            try:
                os.remove(os.path.join(self.directory, STATUS_NAME))
            except OSError:
                pass

    def _append(self, record):
        # JSON escapes line breaks, so one record is always one line.
        line = (json.dumps(record, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8", "backslashreplace")
        try:
            size = os.path.getsize(self.path)
        except OSError:
            size = 0
        if size and size + len(line) > MAX_FILE_BYTES:
            self._rotate()
        for attempt in range(3):
            try:
                with open(self.path, "ab") as f:
                    f.write(line)
                break
            except PermissionError:
                # The Companion App may be clearing the history at this moment.
                if attempt == 2:
                    raise
                time.sleep(0.02)
        if self._last_problem is not None:
            self._last_problem = None
            self._write_status("recording", "")

    def _rotate(self):
        def older(n):
            return os.path.join(self.directory, "commands.%d.jsonl" % n)

        if os.path.exists(older(KEEP_ROTATED)):
            os.remove(older(KEEP_ROTATED))
        for n in range(KEEP_ROTATED - 1, 0, -1):
            if os.path.exists(older(n)):
                os.replace(older(n), older(n + 1))
        os.replace(self.path, older(1))

    def _write_status(self, state, error):
        if not os.path.isdir(self.directory):
            return
        path = os.path.join(self.directory, STATUS_NAME)
        tmp = path + ".tmp"
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            json.dump({"v": SCHEMA_VERSION, "state": state, "pid": os.getpid(),
                       "started_at": self.started_at, "error": error}, f)
        os.replace(tmp, path)


def _make_connection_class(writer):
    from jupyter_server.services.kernels.connection.base import (
        deserialize_binary_message,
        deserialize_msg_from_ws_v1,
    )
    from jupyter_server.services.kernels.connection.channels import ZMQChannelsWebsocketConnection

    class RecordingWebsocketConnection(ZMQChannelsWebsocketConnection):
        """Standard Jupyter kernel connection that also writes the command history."""

        def _open_commands(self):
            return self.__dict__.setdefault("_muse_open_commands", {})

        def _read_request(self, raw):
            if self.subprotocol == "v1.kernel.websocket.jupyter.org":
                _, parts = deserialize_msg_from_ws_v1(raw)
                return self.session.unpack(parts[0]), lambda: self.session.unpack(parts[3])
            msg = deserialize_binary_message(raw) if isinstance(raw, bytes) else json.loads(raw)
            return msg.get("header") or {}, lambda: msg.get("content") or {}

        def _note_request(self, raw):
            header, content_of = self._read_request(raw)
            kind = header.get("msg_type")
            if kind == "execute_request":
                content = content_of()
                code, expressions = content.get("code", ""), content.get("user_expressions")
            elif kind == "debug_request":
                # The debugger can evaluate code too.
                content = content_of()
                if content.get("command") != "evaluate":
                    return
                code, expressions = (content.get("arguments") or {}).get("expression", ""), None
            else:
                return
            msg_id = str(header.get("msg_id") or "")
            request = getattr(self.websocket_handler, "request", None)
            client = str(getattr(request, "remote_ip", "") or "")
            self._open_commands()[msg_id] = time.monotonic()
            writer.command_started(msg_id, self.kernel_id, client, code, expressions)

        def _note_reply(self, stream, raw):
            open_commands = self._open_commands()
            channel = stream if isinstance(stream, str) else getattr(stream, "channel", None)
            if not open_commands or channel not in ("shell", "control"):
                return
            _, parts = self.session.feed_identities(raw)
            if self.session.unpack(parts[1]).get("msg_type") not in ("execute_reply", "debug_reply"):
                return
            msg_id = str(self.session.unpack(parts[2]).get("msg_id") or "")
            if msg_id not in open_commands:
                return
            content = self.session.unpack(parts[4])
            seconds = time.monotonic() - open_commands.pop(msg_id)
            writer.command_finished(msg_id, content.get("status") or "ok", content.get("ename"), seconds)

        def _close_open_commands(self, status):
            open_commands = self._open_commands()
            while open_commands:
                msg_id, started = open_commands.popitem()
                writer.command_finished(msg_id, status, None, time.monotonic() - started)

        def handle_incoming_message(self, incoming_msg):
            try:
                self._note_request(incoming_msg)
            except Exception as exc:
                writer.problem(exc)
            return super().handle_incoming_message(incoming_msg)

        def handle_outgoing_message(self, stream, outgoing_msg):
            try:
                self._note_reply(stream, outgoing_msg)
            except Exception as exc:
                writer.problem(exc)
            return super().handle_outgoing_message(stream, outgoing_msg)

        def on_kernel_restarted(self):
            try:
                self._close_open_commands("kernel_restarted")
            except Exception as exc:
                writer.problem(exc)
            return super().on_kernel_restarted()

        def disconnect(self):
            # The result can no longer reach this connection; say so instead of guessing.
            try:
                gone = self.kernel_id not in self.multi_kernel_manager
                self._close_open_commands("kernel_closed" if gone else "disconnected")
            except Exception as exc:
                writer.problem(exc)
            return super().disconnect()

    return RecordingWebsocketConnection


def install(config_dir):
    """Return the connection class Jupyter should use. Raises if recording cannot start."""
    writer = CommandLogWriter(os.path.join(os.path.dirname(os.path.abspath(config_dir)), "CommandLog"))
    try:
        connection_class = _make_connection_class(writer)
        writer.begin()
    except Exception as exc:
        writer.problem(exc)
        raise
    return connection_class
