# Changelog

## [2.6.0]

- **Strict Missing-Part & Missing-2D-Macro Policy (zero silent procedural fallback)**:
  - `scripts/resolve_parts.py` defaults to `allow_procedural=False`: it searches local `.alk`/`.adb` libraries read-only (detecting broken-image macros) and queries the official Data Portal (`--check-2d`); when neither provides a clean official macro, it exits with code `3`, emits `source: "needs_user_decision"` with 3 structured user decision options, and writes `0` `.ema` files. Pure-vector procedural generation runs only when explicitly authorized via `--user-approved-procedural`.
  - `EplanProjectCli.BuildProjectDsl.cs`, `EplanSchematicDsl.ProjectOrchestrator.cs`, `EplanStandardGenerators.AutoPanel.cs`, `scripts/compile_r01_to_blueprint.py`, and `rules/default-drawing-rules.json` enforce `allowProceduralFallback: false` and `missingPartPolicy: "ask_user_before_procedural"` by default. `build-project-dsl` runs `PreflightRequiredVendorMacros` before creating any page and rolls back partial pages via `RollbackCreatedPages` on refusal (verified `0` leaked pages on disk).
  - Constructors (`AddEthernetSwitchTopology`, `BuildCabinetPanels`, `HydrateFromResolvedParts`, etc.) throw `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED` instead of silently downgrading to hand-drawn placeholders, requiring the AI to pause and ask the user to supply official `.ema` macros / switch models, explicitly authorize datasheet-verified pure-vector drawing (`--user-approved-procedural` / `--allow-procedural-fallback`), or defer the part.
- **R05 Industrial Visual Benchmark as Universal Constructor Default**:
  - `/2` (`RackBackboneAndOverviewBuilder` / `InterCabinetAndOverview`): anti-overlap orthogonal routing labels, zone-header clearance, industrial equipment shapes, and engineering summary box.
  - `/10` (`DriveAndPowerBuilder`): default `R05BottomUp` AC inlet with left lightning warning box, bottom terminals, and top staggered busbars (`16 mm` `N`–`PE` gap).
  - `/20` (`CircuitBlocks` / `PowerUtilityAndHarnessBuilder`): default `R05Industrial` 24 V layout with left AC breaker, real vendor `RT=1` power supply macro priority (`A185`/`A186` matching), right blue engineering notes, optional DC breaker, sequential dual combs with diagonal slash wire-gauge markers, and zero text overlaps.
  - `/50` (`DriveAndPowerBuilder`): partitioned servo drive page with section-aware real vendor `RT=1` macro resolution (CN2 encoder + CN6 STO), right-side brake relay + integrated brake box (`IsMainFunction = false`), dual bundled harnesses, cyan field location box, harness check notes, centered DOL motor starter, and post-`Generate.Connections` composite cable-core protection (`RestoreCableCoreColorsAfterGenerate` in `EplanProjectCli.DrawingStandards.cs`).
  - `/105` (`NetworkAndFinish`): R05 thick-framed peer cards, `(0,0)` sentinel bbox filtering for official 16-port and 8-port switch macros, 2-row centered narrow headers, exact RJ45 port alignment, and vendor faceplate silkscreen de-overlapping.
  - `/150`, `/200`, `/600` (`PlcBuilder`, `FieldMechanismBuilder`, `FieldLoopBuilder`, `SafetyBuilder`): deduplicated cyan zone boxes, right-side power pins, wire-free captions, uniform distribution note bands, and default `UseR05CompactLayout` compact safety relay page with real vendor `RT=1` perimeter pin scanning (`DCP` over internal coils), top `+24V` rail, right vertical STO outputs, and dedicated note box.
  - `/800`, `/805` (`PanelBuilder`, `OperatorAndDoorBuilder`, `ProjectArticles`, `R05Gates`): default 40×60 mm diagonal-cross wire ducts, 35 mm DIN rails, alternating dense `20450` item numbers, sheet-margin & embedded `STANDARD_PANEL_4COL` clamping, EPLAN 2027 PXF 1.23 pure-vector `RT=6` support in `HealthyPanelMacro`, nested-`Group` `PanelOutline` geometry readback, and native `>= 4`-pin servo encoder interface recognition.
