# SPDX-License-Identifier: MIT
"""Thin Kanakkupilla command routing; all native algorithms remain shared."""
import argparse
import importlib.util
import os
from pathlib import Path
import sys

SCRIPTS = {
    "producer": "scripts/native/sqlcipher/build_sqlcipher.py",
    "checker": "scripts/native/android/verify-native-page-alignment.py",
}


def canonical_script(kind, framework_root=None):
    value = os.environ.get("InnvtFrameworkRoot") if framework_root is None else framework_root
    if not value:
        raise SystemExit("Set InnvtFrameworkRoot or pass --framework-root to an admitted Framework checkout.")
    if not Path(value).is_absolute():
        raise SystemExit("Framework root must be an explicit absolute directory.")
    # The caller separately authenticates this canonical helper before use.
    # Loading it is trusted source bootstrap, not root/source authentication.
    selector_path = Path(value) / "scripts/framework_root.py"
    spec = importlib.util.spec_from_file_location("_kanakkupilla_framework_root", selector_path)
    if spec is None or spec.loader is None:
        raise SystemExit(f"Canonical Framework selector is unavailable: {selector_path}")
    selector = importlib.util.module_from_spec(spec)
    try:
        spec.loader.exec_module(selector)
    except (ImportError, OSError) as error:
        raise SystemExit(f"Cannot load the canonical Framework selector: {error}") from error
    try:
        root = selector.resolve_framework_root(
            explicit_root=value,
            required_markers=("scripts/framework_root.py", SCRIPTS[kind]),
        )
    except selector.FrameworkRootError as error:
        raise SystemExit(f"Framework root: {error}") from error
    return root / SCRIPTS[kind]


def main(kind, arguments=None):
    if kind not in ("producer", "checker", "android", "validate"):
        raise SystemExit("Choose producer, checker, android or validate routing.")
    parser = argparse.ArgumentParser(add_help=False, allow_abbrev=False)
    parser.add_argument("--framework-root", default=None)
    options, forwarded = parser.parse_known_args(sys.argv[1:] if arguments is None else arguments)
    if kind == "validate":
        if forwarded:
            raise SystemExit("Root validation accepts only --framework-root; no native arguments.")
        canonical_script("producer", options.framework_root)
        canonical_script("checker", options.framework_root)
        return
    if kind == "android":
        # The canonical parser accepts long-option abbreviations; reject them too.
        if any(
            option.startswith("--") and len(option) > 2 and "--platform".startswith(option)
            for option in (value.split("=", 1)[0] for value in forwarded)
        ):
            raise SystemExit("The Android entrypoint fixes --platform android; do not override it.")
        forwarded = ["--platform", "android", *forwarded]
    target = canonical_script("producer" if kind == "android" else kind, options.framework_root)
    # Replace this routing process; the canonical producer owns its child lifecycle.
    os.execv(sys.executable, [sys.executable, str(target), *forwarded])


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: framework_sqlcipher_entrypoint.py <producer|checker|android> [arguments]")
    main(sys.argv[1], sys.argv[2:])
