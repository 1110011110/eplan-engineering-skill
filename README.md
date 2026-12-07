# EPLAN Engineering Skill

[![GitHub Actions CI](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml/badge.svg)](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml) [![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

把工业自动化电气图从资料收集推进到原生 EPLAN 工程验收。内置默认 A4 制图标准、R01 Excel 模板、三级部件解析与 Data Portal 精确查号、原生 API 构造器与 PDF 视觉门禁。[Full English guide](README_EN.md)

## 工作流与 v2.7.0 / v2.6.0 更新摘要

- **通用泛化与跨机便携（`v2.7.0`）**：全链路去硬编码（支持任意 12/24/48/110 V 直流电压、IEC 81346 多类保护前缀、自定义箱柜与现场代号、`project-blueprint.json` 与 `project-spec.json` 双格式 `check_blueprint.py` 预检、非 R01 JSON BOM 发布核验），`resolve_parts.py` 内置多级本机模糊检索与 `localFuzzyCandidates` 提示，Windows 安装与运行初始化加固（过滤 WindowsApps Python 存根、兼容 OneDrive 重定向用户目录、PS 5.1 stderr 安全与离线工厂机容错），并在 `SKILL.md` 新增**反早停闭环**与实查 PNG 签核回执要求。
- **默认输出对齐 R05 工业标杆**：全链路通用构造器默认按[九张参考标杆图](examples/r05-reference/README.md)排版（`/2` 防重叠走线+汇总框、`/10` 下进线+高压警示框、`/20` 左 AC 空开+原厂 `RT=1` PSU+双序梳斜杠线规+右说明、`/50` 分区伺服+双束线+现场盒+线束核对+复合电缆芯号保护、`/105` 原厂 `RT=1` 丝印去重叠+粗框卡、`/150` 双区 I/O+右电源针、`/200` 现场回路+右说明、`/600` 紧凑安全继电器+顶 24V+右竖 STO、`/800` 原厂 PXF 1.23 / 嵌套 Group `RT=6`+40×60 斜叉线槽+导轨+交错项号、`/805` 柜门 DXF+装配说明）。
- **缺件严禁静默降级手绘**：`resolve_parts.py`（退出码 `3`、`0` 宏落盘）与 `build-project-dsl`（建页前预检 + 原子回滚 `0` 页残留）默认禁用程序化降级，缺件必须暂停询问用户决策；仅获明确授权后方可在 `resolve_parts.py` 传 `--user-approved-procedural`（兼容 `--allow-procedural-fallback` 别名）或在 `build-project-dsl` 传 `--allow-procedural-fallback`。
- **精简 `SKILL.md` 与确定性运行时**：[SKILL.md](SKILL.md) 保持在 **67 行 / 9.0 KB** 以内；完整版本与编译记录见 [CHANGELOG.md](CHANGELOG.md) 与 [BUILD_PROVENANCE.md](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)。

旧图重绘先用 `extract_legacy_pdf.py` 建源图清单；全新设计从 R01 起步。通用或纯文本模型首选免 C# 蓝图总编排（`compile_r01_to_blueprint.py` + `build-project-dsl`），也可用规格批量生成（`generate-pages`）或 C# 5 定制（`run-builder`），共用同一发布门禁。

~~~mermaid
flowchart LR
    A["项目规则与 R05 标杆"] --> B["R01 工程资料"]
    B --> C["本机库/Portal 解析<br/>缺件停机询问用户"]
    C --> D["代表页与原生工程"]
    D --> E["API 独立回读"]
    D --> F["PDF 视觉与跳转检查"]
    E --> G["design-review / full-release"]
    F --> G
~~~

| 能力 | 入口 |
| --- | --- |
| 默认 A4 页段、位号、配电、PLC、束线、安装板与覆盖 | [默认规则 JSON](rules/default-drawing-rules.json) · [制图规范](references/01-drawing-standards.md) |
| 15 表 R01、旧图 PDF 预提取与 40 组品牌针脚预设 | [R01 规范](references/02-excel-intake-schema.md) · [PDF 预提取](scripts/extract_legacy_pdf.py) · [品牌针脚库](catalog/brand-pinout-presets.json) |
| **严格部件与 2D 宏解析（禁静默降级）**：先只读查本机 `.alk`/`.adb`（查断链 JPG），再查官方 Data Portal（`--check-2d`）；**均无干净官方宏时退出码 `3`（`needs_user_decision`）、构造器抛 `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED`，AI 必停下询问用户**（供官方 `.ema`/换型号、明确授权查手册后传 `--user-approved-procedural` / `--allow-procedural-fallback` 纯矢量手绘、或暂缓） | [部件解析器](scripts/resolve_parts.py) · [查号与入库](references/03-dataportal-sync.md) |
| `v2.6.0` R05 对齐全链路通用构造器（自动星源平衡、回填、`/1`–`/999` 全页段、多语种自动表格与标准报表）与免 C# 蓝图 `build-project-dsl` | [蓝图模板](templates/project-blueprint.example.json) · [蓝图编译器](scripts/compile_r01_to_blueprint.py) · [184 行六页标杆](examples/r05-constructor-builder.cs) · [R05FullReferenceBuilder](examples/r05-full-reference-builder.cs) · [构造器指南](references/07-dsl-circuit-blocks.md) · [九张参考标杆图](examples/r05-reference/README.md) |
| 原生工程、审图、自动报表、备份恢复与验收 | [原生验收](references/04-native-workflow-and-qa.md) · [API 实战手册](references/05-eplan-api-playbook.md) |

## 在 Windows 安装与冷启动

从技能源目录运行[跨客户端安装脚本](install-skill.ps1)（`-TargetDir` 自定义路径、`-Force` 保留本机配置更新、`-BackupRoot` 自定义备份位置；升级备份位于 `%LOCALAPPDATA%\eplan-engineering-skill\backups\`，每客户端保留最新两份并清理旧目录）：

~~~powershell
.\install-skill.ps1 -Clients all -DryRun
.\install-skill.ps1 -Clients all -RunSetup
# Windows 默认 ExecutionPolicy 为 Restricted 时，使用进程级 Bypass 运行：
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skill.ps1 -Clients all -DryRun
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skill.ps1 -Clients all -RunSetup
~~~

| 客户端 | `-Clients` | 默认技能目录 |
| --- | --- | --- |
| GPT (Codex) | `codex` | <code>~/&#46;codex/skills/eplan-engineering</code>（或 `CODEX_HOME`） |
| Claude Code | `claude` | <code>~/&#46;claude/skills/eplan-engineering</code>（或 `CLAUDE_CONFIG_DIR`） |
| Gemini (Antigravity) | `gemini` | <code>~/&#46;gemini/config/skills/eplan-engineering</code> |

`-RunSetup` 探测本机 EPLAN 2025/2026/2027（2027 默认部署 SHA256 核验预编译组件，2025/2026 按本机编译；见 [setup.ps1](setup.ps1) · [构建来源](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)）。企业母版（`.zw1`/`.zw9`）、图框（`.fn1`）与部件库（`.alk`/`.adb`）用[本机配置工具](scripts/init_local_config.py)指定（见[配置与多代理同步](references/06-config-and-sync.md)）：

~~~powershell
python scripts/init_local_config.py --auto --template $companyMaster --frame $companyFrame --parts-database $companyParts --output "$PWD/.eplan-skill.local.json"
python scripts/preflight_env.py --config "$PWD/.eplan-skill.local.json"
~~~

**新电脑零依赖冷启动**：① `create-seed --from-eplan-base` 加 `--frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame` 与 `--forms templates/forms/STANDARD_PANEL_4COL.f18`；② 运行 `resolve_parts.py` 闭合 `resolved-parts.json`（遇退出码 `3` / `needs_user_decision` 立即询问用户，**仅用户明确授权手绘后才可传 `--user-approved-procedural` / `--allow-procedural-fallback` 或调用 `create-2d-macro`**），用 `sync-articles` 绑定部件并核对 `/800` 第 4 列；③ 代表页通过后扩展全套并做回读与 PDF 验收。[完整冷启动与验收](references/04-native-workflow-and-qa.md)

## 常用脚本命令

~~~powershell
python scripts/extract_legacy_pdf.py legacy.pdf --output-dir extracted
python scripts/generate_intake_template.py --output intake.xlsx
python scripts/resolve_parts.py --workbook intake.xlsx --output resolved-parts.json --region cn --macro-out-dir macros_2d
# 仅在用户明确授权查手册纯矢量手绘后才允许追加 --user-approved-procedural（兼容 --allow-procedural-fallback 别名）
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

- **交付档位**：`design-review` 与 `full-release` 均核对全量设计页、封面、目录、BOM、实装柜 `/800` 四列清单与可点击 PDF；`full-release` 另核电缆/PLC/端子报表、`.zw1` 恢复、`.zw9` 重建与采购对账。[交付档位](references/04-native-workflow-and-qa.md#设计审图与生产发布) · [24 V 自动示例](templates/project-spec.example-auto-power.json) · [五类显式示例](templates/project-spec.example.json)
- **纯文本模型出图**：首选 `build-project-dsl` 免 C# 蓝图，扩展后以 `verify-all` 原生几何、`qa_pdf_visual.py --redline-dir` 红框坐标和原厂检查明细逐页闭环。[自动布局与验收](references/04-native-workflow-and-qa.md#原生几何与声明式自动布局) · [五类示范](references/04-native-workflow-and-qa.md#五类标准页示范)
- **配置与自定义**：环境配置存为项目根 `.eplan-skill.local.json`（默认门户 `cn`，国际区 `--region global`；见[环境配置](config/eplan-skill.config.example.json)），制图覆盖见[覆盖模板](templates/project-standard-overrides.example.json)。

## 安全边界与社区共建

- 公开查号发送型号与品牌；认证下载、写库、恢复与原生 API 操作需本机授权 EPLAN 与工作副本。`runtime/prebuilt/eplan2027/` 仅含同仓公开源码自研二进制与 SHA256 清单，不包含官方程序集或私有资料。特定项目词表放仓库外并用 `python scripts/privacy_audit.py --root . --blocklist-file ../private-terms.local.txt` 复检。
- 欢迎本地验证并脱敏后通过 `unittest` 与 `privacy_audit.py`，向 `https://github.com/SuperWater925/eplan-engineering-skill` 提交 PR。[贡献指南](CONTRIBUTING.md) · [版本记录](CHANGELOG.md) · [MIT 许可](LICENSE)
