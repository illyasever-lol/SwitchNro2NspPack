# SwitchNro2NspPack v1.0

Windows 下免 `.NET` 运行时、免 `hacpack` 的 Switch 自制包工作台，单文件 GUI/CLI 可执行程序。**本体 BASE / 升级补丁 UPD（含官方 BKTR 间接增量）/ DLC / DLC 解锁器 / 插件前端 / 全能模拟器 ROM 前端** 六种模式一站式打包。

> 发布物：`SwitchNro2NspPack.exe`（约 38.3 MB，SelfContained 单文件，仅此一个文件，不写 C 盘临时目录，缓存位于程序同目录 `cache\`）。
> 许可证：[GPL-2.0-only](LICENSE) 主许可 + [MITNC-1.0 附加排除条款](LICENSE-MITNC-1.0)（适用结构见 [LICENSE-ADDITIONAL.md](LICENSE-ADDITIONAL.md)；内嵌 nx-hbloader 为 ISC License，见 [assets/nx-hbloader.LICENSE.md](assets/nx-hbloader.LICENSE.md)）。

---

## 1. 功能介绍

### 1.1 六种打包模式

| 模式 | 输出 | TitleID / 版本规则 |
|---|---|---|
| **打包本体 BASE** | Application NSP | `0100XXXXXXXX0000`，v0；**支持多 Program 打包**：`programN/`（`N=1..63`，含 `exefs/romfs/logo`）+ `controlN/` + `htmldocN/` + `legalinfoN/`，按 idOffset 自动编号并逐条写入 CNMT |
| **打包 UPD** | Patch NSP | `Body \| 0x800`，v ≥ 65536；Program/Control/HtmlDoc/LegalInfo 的 NCA 与 NPDM 使用本体 TID，Meta/CNMT 使用 Patch ID；**同样支持多 Program 增量**（含 BKTR 按 idOffset 匹配本体各 Program）；支持「本体文件」触发 **BKTR 间接增量补丁**；无 ExeFS 时原生支持纯 RomFS 补丁 |
| **生成 DLC** | AddOnContent NSP | 直接填写完整 DLC TID（低 13 位 `1000..1FFF`），关联本体 ID 由 `TID & ~0x1FFF` 推导；CNMT `0x28` 固定 `0x00010000`（官方常用值） |
| **生成 DLC 解锁器** | 最小 AddOnContent NSP（`dlc.txt`） | 连续 / 等差步长 / 自定义槽位 / 扫描目录四种 TID 批量编排；三种命名格式可选 |
| **插件前端生成** | hbloader forwarder NSP（约 350–850 KB） | 以 nx-hbloader 启动 TF 卡上的原版 `.nro`，注入完整 Homebrew ABI；每次选择 NRO 随机生成常用 `0100XXXXXXXX0000` 应用段 TID，可手动覆盖 |
| **全能模拟器 ROM 前端** | RetroArch forwarder NSP（约 400–850 KB） | 以 libretro 核心 NRO 直接启动 ROM，支持 `.lpl` 播放列表 / 单 ROM / ROM 目录批量；自动按扩展名推荐核心；每个前端随机生成常用 `0100XXXXXXXX0000` 应用段 TID |

**其他能力**

- **多 Program 打包（BASE 与 UPD 均支持）**：源目录存在 `program1/exefs/main.npdm` 等即自动识别多 Program，每个 Program 独立生成 Program / Control / HtmlDoc / LegalInfo NCA 并按 `idOffset` 登记到 CNMT；UPD 的 BKTR 增量会按 `baseId + idOffset` 分别匹配本体各 Program NCA。
- 系统版本与密钥世代完全独立，可任意组合（例如 `11.0.0` + `0x9`）；密钥世代**无需与本体对齐**，只要目标系统固件带有所选世代密钥。
- UPD 数字版本与玩家可见的显示版本号（`NACP 0x3060`）分离；显示版本号写入所有 Program。
- 选择源目录后自动读取本体 TID、标题、发行商、显示版本，并定位图标 / LOGO / 启动动画；右侧预览卡可直接选图替换并写回源目录，图标自动压缩到 ≤100 KB 并覆盖全部语言槽位。插件前端 / ROM 前端（含 MTP 设备路径）同样可选图标 / LOGO / 启动动画，即时预览并写入前端 NSP。
- 缓存统一放在程序目录 `cache\`，不占 C 盘临时空间；启动时自动清理上次异常退出残留。

### 1.2 界面截图

**主界面（打包本体 BASE）**

![主界面](screenshots/release_v1/release-main.png)

**打包 UPD（含「本体文件」BKTR 增量入口、UPD 版本与显示版本）**

![UPD 模式](screenshots/release_v1/release-update-bktr.png)

**生成 DLC**

![DLC 模式](screenshots/release_v1/release-dlc.png)

**生成 DLC 解锁器（TID 编排与命名格式）**

![解锁器模式](screenshots/release_v1/release-unlocker.png)

**插件前端生成（性能预设、显示版本、截图/录像权限）**

![插件前端模式](screenshots/release_v1/release-forwarder.png)

**全能模拟器 ROM 前端（核心路径、rom路径、全屏/截图/录像）**

![全能 ROM 前端模式](screenshots/release_v1/release-romfrontend.png)

**关于 / 使用须知 / 开源致谢**

![关于页](screenshots/release_v1/release-about.png)

**性能预设下拉（每档直接显示写入参数与适用场景）**

![性能预设说明](screenshots/release_v1/release-perf-presets.png)

---

## 2. 使用方法

### 2.1 准备

1. 下载 Release 中的 `SwitchNro2NspPack.exe`，放到任意可写目录（**不要放在只读目录**；缓存会建在同目录 `cache\`）。双击运行即可，无需安装 .NET 运行库或 hacpack。
2. 准备 `prod.keys`（与你的系统固件/密钥世代匹配），放到以下任一位置，或在界面点「选择密钥」：
   - `SwitchNro2NspPack.exe` 同目录 `prod.keys` 或 `keys.txt`
   - `%USERPROFILE%\.switch\prod.keys`
3. 实机安装自制 NSP 需要与你固件匹配的 **sigpatches** 与 `prod.keys`；模拟器（Ryujinx / Sudachi / Eden 等）按各自要求配置 keys。**本工具不包含任何密钥或游戏内容。**

### 2.2 GUI 操作流程

1. 左侧选择模式，界面自动切换对应参数行并显示一句话模式说明。
2. 选择「源目录」（或 `.nro` / `.lpl` / 单个 ROM / ROM 目录），程序会自动回填 TitleID、文件名前缀、标题名称、发行商、图标 / LOGO / 启动动画。
3. 核对「输出目录」（默认桌面）与「密钥文件」。
4. 按模式填写关键项：
   - **BASE / UPD**：本体 TitleID（末三位须为 `000`）；UPD 填 `≥65536` 的数字版本，选填显示版本号。
   - **大体积商业游戏的 UPD**：在「本体文件」中选择本体 `.nsp / .xci / .nca`，启用 BKTR 间接增量，只写入改动文件。
   - **DLC**：直接填完整 DLC TID（如 `0100XXXXXXXX1001`）；系统版本行自动隐藏。
   - **解锁器**：填本体 TID + 起始槽位 / 数量，或选择等差步长 / 自定义槽位 / 扫描 DLC 目录。
   - **插件前端**：点「浏览」可选 `.nro` 文件或含唯一 `.nro` 的文件夹（含 MTP 设备上的 `.nro`；MTP 路径无法读取 NRO 内 ASET 图标/标题，可手填标题或替换图标）；TF 卡路径留空自动推断，每次选择 NRO 随机生成常用 `0100` 段 TID（可手填覆盖）；按需选性能预设与截图/录像权限。
   - **全能 ROM 前端**：「浏览」可选 `.lpl` 合集清单 / 单个 ROM / ROM 目录；核心路径留空按 ROM 扩展名自动匹配，可手填覆盖。
5. 点「开始打包」，底部日志区显示分组标题、进度、速度与逐文件结果。

### 2.3 命令行（高级用法）

无参数启动进入 GUI；传入下列参数走 CLI 分支，**结果写入 exe 同目录的 `cli_result.txt`**。

```bash
# 查看 NSP 元数据
SwitchNro2NspPack.exe --inspect "game.nsp" "D:\path\prod.keys"

