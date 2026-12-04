# EPLAN Engineering Skill

[![GitHub Actions CI](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml/badge.svg)](https://github.com/SuperWater925/eplan-engineering-skill/actions/workflows/ci.yml) [![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

把工业自动化电气图从资料收集推进到原生 EPLAN 工程验收。仓库提供默认制图标准、R01 Excel 模板、Data Portal 精确查号工具、EPLAN 原生运行组件和 PDF 自动门禁。

**English quick guide** · Use this skill to prepare project inputs, match public part numbers, and verify native EPLAN deliverables. See the [full English guide](README_EN.md).

## 工作流

旧图重绘先审源图清单。全新设计从 R01 开始，可先核定资料或按草案出审图版。通用或纯文本模型推荐通过 `v2.5.0` 免 C# 声明式蓝图（`compile_r01_to_blueprint.py` + `build-project-dsl`）直接调度全链路品牌无关通用构造器；也可从规格批量生成标准页（`generate-pages`），或基于 184 行六页通用构造器标杆与底层六页 C# 标杆深度定制（`run-builder`）。各路径共用同一套发布门禁。

~~~mermaid
flowchart LR
    A["同功能样页与项目规则"] --> B["R01 工程资料"]
    B --> C["精确订货号与 2D 外形"]
    C --> D["代表回路与原生工程"]
    D --> E["API 独立回读"]
    D --> F["PDF 渲染与跳转检查"]
    E --> G["审图版或正式发布"]
    F --> G
~~~

| 能力 | 可用入口 |
| --- | --- |
| 默认页段、位置代号、配电、PLC、束线、安装板和制图覆盖 | [默认规则 JSON](rules/default-drawing-rules.json) · [制图规范](references/01-drawing-standards.md) |
| 15 表 R01 输入、旧图 PDF 预提取、40 组常见品牌针脚预设及正式记录门禁 | [Excel 输入规范](references/02-excel-intake-schema.md) · [旧图 PDF 预提取器](scripts/extract_legacy_pdf.py) · [品牌针脚预设库](catalog/brand-pinout-presets.json) |
| 只读查本机部件库并检查安装板宏是否含断链图片，再查官方 Data Portal，两处均无可用宏时生成纯矢量 `RT=6` `.ema` | [三级部件解析器](scripts/resolve_parts.py) · [查号与入库流程](references/03-dataportal-sync.md) |
| `v2.5.0` 全链路品牌无关通用构造器（自动星源平衡与一键物料回填、进线/辅助电源/24V 配电树、跨柜成对馈电、驱动、PLC 机架与 `/100` 全机 IP 表、跨柜光纤骨干、PLC 自动分页/模拟量、现场机构与 6 类混排现场回路、1–24 温区加热、通用多芯束线、双通道安全、柜门一表双出、自动流式安装板、多语种自动表格发现与标准报表）与免 C# 蓝图总编排（`build-project-dsl`） | [免 C# 蓝图模板](templates/project-blueprint.example.json) · [R01 蓝图编译器](scripts/compile_r01_to_blueprint.py) · [184 行通用构造器标杆](examples/r05-constructor-builder.cs) · [R05FullReferenceBuilder](examples/r05-full-reference-builder.cs) · [构造器指南](references/07-dsl-circuit-blocks.md) · [九张参考图](examples/r05-reference/README.md) |
| 原生工程、设计审图、自动报表、备份恢复与验收 | [原生验收](references/04-native-workflow-and-qa.md) · [API 实战手册](references/05-eplan-api-playbook.md) |

## 在 Windows 安装

克隆审核过的版本或解压发布包，从技能源目录运行 [跨客户端安装脚本](install-skill.ps1)。

~~~powershell
.\install-skill.ps1 -Clients all -DryRun
.\install-skill.ps1 -Clients all -RunSetup
~~~

| 客户端 | `-Clients` | 默认技能目录 |
| --- | --- | --- |
| GPT (Codex) | `codex` | <code>~/&#46;codex/skills/eplan-engineering</code>，也读取 `CODEX_HOME` |
| Claude Code | `claude` | <code>~/&#46;claude/skills/eplan-engineering</code>，也读取 `CLAUDE_CONFIG_DIR` |
| Gemini (Antigravity) | `gemini` | <code>~/&#46;gemini/config/skills/eplan-engineering</code> |

`-TargetDir` 指定自定义的最终技能目录，`-Force` 更新已安装技能。安装后在客户端新开会话。安装器输出目标、配置文件和部署状态。升级备份位于 `%LOCALAPPDATA%\eplan-engineering-skill\backups\`，`LOCALAPPDATA` 为空时用系统临时目录，也可用 `-BackupRoot` 指定扫描范围外的路径。每客户端保留最新两份。升级自动清理客户端技能目录内的旧格式备份，避免重复发现 `SKILL.md`。[配置与多代理同步](references/06-config-and-sync.md)

`-RunSetup` 使用 Python 3.10+ 探测本机 EPLAN 2025/2026/2027，生成本机配置并在匹配时准备运行组件及 Python 依赖。未装 EPLAN 时可安装技能并使用默认 R05 规则。可选的企业母版、图框和部件库用 [本机配置工具](scripts/init_local_config.py) 初始化。

~~~powershell
python scripts/init_local_config.py --auto --dry-run
python scripts/init_local_config.py --auto --template $companyMaster --frame $companyFrame --parts-database $companyParts --output "$PWD/engineering-config.local.json"
python scripts/preflight_env.py --config "$PWD/engineering-config.local.json"
~~~

母版支持 `.zw1`、`.zw9`，图框为 `.fn1`，部件库使用 `.alk` 与同名 `.adb`。也可用 `--template-dir` 指向企业资产目录。用 `--config` 或 `EPLAN_SKILL_CONFIG` 选用已生成的本机配置。

2027 优先使用带 SHA256 清单的同仓自研预编译组件。2025/2026 使用本机编译器适配实际安装版本。`setup.ps1 -DryRun` 查看运行组件部署计划，`setup.ps1 -Rebuild` 从源码重建。[运行组件初始化](setup.ps1) · [构建来源](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md)

生成 R01 模板可用 `--no-examples` 获取空白表。录入已核实的正式记录后用 `--strict` 校验表结构、资料和引用。`资料检查` 的公式由电子表格软件计算。也可在工程目录用脚本的完整路径调用，项目配置从工作目录发现。

## 新电脑零依赖冷启动

完成 `install-skill.ps1 -Clients all -RunSetup` 后，用本机匹配的 EPLAN 和许可证执行以下步骤，可从没有旧工程、企业资产、部件库和 Data Portal 宏的环境开始。

1. 用 `create-seed --from-eplan-base` 或可用的 `.zw9` 基础模板创建隔离工程，加 `--frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame` 和 `--forms templates/forms/STANDARD_PANEL_4COL.f18`，可选 `--author`、`--company`。
2. 运行 `resolve_parts.py`，在 `resolved-parts.json` 中逐件核对型号、宏来源与毫米尺寸。用 `sync-articles` 或 `generate-pages` 绑定已核实的项目部件，再核对 `/800` 四列清单的“类型号”。
3. 缺 Data Portal 交换机宏时，用 `create-2d-macro --representation schematic --category switch` 离线生成 `RT=1` 原理图工业 2D 交换机面板宏。直接将输出的 `switchPortAnchors` 填入 `AutoNetwork` 页规格，生成全部规划页后做原生回读和 PDF 验收。[完整原生工程与验收流程](references/04-native-workflow-and-qa.md)

## 脚本示例

~~~powershell
python scripts/extract_legacy_pdf.py legacy.pdf --output-dir extracted
python scripts/generate_intake_template.py --output intake.xlsx
python scripts/resolve_parts.py --workbook intake.xlsx --output resolved-parts.json --region cn --macro-out-dir macros_2d --fallback-procedural
python scripts/partscheck_match.py --model NDR-120-24 --brand MW --check-2d --concurrency 6 --cache-file ../part-metadata.local.json --cache-ttl-hours 24
python scripts/query_catalog.py --brand INO --category harness
python scripts/inspect_intake.py --workbook intake.xlsx --check-refs --strict
python scripts/compile_intake_to_spec.py --workbook intake.xlsx --output project-spec.json
python scripts/compile_r01_to_blueprint.py --workbook intake.xlsx --output project-blueprint.json
.\runtime\local-bin\EplanApiLauncher.exe create-seed approved-master.zw1 working --keep-pages '=DEMO+c01/1'
.\runtime\local-bin\EplanApiLauncher.exe probe-geometry working/approved-master.elk geometry.json
.\runtime\local-bin\EplanApiLauncher.exe build-project-dsl project-blueprint.json working/approved-master.elk blueprint-report.json
.\runtime\local-bin\EplanApiLauncher.exe generate-pages working/approved-master.elk project-spec.json generation.json --pages '=DEMO+c01/20'
.\runtime\local-bin\EplanApiLauncher.exe verify-all working/approved-master.elk verification
python scripts/qa_pdf_visual.py verification/project.pdf --output verification/visual.json
.\runtime\local-bin\EplanApiLauncher.exe verify-panel-form working/approved-master.elk panel-form.json
.\runtime\local-bin\EplanApiLauncher.exe audit project.elk native-audit.json
.\runtime\local-bin\EplanApiLauncher.exe probe-panel project.elk panel.json
.\runtime\local-bin\EplanApiLauncher.exe export-pdf project.elk export.pdf
python scripts/qa_pdf_visual.py export.pdf --workers auto --output visual.json
.\runtime\local-bin\EplanApiLauncher.exe render-dxf working/approved-master.elk '=DEMO+c01/805' door.dxf dxf-report.json --scale 1:10 --create-page
.\runtime\local-bin\EplanApiLauncher.exe create-2d-macro working/approved-master.elk macro-spec.json device.ema macro-report.json
python scripts/normalize_2d_macro.py --check device.ema
python scripts/diff_bom_procurement.py --inspect verification/inspect.json --workbook intake.xlsx --output procurement.json
.\runtime\local-bin\EplanApiLauncher.exe build-reports working/approved-master.elk release --backup-zw1 --verify-restore --export-pdf
python scripts/release_gate.py --project working/approved-master.elk --plan project-spec.json --launcher runtime/local-bin/EplanApiLauncher.exe --output-dir delivery --delivery-mode full-release --workbook intake.xlsx
python scripts/package_release.py --release-dir release --output-zip release.zip
python scripts/inspect_release.py --release-dir delivery/deliverables --archive delivery/release.zip --delivery-mode full-release
python scripts/privacy_audit.py --root .
~~~

`--check-refs` 深查正式记录的外键、回路环和同站 PLC 地址。原生回读与 R01 可以按订货号及主电缆逐项对账。打包遇到活动锁即阻断，保留原生存储描述文件，并以 UTF-8 清单复核 ZIP。静态核验检查文件哈希和 QA 证据。[交付流程](references/04-native-workflow-and-qa.md) · [贡献指南](CONTRIBUTING.md) · [版本记录](CHANGELOG.md)

示例中的母版、图框及完整页名按实际工程填写。R01 编译保留待补项。`--pages` 先限定一页代表回路，`verify-all` 和 PDF 门禁都通过后再扩展。生成默认先归档，`--no-backup` 适用于已有明确回退基线的副本。 [24 V 自动布局示例](templates/project-spec.example-auto-power.json) · [五类显式规格示例](templates/project-spec.example.json) · [原生工作流](references/04-native-workflow-and-qa.md)

## 交付档位

两档均核对全部设计页、原生封面、目录、部件汇总（BOM）、实装柜 `/800` 的四列清单和交互 PDF。`full-release` 另核对工程所需的电缆、PLC、端子报表、`.zw1` 恢复、`.zw9` 重建和采购 BOM。按交付档位运行 `release_gate.py` 并保留同版回执。[交付档位与企业模板](references/04-native-workflow-and-qa.md#设计审图与生产发布)

## 纯文本模型出图

纯文本及通用大模型优先使用 `v2.5.0` 免 C# 声明式蓝图（`compile_r01_to_blueprint.py` + `build-project-dsl`，免手写 C# 5 样板与星源计数），也可直接改写通用构造器 C# 标杆或用 `--layout-mode auto` 编译已审核的标准页拓扑。先验代表页，扩展后逐页核对 `verify-all` 的原生几何、`qa_pdf_visual.py --redline-dir` 的红框坐标和原厂检查明细。修复后重导并复验。[自动布局输入及验收](references/04-native-workflow-and-qa.md#原生几何与声明式自动布局)

## 自定义

首次复现实机五类标准页时，先按示范准备隔离 A4 工程、本机部件宏和实测图框区域，再依次运行 `generate-pages`、`verify-all` 与 PDF 视觉门禁。[实机示范步骤](references/04-native-workflow-and-qa.md#五类标准页示范)

- 将环境示例另存为项目根的 `.eplan-skill.local.json`。配置可指定 EPLAN 安装、产品变体、主数据语言目录、部件库、门户区域、品牌别名和企业 CA。相对 `projectRoot` 从配置文件所在目录解析。自动找到的用户配置和旧版技能配置若未指定 `projectRoot`，则使用当前工作目录。默认门户区域为中国区 `cn`，国际区用 `--region global`。[环境配置](config/eplan-skill.config.example.json)
- 用户未指定项目标准时，助手在开工前告知采用默认规则，并按该规则执行。项目已有标准时，先说明覆盖项及回退项。将覆盖示例复制到项目，按实测图框、原生符号库、图层、安装板扩展区、项目四列嵌入式 `.f18` 和 PDF 方案填写。[制图标准覆盖](templates/project-standard-overrides.example.json)

## 能力和安全边界

公开查号发送型号和品牌信息。Data Portal 中国区认证下载依靠已登录的 EPLAN 2027，在该实例中运行初始化报告 `registerScript` 指向的本地脚本。库写入使用实际许可及审批后的目标，验证备份、精确变体、恢复与回读。[配置与注册操作](references/06-config-and-sync.md)

`runtime/prebuilt/eplan2027/` 只分发同仓公开源码构建的自研 DLL 和 EXE。EPLAN 官方程序集、第三方依赖、工程、部件库、登录信息和本机配置由使用者保存在本地。

审核特定客户或项目用语时，将词表放在仓库外，使用 UTF-8 文本，每行一个检测词。运行 `python scripts/privacy_audit.py --root . --blocklist-file ../private-terms.local.txt`。少量临时检测词可通过 `--extra-term` 添加。

## 社区共建（提交 PR）

如果在实际项目中遇到本 Skill 暂不支持的电路拓扑、生成器页型、2D 宏样式、器件目录或 API 能力，欢迎先在本地自行研发并验证通过，完成完全脱敏与 `unittest` + `privacy_audit.py` 自检后向 `https://github.com/SuperWater925/eplan-engineering-skill` 提交 PR，一起完善本 Skill。[贡献指南](CONTRIBUTING.md)

项目以 MIT 许可发布。[许可文本](LICENSE)
