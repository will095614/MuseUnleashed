#!/usr/bin/env python3
"""Best-effort masking of passwords, tokens, and keys in text that will be stored or shown.

``MuseBridge/TextMask.cs`` implements the same rules for the Companion App and Setup.
``tests/test_command_history.py`` runs both on the same samples, so change them together.

Masking prefers hiding too much over too little. It cannot recognize every secret, which is
why the docs still tell Muse never to put secrets in a command.
"""
import re

_NAMES = (
    r"(?:hashed_password|pass(?:word|wd|phrase|code)|pwd|api[_-]?key|access[_-]?key|secret[_-]?key|"
    r"private[_-]?key|auth[_-]?key|client[_-]?secret|secret|token)"
)
_DQ = r'"[^"\\\r\n]*(?:\\.[^"\\\r\n]*)*"?'
_SQ = r"'[^'\\\r\n]*(?:\\.[^'\\\r\n]*)*'?"
# A bare value may not be a function call or an index such as open(...) or os.environ[...].
_BARE = r"""(?![A-Za-z_][\w.]*[(\[])[^\s"'&;,})]+"""
_VALUE = r"(?:" + _DQ + r"|" + _SQ + r"|" + _BARE + r")"
_END = r"(?![\s\S])"


def _hide(match):
    """Keep the name and the quotes, hide the value. Empty strings are not secrets."""
    head, value = match.group(1), match.group(2)
    quote = value[0] if value[0] in "\"'" else ""
    if quote and value in (quote, quote * 2):
        return match.group(0)
    return head + quote + "***" + quote


_RULES = (
    # Private key blocks, also when the end is missing.
    (re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|" + _END + r")"),
     "(private key hidden)"),
    # Password hashes.
    (re.compile(r"(?:argon2:)?\$argon2(?:id|i|d)\$[^\s\"'&;}]+", re.IGNORECASE), "argon2:***"),
    # https://user:password@host and https://long-token@host
    (re.compile(r"(\b[a-z][a-z0-9+.-]{0,20}://[^\s/:@\"']{0,200}:)([^\s/@\"']+)(?=@)", re.IGNORECASE), r"\1***"),
    (re.compile(r"(\b[a-z][a-z0-9+.-]{0,20}://)([^\s/:@\"']{20,})(?=@)", re.IGNORECASE), r"\1***"),
    # Tokens that are recognizable on their own.
    (re.compile(
        r"\b(?:gh[pousr]_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}|"
        r"sk-[A-Za-z0-9_-]{16,}|AIza[A-Za-z0-9_-]{30,}|ya29\.[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}|"
        r"(?:AKIA|ASIA)[A-Z0-9]{16}|tskey-[A-Za-z0-9-]{8,}|npm_[A-Za-z0-9]{30,}|pypi-[A-Za-z0-9_-]{20,}|"
        r"hf_[A-Za-z0-9]{20,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{4,})"),
     "***"),
    # Authorization: <scheme> <value>, and "Bearer <value>" anywhere.
    (re.compile(
        r"""(authorization["']?\s*[:=]\s*(?:[fFrRbBuU]{0,2}["'])?\s*(?:[A-Za-z]+\s+)?)([^\s"',;}]+)""", re.IGNORECASE),
     r"\1***"),
    (re.compile(r"(\bBearer\s+)([A-Za-z0-9._~+/=-]{8,})", re.IGNORECASE), r"\1***"),
    # name = value, name: value, "name": "value", name == value, $Name -eq value
    (re.compile(
        r"(" + _NAMES + r"""["']?(?:\s*:\s*(?:str|bytes|string|Optional\[\w+\]|(?:str|bytes)\s*\|\s*None)(?=\s*=))?"""
        r"(?:\s*(?:=>|:=|==|!=|=|:)\s*|\s+-(?:eq|ne)\s+)"
        r"""(?:[fFrRbBuU]{1,2}(?=["']))?)(""" + _VALUE + r")", re.IGNORECASE),
     _hide),
    # --password value, -Token value, /password value. An option starts a word, which also keeps
    # the search fast on long runs of hyphens.
    (re.compile(r"((?<![A-Za-z0-9-])(?:--?|/)[A-Za-z0-9-]{0,40}?" + _NAMES + r"\s+)(?!-)(" + _VALUE + r")", re.IGNORECASE), _hide),
    # ["--password", "value"]
    (re.compile(
        r"((?<![A-Za-z0-9-])--?[A-Za-z0-9-]{0,40}?" + _NAMES + r"""["']\s*,\s*[fFrRbBuU]{0,2})(""" + _DQ + r"|" + _SQ + r")", re.IGNORECASE),
     _hide),
    # Commands that take a secret without naming it.
    (re.compile(r"(\bConvertTo-SecureString\s+(?:-String\s+)?)(?!-)(" + _VALUE + r")", re.IGNORECASE), _hide),
    (re.compile(r"(\bsetx\s+[\"']?\w{0,60}?" + _NAMES + r"\w{0,20}[\"']?\s+)(" + _VALUE + r")", re.IGNORECASE), _hide),
    (re.compile(r"(\bnet(?:\.exe)?\s+user\s+[^\s/]+\s+)(?!/)(" + _VALUE + r")", re.IGNORECASE), _hide),
    (re.compile(r"(\s/rp\s+)(" + _VALUE + r")", re.IGNORECASE), _hide),
    (re.compile(r"((?:\s|^)(?:-u|--user)\s+[\"']?[^\s:\"'/\\]{1,100}:)([^\s\"']+)", re.IGNORECASE), r"\1***"),
)


def mask_secrets(text):
    """Return text with recognizable secrets replaced by ***."""
    if not text:
        return text
    for pattern, replacement in _RULES:
        text = pattern.sub(replacement, text)
    return text
