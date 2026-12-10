"""Recoverable share passwords for administrators; login still uses a hash."""

import base64
import hmac
import json
import os
import threading
from pathlib import Path

from cryptography.fernet import Fernet, InvalidToken
from fastapi import HTTPException

from .config import settings

_key_lock = threading.Lock()


def _key(create=False):
    path = Path(
        settings.SHARE_SECRET_PATH
        or Path(settings.ADMIN_AUTH_PATH).with_name(".share-secret.key")
    )
    with _key_lock:
        if create and not path.exists():
            key = Fernet.generate_key()
            try:
                descriptor = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            except FileExistsError:
                pass
            else:
                with os.fdopen(descriptor, "wb") as stream:
                    stream.write(key)
                    stream.flush()
                    os.fsync(stream.fileno())
        return path.read_bytes()


def _cipher(create=False):
    return Fernet(_key(create))


def preview_credentials(username, password_hash):
    # The batch shares a salted hash. Rotating one device's password also
    # rotates its preview password, without changing other batch members.
    try:
        key = base64.urlsafe_b64decode(_key())
        if len(key) != 32:
            raise ValueError("Invalid share key")
        payload = ("wol/share-preview/v1\0" + username + "\0" + password_hash).encode()
        secret = base64.urlsafe_b64encode(hmac.digest(key, payload, "sha256")[:18]).decode()
        return {"preview_username": username + "-view", "preview_password": secret}
    except (OSError, ValueError):
        return {"preview_username": username + "-view", "preview_password": ""}


def seal_password(password, token):
    try:
        return (
            _cipher(create=True)
            .encrypt(json.dumps([token, password], ensure_ascii=False).encode())
            .decode()
        )
    except (OSError, ValueError):
        raise HTTPException(503, "分享密码保存暂不可用，请稍后重试") from None


def reveal_password(secret, token):
    if not secret:
        return ""
    try:
        context, password = json.loads(_cipher().decrypt(secret.encode()))
        return password if context == token and isinstance(password, str) else ""
    except (OSError, ValueError, TypeError, InvalidToken):
        return ""
