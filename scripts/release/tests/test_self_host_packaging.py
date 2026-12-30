# SPDX-License-Identifier: MIT
from __future__ import annotations

import json
from pathlib import Path
import unittest


REPOSITORY_ROOT = Path(__file__).resolve().parents[3]
SELF_HOST_DIR = REPOSITORY_ROOT / "packaging" / "self-host"


class SelfHostPackagingTests(unittest.TestCase):
    def test_self_host_reference_bundle_is_complete_and_free_of_private_server_code(self) -> None:
        required = [
            "README.md",
            "capabilities.sample.json",
            "Caddyfile.example",
            "nginx.conf.example",
            "docker-compose.selfhost.yml",
        ]
        for filename in required:
            path = SELF_HOST_DIR / filename
            self.assertTrue(path.is_file(), f"Missing self-host artifact: {path}")
            text = path.read_text(encoding="utf-8")
            self.assertNotIn("Kanakkupilla.Server", text)
            self.assertNotIn("BEGIN PRIVATE KEY", text)
            self.assertNotIn("/Users/", text)

    def test_capabilities_sample_matches_gateway_v1_schema(self) -> None:
        payload = json.loads((SELF_HOST_DIR / "capabilities.sample.json").read_text(encoding="utf-8"))
        self.assertEqual(1, payload["protocolVersion"])
        self.assertEqual("ready", payload["gatewayStatus"])
        self.assertEqual([], payload["capabilities"])

    def test_proxy_examples_enforce_https_426_empty_get_and_redacted_logs(self) -> None:
        caddy = (SELF_HOST_DIR / "Caddyfile.example").read_text(encoding="utf-8")
        nginx = (SELF_HOST_DIR / "nginx.conf.example").read_text(encoding="utf-8")

        for text in (caddy, nginx):
            self.assertIn("426", text)
            self.assertIn("httpsRequired", text)
            self.assertIn("/api/v1/capabilities", text)
            self.assertIn("/health", text)
            self.assertIn("/ready", text)
            self.assertIn("400", text)
            self.assertIn("invalidRequest", text)

        self.assertNotIn("$args", nginx)
        self.assertNotIn("$http_authorization", nginx)
        self.assertIn("read_only: true", (SELF_HOST_DIR / "docker-compose.selfhost.yml").read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
