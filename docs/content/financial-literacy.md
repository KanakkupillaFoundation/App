# Financial-Literacy Content Policy

Kanakkupilla ships a small offline financial-education surface. It must help a user understand the
app's arithmetic without selecting products, ranking actions, promising outcomes, or presenting
general material as personalized financial, investment, legal, or tax advice.

## Release Boundary

- The first-release reference manifest contains exactly four English (`en-IN`) items.
- The active inline guidance contains four contextual messages and one generic boundary message.
- Inline guidance has resource entries for every currently supported app language.
- The app never downloads, refreshes, or personalizes education content from a server.
- Content may use the user's saved values only to explain deterministic app calculations. It must
  not turn those values into a product or securities recommendation.

The English source set is maintainer-approved. The non-English strings are structurally complete,
but remain a public-release review gate until a proficient reviewer for each language confirms
meaning, tone, and the no-advice boundary. The project's current single-maintainer limitation is
also disclosed in `MAINTAINERS.md`.

## Owned Files

- `src/Kanakkupilla.UI/Assets/Data/financial-literacy.en-IN.json` is the canonical approved
  reference-content manifest.
- `src/Kanakkupilla.UI/Localization/Strings.*.axaml` owns localized inline guidance under the
  `Literacy.*` keys.
- `scripts/quality/validate-literacy-content.py` enforces the first-release editorial policy in CI.
- `tests/integration/Kanakkupilla.Infrastructure.Tests/Services/DailyTipServiceTests.cs` verifies runtime
  validation and database reconciliation.
- `tests/ui/Kanakkupilla.UI.Tests/LiteracyLocalizationTests.cs` verifies resource routing and coverage.

These paths require Code Owner review.

## Manifest Contract

Every manifest revision must include:

- a supported schema version and monotonically advanced content version;
- locale, approval status, review date, and named review owner;
- an explicit general-education and no-personalization boundary;
- HTTPS citations to primary official sources, with access dates;
- stable positive item IDs, approved categories, source references, and delivery-context keys.

The first-release validator rejects stale or draft review metadata, non-official source hosts,
undeclared citations, volatile rupee/percentage claims, recommendation language, guarantees,
return claims, and tax-limit copy. A contributor must revise the policy and its regression tests in
the same pull request before intentionally widening that boundary.

## Editorial Workflow

1. Open an issue describing the user context, learning objective, and why existing content is
   insufficient.
2. Draft neutral copy from current primary material published by an Indian regulator or another
   authority explicitly added to the validator policy.
3. Record every source and access date in the manifest. Do not copy long passages.
4. Have a financial-content reviewer confirm arithmetic, currency, jurisdiction, volatility, and
   the no-recommendation boundary.
5. Have a proficient language reviewer approve each changed translation. Machine-generated or
   unreviewed translation is not release evidence.
6. Advance `contentVersion`, update `reviewedOn` and `reviewOwner`, and run:

   ```bash
   python3 scripts/quality/validate-literacy-content.py
   scripts/quality/check-core.sh
   ```

7. Record the content version, reviewers, test result, and offline UI acceptance in the release
   evidence pack.

## Existing Databases

Deferred startup validates the bundled manifest, then synchronizes the reference table. It updates
approved rows, inserts new IDs, removes every obsolete ID from older corpora, and preserves display
history for approved IDs. This makes withdrawal effective for upgraded and restored databases
without changing user-owned financial records.

## Current Sources

- [SEBI: Financial Goals and Budgeting](https://investor.sebi.gov.in/moneymatters-budandfinangoal.html)
- [SEBI: Management of Income and Expenses](https://investor.sebi.gov.in/moneymatters-inc-exp.html)
- [RBI: Financial Awareness Messages](https://www.rbi.org.in/commonman/images/FAME%20Booklet%20second%20edition/FAME%20Booklet%20English/FAME30072020.pdf)

Source citation supports the general topic; it does not imply regulator endorsement of
Kanakkupilla or its wording.
