# Public Release Security Checklist

Before publishing the App repository:

- Confirm no signing keys, keystores, certificates, provisioning profiles, API keys, tokens, or `.env` files are tracked.
- Rotate any key that was ever committed.
- Confirm private Requirements content is not copied into public docs.
- Confirm internal audits and operational notes are either removed or rewritten as public-safe documentation.
- Run `security.yml` and retain its full-history TruffleHog result. The gate disables remote secret
  verification and fails on both verified-pattern and unverified-pattern findings.
- Run restored NuGet vulnerability audits for core/Desktop, Android, and iOS/iPadOS graphs.
- Review dependency changes against the high/critical vulnerability and prohibited-license policy.
- Check the [distribution notice catalogue](../../packaging/licenses/README.md) against the actual
  restored production graphs, retain complete vendor licence/copyright bodies, and verify the
  packaged `dependency-licenses/THIRD-PARTY-NOTICES.txt` before distribution.
- Generate and validate the SPDX 2.3 SBOM, `SHA256SUMS`, and applicable GitHub/native provenance.
- Confirm `SECURITY.md` has a private vulnerability reporting path.
- Confirm issue templates warn users not to share private financial data.
