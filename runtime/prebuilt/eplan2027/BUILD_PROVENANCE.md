# EPLAN 2027 prebuilt runtime

## v2.3.0 build

Two clean Roslyn builds against EPLAN 2027.0.3.27481 produced byte-identical copies of `EplanApiRuntime.dll`, `EplanApiLauncher.exe` and its configuration. The runtime DLL SHA256 was `182e1086f6964fa41b6fcb1321024e38b8bc7229e6a0cfae04ec214e70cc4022`. All nine distributed files matched the manifest. Both EPLAN 2027.0.3 and 2025.0.3 API builds completed in C# 5 mode with zero compiler errors and warnings. [Distributed hashes](checksums.sha256)

On EPLAN 2027.0.3.27481, `R05FullReferenceBuilder` generated six pages from a zero-page seed. A read-only reopen returned 97 devices, 161 functions, 68 circuit connections and five main cable definitions. The native data identified all five incoming conductors under `10W1`, all four motor cores under `50W1`, eight named comb connections and six named load connections. The six-page design-review audit and the exported PDF visual checks passed. The standard EPLAN check recorded zero errors, one warning and 30 hints. The warning identifies four targets at `10XT1:PE` on a connection point limited to two.

On `/800`, all 32 native placements contained interior geometry. Fourteen numbered rows in `STANDARD_PANEL_4COL` accounted for ten devices and 22 physical terminals in four strips. The exported PDF showed zero intersections between the four wire ducts and 32 device outlines. All five rails aligned with their device rows. A separate native connection test confirmed the up and left `SPECIAL` tee symbols and their branches. [Builder and reproduction steps](../../../examples/r05-reference/README.md)

## v2.2.1 build

Two clean Roslyn builds against EPLAN 2027.0.3.27481 produced identical SHA256 digests for all nine distributed files. Only `EplanApiRuntime.dll` changed since v2.2.0, adding customer parts-library / Data Portal macro priority (`usePlannedPanelMacros: false`, `macroFromArticle: true`), native `Block` sub-placement readback and dual `ARTICLE_GROUPSYMBOLMACRO`/`ARTICLE_MACRO` verification in `EplanProjectCli.R05Gates.cs`, tall-device panel rail sizing, whole terminal-strip `8/1/1` legend normalization, vendor schematic macro text de-overlapping, floorplan `/2` rendering, industrial network cards, native `LocationBox` support, and upgraded 14-category procedural 2D fallback macros. The API kit also compiled with zero warnings against EPLAN 2025.0.3.23821 using both the Framework C# 5 compiler and Roslyn. [Distributed hashes](checksums.sha256)

## v2.2.0 build

Two clean Roslyn builds against EPLAN 2027.0.3.27481 produced identical SHA256 digests for all nine distributed files. Only `EplanApiRuntime.dll` changed since v2.1.3, adding the six high-level `EplanSchematicDsl` circuit blocks (`EplanSchematicDsl.CircuitBlocks.cs`) and three adaptive layout helpers (`EplanSchematicDsl.Layout.cs`). The API kit also compiled with zero warnings against EPLAN 2025.0.3.23821 using both the Framework C# 5 compiler and Roslyn. [Distributed hashes](checksums.sha256)

## v2.1.3 build

Two clean builds against EPLAN 2027.0.3.27481 produced the same SHA256 for each of the nine distributed files. The two files updated since v2.1.2 are `EplanApiLauncher.exe` and `EplanApiRuntime.dll`. The runtime includes the native drawing-detail, interruption-route and network-schedule generators. The API kit also compiled against EPLAN 2025.0.3.23821 with the Framework C# 5 compiler. Two additional clean Roslyn builds against the 2025 references produced byte-identical launcher, runtime and launcher configuration files. [Distributed hashes](checksums.sha256)

## Build inputs and earlier verification

The v2.1.3 API kit accepts an explicit editor when creating a seed. It writes the native project last-modifier property and verifies the supplied editor after closing and reopening the copy. This preserves the intended author in the reference PDF when the release workflow copies a complete project.

The SHA256 manifest covers the repository-built artifacts in this directory. The API launcher, CLI, merge launcher and workers are x64 .NET Framework assemblies. The Data Portal add-in is an x64 .NET 8 Windows assembly. The launcher configuration files come from the matching source directories.

The release build uses the EPLAN Platform 2027.0.3 API references and .NET SDK 10.0.400 Roslyn. Its Framework builds run without debug symbols and use deterministic compilation and path mapping. The add-in uses the SDK's deterministic build with debug symbols disabled. EPLAN and other vendor reference assemblies are resolved from the locally installed product. The manifest lists the only files this package distributes.

