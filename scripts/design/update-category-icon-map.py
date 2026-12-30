#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Call the admitted shared Design helper; this host owns only its domain map and output path."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import stat
import types
import uuid


def snapshot(path, expected_sha):
    if len(expected_sha) != 64 or any(c not in "0123456789abcdef" for c in expected_sha):
        raise ValueError("An exact lowercase SHA-256 is required for each admitted input.")
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
    try:
        before = os.fstat(fd)
        if not stat.S_ISREG(before.st_mode) or before.st_size > 1_048_576:
            raise ValueError("Input must be a bounded ordinary source file.")
        with os.fdopen(fd, "rb", closefd=False) as stream:
            body = stream.read(1_048_577)
        after = os.fstat(fd)
        identity = lambda s: (s.st_dev, s.st_ino, s.st_size, s.st_mtime_ns, s.st_ctime_ns, s.st_mode)
        if identity(before) != identity(after) or len(body) != before.st_size:
            raise ValueError("Input changed during its bounded read.")
        if hashlib.sha256(body).hexdigest() != expected_sha:
            raise ValueError("Input does not match its admitted source pin.")
        return body
    finally:
        os.close(fd)

def publish_source(output_dir, body):
    directory = os.open(output_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    temporary = ".CategoryIconMap.g.cs.pending-" + uuid.uuid4().hex
    fd = None
    owned = None
    failures = []
    try:
        fd = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW,
                     0o644, dir_fd=directory)
        owned = os.fstat(fd)
        with os.fdopen(fd, "wb", closefd=False) as stream:
            stream.write(body)
            stream.flush()
        os.fsync(fd)
        written = os.fstat(fd)
        current = os.stat(temporary, dir_fd=directory, follow_symlinks=False)
        if (not stat.S_ISREG(current.st_mode) or current.st_nlink != 1
                or (current.st_dev, current.st_ino) != (owned.st_dev, owned.st_ino)
                or written.st_size != len(body)):
            raise RuntimeError("Owned temporary output changed before publication.")
        # Atomic no-replacement publication: a pre-existing final file is never overwritten.
        os.link(temporary, "CategoryIconMap.g.cs", src_dir_fd=directory,
                dst_dir_fd=directory, follow_symlinks=False)
        published = os.stat("CategoryIconMap.g.cs", dir_fd=directory, follow_symlinks=False)
        if (published.st_dev, published.st_ino) != (owned.st_dev, owned.st_ino):
            raise RuntimeError("Final output custody changed; retain the foreign file.")
        os.fsync(directory)
    except BaseException as failure:
        failures.append(failure)
    finally:
        try:
            if owned is not None:
                try:
                    current = os.stat(temporary, dir_fd=directory, follow_symlinks=False)
                except FileNotFoundError:
                    current = None
                if current is not None:
                    if (current.st_dev, current.st_ino) != (owned.st_dev, owned.st_ino):
                        raise RuntimeError("Temporary custody changed; retain the foreign file.")
                    os.unlink(temporary, dir_fd=directory)
                    os.fsync(directory)
        except BaseException as failure:
            failures.append(failure)
        try:
            if fd is not None:
                os.close(fd)
        except BaseException as failure:
            failures.append(failure)
        try:
            os.close(directory)
        except BaseException as failure:
            failures.append(failure)
    if len(failures) == 1:
        raise failures[0].with_traceback(failures[0].__traceback__)
    if failures:
        raise RuntimeError("Source output publication/cleanup failures in observed order.",
                           tuple(failures)) from failures[0]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("engine", "canonical", "host", "host-license"):
        parser.add_argument("--" + name, type=Path, required=True)
        parser.add_argument("--" + name + "-sha256", required=True)
    args = parser.parse_args()
    subjects = [(name, getattr(args, name.replace("-", "_")),
                 getattr(args, name.replace("-", "_") + "_sha256"))
                for name in ("engine", "canonical", "host", "host-license")]
    bodies = {name: snapshot(path, sha) for name, path, sha in subjects}
    license_text = bodies["host-license"].decode("utf-8")
    if not license_text.startswith("SPDX-License-Identifier: MIT\n"):
        raise ValueError("The exact owner-admitted MIT host-data licence sidecar is required.")

    # Execute only captured, authenticated owner code; do not reread/import a mutable source path.
    engine = types.ModuleType("innvt_admitted_design_engine")
    engine.__file__ = str(args.engine)
    exec(compile(bodies["engine"], str(args.engine), "exec"), engine.__dict__)
    generated = engine.render_icon_host_map(
        json.loads(bodies["canonical"]), json.loads(bodies["host"]),
        args.host_sha256, "Kanakkupilla.UI.Controls", "CategoryIconMap",
        host_data_license="MIT")
    if not generated.startswith("// SPDX-License-Identifier: MPL-2.0 AND MIT\n"):
        raise ValueError("The shared helper must preserve both generated-code and host-data licences.")
    header, rest = generated.split("\n", 1)
    provenance = ("// Canonical catalog SHA-256: " + args.canonical_sha256 + "\n"
                  "// Shared Design ENGINE SHA-256: " + args.engine_sha256 + "\n"
                  "// Host-data licence source SHA-256: " + args.host_license_sha256 + "\n")
    output_body = (header + "\n" + provenance + rest).encode("utf-8")
    for name, path, sha in subjects:
        if snapshot(path, sha) != bodies[name]:
            raise ValueError("Admitted source changed before output creation.")

    # This script is installed at App/scripts/design; it cannot select another product output.
    app_root = Path(__file__).resolve().parents[2]
    output_dir = app_root / "src/Kanakkupilla.UI/Controls"
    publish_source(output_dir, output_body)
    print(json.dumps({"status": "HOST_MAP_SOURCE_EMITTED_REQUIRES_LITERAL_SOURCE_REVIEW",
                      "inputs": {name: {"path": str(path), "sha256": sha} for name, path, sha in subjects},
                      "output": {"path": str(output_dir / "CategoryIconMap.g.cs"),
                                 "bytes": len(output_body), "sha256": hashlib.sha256(output_body).hexdigest()},
                      "licence": "MPL-2.0 AND MIT", "nativeOrRuntimeAcceptance": False}))


if __name__ == "__main__":
    main()
