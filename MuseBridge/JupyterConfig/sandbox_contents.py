#!/usr/bin/env python3
"""Sandbox ContentsManager for MuseUnleashed JupyterLab.

Blocks filesystem escape from SandboxDir through symlinks, Windows NTFS
junctions, mount points, or relative traversal on every Contents API call.

Note on honest security boundary:
This guards Jupyter's file browser and Contents API. Code executed inside
a Python kernel still runs under the Windows user's non-elevated Limited
token and is not jailed by this class.
"""
import ctypes
import os
import sys

_FILE_ATTRIBUTE_REPARSE_POINT = 0x0400
_INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF


def _is_reparse_point(path):
    """Return True if path is a symlink or Windows reparse point (junction/mount)."""
    try:
        if os.path.islink(path):
            return True
    except OSError:
        pass
    if sys.platform == "win32":
        try:
            k32 = ctypes.WinDLL("kernel32", use_last_error=True)
            k32.GetFileAttributesW.argtypes = [ctypes.c_wchar_p]
            k32.GetFileAttributesW.restype = ctypes.c_uint32
            attrs = k32.GetFileAttributesW(str(path))
            if attrs != _INVALID_FILE_ATTRIBUTES and (attrs & _FILE_ATTRIBUTE_REPARSE_POINT):
                return True
        except Exception:
            pass
    return False


def _norm_for_compare(path):
    return os.path.normcase(os.path.realpath(os.path.abspath(path)))


def is_path_within_root(root_dir, target_os_path, allow_reparse_inside_root=False):
    """Return (allowed: bool, reason: str) checking target_os_path stays inside root_dir.

    Checks:
      1. Logical normalized path stays inside root_dir (blocks '..' traversal).
      2. Real resolved path (following symlinks/junctions) stays inside real root_dir.
      3. Every path component from root_dir down to target_os_path is checked for
         symlinks / Windows NTFS reparse points (junctions); any reparse point
         resolving outside root_dir (or any reparse point at all when
         allow_reparse_inside_root is False) is rejected.
    """
    if not root_dir:
        return False, "SandboxDir root_dir is empty"
    real_root = _norm_for_compare(root_dir)
    abs_root = os.path.normcase(os.path.abspath(root_dir))
    abs_target = os.path.normcase(os.path.abspath(target_os_path))

    try:
        if os.path.commonpath([abs_root, abs_target]) != abs_root:
            return False, "path escapes SandboxDir via relative traversal"
    except ValueError:
        return False, "path is on a different drive than SandboxDir"

    real_target = _norm_for_compare(target_os_path)
    try:
        if os.path.commonpath([real_root, real_target]) != real_root:
            return False, "resolved target escapes SandboxDir"
    except ValueError:
        return False, "resolved target is on a different drive than SandboxDir"

    # Walk every component below root_dir to catch junctions/symlinks even on
    # non-existent child filenames (e.g. creating a file inside a junction).
    rel = os.path.relpath(os.path.abspath(target_os_path), os.path.abspath(root_dir))
    if rel not in (".", ""):
        cur = os.path.abspath(root_dir)
        for part in rel.split(os.sep):
            if not part or part == ".":
                continue
            cur = os.path.join(cur, part)
            if _is_reparse_point(cur):
                cur_real = _norm_for_compare(cur)
                try:
                    inside = os.path.commonpath([real_root, cur_real]) == real_root
                except ValueError:
                    inside = False
                if not inside or not allow_reparse_inside_root:
                    return False, "symlink or NTFS junction blocked inside SandboxDir"
    return True, ""


def assert_path_within_root(root_dir, target_os_path):
    """Raise PermissionError if target_os_path escapes root_dir or uses a junction/symlink."""
    ok, reason = is_path_within_root(root_dir, target_os_path, allow_reparse_inside_root=False)
    if not ok:
        raise PermissionError(
            "SandboxContentsManager blocked access: %s" % reason
        )


def _make_contents_manager_class():
    try:
        from tornado import web
        try:
            from jupyter_server.services.contents.filemanager import (
                AsyncFileContentsManager as _BaseManager,
            )
        except ImportError:
            from jupyter_server.services.contents.filemanager import (
                FileContentsManager as _BaseManager,
            )
    except ImportError:
        return None

    class SandboxContentsManager(_BaseManager):
        """FileContentsManager enforcing SandboxDir symlink/junction containment."""

        def _enforce_sandbox(self, api_path):
            os_path = super()._get_os_path(api_path)
            ok, reason = is_path_within_root(
                self.root_dir, os_path, allow_reparse_inside_root=False
            )
            if not ok:
                raise web.HTTPError(
                    403,
                    "Access outside SandboxDir is blocked (%s)." % reason,
                )
            return os_path

        def _get_os_path(self, path=""):
            return self._enforce_sandbox(path)

    return SandboxContentsManager


SandboxContentsManager = _make_contents_manager_class()
