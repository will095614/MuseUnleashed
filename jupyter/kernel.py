#!/usr/bin/env python3
"""Execute Python code on the local Windows PC via MuseUnleashed Jupyter kernels.

De-secreted: host, ports, and password file come from ``config.json`` (see
``driver.py``); nothing is hardcoded here.

Safety and reliability invariants:
- Protocol compatibility check against ``driver.DRIVER_PROTOCOL_VERSION``:
  stops with a plain mismatch error if cloud driver and kernel helper are out
  of sync.
- Every ``JupyterKernel()`` creates a fresh ``python3`` kernel and deletes
  only its own kernel on ``close()`` (prefer ``with JupyterKernel() as k:``;
  ``weakref.finalize`` acts as an atexit/GC backstop). Kernel state never
  carries across unrelated tasks.
- Never auto-resends code when a websocket or connection drops mid-execution:
  raises ``ConnectionLostUncertainError`` so callers verify PC state instead
  of duplicating commands that may have already taken effect.
- Auto-interrupts on timeout and confirms idle state before reporting stopped.
- Long-running work must launch detached via ``wmi-run.ps1`` (deleting a
  kernel kills its detached process tree).
- Headless-only: every child process spawned inside a kernel must pass
  ``creationflags=subprocess.CREATE_NO_WINDOW`` (PowerShell also
  ``-NoProfile -WindowStyle Hidden``; WMI also ``ShowWindow = [uint16]0``).

Requires the ``websocket-client`` package (``import websocket``).
"""
import datetime
import json
import os
import socket
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
import weakref

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import driver

KERNEL_PROTOCOL_VERSION = 2


def check_protocol_compatibility():
    """Fail fast if driver.py and kernel.py are from mismatched updates."""
    drv_ver = getattr(driver, "DRIVER_PROTOCOL_VERSION", 1)
    if drv_ver != KERNEL_PROTOCOL_VERSION:
        raise RuntimeError(
            "MuseUnleashed driver/kernel protocol mismatch: driver.py is v%s "
            "but kernel.py expects v%s. Update both files together from the "
            "same repository commit before running commands."
            % (drv_ver, KERNEL_PROTOCOL_VERSION)
        )


class KernelDiedError(RuntimeError):
    """The kernel disappeared from the server while waiting for output."""


class ConnectionLostUncertainError(RuntimeError):
    """Websocket/network dropped after execute_request was sent.

    The command MAY already be running or have completed on the Windows PC.
    Callers MUST NOT automatically resend the command without first checking
    remote state or status files.
    """


_CLOSE_DELETE_ATTEMPTS = 3
_CLOSE_DELETE_RETRY_DELAY_SECONDS = 1
_TIMEOUT_INTERRUPT_WAIT_SECONDS = 10
_TIMEOUT_INTERRUPT_POLL_INTERVAL = 0.5


def _cleanup_kernel(ws_box, session_obj, kernel_id):
    """Close websocket and delete kernel on the server."""
    ws = ws_box[0]
    ws_box[0] = None
    if ws is not None:
        try:
            ws.close()
        except Exception:
            pass
    if not kernel_id:
        return
    last_error = None
    for attempt in range(1, _CLOSE_DELETE_ATTEMPTS + 1):
        try:
            session_obj._api("DELETE", "/api/kernels/%s" % kernel_id)
            return
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return
            last_error = e
            print(
                "warning: DELETE kernel %s failed (attempt %d/%d): %s"
                % (kernel_id, attempt, _CLOSE_DELETE_ATTEMPTS, e),
                file=sys.stderr,
            )
            if attempt < _CLOSE_DELETE_ATTEMPTS:
                time.sleep(_CLOSE_DELETE_RETRY_DELAY_SECONDS)
        except Exception as e:
            last_error = e
            print(
                "warning: DELETE kernel %s failed (attempt %d/%d): %s"
                % (kernel_id, attempt, _CLOSE_DELETE_ATTEMPTS, e),
                file=sys.stderr,
            )
            if attempt < _CLOSE_DELETE_ATTEMPTS:
                time.sleep(_CLOSE_DELETE_RETRY_DELAY_SECONDS)
    print(
        "warning: could not delete kernel %s after %d attempts: %s; "
        "it may still be running on the server -- sweep it with "
        "cleanup-kernels.py or Tray Fix"
        % (kernel_id, _CLOSE_DELETE_ATTEMPTS, last_error),
        file=sys.stderr,
    )


