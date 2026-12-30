# Distribution notices

`THIRD-PARTY-NOTICES.txt` contains the application's exact MIT licence followed by component
mappings and complete vendor licence and redistribution-notice bodies. It includes dependency
and native runtime notices, the custom SQLCipher distribution and the OFL licence for the Inter
fonts embedded in `Avalonia.Fonts.Inter`. The existing `font-licenses/` resources also retain the
Noto and Roboto notices.

Only the generated plain text is packaged. Android places it in `assets/dependency-licenses/`
(under `base/` in an AAB), iOS in `dependency-licenses/`, macOS in
`Contents/Resources/dependency-licenses/`, and other desktop payloads in `dependency-licenses/`.
These are host resources; they do not change the shared UI assembly or require a network service.

## Source and regeneration

`catalog.json` records exact reviewed package identities, restored content hashes, metadata,
production profile membership and full-body mappings. `sources/` preserves the original licence
bytes with immutable origin and hash records. Identical bodies are stored once, with every
component explicitly mapped to them. `provenance.json` records the generated text hash and byte
ranges for each unchanged body. The catalogue and provenance remain source evidence.

After reviewing every changed dependency and its full attribution requirements, update the
catalogue and pinned source texts. Regenerate without network access from the App directory:

Before either command below, admit the complete source snapshot and version-matched source
availability for each covered group. The current local corresponding-source manifest is admitted;
current package-graph, generated-output and packaged-byte checks remain pending.

```bash
python3 scripts/release/generate-dependency-notices.py \
  --source-components packaging/licenses/shared-source-components.json
```

Check the generated files and actual restored graphs with:

```bash
python3 scripts/release/generate-dependency-notices.py --check \
  --source-components packaging/licenses/shared-source-components.json \
  --assets android=src/Kanakkupilla.Platform.Android/obj/project.assets.json \
  --assets ios=src/Kanakkupilla.Platform.iOS/obj/project.assets.json \
  --assets macos=src/Kanakkupilla.Platform.Desktop/obj/project.assets.json
```

Each assets file must come from the corresponding production restore; the generic Desktop graph
does not establish native macOS or Windows coverage. A platform runner may check just its own
profile. Unknown packages, changed package content, missing bodies or stale generated output fail
the check. Generation is an authoring step; it is not an app startup dependency.

## Framework and App covered source

`shared-source-components.json` is a separate admitted local corresponding-source manifest.
It binds the twelve selected Framework project identities and the local helper-produced
`CategoryIconMap.g.cs` covered-file group to the admitted Framework and five App source members, exact
original rights, source inventories and a version-matched distributed archive. The matching ZIP
requires actual recipient supply and independent readback before delivery admission. This local
source identity does not establish a current dependency graph. The existing 130-package,
11-supplement, 35-body catalogue and generated outputs retain the earlier reviewed production
graphs until the final authenticated restore and licence review after coding.

The owned-package association must match the catalogue's exact package identity and version.
The retained catalogue names SQLitePCLRaw.core 2.1.11, while the admitted owned-source
association names 3.0.6-innvt.owned2. The generator therefore rejects this dated/current
combination. Final task G063.18.04 refreshes the catalogue from the authenticated current
production restores, then regenerates and checks both outputs through the existing producer.
Source-snapshot, attribution-body and archive maintenance can proceed before that final phase.

The same generator accepts `--source-components packaging/licenses/shared-source-components.json`.
An assets file containing any `Innvt.Framework.*` project fails without that manifest. Once the
registered local covered file exists, omitting the manifest also fails without an assets argument.
The existing package-only mode stays compatible when neither condition is present. Existing
release callers must supply the ready manifest operand before final notice validation; copying
the old notice or omitting the new option cannot establish current source coverage.

A ready manifest must bind an admitted, ordinary source snapshot with exact build/configuration,
project, source-file, original licence-evidence and provenance hashes. Framework project identities
and references must match their XML and the supplied assets profiles; the `.cs`, `.axaml`, `.c` and `.h` inventory
must cover the project source directories. Per-file original SPDX evidence must agree with the
declared file licence and its source header when present. Final MSBuild input selection and
corresponding-source admission still require source review; the offline validator does not run
MSBuild or establish rights by inspecting a root licence.

