# Changelog

## [2.3.0]

- Add `scripts/resolve_parts.py` for workbook and model queries. It searches the local parts library read-only, checks macro variants and linked images, then queries the official Data Portal. When a usable macro is unavailable, it generates a vector `RT=6` footprint and records its source and any reference dimensions.
- Use a project-local vector footprint when a cabinet panel macro is empty or has missing images. Approved page replacement removes the old `PANP` placements. Show one 1.45 mm item number (property `20450`) per individual device or whole terminal strip, with a right-hand legend based on `STANDARD_PANEL_4COL` by default. Reject mounting plates still assigned to `=COMMON`.
- Have `build-reports` fill missing native cover, contents and parts-summary pages. Generate terminal, cable and PLC reports when the corresponding project objects are present.
- Align terminal-strip labels with their strips, remove stray structure prefixes and separate multi-phase and star cross-references. Lay out PLC inputs and outputs on opposite sides, give each relay coil its own contact image, and keep common rails, native cable core labels and dashed field-device boxes readable.
- Add the C# 5 `R05FullReferenceBuilder` for incoming power, 24 V distribution, direct-on-line motor starting, Ethernet, PLC I/O and cabinet layout. All five incoming cores and four motor cores resolve to their cables. The 24 V page identifies eight internal comb connections and six outgoing load connections.
- Verify overview ports against their cabled schematic counterparts and terminal-strip legend rows against their individual mounted terminals. The six-page EPLAN 2027 readback found 68 circuit connections and 32 detailed native panel placements represented by 14 legend rows. The design-review audit and PDF visual checks passed. The standard EPLAN check retained one PE connection-point warning. [Native validation](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)
- Streamline `SKILL.md` and the core workflow guides. Limit pending design-review notes to electrical parameters, cable lengths and order numbers, and require independent page-by-page review against exported drawings and native findings.
- Fix stale project article handles after `LoadFromMasterdata()` (`S063175`). Key the cache by `ProjectFullName`, avoid reopening the parts database inside an active builder transaction, and retain the project-only part number, variant and quantity when reference binding fails (`S063074`).
- When the IEC library lacks `X2_PE`, use `X2_NB` with the verified rail-bonded PE terminal definition `100/6/3` and read back every pin potential. Map `AddTee` up and left stems to the native `SPECIAL` symbols `TLRO` and `TOUL`, both variant A.

## [2.2.1]

- Enforce customer parts-library and Data Portal macro priority (`usePlannedPanelMacros: false`, `macroFromArticle: true`) across the runtime engine, `SKILL.md`, and `references/00-engineering-mindset.md`, falling back to procedural `create-2d-macro --style detailed` outlines only when vendor `RT=1`/`RT=6` variants are unavailable.
- Upgrade `EplanProjectCli.R05Gates.cs`, `EplanProjectCli.ProjectArticles.cs`, and `EplanStandardGenerators` to natively read and validate vendor Data Portal `RT=6` CAD `Block` sub-placements, dual `ARTICLE_GROUPSYMBOLMACRO`/`ARTICLE_MACRO` bindings, vendor tall-device panel rail heights, whole terminal-strip `8/1/1` legend normalization, and vendor schematic macro text de-overlapping.
- Export all 9 180 DPI visual benchmark previews in `examples/r05-reference/page-*.png` directly from an isolated sanitized R05 EPLAN 2027 engineering project (`=EQ01+c01`, `STANDARD_IEC_A4_LANDSCAPE.fn1`, RFC 5737 `192.0.2.0/24`, zero customer/workstation identifiers), preserving authentic production R05 layout density, vendor macros, 16-port switch topology, and 57-device 7-rail `/800` panel layout while keeping the standalone 17-page `LINE01` reproducible specification verified (`verify-all` exit 0, `check_source_coverage` 16/16, `qa_pdf_visual` exit 0).
- Rebuild and double-verify deterministic EPLAN 2027 prebuilt runtime assets and verify EPLAN 2025 zero-warning compilation.

