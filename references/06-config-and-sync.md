# 项目配置和技能同步

在项目目录使用已安装脚本的完整路径。用正在使用的 EPLAN 产品及版本做静态预检，再进入需有授权的原生宿主操作。

~~~powershell
python "$skillRoot/scripts/preflight_env.py" --eplan-version auto
python "$skillRoot/scripts/inspect_intake.py" --workbook engineering-intake.xlsx --strict
~~~

## 配置发现与覆盖

从 [环境配置示例](../config/eplan-skill.config.example.json) 开始。需要跨项目复用的安装位置可放在用户配置，部件库和选型约定宜留在各项目。预检和门户查号一次选择一份 JSON，按以下顺序找文件。

1. `--config` 指定的文件。
2. `EPLAN_SKILL_CONFIG` 指定的文件。
3. 从当前目录向上找到的最近一个 `.eplan-skill.local.json`。
4. 用户目录中的 `eplan-skill/config.local.json`。Windows 以 `%APPDATA%` 为基准，其他系统以 `XDG_CONFIG_HOME` 或家目录的 `.config` 为基准。
5. 技能目录原有的 `config/eplan-skill.config.local.json`。

工具报告 `configSource` 和 `configSourceKind`。字段优先级为 CLI 参数、相应环境变量、所选配置中的值、工具默认值。`EPLAN_PLATFORM_BIN`、`EPLAN_VARIANT_BIN`、`EPLAN_DATA_ROOT`、`EPLAN_PARTS_DB` 和 `EPLAN_PORTAL_REGION` 可分别覆盖机器或项目配置。命令行和环境变量中的相对路径以当前工作目录为基准。路径支持用户主目录和环境变量展开。

配置内的相对 `projectRoot` 以配置文件所在目录为基准。`projectRoot` 缺省或为 `null` 时，自动找到的用户配置（`user`）和旧版技能配置（`legacy`）使用当前工作目录。项目配置（`project`）、`--config`（`cli`）和 `EPLAN_SKILL_CONFIG`（`environment`）选择的配置继续使用配置文件所在目录。其余配置中的相对路径通常以此项目根为基准。

`--eplan-version` 接受 `auto`、年份或小版本前缀。自定义安装可直接设置 `eplanPlatformBin`、`eplanVariantBin` 与 `eplanDataRoot`。`masterDataDirs` 中的相对目录以已选择的主数据根为基准，未发现该根时使用项目根。`companySubdir` 是分类目录下的可选企业子目录。门户默认使用 `cn`。用 `brandAliases` 补项目品牌别名，必要时用 `caBundle` 或 `--ca-bundle` 增加载入的企业 CA。HTTPS 校验保持启用。

环境探测和历史受管状态检查是只读的。`staleMachinePathSuspected` 表示发现可能的旧机路径。迁移前先保存库、资源、状态和备份，独立验证迁移后的路径、精确变体及资源哈希，再按授权更新管理状态。不要根据同名文件直接确认迁移。

## 安装、备份与更新

1. 为每个代理确认实际使用的技能根目录。将经过评审的源仓克隆或复制到该目录下的 `eplan-engineering` 子目录。子目录根应有 `SKILL.md`、`scripts`、`references`、`config` 和 `templates`。
2. 更新已有副本前，记录当前版本，把整个旧目录备份到代理技能搜索目录之外，并核对切换前的两边差异。项目配置保持在项目或用户配置目录中。对从 Git 克隆且工作树干净的副本，可以用 `git pull --ff-only` 更新。
3. 比较已安装 `SKILL.md` 与目标版本，核对被引用的文件齐全。旧的四个拆分版 EPLAN 技能若仍被 Claude 或其他代理发现，在核对备份与新版可用后按平台方式停用旧项，以避免同时匹配两套规则。

在已有技能根目录中全新安装时，可从指定的同一版本分别克隆到各代理目录。下面两项为调用方选定的仓库或克隆来源和技能根目录。

~~~powershell
git clone $reviewedSource (Join-Path $skillsRoot 'eplan-engineering')
~~~

仓库发布前使用 [脱敏审计](../scripts/privacy_audit.py) 的默认全量模式，确保发布文件不包含本机配置或项目资料。在本机工程机上如需略过 Git 忽略的未跟踪文件，可显式添加 `--respect-gitignore`。运行离线测试使用 `python -B -m unittest discover -s tests`。
