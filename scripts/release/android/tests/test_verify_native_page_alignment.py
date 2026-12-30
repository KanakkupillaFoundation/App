from __future__ import annotations

import importlib.util
import pathlib
import struct
import sys
import tempfile
import unittest
import zipfile


sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[3] / "native"))
from framework_sqlcipher_entrypoint import canonical_script

SCRIPT_PATH = canonical_script("checker")
SPEC = importlib.util.spec_from_file_location("native_alignment", SCRIPT_PATH)
if SPEC is None or SPEC.loader is None:
    raise RuntimeError(f"Unable to import {SCRIPT_PATH}")
native_alignment = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = native_alignment
SPEC.loader.exec_module(native_alignment)


def elf64(
    alignment: int,
    *,
    virtual_address: int = 0,
    relro_address: int = 0,
    relro_size: int = 16 * 1024,
    load_memory_size: int = 16 * 1024,
    include_relro: bool = True,
) -> bytes:
    program_count = 2 if include_relro else 1
    header = bytearray(64 + 56 * program_count)
    header[:6] = b"\x7fELF\x02\x01"
    struct.pack_into("<Q", header, 32, 64)
    struct.pack_into("<H", header, 54, 56)
    struct.pack_into("<H", header, 56, program_count)
    struct.pack_into(
        "<IIQQQQQQ",
        header,
        64,
        1,
        5,
        0,
        virtual_address,
        virtual_address,
        len(header),
        load_memory_size,
        alignment,
    )
    if include_relro:
        struct.pack_into(
            "<IIQQQQQQ",
            header,
            64 + 56,
            native_alignment.PT_GNU_RELRO,
            4,
            0,
            relro_address,
            relro_address,
            relro_size,
            relro_size,
            1,
        )
    return bytes(header)


def artifact(
    path: pathlib.Path,
    native_binary: bytes,
    *,
    abis: tuple[str, ...] = ("arm64-v8a", "x86_64"),
) -> None:
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
        for abi in abis:
            archive.writestr(f"base/lib/{abi}/libfixture.so", native_binary)


class NativeAlignmentTests(unittest.TestCase):
    def test_accepts_16_kb_aligned_load_segment(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "good.aab"
            artifact(path, elf64(16 * 1024))

            self.assertEqual(2, native_alignment.verify_artifact(path))

    def test_rejects_4_kb_load_segment(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "bad.apk"
            artifact(path, elf64(4 * 1024))

            with self.assertRaisesRegex(
                native_alignment.VerificationError, "align=4096"
            ):
                native_alignment.verify_artifact(path)

    def test_rejects_incongruent_16_kb_segment(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "bad.aab"
            artifact(path, elf64(16 * 1024, virtual_address=4 * 1024))

            with self.assertRaises(native_alignment.VerificationError):
                native_alignment.verify_artifact(path)

    def test_rejects_missing_relro_segment(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "missing-relro.apk"
            artifact(path, elf64(16 * 1024, include_relro=False))

            with self.assertRaisesRegex(
                native_alignment.VerificationError, "missing PT_GNU_RELRO"
            ):
                native_alignment.verify_artifact(path)

    def test_accepts_aligned_relro_prefix_with_later_writable_data(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "aligned-relro.aab"
            artifact(
                path,
                elf64(
                    16 * 1024,
                    relro_address=0,
                    relro_size=16 * 1024,
                    load_memory_size=32 * 1024,
                ),
            )

            self.assertEqual(2, native_alignment.verify_artifact(path))

    def test_rejects_unaligned_relro_prefix_with_later_writable_data(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "bad-relro.aab"
            artifact(
                path,
                elf64(
                    16 * 1024,
                    relro_address=0,
                    relro_size=4 * 1024,
                    load_memory_size=16 * 1024,
                ),
            )

            with self.assertRaisesRegex(
                native_alignment.VerificationError,
                "PT_GNU_RELRO end is not 16 KB aligned",
            ):
                native_alignment.verify_artifact(path)

    def test_rejects_release_artifact_missing_required_abi(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "arm64-only.apk"
            artifact(path, elf64(16 * 1024), abis=("arm64-v8a",))

            with self.assertRaisesRegex(
                native_alignment.VerificationError,
                "missing required release ABI.*x86_64",
            ):
                native_alignment.verify_artifact(path)

    def test_rejects_archive_without_64_bit_native_libraries(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "empty.aab"
            with zipfile.ZipFile(path, "w") as archive:
                archive.writestr("base/manifest/AndroidManifest.xml", b"fixture")

            with self.assertRaisesRegex(
                native_alignment.VerificationError, "no arm64-v8a or x86_64"
            ):
                native_alignment.verify_artifact(path)


if __name__ == "__main__":
    unittest.main()
