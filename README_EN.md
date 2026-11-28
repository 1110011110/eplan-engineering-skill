# EPLAN Engineering Skill

An agent skill for industrial electrical engineering in EPLAN. It covers project intake, exact Data Portal part matching, native drawing and layout workflows, and delivery verification.

[中文说明](README.md)

## Workflow

~~~mermaid
flowchart LR
    A["Project standard and reference sheets"] --> B["Verified R01 input records"]
    B --> C["Exact parts and 2D evidence"]
    C --> D["Representative circuits and native build"]
    D --> E["Independent native API readback"]
    D --> F["Rendered PDF and link checks"]
    E --> G["Design review or full release"]
    F --> G
~~~

| Area | Guide |
| --- | --- |
| A4 page organization, device tags, power distribution, PLC I/O, cable assemblies, and mounting panels | [Drawing standards](references/01-drawing-standards.md) |
| Fifteen-sheet workbook, formal records, cross-references, and validation | [R01 intake](references/02-excel-intake-schema.md) |
| Public search in the China and global regions, genuine 2D checks, and controlled library merges | [Data Portal workflow](references/03-dataportal-sync.md) |
| Native project build, release gates, PDF delivery, automated reports, and restore checks | [Native workflow and QA](references/04-native-workflow-and-qa.md) |
| Verified API behavior and placement pitfalls for Electric P8 workflows | [API playbook](references/05-eplan-api-playbook.md) |

## Install and get started

Clone or copy this repository as `eplan-engineering` under your agent's skills directory. The root is the skill entry point. [SKILL.md](SKILL.md)

~~~sh
git clone <repository-url> <skills-directory>/eplan-engineering
cd <skills-directory>/eplan-engineering
python -m pip install openpyxl
python scripts/generate_intake_template.py --output intake.xlsx
python scripts/inspect_intake.py --workbook intake.xlsx --output intake-report.json
~~~

The scripts support Python 3.10 and later. Excel commands require `openpyxl`. Use `--no-examples` to create a blank intake workbook. After entering verified formal records, add `--strict` to check the required sheets and their records. The inspector reads the workbook without saving or recalculating it.

The examples use paths relative to the skill checkout. You can also run the scripts by their absolute paths from any project directory. The environment and catalog commands look for project settings from that working directory. [Configuration and installed copies](references/06-config-and-sync.md)

## Run a script

~~~sh
python scripts/partscheck_match.py --model 6GK5008-0BA10-1AB2 --brand SIE --region global --check-2d
python scripts/partscheck_match.py --workbook intake.xlsx --output parts-plan.json --region cn --batch-partscheck --check-2d
python scripts/preflight_env.py --eplan-version auto
python scripts/inspect_release.py --release-dir release --manifest release/manifest.json --archive release.zip
python scripts/privacy_audit.py --root .
~~~

The release inspector expects a UTF-8 JSON object with a `files` array. Each entry records a release-relative `path`, integer `bytes`, and a 64-character hexadecimal `sha256`. The optional ZIP contains a manifest of the same name and the files listed in it. The inspector summarizes JSON QA records and XML snapshots under the release's `logs/` directory. A zero exit status means the requested checks passed. Reports explain failures.

## Customize for your project

Copy the environment example to `.eplan-skill.local.json` in your project root. Set any installation, product variant, master-data directories, database, portal region, brand aliases, or corporate CA file needed by your project. A relative `projectRoot` resolves from the configuration file. Automatically discovered user and legacy skill settings use the working directory when `projectRoot` is unset. CLI arguments take precedence over environment variables and file settings. The default portal region is China (`cn`). Use `--region global` for the international catalog. [Environment example](config/eplan-skill.config.example.json)

Use `--config` or `EPLAN_SKILL_CONFIG` to select a particular file. Otherwise the tools check the nearest project settings, the user settings, and then the legacy skill-local file in that order. Reports include the selected `configSource`. Absolute script paths let you keep your working directory in the project while using one shared skill installation.

Use the drawing override example to record approved page bands, power group numbering, cable defaults, actual frame geometry, symbol libraries, layers, panel forms, and the active PDF export scheme. Follow the project's approved standard and preserve an existing numbering system for localized revisions. [Drawing override example](templates/project-standard-overrides.example.json)

## Operating boundaries

Public matching sends model and brand queries to the selected Data Portal region. Authenticated downloads, part-library changes, native editing, and restore verification require a licensed local EPLAN environment and an authorized working copy or verified backup. The environment and release scripts provide static checks. Keep official binaries, project files, customer data, and credentials out of the public repository.

For project-specific privacy checks, keep a UTF-8 blocklist outside the repository with one literal term per line. Run `python scripts/privacy_audit.py --root . --blocklist-file ../private-terms.local.txt`. Use `--extra-term` for an additional term in a single run.

Distributed under the MIT license. [License](LICENSE)
