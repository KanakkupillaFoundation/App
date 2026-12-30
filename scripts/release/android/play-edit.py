#!/usr/bin/env python3
"""Google Play Android Publisher edit helpers for Kanakkupilla releases."""

from __future__ import annotations

import argparse
import base64
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
from typing import Any

ANDROID_PUBLISHER_SCOPE = "https://www.googleapis.com/auth/androidpublisher"
TOKEN_URL = "https://oauth2.googleapis.com/token"
API_ROOT = "https://androidpublisher.googleapis.com/androidpublisher/v3/applications"
UPLOAD_ROOT = "https://androidpublisher.googleapis.com/upload/androidpublisher/v3/applications"
PLAY_TRACK_TO_API_TRACK = {
    "internal": "qa",
    "alpha": "alpha",
    "beta": "beta",
    "production": "production",
}


def b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).decode("ascii").rstrip("=")


def load_service_account() -> dict[str, Any]:
    raw_json = os.environ.get("GOOGLE_PLAY_SERVICE_ACCOUNT_JSON")
    json_file = os.environ.get("GOOGLE_PLAY_SERVICE_ACCOUNT_JSON_FILE")

    if raw_json:
        return json.loads(raw_json)
    if json_file:
        return json.loads(pathlib.Path(json_file).read_text(encoding="utf-8"))

    raise RuntimeError(
        "Set GOOGLE_PLAY_SERVICE_ACCOUNT_JSON or GOOGLE_PLAY_SERVICE_ACCOUNT_JSON_FILE."
    )


def access_token() -> str:
    account = load_service_account()
    now = int(time.time())
    header = {"alg": "RS256", "typ": "JWT"}
    claim = {
        "iss": account["client_email"],
        "scope": ANDROID_PUBLISHER_SCOPE,
        "aud": TOKEN_URL,
        "iat": now,
        "exp": now + 3600,
    }
    unsigned = f"{b64url(json.dumps(header, separators=(',', ':')).encode())}.{b64url(json.dumps(claim, separators=(',', ':')).encode())}"

    with tempfile.NamedTemporaryFile("w", encoding="utf-8", delete=False) as key_file:
        key_file.write(account["private_key"])
        key_path = key_file.name

    try:
        signature = subprocess.check_output(
            ["openssl", "dgst", "-sha256", "-sign", key_path],
            input=unsigned.encode("ascii"),
        )
    finally:
        pathlib.Path(key_path).unlink(missing_ok=True)

    assertion = f"{unsigned}.{b64url(signature)}"
    body = urllib.parse.urlencode(
        {
            "grant_type": "urn:ietf:params:oauth:grant-type:jwt-bearer",
            "assertion": assertion,
        }
    ).encode("utf-8")

    response = http_request(
        "POST",
        TOKEN_URL,
        token=None,
        body=body,
        content_type="application/x-www-form-urlencoded",
    )
    return response["access_token"]


def http_request(
    method: str,
    url: str,
    token: str | None,
    body: bytes | dict[str, Any] | None = None,
    content_type: str = "application/json",
) -> Any:
    data: bytes | None
    if isinstance(body, dict):
        data = json.dumps(body, separators=(",", ":")).encode("utf-8")
    else:
        data = body

    request = urllib.request.Request(url, data=data, method=method)
    request.add_header("Accept", "application/json")
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    if data is not None:
        request.add_header("Content-Type", content_type)

    try:
        with urllib.request.urlopen(request, timeout=240) as response:
            payload = response.read()
    except urllib.error.HTTPError as error:
        payload = error.read().decode("utf-8", errors="replace")
        print(f"Google Play API {method} {url} failed: {error.code}\n{payload}", file=sys.stderr)
        raise

    if not payload:
        return {}
    return json.loads(payload.decode("utf-8"))


def app_url(package_name: str, suffix: str = "") -> str:
    return f"{API_ROOT}/{urllib.parse.quote(package_name, safe='')}{suffix}"


def upload_url(package_name: str, suffix: str = "") -> str:
    return f"{UPLOAD_ROOT}/{urllib.parse.quote(package_name, safe='')}{suffix}"