class _Session:
    """One logged-in Jupyter HTTP session."""

    def __init__(self, config=None):
        check_protocol_compatibility()
        self.opener, self.cj, self.base = driver.login_session(config)
        self.cookie_header = driver.cookie_header(self.cj)

    def _api(self, method, path, body=None):
        url = self.base + path
        data = json.dumps(body).encode() if body is not None else None
        req = urllib.request.Request(url, data=data, method=method)
        req.add_header("Content-Type", "application/json")
        xsrf = driver._xsrf(self.cj)
        if xsrf:
            req.add_header("X-XSRFToken", xsrf)
        with self.opener.open(req, timeout=30) as r:
            raw = r.read().decode("utf-8")
            return json.loads(raw) if raw else {}


class JupyterKernel:
    def __init__(self, config=None):
        check_protocol_compatibility()
        self.ws = None
        self._ws_box = [None]
        self.kernel_id = None
        self._closed = False
        self._finalizer = None
        self.last_timeout_idle_confirmed = None
        self.session_obj = _Session(config=config)
        k = self.session_obj._api("POST", "/api/kernels", {"name": "python3"})
        self.kernel_id = k["id"]
        self._finalizer = weakref.finalize(
            self, _cleanup_kernel, self._ws_box, self.session_obj, self.kernel_id
        )
        try:
            self._connect_ws()
        except BaseException:
            self.close()
            raise

    def _connect_ws(self):
        import websocket
        ws_url = (
            self.session_obj.base.replace("http://", "ws://")
            + "/api/kernels/%s/channels" % self.kernel_id
        )
        phost, pport = driver.proxy_parts(
            urllib.parse.urlparse(self.session_obj.base).hostname)
        kwargs = {
            "cookie": self.session_obj.cookie_header,
            "timeout": 30,
        }
        if phost:
            kwargs.update({"http_proxy_host": phost, "http_proxy_port": pport})
        self.ws = websocket.create_connection(ws_url, **kwargs)
        self._ws_box[0] = self.ws
        self.session = uuid.uuid4().hex
        self._drain_startup()

    def _drain_startup(self):
        self.ws.settimeout(3)
        try:
            while True:
                msg = json.loads(self.ws.recv())
                if msg.get("msg_type") == "status" and msg["content"].get(
                    "execution_state"
                ) == "idle":
                    break
        except Exception:
            pass

    def _query_kernel_status(self):
        """Return (alive, execution_state) from a single REST lookup."""
        if self._closed or not self.kernel_id:
            return False, None
        try:
            info = self.session_obj._api("GET", "/api/kernels/%s" % self.kernel_id)
            return True, info.get("execution_state")
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return False, None
            return True, None
        except Exception:
            return True, None

    def _kernel_alive(self):
        alive, _ = self._query_kernel_status()
        return alive

    def state(self):
        """Return this kernel's execution_state ('idle'/'busy'/'starting'/...) or None."""
        if self._closed or not self.kernel_id:
            return None
        _, exec_state = self._query_kernel_status()
        return exec_state

    def _wait_for_idle_after_interrupt(self, msg_id, out, err,
                                       wait_seconds=None,
                                       poll_interval=None):
        import websocket

        if wait_seconds is None:
            wait_seconds = _TIMEOUT_INTERRUPT_WAIT_SECONDS
        if poll_interval is None:
            poll_interval = _TIMEOUT_INTERRUPT_POLL_INTERVAL
        wait_deadline = time.time() + max(0.0, wait_seconds)
        ws_usable = self.ws is not None
        confirmed_idle = False
        last_state = None
        timeout_excs = (websocket.WebSocketTimeoutException, TimeoutError, socket.timeout)

        while time.time() < wait_deadline and not confirmed_idle:
            remaining = wait_deadline - time.time()
            if remaining <= 0:
                break
            if ws_usable:
                self.ws.settimeout(min(poll_interval, max(0.05, remaining)))
                try:
                    msg = json.loads(self.ws.recv())
                    mt = msg.get("msg_type")
                    content = msg.get("content", {})
                    if mt == "stream":
                        (out if content.get("name") == "stdout" else err).append(
                            content.get("text", "")
                        )
                    elif mt == "execute_result":
                        out.append(content.get("data", {}).get("text/plain", ""))
                    elif mt == "error":
                        err.append("\n".join(content.get("traceback", [])))
                    elif mt == "status" and content.get("execution_state") == "idle":
                        if (msg.get("parent_header") or {}).get("msg_id") == msg_id:
                            confirmed_idle = True
                            last_state = "idle"
                            break
                    continue
                except timeout_excs:
                    pass
                except Exception:
                    ws_usable = False

            alive, exec_state = self._query_kernel_status()
            if not alive:
                raise KernelDiedError(
                    "kernel %s died while waiting for idle after timeout "
                    "interrupt of execute_request %s" % (self.kernel_id, msg_id)
                )
            if exec_state is not None:
                last_state = exec_state
            if exec_state == "idle":
                confirmed_idle = True
                break
            if not ws_usable:
                sleep_for = min(poll_interval, max(0.0, wait_deadline - time.time()))
                if sleep_for > 0:
                    time.sleep(sleep_for)

        if not confirmed_idle:
            alive, exec_state = self._query_kernel_status()
            if not alive:
                raise KernelDiedError(
                    "kernel %s died while waiting for idle after timeout "
                    "interrupt of execute_request %s" % (self.kernel_id, msg_id)
                )
            if exec_state is not None:
                last_state = exec_state
            if exec_state == "idle":
                confirmed_idle = True
        return confirmed_idle, last_state

    def interrupt(self):
        """Send an interrupt request to this kernel via Jupyter REST API."""
        if self._closed or not self.kernel_id:
            raise RuntimeError("cannot interrupt a closed kernel")
        self.session_obj._api("POST", "/api/kernels/%s/interrupt" % self.kernel_id)

    def restart(self):
        """Restart this kernel via Jupyter REST API and reconnect its websocket."""
        if self._closed or not self.kernel_id:
            raise RuntimeError("cannot restart a closed kernel")
        if self.ws is not None:
            try:
                self.ws.close()
            except Exception:
                pass
            self.ws = None
            self._ws_box[0] = None
        self.session_obj._api("POST", "/api/kernels/%s/restart" % self.kernel_id)
        self._connect_ws()

    def execute(self, code, timeout=300):
        """Run code once (never auto-resends on disconnect).

        Returns (combined_text, error_text_or_None, timed_out).
        Raises ConnectionLostUncertainError if the websocket drops after the
        request was transmitted, so callers inspect PC state instead of
        re-executing commands that may already have taken effect.
        """
        if self._closed or self.ws is None:
            raise RuntimeError("cannot execute on a closed kernel")
        import websocket

        self.last_timeout_idle_confirmed = None

        msg_id = uuid.uuid4().hex
        req = {
            "header": {"msg_id": msg_id, "msg_type": "execute_request",
                       "username": "muse", "session": self.session,
                       "date": datetime.datetime.now(
                           datetime.timezone.utc).isoformat().replace(
                               "+00:00", "Z"),
                       "version": "5.3"},
            "parent_header": {}, "metadata": {},
            "content": {"code": code, "silent": False, "store_history": False,
                        "user_expressions": {}, "allow_stdin": False},
            "channel": "shell",
        }
        self.ws.send(json.dumps(req))
        out, err = [], []
        deadline = time.time() + timeout
        idle = False
        consecutive_errors = 0
        while time.time() < deadline and not idle:
            remaining = deadline - time.time()
            if remaining <= 0:
                break
            self.ws.settimeout(min(10, max(0.1, remaining)))
            try:
                msg = json.loads(self.ws.recv())
                consecutive_errors = 0
            except (websocket.WebSocketTimeoutException, TimeoutError, socket.timeout):
                if not self._kernel_alive():
                    raise KernelDiedError(
                        "kernel %s died while waiting for output of "
                        "execute_request %s" % (self.kernel_id, msg_id)
                    )
                continue
            except Exception as e:
                if not self._kernel_alive():
                    raise KernelDiedError(
                        "kernel %s died while waiting for output of "
                        "execute_request %s" % (self.kernel_id, msg_id)
                    )
                consecutive_errors += 1
                if isinstance(e, websocket.WebSocketConnectionClosedException) or consecutive_errors >= 3:
                    raise ConnectionLostUncertainError(
                        "websocket connection lost for kernel %s after sending "
                        "execute_request %s (%s); command may already have taken "
                        "effect on the PC -- do NOT automatically resend without "
                        "verifying remote state first."
                        % (self.kernel_id, msg_id, e)
                    ) from e
                time.sleep(0.5)
                continue
            mt = msg.get("msg_type")
            content = msg.get("content", {})
            if mt == "stream":
                (out if content.get("name") == "stdout" else err).append(content.get("text", ""))
            elif mt == "execute_result":
                out.append(content.get("data", {}).get("text/plain", ""))
            elif mt == "error":
                err.append("\n".join(content.get("traceback", [])))
            elif mt == "status" and content.get("execution_state") == "idle":
                if (msg.get("parent_header") or {}).get("msg_id") == msg_id:
                    idle = True
        if not idle and not self._kernel_alive():
            raise KernelDiedError(
                "kernel %s died while waiting for output of "
                "execute_request %s" % (self.kernel_id, msg_id)
            )
        if not idle:
            interrupt_sent = False
            interrupt_error = None
            try:
                self.interrupt()
                interrupt_sent = True
            except urllib.error.HTTPError as e:
                if e.code == 404:
                    raise KernelDiedError(
                        "kernel %s died during timeout interrupt for "
                        "execute_request %s" % (self.kernel_id, msg_id)
                    )
                interrupt_error = e
            except Exception as e:
                if not self._kernel_alive():
                    raise KernelDiedError(
                        "kernel %s died during timeout interrupt for "
                        "execute_request %s" % (self.kernel_id, msg_id)
                    )
                interrupt_error = e

            if interrupt_sent:
                confirmed_idle, final_state = self._wait_for_idle_after_interrupt(
                    msg_id, out, err
                )
            else:
                alive, final_state = self._query_kernel_status()
                if not alive:
                    raise KernelDiedError(
                        "kernel %s died during timeout interrupt for "
                        "execute_request %s" % (self.kernel_id, msg_id)
                    )
                confirmed_idle = final_state == "idle"

            self.last_timeout_idle_confirmed = confirmed_idle
            if confirmed_idle:
                if interrupt_sent:
                    print(
                        "warning: execute() timed out after %ss on kernel %s; "
                        "auto-interrupt sent and kernel confirmed idle."
                        % (timeout, self.kernel_id),
                        file=sys.stderr,
                    )
                else:
                    print(
                        "warning: execute() timed out after %ss on kernel %s; "
                        "auto-interrupt request failed (%s), but kernel state "
                        "is now confirmed idle."
                        % (timeout, self.kernel_id, interrupt_error),
                        file=sys.stderr,
                    )
            else:
                if interrupt_sent:
                    warn_msg = (
                        "execute() timed out after %ss on kernel %s; "
                        "auto-interrupt was sent, but kernel did not confirm "
                        "idle within %ss (state=%s) -- code may STILL BE "
                        "RUNNING. Do not report it stopped; check k.state() "
                        "and call k.restart() or k.close() before reusing."
                        % (timeout, self.kernel_id,
                           _TIMEOUT_INTERRUPT_WAIT_SECONDS, final_state)
                    )
                else:
                    warn_msg = (
                        "execute() timed out after %ss on kernel %s; "
                        "auto-interrupt failed (%s) and kernel idle could not "
                        "be confirmed (state=%s) -- code may STILL BE RUNNING. "
                        "Do not report it stopped; check k.state() and call "
                        "k.interrupt(), k.restart(), or k.close()."
                        % (timeout, self.kernel_id, interrupt_error, final_state)
                    )
                print("warning: " + warn_msg, file=sys.stderr)
                if err and not err[-1].endswith("\n"):
                    err.append("\n")
                err.append(warn_msg)
        return "".join(out), "".join(err) or None, not idle

    def close(self):
        if self._closed:
            return
        self._closed = True
        if self._finalizer is not None:
            self._finalizer.detach()
            self._finalizer = None
        self.ws = None
        _cleanup_kernel(self._ws_box, self.session_obj, self.kernel_id)

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()
        return False


def main():
    try:
        with JupyterKernel() as k:
            print("kernel:", k.kernel_id)
            out, err, to = k.execute(
                "import sys, os\n"
                "print(sys.executable)\n"
                "print(sys.platform)\n"
                "print(os.getcwd())\n"
            )
            print("--- out ---")
            print(out)
            print("--- err ---")
            print(err)
            print("timed_out:", to)
    except KernelDiedError as e:
        print("ERROR: kernel died:", e, file=sys.stderr)
        sys.exit(1)
    except Exception as e:
        print("ERROR: could not create/run kernel:", e, file=sys.stderr)
        print("If this is HTTP 500, kernels may have accumulated: run "
              "Tray Fix or preview jupyter/cleanup-kernels.py --dry-run "
              "before deleting anything.", file=sys.stderr)
        sys.exit(1)
    print("closed")


if __name__ == "__main__":
    main()