The API kit compiler includes the drawing, cache, release, geometry and command partials plus the standard page generator in the same runtime assembly. The native macro command uses the .NET Framework XML library from the local machine. The native merge worker uses the same Framework compiler for the isolated snapshot-and-stage operation. Store generated seeds, project reports and working caches outside the repository package.

The v2.1.2 API kit was compiled against the local EPLAN 2025.0.3 and 2027.0.3 APIs. Two separate 2027 builds produced identical SHA256 digests for all nine distributed artifacts. The launcher and runtime assembly changed. Seven previously distributed files retained their hashes. The manifest covers repository-owned files only. [Checksums](checksums.sha256)

On EPLAN 2027.0.3.27481, the independently reopened 17-page R05 project had 130 circuit connections, 12 native main cables, and 27 of 27 expected cabinet devices on the mounting plate. All 27 panel articles had detailed graphics saved with their placements. The project check recorded 0 errors, 68 warnings and 42 hints. A separate isolated project retained the genuine panel and added hand-drawn device outlines, one bare native article, floating boxes and disconnected circuit pages. New gates identified 18 floating boxes, the DCP-only circuit, the mixed panel, the bare placement, missing cross-page points and missing safety channels.

On a three-structure native report fixture, two report pages followed the three design pages. The native parts summary contained a quantity of 3. A separately reopened copy with that evaluated quantity changed to zero was rejected, and zero prices on the valid form were accepted. Regeneration from the basic-project archive retained report quality. Separate 66-page offline regressions cover interleaved reports and title-block collisions.

The automatic IEC seed and explicit IEC and GB templates were tested with the bundled frame and legend form. Independent runs reopened the saved projects and exported each cover. All 19 managed fields matched their cleared or supplied values. The three rendered covers contained no stock project name or administrator login. Generating a page from a seed verified seven supplied project fields and its editor after reopen.

The R05 design-review release gate returned 0, including 16 of 16 source blocks, all 17 PDF pages, and internal jumps on all 13 eligible schematic pages. The negative native fixture returned 2 and identified both missing planned cables and the two physical N/PE terminals whose native strip counts were zero. Panel evidence in the portable R05 package uses the embedded detailed geometry and panel article binding. The original external macro files were outside the regression input.

The v2.1.1 native regression used EPLAN 2027.0.3.27481. The 17-page R05 reference returned 0 for both `verify-all` and the design-review release gate. It retained 130 native connections and 27 of 27 matched enclosure-legend rows on `/800`. The native project check recorded zero errors. In a separate fixture, native verification returned 2 for graphic panel devices, a graphic equipment table, truncation text, out-of-frame lines, and blackbox breaker, motor and solenoid symbols. Power-supply, servo and PLC blackboxes were accepted.

Cold-start acceptance used EPLAN 2027.0.3.27481. An older installed IEC basic project was upgraded through a temporary copy. The seed reopened read-only with its project properties, dynamic plot frame, and four-column form. The offline `RT=1` switch macro returned four anchors for four native Ethernet connections. A new project-local switch part bound a normalized `RT=6` macro, and the enclosure legend matched the type number for all five placements. The C# 5 IEC fixture exercised all ten DSL helpers. Its read-only inspection found 18 symbols and 21 native connections, and the EPLAN project check returned zero errors and warnings. Both fixture projects passed `verify-all`.

EPLAN 2027.0.3.27481 was used for read-only reopen of the C# builder project, four RT=6 detailed macro exports, and negative release-gate tests. The 17-page R05 project used the bundled sanitized native IEC A4 plot frame. Native inspection, PDF visual checks and the design-review release gate succeeded. The native reference project status and reviewed preview images are recorded in the [R05 reference documentation](../../../examples/r05-reference/README.md).

From the repository root, rebuild with the same EPLAN build, Framework reference files and .NET SDK:

~~~powershell
.\setup.ps1 -EplanVersion 2027.0.3 -Rebuild
~~~

Compare SHA256 for the manifest files with the corresponding files in runtime/local-bin. The local output also contains the Starter assembly from your own installation and the registration script. Exact output hashes depend on the compiler and referenced product build. The installed runtime remains subject to the product's compatibility and license requirements.

Source locations are [API kit](../../eplan-api-kit), [Data Portal add-in](../../dataportal-bridge/download) and [library merge host](../../dataportal-bridge/native).
