# R05 脱敏参考包

LINE01 是虚构的模组压装工作站。规格使用公开原厂型号和文档示例 IP，页号、设备位号、拓扑与机械几何均为示范数据。

- [17 页工程规格](../../templates/project-spec.r05-reference.json)
- [8 张源页与 16 个功能块的迁移清单](../../templates/source-manifest.example.json)
- [复杂阀岛 C# 构建器](../r05-builder-example.cs) · [两张 DXF 的生成脚本](generate_reference_assets.py)
- [离线器件目录](../../catalog/verified-parts.json)

## 页型与版面

| 页号 | 版面验收要点 |
| --- | --- |
| /1、/2 | 机械外形、设备锚点、动力和控制走线分别占区。设备卡片旁保留辨识和跨页定位空间。 |
| /10、/11、/12、/30 | 总进线五线并排。/11 的配电块和保护接地排为各支路提供独立接线位置。远程箱馈电按箱分组，辅助 220 V 的 L、N、PE 各占固定列。 |
| /20 | 0 V 左梳、+24 V 右梳，两梳互不相交。六个业务支路加一对备用端子。活跃支路的配对端子同高排列，负载名称沿阅读方向。两级干线与三级转接号使用同一组号和支路号。 |
| /50、/60 | 动力和编码器各成束，抱闸并入动力束。两个 STO 通道留出独立走线空间。变频页按进线保护、变频器、三相电机纵向阅读。 |
| /100、/105 | /100 的 `ipTable` 保存完整 IP 对照，原生网络卡片显示用于该页的地址；表格数据本身由规格读取。/105 使用精确 XB008 窗宏，四条星形连接从实测的 P1–P4 端口引出。 |
| /150、/200 | 模块居中，DI 在下、DO 在上。现场端子与模块端点以列对齐。阀岛四列走向一致，每路以同名主、副 `CABDL` 管理两芯。 |
| /600、/700 | 急停输入按通道分列，供电和安全输出各占一区。HMI 供电位号与门上安装件交叉定位。 |
| /800、/805 | 安装板按进线、驱动、控制、接口分层，分区名称在板外沿导轨中心右对齐。线槽隔离层间，模块右侧留连续 I/O 扩展区。安装件用原生项号与四列清单对应。清单使用行号、器件位号、订货号、功能说明四列，门板标明实际开孔。 |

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

无企业母版的电脑可直接导入[随附 IEC A4 横向图框](../../templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1)。图框沿用 R04 图面，保留全部矢量线、0–9 / A–F 坐标格、字体和动态标题栏。420 × 297 是 EPLAN 逻辑坐标，PDF 按 A4 横向打印。

```powershell
EplanApiLauncher.exe create-seed approved-master.elk working --frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame --forms F18_005_CN4.f18
```

将规格和 `reference-assets` 放在同一层。/105 使用 XB008 RT=1 F 变体和实测端口，回读四条网络连接和至 /11 接地排的黄绿 PE 导线。/800 按原厂外形尺寸准备 RT=6 宏，按组合条宽选择端子排变体，再回读原生放置和四列清单。用于装配时仍须根据实际部件复核伺服接插件净空与端子组件。[尺寸来源](#尺寸来源)

EPLAN 2027.0.3.27481 独立重开回读了 17 页、40 个带部件号的主器件和 130 条原生连接。原厂检查 Error 为 0，源图功能块覆盖 16/16，/800 有 27 个 PANP、27 项原生清单条目，柜内原理图设备覆盖 24/24。原生审计、PDF 视觉检查和 design-review 发布门禁均返回 0。/105 的图面下端净空为 49.485 mm。

规格使用 `project.titleBlock` 提供示例项目描述和示例编辑者，共享样图时可以保留原生动态标题栏。新生成时，逐页生成命令对未同时回读的跨页中断点及桥接端子仍返回 2。完整工程关闭重开后执行 `verify-all`，用已保存的原生连接、图面和覆盖率核验结果。[原生验收流程](../../references/04-native-workflow-and-qa.md)

v2.1.2 重新核验了同一份 17 页工程。12 根原生主电缆、130 条连接和 27 个安装件均已读回。柜内覆盖率的新分母包含三组端子排，结果为 27/27。`/800` 的 27 个安装件逐个读回了已保存的详细二维图形，原外部宏不在本轮回读范围。原厂检查为 0 Error、68 Warning、42 Hint。

### 脱敏预览

下列 144 DPI 预览来自 EPLAN 2027 实机导出的 PDF。每张图保留真实原生图框。

| 页号 | 图面 |
| --- | --- |
| /10 | [总进线](page-010.png) |
| /20 | [24 V 双梳状配电](page-020.png) |
| /50 | [伺服双束线与 STO](page-050.png) |
| /105 | [XB008 四端口星形网络](page-105.png) |
| /150 | [集中 PLC I/O](page-150.png) |
| /800 | [27 个安装件与四列清单](page-800.png) |

### 尺寸来源

- EA9XN5210 的外壳尺寸来自该订货号的产品规格。[施耐德电气 Pro-face 产品规格](https://www.proface.com/en/product/spec/EA9XN5210)
- SV660FS5R5I-FS 的示例外壳采用本系列 Size B 的安装尺寸，实际装配另核接插件净空。[汇川 SV660F 安装手册 A00，图 3-6](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00005065_PDF_EN/A00/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E5%AE%89%E8%A3%85%E6%89%8B%E5%86%8C-EN-A00.PDF#page=20)
- LGY410028 的四极独立接线位置与 LVS04202 的铜排尺寸来自 Linergy 原厂资料。铜排外形用于图面参考，安装时另计端子和导线弯曲余量。[四极配电块](https://www.se.com/uk/en/product/LGY410028/linergy-ds-screw-distribution-block-4p-100a-28-holes/) · [保护接地排](https://www.se.com/ie/en/product/LVS04202/bar-linergy-tb-with-20-jumpers-and-a-terminal-16-to-35mm%C2%B2-l200mm/)
