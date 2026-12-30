# Shared SQLCipher source and command entrypoints

The maintained producer, pinned manifest, entropy source and alignment checker
belong to the admitted Innvt Framework checkout. Kanakkupilla retains only thin
command routing; its existing local command paths do not own another algorithm.
Set `InnvtFrameworkRoot` to an explicit normalized absolute admitted checkout,
or pass `--framework-root` to a command. No organization-path or old binary
fallback is supplied. The locator checks selected script availability; the caller
must authenticate the actual canonical source/toolchain and coding release before
invocation. It does not bind mutable filesystem bytes or establish native output
provenance by itself.

The canonical paths are `scripts/native/sqlcipher/build_sqlcipher.py`, its
`sources.json` and `os_entropy.c`, `eng/SqlCipher.Native.targets`, and
`scripts/native/android/verify-native-page-alignment.py`. The source-only canonical
installation preserves SQLCipher4.19.0/SQLite3.53.4/LibTomCrypt1.18.2 and owns the
captured-checker input custody and bounded child lifecycle. See its README for
required pinned local checkouts, explicit tools, platform routes and notices.

`python3 scripts/native/sqlcipher/build_sqlcipher.py [--framework-root ROOT]`
forwards the producer arguments unchanged. The old Android rebuild path now
forwards to the same producer with `--platform android` fixed; supply every
required source/tool operand and an explicit fresh `--output`. Old positional
output syntax and default live-asset replacement are retired. This route retains
API31, NDK29.0.14206865, all four ABIs and requested16KiB/RELRO source policy;
there is no caller-selectable downgrade, fetch, cb4.5.2 generation or copied build
orchestration. The canonical producer currently requires each selected new output
to be below `<Framework>/artifacts/native/sqlcipher`; choose a distinct run leaf.
It never installs that output into `Native/SQLCipher`.

The local release checker path forwards archive arguments to the shared checker.
Existing verifier regression cases load that same canonical module using explicit
`InnvtFrameworkRoot`. CI/development must obtain and authenticate the checkout and
set this operand before using the commands or tests. The checker covers the two
64bit Android ABIs; this alone does not accept the two32bit outputs, APK ZIP
alignment, app/native compatibility, encryption, key custody or backup behavior.

The exact prior donor files and notices remain in immutable dated source evidence;
the accepted redirect unit retains their exact before copies. Removing the two
local policy/entropy source copies requires actual canonical six-source adoption
and completion of the enumerated consumer redirects plus the coherent Core/provider/native-input cutover. Existing licensed notices,
`Native/SQLCipher` binaries, dated G061/G062 source/runtime evidence and databases
remain retained until separately accepted replacement outputs and consumer graph.
This source unit performs no binary, package, source-checkout or evidence cleanup.

## Explicit root and CI admission

The non-executing `validate` locator mode checks the explicit root and both shared
script paths. Quality gates and AAB validation use it before their work; it does
not import the shared algorithms, build outputs or admit their runtime behavior.
An explicit `--framework-root` remains supported by producer/checker commands;
quality/test callers require the exported `InnvtFrameworkRoot` operand.

Core CI, Android CI and Android Publish use one local checkout action. Its
required `INNVT_FRAMEWORK_REPOSITORY` and full40hex `INNVT_FRAMEWORK_COMMIT`
repository variables must identify the published, owner-admitted Framework source.
The action selects that exact commit, requires a clean checkout and authenticates
the 29 source hashes in `.github/innvt-framework-native-source-pins.sha256`
before native checker tests or SDK/build commands. The root is explicitly
`$GITHUB_WORKSPACE/Dependencies/InnvtFramework`; no default branch, guessed remote,
organization path, alternate provider, native binary or mutable-version fallback
is selected. Source hashes are dated admitted inputs, never auto-refreshed.

The authentic published repository/full-commit operands are not yet supplied.
Owned Core and the coherent receiver package/provider/head source cutover are
installed and source-reviewed; restored and published graphs, native outputs,
selected toolchains and Windows profiles remain pending. This source hash list
and the thin entrypoints do not establish runnable CI or native acceptance. The
29 rows bind only the explicitly admitted dated source bodies, including the
current shared tooling, README and original NOTICE successors. A later owner
source change requires an explicit reviewed rebase and authentic commit before
execution; no hash mismatch is waived. No local policy/entropy source, historical
native binary or licensed notice is removed by this source reconciliation.

## Local corresponding-source delivery

A separately admitted local source distribution may use the matching-source
version `0.1.0-alpha.1+source.9b53df32ce4c6056`. Its expected archive is
`packaging/licenses/corresponding-source/kanakkupilla-corresponding-source.zip`,
641,715 bytes, with SHA-256
`a9f232ec010540d75aab30dcd0045cf97b2533217eddf62eef315018be0d800d`.
The matching sibling `corresponding-source/snapshot` contains 259 ordinary files;
admission requires the exact archive, source snapshot and source-component
manifest, safe unique members, original rights and independent actual readback.
This tuple identifies the separately reviewed local corresponding-source delivery;
actual delivery admission requires guarded copies and independent readback. Source
alone does not validate build output.

Supply the exact matching archive with each native distribution that relies on
this source identity. The notice renderer validates the supplied archive and
writes notices; it does not copy the archive into native output automatically.
Final export acceptance must verify the archive actually accompanies the artifact
and matches the named byte/hash tuple and recipient retrieval instructions.

This local route establishes only the separately admitted matching-source
delivery scope. Hosted CI still requires the authentic published repository and
full40hex commit above; neither operand is supplied by this ZIP. The immutable
29-row hash guard, selected toolchain/native-output holds and strict failure on
source mismatch remain unchanged. No runnable CI, package or native/runtime
acceptance is claimed by this source-delivery caption.
