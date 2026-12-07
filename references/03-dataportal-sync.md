# 部件解析、缺件询问与 Data Portal 安全库合并

物料与安装板 2D 宏的唯一入口是 [`scripts/resolve_parts.py`](../scripts/resolve_parts.py)，从项目型号或已预检的 R01 启动。[工程资料预检](02-excel-intake-schema.md)

```bash
python scripts/resolve_parts.py --query "NXM-125S/3300" "NXC-50" --output resolved-parts.json
python scripts/resolve_parts.py --workbook intake.xlsx --output resolved-parts.json --region cn --macro-out-dir macros_2d
python scripts/resolve_parts.py --workbook intake.xlsx --output resolved-parts.json --region cn --macro-out-dir macros_2d --user-approved-procedural
```

> 命令行开关区分：`resolve_parts.py` 使用 `--user-approved-procedural`（同时兼容 `--allow-procedural-fallback` 别名），`EplanApiLauncher.exe build-project-dsl` 使用 `--allow-procedural-fallback`。两者均**仅可在用户明确授权查官方手册尺寸后纯矢量手绘时使用**，严禁默认附带。

| 顺序 | 核实依据与硬红线 | 状态 / 来源 |
| --- | --- | --- |
| ① 本机部件库 | 只读多级模糊检索 `.alk` / `.adb`（多库环境显式传 `--parts-db`，可重复传参；未精确命中时自动返回 `localFuzzyCandidates` 与 `warnings`，可改传裸型号/系列码复查），核对型号、厂家、变体并检查宏内外部图片能否解析。严禁猜 `PartNr` 前缀撞 `LoadFromMasterdata()`，严禁将断链 JPG 贴图宏放上安装板。 | `local_db` |
| ② 官方 Data Portal | 本机未命中或宏损坏时自动按完整型号与厂家查官方库并筛查 2D。单独复查用 `partscheck_match.py --check-2d`，取得实际宏后核实 `RT=6` 变体与引用资源。 | `dataportal` |
| ③ 缺件停机询问用户 | 两端均无干净官方部件/宏时，`resolve_parts.py` 返回退出码 `3`（`needs_user_decision`），构造器抛出 `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED`。**AI 必须停下并主动询问用户**：(1) 提供本机部件库 / 官方 `.ema` 宏或更换为库内已有型号；(2) 明确授权 AI 查官方手册尺寸后纯矢量手绘 `RT=6` `.ema`（同意后在 `resolve_parts.py` 传 `--user-approved-procedural` / 别名 `--allow-procedural-fallback`，在 `build-project-dsl` 传 `--allow-procedural-fallback`）；(3) 暂缓该部件或按指定方案处理。**严禁擅自静默降级手绘，严禁不经用户确认放程序化简框或空白方框。** | `needs_user_decision` → 授权后 `procedural_2d` |

逐件对照输入清单与 `resolved-parts.json`，每件均须落实为 `local_db`、`dataportal` 或经用户明确授权的 `procedural_2d`（安装件须带可用外形），100% 闭合才进入落板。遇到型号歧义、查询失败或 `referenceDimensions` 须补证并重验；正式下载、写库与备份恢复在授权 EPLAN 宿主执行并保留独立回执。

## 公开目录查号与 2D 预筛查

| 地区 | API 根地址 |
| --- | --- |
| 中国区 `cn`（默认） | `https://dataportal.eplan.com.cn/api` |
| 国际区 `global` | `https://dataportal.eplan.com/api` |