- **Slimmed `SKILL.md` & Reference Documentation**:
  - Slimmed `SKILL.md` from 125 lines / 18,858 bytes down to **66 lines / 8,452 bytes (-55.2%)**, placing the missing-part stop-and-ask red line and R05 defaults at the top and adding an automated conciseness guard (`<= 95` lines and `<= 9,500` bytes) in `tests/test_skill_workflow_contract.py`.
  - Streamlined `README.md` (-28.5%), `README_EN.md` (-33.6%), and `references/{00,01,03,04,07}-*.md` (-34% to -57%) while keeping 100% of executable commands, property IDs, and workflow links intact.
- **Deterministic Runtime & Independent Verification**:
  - Rebuilt and verified deterministic C# 5 binaries across EPLAN `2027.0.3.27481` and `2025.0.3.23821` under both Roslyn and .NET Framework (0 errors, 0 warnings): `EplanApiLauncher.exe` (`0db3475ae72f61b52089d378c5b73d5969d11b52a9a43e09369a38d786118683`) and `EplanApiRuntime.dll` (`f8d22b0263a61929a616417576fdc23328acf74a67ec394b671f4b2ce85f5c1b`).
  - Independent adversarial live EPLAN `2027.0.3.27481` QA passed all 7/7 acceptance gates (`verify-all` exit `0` with `0` findings, `verify-panel-form` exit `0`, `0` wire-duct intersections, `qa_pdf_visual.py` exit `0` with scores `98–100`), alongside `460` passing Python unit tests and `0` findings in `scripts/privacy_audit.py --root .`.

## [2.5.0]

- Complete the full-lifecycle brand-agnostic universal constructor suite in `EplanSchematicDsl` across `/1`–`/999` with seven new C# 5 constructor modules:
  - `EplanSchematicDsl.AutoBalanceAndHydrate.cs`: `AutoBalanceInterruptionStars` / `PlanInterruptionStarSelection` / `MarkPreferredStarSource` (wired directly into `FinishProject` to eliminate manual star-source counting: flags unpaired singletons, enforces point-to-point for pairs, and elects a unique deterministic star source for 3+ occurrences) and one-line `HydrateFromResolvedParts` / `HydrateFromRecords` / `ParseResolvedPartsJson` consuming `scripts/resolve_parts.py` JSON output directly into project-local articles and verified 2D macros.
  - `EplanSchematicDsl.FieldMechanismBuilder.cs`: `BuildFieldMechanismPages` / `PlanFieldMechanismPagination` covering `/200–/599` `DoubleCoilCylinder` (extend main + retract `IsMainFunction = false` under one `ValveTag` for strict single-BOM counting plus 4-core cable and optional limit sensors), `SingleCoilValve`, `SensorCluster`, and `HeaterZone` (breaker + SSR + heater + optional TC/PT100 sensor with single-ended `PinPotentialType.SH` shield grounding).
  - `EplanSchematicDsl.SafetyBuilder.cs`: `BuildSafetyPages` / `PlanSafetyPagination` covering `/600–/699` `SafetyRelay` and `SafetyPlcModule` topologies with strict dual-channel `CH1 != CH2` validation (distinct pins, terminals, OSSD and STO nets, PE-free supply/return, multi-station E-Stops, guard-lock doors, OSSD light curtains, EDM/reset chains, and dual-channel STO output zones).
  - `EplanSchematicDsl.OperatorAndDoorBuilder.cs`: `BuildOperatorAndDoorPages` / `PlanDoorFrontLayout` providing one-table dual output from a single `OperatorDoorDeviceSpec` list to both `/700–/749` IEC operator schematics (HMI, stack light, illuminated buttons, selector switches, E-Stops, pilot lamps, transition strip & door cable) and `/805` native `PanelLayout` door elevation & cutout drawings (optimal scale, ergonomic row alignment, cutout callouts, optional DXF overlay, `PAN`/`PANP` + `20450` item numbers, and embedded `STANDARD_PANEL_4COL` legend).
  - `EplanSchematicDsl.PowerUtilityAndHarnessBuilder.cs`: `BuildPower24VPages` / `FormatThreeLevelDcNet` (one-PSU-per-page multi-PSU 24 V tree & 3-level numbering), `AddCabinetUtilityPage` / `BuildCabinetUtilityPages` (transformer, door-switched light, maintenance socket, thermostat fan, and heater with mandatory PE bypass around breakers/transformers), and `AddMultiPinHarness` / `BuildMultiPinHarnessPages` (brand-agnostic multi-pin aviation plug & prefabricated harnesses using native `StrandConnector` `19072` designations and optional PE shield drain).
  - `EplanSchematicDsl.RackBackboneAndOverviewBuilder.cs`: `BuildPlcRackHardwarePages` / `PlanPlcRackPages` (`/100–/104` native `Overview` PLC/remote I/O racks with `LightNewPotentialGroup` / `DarkBridgedPotential` BaseUnit bars and I/O expansion reserve slots), `BuildMultiCabinetNetworkPages` (`/105–/149` multi-cabinet switch pages with paired `CopperEthernet` / `SingleModeWdmFiber` media-converter / `MultiModeFiber` trunks), and `BuildOverviewAndRoutingPages` (`/1` verified mechanical DXF overview and `/2` equipment & orthogonal routing overview with legend).
  - `EplanSchematicDsl.StandardReportsBuilder.cs`: `EnsureStandardReports` / `PlanRequiredReports` / `PlanReportFormSpecs` / `ResolveBestFormFile` providing mode-aware (`design-review` / `full-release`) native report generation in the `/900+` band (TitlePage at page 1), automatic form discovery, mandatory `TableOfContents` refresh LAST, and fail-fast missing-report checks.
  - `EplanSchematicDsl.FieldLoopBuilder.cs`: `BuildFieldLoopPages` / `PlanFieldLoopPagination` covering 6-kind mixed field batch auto-pagination (`SingleSolenoidValve`, `DualCoilCylinder` with single-BOM counting, `Sensor3Wire`, `ButtonOrLimit`, `RelayCoil` banks, and `AlarmOrIndicator`) with upper/lower `CABDL` cables and field location boxes.
  - `EplanSchematicDsl.HeatingZoneBuilder.cs`: `BuildHeatingZonePages` / `PlanHeatingZonePagination` scaling 1–24+ multi-zone `1P/2P/3P` heating circuits (`SolidStateRelay` / `Contactor` / `ThyristorController`, optional `FU` fast fuse, optional `TA` current transformer, and `Pt100ThreeWire` / `Thermocouple` sensing) across 4–6 columns/page via `AutoColumns`.
  - `EplanSchematicDsl.InterCabinetAndOverview.cs`: atomic `BuildInterCabinetFeederPairs` (synchronized source-cabinet feeder + target-cabinet main-infeed pairs with 100% matched interruption nets), auto-scanned numeric-IPv4 sorted `/100` `BuildPlcOverviewAndIpTablePage` with automatic continuation pages, and `/2` `BuildSystemRoutingOverviewPage`.
  - `EplanProjectCli.AutoForms.cs`: `DiscoverBestReportForms` / `SelectBestFormCandidates` / `RankFormCandidates` / `ApplyAutoReportForms` for multi-locale (`表格` / `Forms` / `Formulare`) EPLAN masterdata report-form discovery with deterministic scoring and bundled `STANDARD_PANEL_4COL.f18` priority.
- Add Mode A legacy PDF pre-extractor (`scripts/extract_legacy_pdf.py`) generating per-page PNGs, 8-class device/wire/cable/IP inventory (`legacy-inventory.json`), and a `check_source_coverage.py`-compatible `source-manifest.draft.json`, plus 40 evidence-backed industrial pinout & dimension presets across 15 brands (`catalog/brand-pinout-presets.json`).
- Add the Zero-C# JSON Blueprint Orchestrator (`EplanApiLauncher.exe build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json`), R01 blueprint compiler (`scripts/compile_r01_to_blueprint.py`), and declarative example (`templates/project-blueprint.example.json`) so general and text-only LLMs can invoke the entire `v2.5.0` constructor fleet without writing C# 5 boilerplate, manual star-source lists, or article hydration loops.
- Update `SKILL.md`, `references/07-dsl-circuit-blocks.md`, `references/04-native-workflow-and-qa.md`, `README.md`, and `README_EN.md` to document the `v2.5.0` full constructor fleet, `EnsureStandardReports`, multi-locale `AutoForms`, `extract_legacy_pdf.py`, `brand-pinout-presets.json`, and the Zero-C# `build-project-dsl` workflow.

## [2.4.0]

- Add four brand-agnostic universal engineering constructors to `EplanSchematicDsl` in C# 5:
  - `EplanSchematicDsl.DriveAndPowerBuilder.cs`: `AddMainAcInlet` (`AcInletSystem`: `SinglePhaseThreeWire` 1P+N+PE / `ThreePhaseFiveWire` 3P+N+PE with optional SPD), `AddAcFeederComb` / `BuildAcFeederPages`, `AddVfdDrivePage`, `AddServoDrivePage`, `AddReversingStarterColumn`, `AddStarDeltaStarter`, and `BuildDrivePages` / `PlanDrivePagination`.
  - `EplanSchematicDsl.PlcBuilder.cs`: `BuildPlcPages` / `PlanPlcPagination` with automatic multi-page DI/DO slicing, single-sided continuation vertical centering, continuation strip labels and `StripDescription`, auxiliary contact `20010` device tags, and `AddAnalogChannelLoop` supporting all five `AnalogSignalKind` modes (`TwoWire4To20mA`, `FourWire4To20mA`, `Voltage0To10V`, `RtdPt100ThreeWire`, `AnalogOutput4To20mA`), `LIYCY` shielded cables, default `INT` PLC data types, and single-ended `PinPotentialType.SH` shield-grounding terminals placed cleanly outside the `PLCC` frame.
  - `EplanSchematicDsl.NetworkAndFinish.cs`: `AddEthernetSwitchTopology` / `PlanSwitchTopologyLayout` auto-adapting to `SwitchPortDistribution` bilateral (`Bilateral`) or narrow tall unilateral (`LeftOnly` / `RightOnly`) switches and bottom/top/side power feeds with automatic vector-fallback port labels, plus `AddCableWithCores` / `ApplyPendingCableCrossings`, `FinalizeTerminalStrip`, `AddFieldLocationBox`, and `FinishProject` (with `try`/`finally` pending-state cleanup).
  - `EplanSchematicDsl.PanelBuilder.cs`: `BuildCabinetPanels` / `BuildCabinetPanelPage` / `PlanPanelFlowRows` scanning cabinet devices and terminals automatically, resolving `RT=6` macros across vendor/project/procedural tiers, dynamically shifting rail rows at placement time to clear wire ducts, auto-paginating continuation panel pages (`/801`+), numbering `20450`, syncing schematic descriptions, and embedding `STANDARD_PANEL_4COL`.
- Add the concise 184-line declarative six-page constructor benchmark `examples/r05-constructor-builder.cs` and its test suite `tests/test_r05_constructor_builder.py` while keeping `examples/r05-full-reference-builder.cs` completely intact.
- Sink live EPLAN 2027.0.3 verification fixes directly into the runtime constructors and gates: key pending cable crossings by `ProjectLinkFilePath` so `ApplyPendingCableCrossings` survives EPLAN managed wrapper re-instantiation, probe macro variants on a scratch page to prevent `S063055`, bind generated Tier 3 `RT=6` panel macros with rooted paths so `MountingPanelService` preserves interior geometry, recognize multi-page `PanelLayout` continuations in `panelDeviceCoverage` and `FitEmbeddedPanelLegends`, preserve single-ended `PinPotentialType.SH` shield terminals in `EnsureTerminalNativeRole` and `incompleteTerminals`, and extend `ModulePrefixes` for analog transmitters and VFDs (`PT`/`TT`/`LT`/`FT`/`BP`/`BT`/`BL`/`BF`/`VF`/`INV`).
- Verify two end-to-end native EPLAN 2027.0.3.27481 builds against the deterministic published runtime: the six-page `LINE01` constructor benchmark (67 circuit connections, 5 main cables, 15 cable-assigned connections, 31 detailed `PANP`s, 14/14 legend rows, 0 EPLAN errors, 0 PDF visual issues, 0 PyMuPDF duct-vs-device intersections) and a nine-page cross-brand swap test (Phoenix-style narrow/tall 22.5×140 mm `RightOnly` + top-powered 8-port switch, ABB 95×223 mm VFD, 10 DI + 2 DO + 1 AO auto-paginated PLC across `/150`–`/151`, 4–20 mA 2-wire analog loop with `SH` outside `PLCC` on `/152`, and 2-page auto-flow panel `/800`–`/801` with 40 detailed `PANP`s, 0 bare frames, 15/15 legend rows, 0 EPLAN errors / 3 warnings, 0 visual issues, and 0 duct intersections).
- Rebuild deterministic EPLAN 2027 prebuilt runtime (`EplanApiRuntime.dll` SHA256 verified identical across two clean Roslyn passes) and verify zero-error, zero-warning C# 5 compilation against both EPLAN 2027.0.3 and EPLAN 2025.0.3. [Native validation](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)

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