MIT, MPL-2.0 and Apache-2.0 source families remain distinct. The Framework root MIT notice does
not relicense covered Aquavelle files or Tapal controls. The generated host map's MPL-2.0 AND MIT
header does not change the MIT licence of its raw host map; Google geometry remains Apache-2.0
in Design. Original notices and modification provenance are retained verbatim. Distinct Tapal and
Google Apache licence bodies remain distinct even though both use the same licence identifier.
Original product-specific references inside source notices do not declare those products'
dependency inventories to be shipped in Kanakkupilla.

Each source group needs explicit version-matched recipient source availability. A distributed ZIP
must have an exact admitted hash, safe unique members and the exact recorded covered sources,
notices and provenance. Alternatively, independently admit a public immutable repository/revision
and the matching snapshot; the offline validator checks the exact revision operand but cannot
prove remote availability. Framework and App groups use separate identities when their origins
differ. No release URL or generated-source hash is guessed. A planned group, empty inventory,
missing availability, altered notice or omitted App covered-file group fails closed.

The one existing renderer appends these source mappings, availability instructions and complete
original bodies; the one provenance output binds their separate source identities and byte ranges.
The existing head resources and artifact verifier continue to distribute/check that same plain
text. Latest restored package/runtime/native attribution, actual source export, regeneration and
packaged-byte validation remain final-stage work. No About feature or second notice renderer is
introduced.

## Release coverage

The catalogue describes the actual reviewed Android, iOS simulator and native macOS dependency
graphs. Package metadata can include assets for other runtimes without establishing that those
assets are shipped. Windows, Linux and other unproduced profiles require fresh graph and licence
review before distribution; copying this file alone does not certify their attribution.

The shared artifact verifier compares the packaged bytes with the reviewed text and rejects
missing, empty, changed, symlinked or duplicate archive entries. Native signatures, SPDX SBOMs,
vulnerability checks and production signing are separate release gates.

## Owned Core and optional Windows source admission

The same manifest may declare `owned_package_sources` for the exact custom
`SQLitePCLRaw.core` identity/version. The existing package mapping links to its
canonical project, isolated properties/shared versions, original Apache licence
and NOTICE, modification provenance and public-only signing metadata. Public
signing does not authenticate a publisher. The original Apache body is reused;
Core NOTICE and current provenance are retained verbatim. A ready association
requires its explicit compile/resource inventory, source evidence and separately
version-matched recipient availability. Missing, conflicting or stale joins fail.

The three baseline profiles remain mandatory. Windows is optional only when its
nonempty authentic reviewed catalog profile and actual `--assets windows=PATH`
are supplied, with matching Framework/App/owned package source membership. This
is schema support, not a Windows graph or package claim. The existing130/11/35
catalog/notice/provenance remain dated and unchanged. The local manifest has exact
source inventories and distributed-source availability; current package graphs and generated
notice validation remain pending. No source URL, restore result or Windows assets is
fabricated. Final graph/source export and notice regeneration remain END work.

For a ready Windows profile, `target_frameworks` records **every full assets target
key**, including the declared `net10.0-windows10.0.19041.0` base and one or both
`/win-x64` and `/win-arm64` targets. The actual Windows assets must match that
full set exactly. Renaming a generic/Android graph, omitting its Windows RID or
substituting a foreign/mismatched RID fails; the other three profile policies
retain their existing framework-family comparison. These are source constraints,
not authenticated Windows restore operands or a generated dependency graph.

## PUBLIC494 recovery source successor

The active source snapshot and its matching 500-member recipient archive contain the complete PUBLIC494 Framework recovery successor and the five unchanged App covered-source members. The Apache-2.0 Core structural scanner and scoped Aquavelle MPL-2.0 browser module, declaration and provenance retain their original terms and full notices. Browser/test material is source-only; it adds no runtime component or browser import.

The catalogue and generated notices/provenance remain dated until authenticated current production graphs are obtained after coding. The existing SQLitePCLRaw version mismatch remains a final-phase gate; this intake runs no generator, build or tests.
