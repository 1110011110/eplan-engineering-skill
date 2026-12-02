# R05 脱敏参考包

LINE01 是虚构的模组压装工作站。规格使用公开原厂型号和文档示例 IP，页号、设备位号、拓扑与机械几何均为示范数据。

- [16 页工程规格](../../templates/project-spec.r05-reference.json)
- [8 张源页与 16 个功能块的迁移清单](../../templates/source-manifest.example.json)
- [复杂阀岛 C# 构建器](../r05-builder-example.cs) · [两张 DXF 的生成脚本](generate_reference_assets.py)
- [离线器件目录](../../catalog/verified-parts.json)

## 页型与版面

| 页号 | 版面验收要点 |
| --- | --- |
| /1、/2 | 机械外形、设备锚点、动力和控制走线分别占区。设备卡片旁保留辨识和跨页定位空间。 |
| /10、/12、/30 | 总进线五线并排。远程箱馈电按箱分组，辅助 220 V 的 L、N、PE 各占固定列。 |
| /20 | 0 V 左梳、+24 V 右梳，两梳互不相交。六个业务支路加一对备用端子。活跃支路的配对端子同高排列，负载名称沿阅读方向。两级干线与三级转接号使用同一组号和支路号。 |
| /50、/60 | 动力和编码器各成束，抱闸并入动力束。两个 STO 通道留出独立走线空间。变频页按进线保护、变频器、三相电机纵向阅读。 |
| /100、/105 | /100 的 `ipTable` 保存完整 IP 对照，原生网络卡片显示用于该页的地址；表格数据本身由规格读取。/105 使用精确 XB008 窗宏，四条星形连接从实测的 P1–P4 端口引出。 |
| /150、/200 | 模块居中，DI 在下、DO 在上。现场端子与模块端点以列对齐。阀岛四列走向一致，每路以同名主、副 `CABDL` 管理两芯。 |
| /600、/700 | 急停输入按通道分列，供电和安全输出各占一区。HMI 供电位号与门上安装件交叉定位。 |
| /800、/805 | 安装板按进线、驱动、控制、接口分层，线槽隔离层间，模块右侧留连续 I/O 扩展区。清单使用行号、器件位号、订货号、功能说明四列，门板标明实际开孔。 |

每页先确定可用图框和原生栅格，再安排主阅读区、器件属性区和跨页引用区。普通线号沿线侧约 0.5 mm，网线标签约 2.1 mm，并在 PDF 中核对重叠、边界、字号和留白。对照[默认制图标准](../../references/01-drawing-standards.md)。

## 离线准备

将规格复制到隔离案例目录。生成器按规格文件目录解析 DXF 和本机宏。将 `reference-assets` 放在规格旁边，并从案例目录运行原生命令。

```powershell
python path/to/skill/examples/r05-reference/generate_reference_assets.py reference-assets
EplanApiLauncher.exe run-builder path/to/skill/examples/r05-builder-example.cs working.elk builder-report.json
```

第一个命令生成 /1 机械布局和 /805 柜门开孔的 ASCII DXF。第二个命令在独立授权副本内生成 /205 三阀服务回路，可在独立回读中核对每根电缆的两根芯线。每根电缆由一对实体接线端子与阀岛的两个原生端点闭合。

```powershell
python scripts/query_catalog.py --list --category breaker --brand Schneider
python scripts/query_catalog.py --order-number NDR-240-24 --brand "Mean Well"
```

## Wave 2 EPLAN 2027 实机复核

在隔离工程导入 `DEMO_A4_L_R01.fn1` 和 `F18_005_CN4.f18`。将规格和 `reference-assets` 放在同一层，按规格准备 XB008 RT=1 F 变体。本次用实测端口叠加原生 RJ45 端点，/105 独立回读四条连接。根据目录明确的毫米尺寸准备匹配的 RT=6 宏并绑定到工程内部部件。组合端子排按规格选择三种实装宽度变体，再核对条目、放置尺寸和清单行。实际安装另须复核伺服接插件净空与端子组件。[两种补充尺寸来源](#尺寸来源)

EPLAN 2027.0.3.27481 已生成并独立回读 16 页，源图覆盖 16/16。/800 有 25 个原生 PANP，四列清单逐行匹配。/805 的 1 个 PANP 和清单也已回读。原厂检查仍有 3 个 Error，集中于 /10 断路器端子的多连接。原生审计仍报告开口引脚、未配对中断点及 /105 的保护地端子缺少已保存端到端连接，整套 design-review 门禁返回 2。继续按审定的配电拓扑和接线资料闭合。流程见[原生出图和验收](../../references/04-native-workflow-and-qa.md)。

### 脱敏预览

下列 144 DPI PNG 均来自 EPLAN 实机导出的 PDF，用于当前图面复核。/800 安装板本体仍有少数并排器件标注挤靠，25 行原生清单可逐行阅读。

| 页号 | 图面 |
| --- | --- |
| /10 | [总进线](page-010.png) |
| /20 | [24 V 双梳状配电](page-020.png) |
| /50 | [伺服双束线与 STO](page-050.png) |
| /105 | [XB008 四端口星形网络](page-105.png) |
| /150 | [集中 PLC I/O](page-150.png) |
| /800 | [25 器件分层安装板与四列清单](page-800.png) |

### 尺寸来源

- EA9XN5210 的外壳尺寸来自该订货号的产品规格。[施耐德电气 Pro-face 产品规格](https://www.proface.com/en/product/spec/EA9XN5210)
- SV660FS5R5I-FS 的示例外壳采用本系列 Size B 的安装尺寸，实际装配另核接插件净空。[汇川 SV660F 安装手册 A00，图 3-6](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00005065_PDF_EN/A00/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E5%AE%89%E8%A3%85%E6%89%8B%E5%86%8C-EN-A00.PDF#page=20)