## [2.2.0]

- Add six high-level native circuit blocks (`AddPower24VComb`, `AddSensor3WireLoop`, `AddButtonDiLoop`, `AddValveDoLoop`, `AddSafetyDualChannelBlock`, `AddMotorStarterColumn`) and three adaptive layout helpers (`AutoColumns`, `ShouldRotateLabel90`, `SelectOptimalPanelScale`) to `EplanSchematicDsl`, documented in `references/07-dsl-circuit-blocks.md`.
- Ship an evidence-backed symbol pin cheatsheet (`catalog/symbol-pin-cheatsheet.json`, 37 symbols / 55 variants) and a verified Starter BOM catalog (`catalog/starter-bom.json`, 21 roles / 28 exact catalog parts with dimensions), exposed via `scripts/query_catalog.py --symbol-cheatsheet` and `--starter-bom` and documented in `references/08-symbol-cheatsheet-and-starter-bom.md`.
- Add fast offline whole-project electrical blueprint preflight (`scripts/check_blueprint.py`) checking power trees, interruption-point pairing, I/O and IP uniqueness, panel rail space math, and page-band ordering in under a second before launching EPLAN.
- Upgrade `scripts/qa_pdf_visual.py` with `--redline-dir` / `--redline-scale` annotated full-page redlines, 3× zoomed local finding crops, `contentFillRatio`, `balanceScore`, and millimeter-level `layoutAdjustmentHints`.
- Rebuild and double-verify EPLAN 2027 prebuilt runtime assets and verify EPLAN 2025 compilation with zero warnings.

## [2.1.3]

- Add a cross-model drawing guide for complete circuits, power and cable tracing, panel assembly, and page-by-page review. Link it from the skill entry point, drawing standards, and native QA workflow.
- Rebuild the 17-page fictional LINE01 benchmark around a protected AC/DC supply, a single-phase press servo with independent brake power, eight wired Ethernet nodes, native field I/O and dual-channel safety. Publish nine bookmark-matched high-resolution page previews.
- Generate original enclosure and network outlines from public part identifiers and dimensional recipes. Use a zero-page basic-project seed, explicitly planned article macros, and a native four-column panel form. Reconcile saved footprints with the mounting plate and its legend before rendering the reference set.
- Preserve the planned editor when creating the release copy so the native PDF carries the public drawing identity. The reference exporter can also write a shareable PDF with a portable project identifier in Info and XMP. Pin the reviewed form by checksum and keep workstation-specific privacy terms outside the distributed tests.

## [2.1.2]

- Reject terminal-only IEC counts, stick-figure circuits, disconnected device boxes, mixed graphic panel placeholders and bare panel placements. Include unresolved cabinet devices and main terminal strips in the panel reconciliation.
- Check multi-page interruption points, native safety channel connections, and empty location identifiers. Check report titles, placement in the drawing set and quantities on native parts summaries.
- Reconcile planned network, harness and valve cables with native main cable definitions. Compare neutral and protective-earth terminals with the native N and PE/PEN strip counts.
- Clear inherited basic-project metadata when creating a seed, apply the project's title-block fields and verify saved values after reopening. Use the project proofreader in the bundled plot frame.
- Check PDF title-block text against cell boundaries and other text. Detect panel outlines and rails passing through labels.

## [2.1.1]

- Reject hand-drawn panel devices and equipment tables, truncated legends, and panel graphics outside the plot frame.
- Reject standard IEC devices drawn as blackboxes. Preserve real module interfaces and the published R05 drawings whose exact native pin connections match the reviewed reference.
- Require the new native evidence in `release_gate.py`, render page PNGs, and record the gate exit code for the delivery receipt.

## [2.1.0]

