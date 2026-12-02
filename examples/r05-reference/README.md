# R05 脱敏参考包

LINE01 是虚构的模组压装工作站。规格使用公开原厂型号和文档示例 IP，页号、设备位号、拓扑与机械几何均为示范数据。

- [16 页工程规格](../../templates/project-spec.r05-reference.json)
- [8 张源页与 16 个功能块的迁移清单](../../templates/source-manifest.example.json)
- [复杂阀岛 C# 构建器与两张 DXF 的生成代码](../r05-builder-example.cs)
- [离线器件目录](../../catalog/verified-parts.json)

## 页型与版面

| 页号 | 版面验收要点 |
| --- | --- |
| /1、/2 | 机械外形、设备锚点、动力和控制走线分别占区。设备卡片旁保留辨识和跨页定位空间。 |
| /10、/12、/30 | 总进线五线并排。远程箱馈电按箱分组，辅助 220 V 的 L、N、PE 各占固定列。 |
| /20 | 0 V 左梳、+24 V 右梳，两梳互不相交。六个业务支路加一对备用端子。活跃支路的配对端子同高排列，负载名称沿阅读方向。两级干线与三级转接号使用同一组号和支路号。 |
| /50、/60 | 动力和编码器各成束，抱闸并入动力束。两个 STO 通道留出独立走线空间。变频页按进线保护、变频器、三相电机纵向阅读。 |
| /100、/105 | /100 的 `ipTable` 保存完整 IP 对照，原生网络卡片显示用于该页的地址；表格数据本身由规格读取。/105 使用精确 XB008 窗宏，星形连接从经实测的左右端口引出。 |
| /150、/200 | 模块居中，DI 在下、DO 在上。现场端子与模块端点以列对齐。阀岛四列走向一致，每路以同名主、副 `CABDL` 管理两芯。 |
| /600、/700 | 急停输入按通道分列，供电和安全输出各占一区。HMI 供电位号与门上安装件交叉定位。 |
| /800、/805 | 安装板按进线、驱动、控制、接口分层，线槽隔离层间，模块右侧留连续 I/O 扩展区。清单使用行号、器件位号、订货号、功能说明四列，门板标明实际开孔。 |

每页先确定可用图框和原生栅格，再安排主阅读区、器件属性区和跨页引用区。普通线号沿线侧约 0.5 mm，网线标签约 2.1 mm，并在 PDF 中核对重叠、边界、字号和留白。对照[默认制图标准](../../references/01-drawing-standards.md)。

## 离线准备

先将规格复制到隔离案例目录。从 Windows 的 .NET Framework C# 编译器启动环境运行以下命令，`<work>` 指案例目录。生成器按进程工作目录打开 DXF，因此原生验证时也应从该案例目录调用已部署的启动器。

```powershell
csc /nologo /r:System.Web.Extensions.dll /out:<work>/R05BuilderExample.exe examples/r05-builder-example.cs
& '<work>/R05BuilderExample.exe' --assets '<work>/reference-assets'
& '<work>/R05BuilderExample.exe' --builder '<work>/service-manifold.json'
```

`--assets` 生成 /1 机械布局和 /805 柜门开孔的 ASCII DXF。`--builder` 生成独立 /205 阀岛服务回路，示范如何声明端点、双段原生电缆和端子返回线。运行时按同一生成器合成电缆并回读两根芯线。示范供电与回线中断点需要配套页对接。重复执行时，内容相同的生成文件可直接复用。

```powershell
python scripts/query_catalog.py --list --category breaker --brand Schneider
python scripts/query_catalog.py --order-number NDR-240-24 --brand "Mean Well"
```

## Wave 2 实机验收

在隔离工程绑定图框、四列表格 `Reference-panel-four-columns`、精确部件和本机 RT=6 宏。按规格中的 `hostChecks` 核对待测外形、编码器订货号、交换机原生端点及安全回路。需要替换的变量包括门板装配尺寸、机柜安装板实物尺寸和线槽间距。分批执行 `probe-geometry`、`generate-pages`、`verify-all` 和 PDF 质检，检查原生端点、电缆归属、断路器和非备用端子导通。门板开孔应与实际选用的操作件及其锁紧空间相符。流程见[原生出图和验收](../../references/04-native-workflow-and-qa.md)。

| 高清参考图 | Wave 2 待填 |
| --- | --- |
| /20 左右 24 V 梳状分配 | 全页和端子局部图 |
| /50 双束线和双路 STO | 全页和束线局部图 |
| /105 交换机星形拓扑 | 全页和端口标注局部图 |
| /150 PLC 集中 I/O | 全页和端子、线号局部图 |
| /200 四路电磁阀阵列 | 全页和主、副 CABDL 局部图 |
| /800 分层安装板 | 全页和四列清单局部图 |
| /805 柜门开孔 | 全页和开孔局部图 |