- 第二级单独诊断用[公开只读查号工具](../scripts/partscheck_match.py)。工作簿仅读取 `器件`、`箱柜`、`电缆网络` 带独立 ID 的正式行；母版别名标 `引用母版` 并从 `默认规则` 取完整型号。`--model` 直接查目录，`--region` 优先于 `EPLAN_PORTAL_REGION` 与文件配置，`brandAliases` 补供应商代码。[配置发现](06-config-and-sync.md)
- 默认 `GET /partscheck/<型号>?exact=1&allow_multiple_results=true`；加 `--batch-partscheck` 每批最多 50 个去重型号 `POST /partscheck`（`text/plain`），失败或缺项时回退逐条 GET。`partnr`/`typenr`/`ordernr` 区分大小写逐字匹配，按 `data_supplier` 核对品牌，区分 `unmatched`、`multiple_matches`、`query_failed`。遵循系统代理，企业 CA 用 `--ca-bundle` / `caBundle`，`errorKind` 区分 TLS/代理/超时。
- `partscheck_match.py --check-2d` 默认 `--concurrency 6`（`--cache-file` / `--cache-ttl-hours 24` 放仓库外），调用 `GET /parts/{id}?include=data_types,graphic_macro,group_symbol_macro` 检查 `2d_graphical_data`（`available` / `not_listed` / `unknown`）。文件名 `_2D.ema`、缩略图和 3D（`RT=10`）均不能代替原生 `RT=6` 回读。
- 仅在用户明确授权手绘后，按原厂手册毫米尺寸与特征生成 `RT=6` `.ema`，保留原部件号、订货号与厂商，用 `normalize_2d_macro.py --check` 质检并在原生重开核验包围盒与朝向。[原生宏与线型](05-eplan-api-playbook.md) · [离线宏质检](../scripts/normalize_2d_macro.py)

## 授权下载、库快照与安全写入

- 授权下载由已登录的 EPLAN 宿主插件执行，提交前重核门户 ID、完整部件号、供应商与版本，逐文件流式校验清单长度与摘要；超时先查原任务与宿主状态，不盲目重提交。
- [工作簿同步管线](../runtime/dataportal-bridge/pipeline/run_excel_to_library.py) 默认连接授权 EPLAN 2027 本地命名管道。`--skip-unchanged-managed` 仅在区域、门户 ID、部件号、厂家、版本、原生基线与资源 SHA256 全吻合时跳过（记入 `skippedBeforeDownload`）；`snapshot-and-stage` 先读目标库再隔离暂存；写库须显式 `--apply`。
- **实体与版本保护**：键用精确 `PartNr + Variant`（`<variant P_ARTICLE_VARIANT>`）；同时保存源包指纹、原生基线、目标全库快照与外部资源引用摘要。检测到本地编辑、未受管冲突或版本回退时停在写前；先在独立候选库以显式 `InternalRefDefScheme` 验通共享依赖与兄弟变体。
- **备份、写入与回读**：写前用原生 `backup TYPE=MASTERDATA MDTYPE=ARTICLES` 生成 `.zw6` 并保存外部宏/图/文档，在独立目录试还原核对全量摘要（普通文件拷贝不可保证活库一致）。纯新增经验证后可按依赖序 `bulkInsert`（`AppendNew`）；混合/更新批次按精确变体执行 `RemovePart(精确变体)` 后 `AppendNew`（实测 `ReplaceAndAppend`/`UpdateExistingRecords`/`MDPartsDatabaseTransaction.Rollback` 均不可靠）。写后独立全库回读并核对外部资源字节，证据齐全再提交 `state.json`。

## 故障恢复契约

| 状态 | 处理 |
| --- | --- |
| `merge.lock` 存在 | 核实真实句柄与进程；协调 EPLAN GUI 与其它客户端写入，禁并行。 |
| `pending.json` 且写入者存活/不明 | 保留现场与日志，等原任务结束并取证，禁并行写入或恢复。 |
| 全库匹配预期后快照且原生/宿主/试还原证据齐全 | 提交 `state.json` 并归档 `pending.json`。 |
| 仅日志 verified 但缺原生或备份证据 | 保留 `pending.json`，补齐证据后再定。 |
| 旧 writer 已退出且全库等于写前状态 | 归档撤销待提交计划。 |
| 旧 writer 已退出且发生部分写入 | 按逆依赖序仅补偿本批可归属对象并恢复校验原件，全库回读。 |
| 存在无法归属人工变更或快照/备份不符 | 保留现场与日志，退出自动恢复。 |

`state.json` 为已确认基线，`pending.json` 仅为待提交状态；新批次开工前须先判定旧任务状态并用[静态预检](../scripts/preflight_env.py)核环境。