- Create isolated seeds from EPLAN basic projects with a bundled dynamic IEC A4 frame, a native four-column enclosure legend, and project author and company metadata. Upgrade an older `.zw9` through a temporary copy.
- Populate project-local articles and bind detailed `RT=6` macros for panel placement. Generate offline `RT=1` switch and PLC outlines, with switch anchors for native Ethernet star layouts.
- Add ten IEC schematic DSL helpers for motors, valves, relays, switches, lamps, sensors, and warning boxes. Preserve project-local part references through builder save and reopen.
- Move installer backups outside client skill directories, clean legacy backup directories, and preserve private client configurations.
- Verify native cold start on EPLAN 2027.0.3 and build the API kit against EPLAN 2025.0.3 and 2027.0.3. Ship nine reproducible EPLAN 2027 assets with SHA256 checksums.

## [2.0.1]

- Clarify Mode B (new-design) intake interaction in `SKILL.md` and `references/04-native-workflow-and-qa.md`: when no formal R01 workbook is provided and no preference was stated, prompt the user to choose between reviewing an R01 draft first or generating a `design-review` native schematic with `待核` placeholders before closing R01 for `full-release`.

## [2.0.0]

- Generate 12 types of native EPLAN pages through declarative specifications or C# 5 builders using `EplanSchematicDsl` and `run-builder`.
- Generate detailed industrial 2D macros in eight categories with native RT=6 representation.
- Enforce five hard release requirements for native schematic pages, traceability to real circuits, connected terminals and populated cabinet layouts, complete planned-page coverage, and zero native EPLAN errors with visual evidence. Run `release_gate.py` and `check_source_coverage.py` to verify the delivery.
- Expand the original 80-entry public parts catalog to 82 entries. Ship a 17-page R05 reference package that passed native, visual, and design-review checks, plus the sanitized dynamic `STANDARD_IEC_A4_LANDSCAPE.fn1` plot frame.
- Document redraw and new-design workflows across models, shared release requirements, and community pull requests for capabilities validated in isolated projects.
- Install on new computers for Codex, Claude Code, and Gemini using `install-skill.ps1` and generate private machine-specific configuration with `init_local_config.py`.
- Validate zero-warning API kit builds against EPLAN 2027.0.3 and 2025.0.3. Publish a SHA256 manifest for nine reproducible EPLAN 2027 runtime assets built in two independent passes.

## v1.1.0 (2026-12-02)

- Add Linux and Windows CI for unit tests, the repository privacy audit, prebuilt checksums, and the offline intake-to-delivery workflow.
- Add native report generation, PDF export, project backup with restore verification, and deterministic delivery ZIP creation with manifest validation.
- Add DXF rendering to approved working copies, integrate native valve cables and wire labels into the page generators, and update the public demonstration specification.
- Add native RT=6 macro generation and offline checks, cleanup, and dimension-based derivation.
- Reconcile native main-function article quantities and cable specifications with formal R01 procurement records.
- Add optional R01 cross-table checks for missing references, power-parent cycles, and PLC address reuse under the same controller.

## Performance and data-driven generation (`510e3be`)

- Cache EPLAN symbol variants and macro placement offsets. Verify multiple native outputs in one EPLAN session.
- Parallelize Data Portal 2D metadata checks and PDF visual checks. Add optional safe reuse of managed parts and combine the native snapshot and candidate staging phases.
- Add the shared verified parts catalog, R01 specification compiler, five standard page generators, and selected-page rebuild and PDF export.

## Ready-to-use runtime and drawing defaults (`96d4598`)

- Bundle reproducible project-owned API and Data Portal binaries with their checksums. Set up the runtime against an installed EPLAN version.
- Ship default A4 drawing and wiring rules, a project override template, and a PDF visual and navigation gate.

## Configuration portability and validation (`f87d398`)

- Discover local configuration across project directories and platforms. Strengthen script portability, release inspection, and the sharing audit.

## Initial open-source release (`7c45aac`)

- Publish the unified EPLAN engineering workflow with drawing guidance, R01 intake, exact Data Portal lookup, and native project review.
- Document optional GitHub Star behavior in the subsequent update (`c9d00b3`).
