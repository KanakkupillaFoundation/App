# Android Publication Branching

Kanakkupilla uses repository branches as release-stage indicators and GitHub Environments as the approval and secret boundary for each Google Play track.

## Branches

| Branch | GitHub Environment | Google Play stage | API track |
| --- | --- | --- | --- |
| `main` | none | CI only; never publishes | none |
| `play-internal` | `play-internal` | Internal testing | `qa` |
| `play-alpha` | `play-alpha` | Closed testing | `alpha` |
| `play-beta` | `play-beta` | Open testing | `beta` |
| `play-production` | `play-production` | Production staged rollout | `production` |

Promotion should move in one direction:

```text
main -> play-internal -> play-alpha -> play-beta -> play-production
```

Use pull requests for each promotion so CI, review, and environment approvals are visible. Direct pushes to `play-*` branches should be avoided except for emergency recovery by a repository admin.

## Workflow Behavior

`android-ci.yml` runs quality gates on `main` and pull requests.

`android-publish.yml` publishes only when either:

- A workflow is manually dispatched with a selected track.
- A commit is pushed to `play-internal`, `play-alpha`, `play-beta`, or `play-production`.

Production publishes as an in-progress staged rollout by default. The manual workflow input defaults to a `0.1` rollout fraction, so production starts at 10% unless explicitly changed.

## GitHub Setup

Create these environments in `Kanakkupilla/App` under Settings > Environments:

- `play-internal`
- `play-alpha`
- `play-beta`
- `play-production`

For each environment, restrict deployment branches to the matching branch name. For example, `play-internal` should only allow the `play-internal` branch. Add required reviewers for `play-alpha`, `play-beta`, and especially `play-production`.

Protect these branches under Settings > Branches:

- `main`
- `play-internal`
- `play-alpha`
- `play-beta`
- `play-production`

Recommended branch protections:

- Require pull request before merging.
- Require at least one approval.
- Require `Android CI` to pass.
- Block force pushes and deletions.
- Require linear history if the team is comfortable with rebase/squash promotion.

## Required Secrets

Add these as environment secrets to every `play-*` environment. Environment secrets are preferred over repository secrets because they are only released to the workflow after the environment approval gate passes.

| Secret | Purpose |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | Base64 encoded upload keystore used to sign the AAB before upload. |
| `ANDROID_KEYSTORE_ALIAS` | Alias of the upload key inside the keystore. |
| `ANDROID_KEYSTORE_STORE_PASS` | Password for the keystore file. |
| `ANDROID_KEYSTORE_KEY_PASS` | Password for the key alias. |
| `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` | Full JSON key for the Google Cloud service account invited into Play Console. |

## How To Get The Android Upload Key

If the current Play app already has an upload key, keep using that key. If this is a new Play app or Google asks for a reset, create a new upload keystore:

```bash
keytool -genkeypair \
  -v \
  -keystore kanakkupilla-upload.jks \
  -alias kanakkupilla-upload \
  -keyalg RSA \
  -keysize 4096 \
  -validity 10000
```

Then encode it for GitHub:

```bash
base64 -i kanakkupilla-upload.jks | pbcopy
```

On Linux runners or workstations, use:

```bash
base64 -w 0 kanakkupilla-upload.jks
```

Save the alias as `ANDROID_KEYSTORE_ALIAS` and the passwords as the two password secrets. Store the original `.jks` outside the repository in a secure password manager or vault.

## How To Get The Play API JSON

1. Open Google Cloud Console and create or choose a project.
2. Enable the Google Play Android Developer API for that project.
3. Create a service account.
4. Create a JSON key for the service account.
5. Open Play Console > Users and permissions.
6. Invite the service account email as a user.
7. Grant app-level access to Kanakkupilla with permissions to manage releases on testing tracks and production.
8. Paste the full downloaded JSON into `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON`.

Use the least permissions that allow release edits, bundle upload, track update, validation, and commit.

## Play Console Setup

Confirm Play App Signing is enabled. The CI keystore should be the upload key, not the app signing key used by Google to sign delivered APKs.

Confirm the testing tracks exist:

- Internal testing uses API track `qa`.
- Open testing uses API track `beta`.
- Closed testing must be created manually; use the track name `alpha` so the API track matches the workflow.

Add testers or Google Groups for internal and closed testing before relying on those tracks.

## Research Anchors

- Google Play tracks and API track names: https://developers.google.com/android-publisher/tracks
- Google Play test setup: https://support.google.com/googleplay/android-developer/answer/9845334
- Google Play Developer API setup: https://developers.google.com/android-publisher/getting_started
- Google Play App Signing and upload keys: https://support.google.com/googleplay/android-developer/answer/9842756
- Android Publisher edit, bundle, track, validate, commit APIs: https://developers.google.com/android-publisher/api-ref/rest
- .NET Android CLI publishing and signing: https://learn.microsoft.com/en-us/dotnet/maui/android/deployment/publish-cli
- GitHub Actions environments: https://docs.github.com/en/actions/reference/workflows-and-actions/deployments-and-environments
- GitHub branch protection: https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches
