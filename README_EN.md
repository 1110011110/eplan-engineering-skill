# EPLAN Engineering Skill

[![GitHub Actions CI](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml/badge.svg)](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml) [![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

An agent skill for industrial electrical engineering in EPLAN: configurable A4 drawing defaults, R01 project intake, strict parts & 2D macro resolution, native API constructors, and automated PDF delivery gates. [中文说明](README.md)

## Workflow & What's New in v2.7.0 / v2.6.0

- **Universal Generality & Cross-Machine Portability (`v2.7.0`)**: Removed hardcoded project assumptions across constructors and preflight gates (supporting 12/24/48/110 V DC rails, IEC 81346 protection prefixes, custom cabinet/field location codes, dual-schema `check_blueprint.py` validation for both `project-blueprint.json` and `project-spec.json`, and JSON BOM release reconciliation); added multi-tier local fuzzy matching (`localFuzzyCandidates`) in `resolve_parts.py`; hardened Windows installation & runtime bootstrap (filtering WindowsApps Python stubs, tolerating OneDrive-redirected user profiles, PS 5.1 stderr safety, and air-gapped offline `pip` resilience); and added an **anti-early-stop closure rule** plus explicit PNG count/sign-off receipts in `SKILL.md`.
- **R05 Industrial Benchmark as Default**: Full-lifecycle universal constructors default directly to the [nine R05 visual benchmark drawings](examples/r05-reference/README.md) (`/2` anti-overlap routing + summary box, `/10` bottom-up inlet + lightning warning box, `/20` left AC breaker + vendor `RT=1` PSU + dual sequential combs with slash wire-gauge markers + right engineering notes, `/50` partitioned servo/drive + dual bundled harnesses + field box + harness check notes + composite cable-core protection, `/105` vendor `RT=1` silkscreen de-overlap + thick-framed peer cards, `/150` dual zone boxes + right-side power pins, `/200` field loops + right notes, `/600` compact safety relay + top 24 V rail + right vertical STO outputs, `/800` PXF 1.23 & nested-Group vendor `RT=6` + 40×60 diagonal-cross wire ducts + DIN rails + alternating item numbers, `/805` door DXF + assembly notes).
- **Strict No-Silent-Fallback Gate**: `resolve_parts.py` (exit code `3`, `0` `.ema` written) and `build-project-dsl` (preflight + atomic `0`-page rollback) disable silent procedural fallback by default; missing parts require explicit user decision, and pure-vector drawing runs only with explicit `resolve_parts.py --user-approved-procedural` (alias `--allow-procedural-fallback`) or `build-project-dsl --allow-procedural-fallback`.
- **Concise `SKILL.md` & Verified Runtime**: [SKILL.md](SKILL.md) stays within **67 lines / 9.0 KB**; see [CHANGELOG.md](CHANGELOG.md) and [BUILD_PROVENANCE.md](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md) for full release and provenance records.

For legacy redraws, pre-extract a source manifest with `extract_legacy_pdf.py`. For new designs, start from R01. General and text-only models should prefer the Zero-C# declarative blueprint orchestrator (`compile_r01_to_blueprint.py` + `build-project-dsl`); `generate-pages` and C# 5 `run-builder` remain available and share the same release gate.

~~~mermaid
flowchart LR
    A["Project rules & R05 benchmark"] --> B["R01 input records"]
    B --> C["Local DB / Portal lookup<br/>Ask user if missing"]
    C --> D["Representative page & native build"]
    D --> E["Independent native API readback"]
    D --> F["Rendered PDF & link checks"]
    E --> G["design-review / full-release"]
    F --> G
~~~

| Area | Guide |
| --- | --- |
| A4 page bands, tags, power, PLC I/O, harnesses, panels & overrides | [Drawing rules JSON](rules/default-drawing-rules.json) · [Drawing standards](references/01-drawing-standards.md) |
| Fifteen-sheet R01 intake, legacy PDF pre-extractor & 40 brand pinout presets | [R01 intake](references/02-excel-intake-schema.md) · [Legacy PDF extractor](scripts/extract_legacy_pdf.py) · [Brand pinout presets](catalog/brand-pinout-presets.json) |
| **Strict Parts & 2D Macro Policy (no silent fallback)**: search local `.alk`/`.adb` read-only (with broken-JPG checks), then query the official Data Portal (`--check-2d`). **If neither has a clean official macro, `resolve_parts.py` exits with code `3` (`needs_user_decision`) and constructors throw `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED`; the AI MUST stop and ask the user** (provide local/official `.ema` or switch models, explicitly authorize datasheet-verified vector drawing via `--user-approved-procedural` / `--allow-procedural-fallback`, or defer). | [Parts resolver](scripts/resolve_parts.py) · [Lookup and library workflow](references/03-dataportal-sync.md) |
| `v2.6.0` R05-aligned universal constructors (auto star-balance & hydration, `/1`–`/999` pages, multi-locale auto-forms & TOC-last standard reports) + Zero-C# `build-project-dsl` | [Blueprint Example](templates/project-blueprint.example.json) · [R01 Blueprint Compiler](scripts/compile_r01_to_blueprint.py) · [184-line Benchmark](examples/r05-constructor-builder.cs) · [R05FullReferenceBuilder](examples/r05-full-reference-builder.cs) · [Constructor Guide](references/07-dsl-circuit-blocks.md) · [Nine reference drawings](examples/r05-reference/README.md) |
| Native build, release gates, PDF delivery, reports & restore checks | [Native workflow and QA](references/04-native-workflow-and-qa.md) · [API playbook](references/05-eplan-api-playbook.md) |

## Install on Windows & Cold Start

Run the [cross-client installer](install-skill.ps1) from the skill source folder (`-TargetDir` custom destination, `-Force` preserves local config, `-BackupRoot` custom backup folder; upgrades store the newest two backups per client under `%LOCALAPPDATA%\eplan-engineering-skill\backups\`):

~~~powershell
.\install-skill.ps1 -Clients all -DryRun
.\install-skill.ps1 -Clients all -RunSetup
# If default Windows ExecutionPolicy is Restricted, run with process-scoped Bypass:
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skill.ps1 -Clients all -DryRun
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skill.ps1 -Clients all -RunSetup
~~~

| Client | `-Clients` | Default skill directory |
| --- | --- | --- |
| GPT (Codex) | `codex` | <code>~/&#46;codex/skills/eplan-engineering</code> or `CODEX_HOME` |
| Claude Code | `claude` | <code>~/&#46;claude/skills/eplan-engineering</code> or `CLAUDE_CONFIG_DIR` |
| Gemini (Antigravity) | `gemini` | <code>~/&#46;gemini/config/skills/eplan-engineering</code> |

`-RunSetup` detects EPLAN 2025/2026/2027 (preferring checksum-verified first-party prebuilt binaries on 2027 and compiling from source on 2025/2026; see [setup.ps1](setup.ps1) · [Build provenance](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)). Register optional company masters (`.zw1`/`.zw9`), frames (`.fn1`), and `.alk`/`.adb` libraries with [init_local_config.py](scripts/init_local_config.py) ([Configuration guide](references/06-config-and-sync.md)):

~~~powershell
python scripts/init_local_config.py --auto --template $companyMaster --frame $companyFrame --parts-database $companyParts --output "$PWD/.eplan-skill.local.json"
python scripts/preflight_env.py --config "$PWD/.eplan-skill.local.json"
~~~

**Zero-dependency cold start**: (1) `create-seed --from-eplan-base` with `--frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame` and `--forms templates/forms/STANDARD_PANEL_4COL.f18`; (2) run `resolve_parts.py` to close `resolved-parts.json` (on exit code `3` / `needs_user_decision`, stop and ask the user — pass `--user-approved-procedural` / `--allow-procedural-fallback` or call `create-2d-macro` ONLY after explicit user approval), then bind articles with `sync-articles` and check column 4 on `/800`; (3) verify a representative page before expanding and running native + PDF gates. [Full cold-start workflow](references/04-native-workflow-and-qa.md)

## Common Commands

~~~powershell
python scripts/extract_legacy_pdf.py legacy.pdf --output-dir extracted
python scripts/generate_intake_template.py --output intake.xlsx
python scripts/resolve_parts.py --workbook intake.xlsx --output resolved-parts.json --region cn --macro-out-dir macros_2d
# Pass --user-approved-procedural (alias --allow-procedural-fallback) ONLY after the user explicitly authorizes datasheet-based vector drawing
python scripts/partscheck_match.py --model NDR-120-24 --brand MW --check-2d --concurrency 6 --cache-file ../part-metadata.local.json --cache-ttl-hours 24
python scripts/query_catalog.py --brand INO --category harness
python scripts/inspect_intake.py --workbook intake.xlsx --check-refs --strict
python scripts/compile_intake_to_spec.py --workbook intake.xlsx --output project-spec.json
python scripts/compile_r01_to_blueprint.py --workbook intake.xlsx --output project-blueprint.json
python scripts/check_blueprint.py --spec project-blueprint.json
.\runtime\local-bin\EplanApiLauncher.exe create-seed approved-master.zw1 working --keep-pages '=DEMO+c01/1'
.\runtime\local-bin\EplanApiLauncher.exe probe-geometry working/approved-master.elk geometry.json
.\runtime\local-bin\EplanApiLauncher.exe build-project-dsl project-blueprint.json working/approved-master.elk blueprint-report.json --resolved-parts resolved-parts.json --macro-dir macros_2d
.\runtime\local-bin\EplanApiLauncher.exe generate-pages working/approved-master.elk project-spec.json generation.json --pages '=DEMO+c01/20'
.\runtime\local-bin\EplanApiLauncher.exe verify-all working/approved-master.elk verification
.\runtime\local-bin\EplanApiLauncher.exe verify-panel-form working/approved-master.elk panel-form.json
.\runtime\local-bin\EplanApiLauncher.exe render-dxf working/approved-master.elk '=DEMO+c01/805' door.dxf dxf-report.json --scale 1:10 --create-page
.\runtime\local-bin\EplanApiLauncher.exe create-2d-macro working/approved-master.elk macro-spec.json device.ema macro-report.json
python scripts/normalize_2d_macro.py --check device.ema
python scripts/diff_bom_procurement.py --inspect verification/inspect.json --workbook intake.xlsx --output procurement.json
.\runtime\local-bin\EplanApiLauncher.exe build-reports working/approved-master.elk release --backup-zw1 --verify-restore --export-pdf
python scripts/release_gate.py --project working/approved-master.elk --plan project-spec.json --launcher runtime/local-bin/EplanApiLauncher.exe --output-dir delivery --delivery-mode full-release --workbook intake.xlsx --eplan-check eplan-check.json
python scripts/qa_pdf_visual.py verification/project.pdf --workers auto --redline-dir verification/redlines --output verification/visual.json
python scripts/package_release.py --release-dir release --output-zip release.zip
python scripts/inspect_release.py --release-dir delivery/deliverables --archive delivery/release.zip --delivery-mode full-release
python scripts/privacy_audit.py --root .
~~~

- **Delivery modes**: Both `design-review` and `full-release` require all design pages, native cover, TOC, BOM, four-column `/800` legends, and interactive PDF; `full-release` adds cable/PLC/terminal reports, `.zw1` restore, `.zw9` rebuild, and BOM reconciliation. [Delivery requirements](references/04-native-workflow-and-qa.md#设计审图与生产发布) · [Auto 24 V example](templates/project-spec.example-auto-power.json) · [Five explicit pages](templates/project-spec.example.json)
- **Text-only models**: Prefer Zero-C# `build-project-dsl`, then verify every page via `verify-all` geometry, `qa_pdf_visual.py --redline-dir` redline coordinates, and EPLAN's native check findings. [Auto layout & checks](references/04-native-workflow-and-qa.md#原生几何与声明式自动布局) · [Five-page demo](references/04-native-workflow-and-qa.md#五类标准页示范)
- **Customization**: Save project environment settings as `.eplan-skill.local.json` (default region `cn`; use `--region global` internationally; see [environment example](config/eplan-skill.config.example.json)) and drawing overrides from [override example](templates/project-standard-overrides.example.json).

## Operating Boundaries & Contributing

- Public matching sends model/brand queries to the selected Data Portal region; authenticated downloads, library writes, and native operations require a licensed local EPLAN installation and an authorized working copy. Prebuilt binaries come strictly from public repo source with SHA256 verification; vendor assemblies, projects, and credentials remain local. Audit custom terms with `python scripts/privacy_audit.py --root . --blocklist-file ../private-terms.local.txt`.
- Contributions verified locally and passing `unittest` + `privacy_audit.py` are welcome via PR to `https://github.com/SuperWater925/eplan-engineering-skill`. [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE)
