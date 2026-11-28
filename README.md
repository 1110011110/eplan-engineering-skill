# EPLAN Engineering Skill

把工业自动化电气图从资料收集推进到原生 EPLAN 工程验收。仓库包含可定制的 A4 制图参考、R01 Excel 模板、Data Portal 公开查号工具和 EPLAN API 工程流程。

**English quick guide** · Use this skill to prepare project inputs, match public part numbers, and verify native EPLAN deliverables. See the [full English guide](README_EN.md).

## 工作流

~~~mermaid
flowchart LR
    A["同功能样页与项目规则"] --> B["R01 正式工程资料"]
    B --> C["精确订货号与 2D 外形"]
    C --> D["代表回路与原生工程"]
    D --> E["API 独立回读"]
    D --> F["PDF 渲染与跳转检查"]
    E --> G["审图版或正式发布"]
    F --> G
~~~

| 能力 | 可用入口 |
| --- | --- |
| 推荐页段、位置代号、配电、PLC、束线、安装板和制图覆盖 | [制图规范](references/01-drawing-standards.md) |
| 15 表 R01 输入、一致性检查及正式记录门禁 | [Excel 输入规范](references/02-excel-intake-schema.md) |
| 中国区和国际区精确查号、真 2D 证据、库合并与恢复约定 | [Data Portal 工作流](references/03-dataportal-sync.md) |
| 原生工程、设计审图、自动报表、备份恢复与验收 | [原生验收](references/04-native-workflow-and-qa.md) · [API 实战手册](references/05-eplan-api-playbook.md) |

## 安装和快速开始

将仓库克隆或复制到所用代理的技能目录，子目录命名为 `eplan-engineering`。仓库根目录就是技能根目录。[SKILL.md](SKILL.md)

~~~sh
git clone <repository-url> <skills-directory>/eplan-engineering
cd <skills-directory>/eplan-engineering
python -m pip install openpyxl
python scripts/generate_intake_template.py --output intake.xlsx
python scripts/inspect_intake.py --workbook intake.xlsx --output intake-report.json
~~~

运行脚本需要 Python 3.10+。模板默认带示例，使用 `--no-examples` 生成空白表。填入已核实的正式记录后，使用 `--strict` 检查表结构、正式资料和引用问题。`资料检查` 的公式由电子表格软件计算。

这些示例从技能根目录调用脚本。平时也可在任意工程目录，使用脚本的完整路径运行。环境预检和门户查号会从工作目录向上定位项目配置。[配置与多代理同步](references/06-config-and-sync.md)

## 脚本示例

~~~sh
python scripts/partscheck_match.py --model 6GK5008-0BA10-1AB2 --brand SIE --region global --check-2d
python scripts/partscheck_match.py --workbook intake.xlsx --output parts-plan.json --region cn --batch-partscheck --check-2d
python scripts/preflight_env.py --eplan-version auto
python scripts/inspect_release.py --release-dir release --manifest release/manifest.json --archive release.zip
python scripts/privacy_audit.py --root .
~~~

静态发布清单为 UTF-8 JSON，每个 `files` 项包含发布目录内的相对 `path`、整数 `bytes` 和 64 位十六进制 `sha256`。ZIP 应包含同名清单及其登记文件。发布核验还汇总 `logs/` 下提供的 JSON 质检记录和 XML 快照。脚本退出码 `0` 表示请求的检查通过，非 `0` 时查看控制台或 JSON 报告。

## 自定义

- 将环境示例另存为项目根的 `.eplan-skill.local.json`。配置可指定 EPLAN 安装、产品变体、主数据语言目录、部件库、门户区域、品牌别名和企业 CA。相对 `projectRoot` 从配置文件所在目录解析。自动找到的用户配置和旧版技能配置若未指定 `projectRoot`，则使用当前工作目录。默认门户区域为中国区 `cn`，国际区用 `--region global`。[环境配置](config/eplan-skill.config.example.json)
- 将制图模板复制到项目，按实测图框、原生符号库、图层、安装板模板页、四列嵌入式 `.f18` 清单和当前 PDF 方案覆盖示例值。[制图标准覆盖](templates/project-standard-overrides.example.json)

## 能力和安全边界

公开查号发送型号和品牌信息。认证下载与原生写入使用已授权的本地 EPLAN 环境，并按对应流程验证备份、精确变体、恢复与回读。原生 API 需要匹配的宿主和许可证。分享时只包含通用说明、模板与脚本。把工程、部件库、官方程序、登录信息和本机配置留在本地。

审核特定客户或项目用语时，将词表放在仓库外，使用 UTF-8 文本，每行一个检测词。运行 `python scripts/privacy_audit.py --root . --blocklist-file ../private-terms.local.txt`。少量临时检测词可通过 `--extra-term` 添加。

项目以 MIT 许可发布。[许可文本](LICENSE)
