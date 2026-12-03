# Changelog

## [2.2.1]

- Enforce customer parts-library and Data Portal macro priority (`usePlannedPanelMacros: false`, `macroFromArticle: true`) across the runtime engine, `SKILL.md`, and `references/00-engineering-mindset.md`, falling back to procedural `create-2d-macro --style detailed` outlines only when vendor `RT=1`/`RT=6` variants are unavailable.
- Upgrade `EplanProjectCli.R05Gates.cs`, `EplanProjectCli.ProjectArticles.cs`, and `EplanStandardGenerators` to natively read and validate vendor Data Portal `RT=6` CAD `Block` sub-placements, dual `ARTICLE_GROUPSYMBOLMACRO`/`ARTICLE_MACRO` bindings, vendor tall-device panel rail heights, whole terminal-strip `8/1/1` legend normalization, and vendor schematic macro text de-overlapping.
- Rebuild the public 17-page sanitized `LINE01` benchmark (`templates/project-spec.r05-reference.json` and all 9 180 DPI previews in `examples/r05-reference/page-*.png`) to full industrial R05 visual craftsmanship: floorplan `/2` with formal 2-column table, `/10` warning box and real 3P `Q_3LI`, `/20` centered compact PSU + dual combs + `BU / 1.5mm²` ticks, `/50` compartmentalized servo + teal field zone, `/105` library-first Siemens `SCALANCE XB008` + industrial cards, `/150` teal door/sensor zones, `/200` native `LocationBox +f02`, `/600` compact Pilz safety relay + 3 real IEC NO contacts, and `/800` library-first panel layout with 30/30 legend rows — passing `verify-all` (exit 0), `check_source_coverage` (16/16), and `qa_pdf_visual` (exit 0, 0 issues, 13/13 jumps).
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