# 打包 BASE / UPD / DLC / 解锁器
SwitchNro2NspPack.exe --pack --mode=Base --source="源目录" --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --keys="prod.keys" --fw=18.1.0 --gen=0x11
SwitchNro2NspPack.exe --pack --mode=Update --source="改动文件目录" --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --version=65536 --displayver=1.0.1 --keys="prod.keys" --baseprogramnca="本体.nsp"
SwitchNro2NspPack.exe --pack --mode=Dlc --source="data目录" --out="输出目录" --tid=0100ABCD00001001 --name=MyDLC --keys="prod.keys"
SwitchNro2NspPack.exe --pack --mode=DlcUnlocker --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --dlc=1 --count=10 --keys="prod.keys"

# 插件前端 / 全能模拟器 ROM 前端
SwitchNro2NspPack.exe --forwarder "sdmc:/switch/game/game.nro" "输出目录" "prod.keys" MyGame --cores=3 --bits=36
SwitchNro2NspPack.exe --romfrontend "playlist.lpl" "输出目录" "prod.keys" MyRoms --core="retroarch/cores/fbneo_libretro_libnx.nro" --args=--fullscreen

# 结构诊断与素材替换
SwitchNro2NspPack.exe --nspdiag "补丁.nsp" "prod.keys"
SwitchNro2NspPack.exe --bktrdiag "补丁.nsp" "prod.keys"
SwitchNro2NspPack.exe --nspdump "本体.nsp" "导出目录" "prod.keys"
SwitchNro2NspPack.exe --replaceasset "源目录" icon "new_icon.png"
SwitchNro2NspPack.exe --nroinfo "game.nro"
```

| 参数 | 说明 |
|---|---|
| `--mode=<Base\|Update\|Dlc\|DlcUnlocker\|Forwarder\|RomFrontend>` | 打包模式 |
| `--keys=<路径>` / `--fw=<主.次.修订>` / `--gen=<1-32 或 0xN>` | 密钥、系统版本、密钥世代（后两者独立，不联动） |
| `--baseprogramnca=<本体 NSP/XCI/NCA>` | UPD 启用 BKTR 间接增量所需的本体文件 |
| `--version=<数字>` / `--displayver=<如 1.0.1>` | UPD 数字版本 / 玩家可见显示版本 |
| `--cores=<3\|4>` / `--bits=<36\|39>` | 前端性能预设（CPU 核心数 / 地址空间位数） |
| `--sdmcpath=<sdmc:/...>` / `--args=<启动参数>` / `--screenshot=<0\|1>` / `--videocapture=<0\|1>` | 前端启动路径、附加参数与 NACP 权限 |
| `--core=<retroarch/cores/xxx.nro>` / `--rompath=<roms/xxx.zip>` / `--ranro=<核心 NRO>` | ROM 前端核心与 ROM 路径 |
| `--tidmode=<sequential\|stride\|custom\|scan>` / `--dlc=<起始>` / `--stride=<步长>` / `--count=<数量>` / `--tidSlots=<槽位>` | 解锁器 TID 编排 |

### 2.4 使用须知

- **UPD 不能脱离 BASE 独立启动**，其 TitleID 为 `Base | 0x800`，ExeFS 与 RomFS 合并都依赖本体。
- 安装新 UPD 前请先清理同 TitleID 的旧 UPD，避免旧 CNMT 元数据缓存干扰。
- 插件前端只保存启动路径，TF 卡上必须保留原版 `.nro` / libretro 核心 / ROM 及其资源目录，且 `nextNroPath` 需与 TF 卡实际路径一致。
- 系统版本与密钥世代不自动关联：系统版本决定 BASE/UPD 的 CNMT `0x28` 与 NCA SDK 版本（下限 `11.0.0`），密钥世代决定 NCA 头密钥与头部世代字段，由用户自行选择。

---

## 3. NRO 打包前端的性能预设与设备差异

「插件前端生成」与「全能模拟器 ROM 前端」两种模式共用同一套 **4 档性能预设**，实际写入的是 **NPDM（Program Parameter Metadata）** 中的 CPU 核心占用与虚拟地址空间类型，直接决定程序在 Switch 设备上可使用的资源上限。

| 性能预设 | CPU 核心 | 地址空间 | CLI 参数 | NPDM 关键值 | 适用场景 |
|---|---|---|---|---|---|
| **默认（3 核 / 36 位）** | 3 | 36-bit（上限 4 GiB） | `--cores=3 --bits=36` | flags `0x2C0003`、KAC `0x020073B7` | 大多数自制 NRO、插件、轻量 libretro 核心；为系统保留 1 核，稳定性与兼容性最好 |
| **高性能（4 核 / 36 位）** | 4 | 36-bit（上限 4 GiB） | `--cores=4 --bits=36` | flags `0x2C0003`、KAC `0x030073F7` | 计算密集但内存需求正常的移植游戏 / 模拟器核心（如 DND 平铺布局） |
| **大内存（3 核 / 39 位）** | 3 | 39-bit（上限 512 GiB） | `--cores=3 --bits=39` | flags `0x2C0007`、KAC `0x020073B7` | 需要大虚拟地址映射的核心 / NRO（大 ROM、纹理缓存），保留 1 核给系统 |
| **高性能力（4 核 / 39 位）** | 4 | 39-bit（上限 512 GiB） | `--cores=4 --bits=39` | flags `0x2C0007`、KAC `0x030073F7` | 重负载 3D 移植 / 高要求 libretro 核心（如 MGR deko3d），同时占满 4 核并放开地址空间 |

GUI 里无需查表：展开「性能预设」下拉时，每一档下方都会显示该档的核数、地址空间上限、CLI 参数、flags/KAC 与适用场景；选中后参数区的「预设说明」同步更新。

![性能预设下拉说明](screenshots/release_v1/release-perf-presets.png)

**字段级实现**

- `ForwarderBuilder.PatchNpdm` 修改 NPDM META `0x0C` 的 `flags` bits[1..3]：`36-bit → AddressSpaceType=1`，`39-bit → AddressSpaceType=3`。
- 在 ACI0 与 ACID 的 KAC 核心/优先级描述符写入 `0x020073B7`（3 核）或 `0x030073F7`（4 核）。
- 同时把 ACID `+0x210` / `+0x218` 与 ACI0 `+0x10` 的 ProgramId 区间写为前端 TID，META `+0x20` 写 16 字节 ASCII 标题名，最后由随机 RSA 签名器补写 ACID 公钥 modulus。

**两种前端模式其余差异（与性能无关）**

| 项 | 插件前端生成 | 全能模拟器 ROM 前端 |
|---|---|---|
| `nextNroPath` | `sdmc:/switch/.../xxx.nro` | `sdmc:<corePath>`（libretro 核心 NRO） |
| `nextArgv` | `sdmc:/switch/.../xxx.nro [附加参数]` | `sdmc:<corePath> "sdmc:<romPath>" [附加参数]` |
| 默认开关 | 截图开、录像开 | 全屏关（开启追加 `--fullscreen`）、截图开、录像开 |
| NACP 权限写入 | `0x30FA` 截图、`0x30FB` 录像 | 同左，另可追加全屏启动参数 |
| 显示版本优先级 | 用户填写 > NRO ASET 内置版本 > `1.0.0` | 同左 |

> 建议：拿不准时用「默认（3 核 / 36 位）」；出现卡顿或核心/大 ROM 内存映射不足时再逐级升到 4 核与 39 位。39 位与 4 核会占用更多系统资源，少数旧自制程序可能不适配。

---

## 4. 各功能实现方法原理

### 4.1 整体架构

- `src/` 核心：PFS0 / NCA / CNMT / NACP / NPDM / RomFS / IVFC / AES-CTR / LZ4 全是 C# 原生实现，不调用 `hacpack` / `hactool`。`src/Builder.cs` 负责标准 NSP 组装，`src/PackService.cs` 负责六模式调度与 TID/密钥校验。
- `gui/`：Win32 原生窗口 + GDI+ 自绘（无 WPF/WinForms 依赖），自动适配浅/深主题；主窗口销毁时 `PostQuitMessage(0)` 保证进程干净退出。
- `assets/hbl_main.nso`、`assets/hbl_main.npdm` 以 `EmbeddedResource` 内嵌进单文件 exe，无需外部依赖。
- **密钥与系统版本独立**：`Options.KeyGeneration` 只决定 `key_area_key_application_{gen-1}` 与 NCA 头 `0x220` 密钥世代字段；CLI 未传 `--gen` 固定为 1。系统版本只决定 BASE/UPD 的 CNMT `0x28` 与 SDK 版本（`FirmwareVersions.MinSdkVersion = 0x000B0000`，即 11.0.0）。

### 4.2 CNMT 正确写入规则

| 模式 | CNMT 类型 | `0x18` | `0x28` | 扩展头 |
|---|---|---|---|---|
| BASE | `0x80` Application | 恒 0 | `RequiredSystemVersion = major<<26 \| minor<<20 \| micro<<16` | 无 |
| UPD | `0x81` Patch + `0x18` 扩展头 | 恒 0 | `RequiredSystemVersion`（同上） | `ApplicationId = baseId` |
| DLC / 解锁器 | `0x82` AddOnContent + `0x10` 扩展头 | 恒 0 | 固定 `0x00010000`（官方常用值，要求本体 1.0.0 起） | `LinkedId = baseId`，`RequiredApplicationVersion = 0` |

- UPD 的 Program / Control / HtmlDoc / LegalInfo NCA 及 `main.npdm` ACI0 的 ProgramId 使用**本体 TID `baseId + idOffset`**；只有 Meta NCA 与 Patch CNMT 使用 Patch ID `baseId | 0x800`。
- DLC/解锁器 GUI 隐藏系统版本行，避免把系统版本位域写进 `0x28` 污染 `RequiredApplicationVersion`（曾导致 `2.1024.0` 等异常显示）。
- NPCM/NACP 显示版本号写入 `control.nacp` 偏移 `0x3060`，与数字版本互相独立；UPD 会写入所有 Program 的 Control NACP。

### 4.3 多 Program 打包（BASE / UPD）

`Builder.DetectSlots` 按常见解包规范自动扫描多个 Program，**BASE 与 UPD 共用同一套识别与写入逻辑**：

```text
源目录/
├── exefs/  romfs/  logo/  control/  htmldoc/  legalinfo/   ← idOffset 0
├── program1/{exefs,romfs,logo}/  control1/  htmldoc1/  legalinfo1/  ← idOffset 1
├── program2/{exefs,romfs,logo}/  control2/  htmldoc2/  legalinfo2/  ← idOffset 2
└── …（最多 program63）
```

- 判定条件：`programN/exefs/main.npdm` 存在；`controlN/control.nacp` 必须存在（多 Program 时）。
- 每个 Program 独立生成 Program / Control /（可选）HtmlDoc / LegalInfo NCA，`ProgramId = baseId + idOffset`，`NPDM ACI0` 同步改写；CNMT 按 `idOffset` 逐条登记内容记录。
- UPD 的 BKTR 增量按 `baseId + idOffset` 从本体包中分别定位对应 Program NCA，并各自生成间接 RomFS 段；普通 UPD（不选「本体文件」）则直接整段替换各 Program 的 RomFS。
- `NoExefs` 纯 RomFS 补丁仅处理 idOffset 0；多 Program 与 BKTR 组合需提供完整 `exefs` 结构。

### 4.4 UPD 的 BKTR 间接增量与 LegalInformation 正确写入方式

> 这套写入方式经独立 LibHac 联合 RomFS 全量校验（76 文件 `ErrorOnInvalid`）与**实机安装测试通过**，是纯 RomFS 修改类大作 UPD 的推荐模板。

`Builder.RunPatch` 在指定「本体文件」（`--baseprogramnca`）时调用 `BktrPatch.Build`，从本体 Program NCA 的 RomFS 段解析文件清单，与补丁目录按路径合并，生成官方 BKTR 间接 RomFS Program Section，而不是整段替换 200 GB 级 RomFS。

**Program NCA 区段布局**

- `sections[0]` = ExeFS PFS0（整段替换；无 `exefs/main.npdm` 时 `NoExefs=true`，跳过该段）
- `sections[1]` = BKTR 间接 RomFS（`EncryptionType = 4`，AesCtrEx）
- `sections[2]` = Logo
- 随同生成 Control / HtmlDoc / **LegalInfo** NCA，CNMT 逐条登记

**BKTR 关键字段（与官方 UPD 一致）**

| 字段 | 正确值 | 说明 |
|---|---|---|
| `NcaFsHeader` `0x100` / `0x108` / `0x110` | `indirect_offset` / `indirect_size` / `indirect_header` | 表起点按 `0x200` 对齐 |
| `NcaFsHeader` `0x120` / `0x128` / `0x130` | `aes_ctr_ex_offset` / `aes_ctr_ex_size` / `aes_ctr_ex_header` | CtrEx 表起点按 `0x200` 对齐 |
| `NcaAesCtrUpperIv` `0x140` | `upperIv = (ulong)SecureValue << 32 = 0x0000000200000000` | **generation=0、secure_value=2**，与官方 Snipperclips UPD 一致；整段与 BKTR/CTREX 表共用，禁止分段 IV 切换 |
| `NcaAesCtrUpperIv` `0x144` | `SecureValue = 2`（RomFS section index 1 + 1） | 与 upperIv 高 32 位自洽 |
| CtrEx 表项（每项 `0x10`） | `offset`, `encryption_value`, `generation = 0` | 官方 BKTR 更新段 `generation=0` |
| Indirect 表项（每项 `0x14`） | `virt_offset`, `phys_offset`, `storage_index` | `storage_index=0` 引用本体，`1` 引用补丁 NCA 自身数据 |
| BucketTree 节点头 | L1 `index=0`，L2 `index=n`，EntrySet `index=set` | Atmosphere `NodeHeader::Verify` 严格校验 `index == node_index`，不匹配即 `2002-4038` |

**对齐与哈希规则**

- 所有 Indirect 区间的**虚拟起点与长度均按 `0x10`（AES-CTR 块大小）对齐**；本体文件长度非对齐时拆成「对齐本体段 + 补丁扇区（复制本体尾部字节）」。
- IVFC 第五层哈希复用本体未改块的哈希，仅重算脏块；`DataSource` 以零拷贝方式从 200 GB 级本体 NSP 内嵌读取所需 NCA 片段，避免全量扫描。
- 历史踩坑：Indirect 区间未 `0x10` 对齐 → LibHac 报 `Offset must be a multiple of 16`；`upperIv.generation` 写错 + 分段 IV 切换 → 实机报 `2002-4038 = ams::fs::ResultInvalidBucketTreeNodeIndex`。可用 `--bktrdiag` 逐项对照表头、节点、表项与 upperIv。

**LegalInformation 正确写入**

- `Builder.DetectSlots` 自动识别 `legalinfo` / `legalinfoN` 目录（有文件即生成），`ProgramSlot.LegalInfoDir` 透传给 `Run` 与 `RunPatch`。
- 以 `WriteRomFsNca("LegalInfo", NcaContentType.Manual, legal, programId, null)` 写出 NCA（`NcaContentType.Manual` 对应 LegalInformation 数据）。
- CNMT 登记 `ContentType = 5 (LegalInformation)`，记录 `idOffset` 与 Program 一致，NCA 哈希纳入内容记录；`NspWriter` 期望文件数按 `content 数 + title 数` 计算。
- 实测确认：UPD 中 LegalInformation 成功写入，与 Program / Control 一同被系统识别。

### 4.5 插件前端与全能 ROM 前端原理

不改动 NRO 源码，而是生成一个极小的 Application NSP：

1. ExeFS `main` = 内嵌 nx-hbloader NSO（54085 B），`main.npdm` = 按性能预设与 TID 修补的 hbloader NPDM（1016 B）。
2. Program RomFS 仅含两个文本文件 `nextNroPath` 与 `nextArgv`；hbloader 运行时注入完整 Homebrew ABI（含自身进程句柄 Key 10），加载 TF 卡上的原版 NRO，因此兼容自制游戏、全能模拟器与插件。
3. TitleID 使用 CSPRNG 随机生成常用应用段 `0100XXXXXXXX0000`（低 13 位为 0，避免被识别为 UPD/DLC，也不会触发「超出常规应用范围」提示）；GUI 每次选择 NRO / ROM 都会重新随机，也支持手工填写 16 位自定义 TID。
4. NACP 从 NRO ASET 读取图标 / 标题 / 发行商 / 版本，关闭存档/数据丢失提示与联网许可，写入截图、录像、账号选择标志与显示版本号。
5. 复用 `Builder.Run()` 生成标准 Application NSP。
6. ROM 前端对齐 `nsp-forwarder.n8.io/retroarch` 的调用格式：`nextNroPath = sdmc:<corePath>`，`nextArgv = sdmc:<corePath> "sdmc:<romPath>" [附加参数]`，支持 `.lpl` 播放列表批量解析与按扩展名推荐核心。

### 4.6 其他

- **TID 规则**：低 13 位 `0x0000` = BASE、`0x0800` = UPD、`0x1000..0x1FFF` = DLC；GUI「检测 TID」按规则校验并自动修正本体 TID，DLC 模式要求填写完整 DLC TID。
- **解锁器 TID 编排**：连续递增 / 等差步长 / 自定义十六进制槽位或范围 / 递归扫描目录内 NSP/NSZ/XCI/XCZ 文件名 `[16位TID]` 去重。
- **素材替换**：`AssetService` 扫描全部 `control` / `controlN` / `programN/control` 的 `icon_*.dat` 原位覆盖；图标按 256×256 JPEG q90→q30、再降分辨率逐级压缩到 ≤100 KB；Logo 160×40 PNG、启动动画 256×80 GIF。
- **缓存**：`<程序目录>/cache/`，只读时回退系统临时目录；`FileSource` 支持从大体积 NSP 中零拷贝读取嵌入 NCA 段。

---

## 5. 编译方式

需要 **Windows x64** 与 **.NET 10 SDK**（`global.json` 约束 `10.0.301`，`rollForward: latestPatch`）。

```bash
cd SwitchNro2NspPack
dotnet build -c Release --nologo
dotnet publish -c Release -o publish --nologo
```

产物：`publish/SwitchNro2NspPack.exe`（约 38.3 MB）。

关键配置（`SwitchNro2NspPack.csproj`）：

```xml
<OutputType>WinExe</OutputType>
<TargetFramework>net10.0</TargetFramework>
<Version>1.0.0</Version>
<PublishSingleFile>true</PublishSingleFile>
<SelfContained>true</SelfContained>
<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
<RuntimeIdentifier>win-x64</RuntimeIdentifier>
<OptimizationPreference>Speed</OptimizationPreference>
```

- **SelfContained 单文件**：已包含 .NET 10 运行时与内嵌 hbloader 资源，目标机无需安装 .NET，也不依赖 `hacpack` / `hactool`；`hactool` 仅用于开发期校验。
- **未采用 NativeAOT**：本机无 MSVC / Windows SDK（`advapi32.lib` 缺失），SelfContained 单文件已满足免运行时目标。
- 编译项：`gui\*.cs` + `src\**\*.cs`（排除原项目 CLI/TUI 入口 `src/Program.cs`、`src/Tui.cs`、`src/TuiInside.cs`），并内嵌 `assets/hbl_main.nso` 与 `assets/hbl_main.npdm`。

---

## 6. 上游借物鸣谢

软件作者主页：https://space.bilibili.com/36010

基于 GNU GPL-2.0-only 发布，完整许可证见 [LICENSE](LICENSE)；作者原创部分另叠加 [MITNC-1.0](LICENSE-MITNC-1.0) 排除条款，说明见 [LICENSE-ADDITIONAL.md](LICENSE-ADDITIONAL.md)。

### 6.1 直接代码来源

- **[hacBrewPackLZ](https://gitlab.com/ismaellozanoperezserrano/hacbrewpacklz)**（中文 GUI 版 `hacbrewpacklz_zh`）—— GNU GPL-2.0-only
  - `src/` 的 NCA / NSP / PFS0 / RomFS / CNMT / 加密 / 压缩核心，以及 `gui/` 的 Win32 原生绘制体系、主题、控件与文件对话框，直接源自该项目；命名空间与窗口类名已统一改为 `SwitchNro2NspPack`，`assets/app.ico` 已替换为项目自有图标。
  - 按 GPLv2 要求保留上游版权声明与来源致谢、公开完整对应源码，并随附 `LICENSE` 全文。

### 6.2 内嵌二进制

- **[nx-hbloader](https://github.com/switchbrew/nx-hbloader)** —— ISC License
  - Copyright 2017-2018 nx-hbloader Authors；`assets/hbl_main.nso`（54085 B）与 `assets/hbl_main.npdm`（1016 B）作为 `EmbeddedResource` 内嵌进 exe，用于前端的 ExeFS `main` 与 `main.npdm`。
  - 版权声明与许可全文见 [assets/nx-hbloader.LICENSE.md](assets/nx-hbloader.LICENSE.md)。

### 6.3 格式规范与算法参考（未复制源码）

| 项目 | 用途 |
|---|---|
| [sphaira](https://github.com/NaGaa95/sphaira) | forwarder 结构、`forwarder_id` 哈希、`patch_npdm` / `patch_nacp`、`nextNroPath` / `nextArgv` 机制 |
| [Vita3K-nx](https://github.com/NaGaa95/Vita3K-nx) | forwarder 与性能配置方向 |
| [TooTallNate/switch-tools](https://github.com/TooTallNate/switch-tools) / [NSP Forwarder Generator](https://nsp-forwarder.n8.io/retroarch) | RetroArch ROM 前端 `sdmc:<core>` / `"sdmc:<rom>"` 路径格式、normalizePath、NACP 默认版本 `1.0.0` 与截图/录像/选用户标志 |
| [Switchbrew Wiki](https://switchbrew.org/wiki/NCA) | NCA / CNMT / NSO / NRO 格式定义 |
| [switchbrew/switch-tools](https://github.com/switchbrew/switch-tools) | NRO / NSO 布局、ASET、段偏移与哈希算法 |
| [Atmosphère](https://github.com/Atmosphere-NX/Atmosphere) | NCA / RomFS / BKTR / 压缩层格式与 `BucketTree` / 结果码定义 |
| [LZ4 Block Format](https://github.com/lz4/lz4/blob/dev/doc/lz4_Block_format.md) | `src/Lz4Block.cs` 独立实现的块压缩参考 |
| hacpack / hactool | 仅用于开发期解包与回读验证，未打包进本项目 |

### 6.4 免责声明

- 本工具仅供个人备份、自制软件与合法学习研究使用；**不含任何 `prod.keys`、系统固件、游戏 NSP/XCI 或 ROM 文件**，请勿将密钥或受版权保护的内容随仓库分发。
- 实机运行自制 NSP 需自行配置签名补丁（sigpatches）与匹配的密钥；因使用本工具造成的任何后果由使用者自行承担。