def api_track_name(track: str) -> str:
    return PLAY_TRACK_TO_API_TRACK.get(track, track)


def create_edit(token: str, package_name: str) -> str:
    edit = http_request("POST", app_url(package_name, "/edits"), token)
    return edit["id"]


def list_tracks(token: str, package_name: str, edit_id: str) -> list[dict[str, Any]]:
    response = http_request("GET", app_url(package_name, f"/edits/{edit_id}/tracks"), token)
    return response.get("tracks", [])


def highest_version_code(tracks: list[dict[str, Any]]) -> int:
    highest = 0
    for track in tracks:
        for release in track.get("releases", []):
            for code in release.get("versionCodes", []):
                highest = max(highest, int(code))
    return highest


def command_highest_version_code(args: argparse.Namespace) -> int:
    token = access_token()
    edit_id = create_edit(token, args.package_name)
    print(highest_version_code(list_tracks(token, args.package_name, edit_id)))
    return 0


def command_upload(args: argparse.Namespace) -> int:
    token = access_token()
    edit_id = create_edit(token, args.package_name)
    api_track = api_track_name(args.track)
    current_highest = highest_version_code(list_tracks(token, args.package_name, edit_id))

    if args.version_code <= current_highest:
        raise RuntimeError(
            f"Version code {args.version_code} must be greater than active Play version code {current_highest}."
        )

    aab_path = pathlib.Path(args.aab)
    if not aab_path.exists():
        raise FileNotFoundError(f"AAB not found: {aab_path}")

    bundle = http_request(
        "POST",
        upload_url(
            args.package_name,
            f"/edits/{edit_id}/bundles?uploadType=media",
        ),
        token,
        body=aab_path.read_bytes(),
        content_type="application/octet-stream",
    )
    uploaded_code = int(bundle["versionCode"])
    if uploaded_code != args.version_code:
        raise RuntimeError(
            f"Uploaded bundle version code {uploaded_code} did not match expected {args.version_code}."
        )

    release: dict[str, Any] = {
        "name": f"{args.version_name} ({args.version_code})",
        "versionCodes": [str(args.version_code)],
        "status": "inProgress" if args.track == "production" else "completed",
        "releaseNotes": [{"language": args.language, "text": args.release_notes}],
    }
    if args.track == "production":
        release["userFraction"] = args.production_rollout_fraction

    track_body = {"track": api_track, "releases": [release]}
    http_request(
        "PUT",
        app_url(args.package_name, f"/edits/{edit_id}/tracks/{urllib.parse.quote(api_track, safe='')}"),
        token,
        body=track_body,
    )

    http_request("POST", app_url(args.package_name, f"/edits/{edit_id}:validate"), token)
    print(f"Validated Google Play edit {edit_id} for {args.track} ({api_track}).")

    if args.dry_run:
        print("Dry run requested; edit was validated but not committed.")
        return 0

    http_request("POST", app_url(args.package_name, f"/edits/{edit_id}:commit"), token)
    print(f"Committed Google Play edit {edit_id} to {args.track} ({api_track}).")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    subparsers = parser.add_subparsers(dest="command", required=True)

    highest = subparsers.add_parser("highest-version-code")
    highest.add_argument("--package-name", required=True)
    highest.set_defaults(func=command_highest_version_code)

    upload = subparsers.add_parser("upload")
    upload.add_argument("--package-name", required=True)
    upload.add_argument("--track", required=True, choices=("internal", "alpha", "beta", "production"))
    upload.add_argument("--aab", required=True)
    upload.add_argument("--version-code", required=True, type=int)
    upload.add_argument("--version-name", required=True)
    upload.add_argument("--release-notes", required=True)
    upload.add_argument("--language", default="en-IN")
    upload.add_argument("--production-rollout-fraction", type=float, default=0.1)
    upload.add_argument("--dry-run", action="store_true")
    upload.set_defaults(func=command_upload)

    args = parser.parse_args()
    return args.func(args)


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as ex:
        print(f"play-edit failed: {ex}", file=sys.stderr)
        raise SystemExit(1)
