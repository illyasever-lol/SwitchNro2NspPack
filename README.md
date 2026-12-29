# SwitchNro2NspPack v1.0



> Windows 下开箱即用的 Switch 自制包打包工具（单文件免安装，无需配置 `.NET` 运行环境，也不用额外下载 `hacpack`）。  

> 同时提供图形界面（GUI）与命令行（CLI），**游戏本体 / 升级补丁（支持省空间增量补丁）/ DLC / DLC 解锁器 / 桌面快捷方式（插件前端）/ 模拟器 ROM 直启前端**，六种常用功能一站式搞定。



[![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D6?style=flat-square)](#5-自己编译源码)

[![Runtime](https://img.shields.io/badge/.NET-10%20SelfContained-512BD4?style=flat-square)](#5-自己编译源码)

[![License](https://img.shields.io/badge/license-GPL--2.0--only%20%2B%20MITNC--1.0-green?style=flat-square)](#6-致谢与免责声明)



- **发布文件**：`SwitchNro2NspPack.exe`（约 `38.3 MB`，只有一个文件，双击就能用；不会往 C 盘写临时垃圾，缓存默认放在程序旁边的 `cache\` 文件夹）

- **开源许可**：[GPL-2.0-only](LICENSE) 主许可 + [MITNC-1.0 附加排除条款](LICENSE-MITNC-1.0)（适用范围见 [LICENSE-ADDITIONAL.md](LICENSE-ADDITIONAL.md)；内嵌 `nx-hbloader` 采用 ISC License，见 [assets/nx-hbloader.LICENSE.md](assets/nx-hbloader.LICENSE.md)）



## 目录



- [1. 它能做什么](#1-它能做什么)

- [2. 怎么使用](#2-怎么使用)

- [3. 前端性能预设怎么选](#3-前端性能预设怎么选)

- [4. 实现原理（进阶参考）](#4-实现原理进阶参考)

- [5. 自己编译源码](#5-自己编译源码)

- [6. 致谢与免责声明](#6-致谢与免责声明)



---



## 1. 它能做什么



### 1.1 六种打包模式



| 模式 | 打包出什么 | 编号 / 版本规律 | 适合什么场景 |

| :--- | :--- | :--- | :--- |

| **打包本体 BASE** | 完整游戏安装包（Application NSP） | `0100XXXXXXXX0000`，`v0` | 把解包后的游戏或自制程序重新打成可安装本体；支持多 Program 合集结构（`program1..63`、`controlN` 等） |

| **打包 UPD** | 升级补丁包（Patch NSP） | `本体编号 \| 0x800`，`v >= 65536` | 制作汉化、Mod 或版本更新补丁；选上「本体文件」就能只打包改动部分（BKTR 增量补丁），大幅减小体积，也支持纯 RomFS 补丁 |

| **生成 DLC** | 扩展内容包（AddOnContent NSP） | 末 4 位在 `1000..1FFF` | 手动打包单个 DLC，程序会自动根据 DLC 编号反推出对应的游戏本体 |

| **生成 DLC 解锁器** | 超小 DLC 解锁包（仅含 `dlc.txt`） | 支持批量生成 | 提供连续、等差步长、自定义编号、扫描文件夹四种批量方式，并有三种命名格式可选 |

| **插件前端生成** | 桌面直启快捷方式（约 350–850 KB） | 自动随机生成独立编号（可手改） | 把 TF 卡里的 `.nro` 插件/自制软件做成桌面图标，点一下直接打开，不用每次进相册找 |

| **全能模拟器 ROM 前端** | 模拟器游戏直启图标（约 400–850 KB） | 自动随机生成独立编号（可手改） | 给 RetroArch 游戏制作桌面图标，支持 `.lpl` 播放列表、单个 ROM 或整个文件夹批量生成，并按后缀自动推荐核心 |



### 1.2 实用细节



- **多 Program 自动识别**：BASE 和 UPD 都能自动识别 `programN/exefs/main.npdm` 这类多子程序合集，不用手动拆开打包。

- **固件版本与密钥世代分开填**：两者互不干扰（比如可以自由组合 `11.0.0` + `0x9`），只要目标机器的系统里有对应密钥就能用。

- **版本号更直观**：UPD 的内部数字版本和桌面看到的显示版本（如 `1.0.1`）分开填写，显示版本会自动同步到所有子程序。

- **所见即所得换图**：选好目录后自动读取编号、游戏名、发行商、图标、LOGO 和启动动画；右侧预览区可直接换图并保存回源目录（图标自动压到 `<= 100 KB` 并覆盖所有语言）。前端模式连 MTP 手机/掌机路径也支持换图。

- **自动清理残留**：所有临时缓存都放在程序同目录的 `cache\` 里，每次启动会自动清掉上次意外关闭留下的文件。



### 1.3 界面截图



<details open>

<summary><strong>常用模式截图（点击展开/收起）</strong></summary>



| 主界面（打包本体 BASE） | 打包 UPD（含 BKTR 增量入口） |

| :---: | :---: |

| ![主界面](screenshots/release_v1/release-main.png) | ![UPD 模式](screenshots/release_v1/release-update-bktr.png) |



| 生成 DLC | 生成 DLC 解锁器 |

| :---: | :---: |

| ![DLC 模式](screenshots/release_v1/release-dlc.png) | ![解锁器模式](screenshots/release_v1/release-unlocker.png) |



</details>



<details>

<summary><strong>前端生成、关于页与性能预设截图</strong></summary>



| 插件前端生成 | 全能模拟器 ROM 前端 |

| :---: | :---: |

| ![插件前端模式](screenshots/release_v1/release-forwarder.png) | ![全能 ROM 前端模式](screenshots/release_v1/release-romfrontend.png) |



| 关于 / 使用须知 | 性能预设下拉说明 |

| :---: | :---: |

| ![关于页](screenshots/release_v1/release-about.png) | ![性能预设说明](screenshots/release_v1/release-perf-presets.png) |



</details>



---



## 2. 怎么使用



### 2.1 准备工作



1. 把 `SwitchNro2NspPack.exe` 放到**可以新建文件的文件夹**里（不要放在只读目录，因为软件要在旁边建 `cache\` 缓存文件夹）。

2. 准备好自己导出的密钥文件 `prod.keys`，放到下面任意位置，或者打开软件后点「选择密钥」手动选：

   - 和 `SwitchNro2NspPack.exe` 同目录的 `prod.keys` 或 `keys.txt`

   - `%USERPROFILE%\.switch\prod.keys`

3. 在实机上安装自制 NSP 需要配套的 **sigpatches**；用模拟器的话按模拟器说明放好密钥即可。**本工具不包含任何密钥、固件或游戏文件。**



### 2.2 图形界面（GUI）操作步骤



1. 在左侧点选要用的模式，界面会自动切出对应的输入框，并附带一句说明。

2. 选择「源目录」（或者 `.nro` / `.lpl` / 单个 ROM / ROM 文件夹），软件会自动填好 TitleID、文件名前缀、标题、发行商以及图标素材。

3. 核对「输出目录」（默认放在桌面）和「密钥文件」。

4. 根据模式补充关键选项：

   - **BASE / UPD**：本体 TitleID 末三位必须是 `000`；UPD 需要填 `>= 65536` 的数字版本，显示版本号可按需填写。

   - **大体积游戏做 UPD 补丁**：在「本体文件」里选上游戏本体 `.nsp / .xci / .nca`，即可启用 BKTR 增量模式，只把改动过的文件打进去。

   - **DLC**：直接填完整的 DLC TitleID（例如 `0100XXXXXXXX1001`），此时不需要填系统版本。

   - **DLC 解锁器**：填好本体编号和起始位置/数量，也可以切到等差步长、自定义编号或扫描文件夹模式。

   - **插件前端**：支持选电脑本地或 MTP 连接中的 `.nro`（MTP 路径读不到内置图标和名字，手动填一下或换张图就行）；TF 卡路径留空会自动推断，每次选新 `.nro` 都会随机生成独立编号。

   - **全能 ROM 前端**：支持选 `.lpl` 合集清单、单个 ROM 或整个 ROM 文件夹；核心路径留空会按游戏后缀自动匹配。

5. 点「开始打包」，底部日志区会实时显示进度、速度和每个文件的处理结果。



### 2.3 命令行（CLI，适合批量或脚本调用）



直接双击打开就是图形界面；带上参数运行则走命令行模式，**运行结果会写在 exe 同目录的 `cli_result.txt` 里**。



```bash

# 查看 NSP 信息

SwitchNro2NspPack.exe --inspect "game.nsp" "D:\path\prod.keys"



# 打包 BASE / UPD / DLC / 解锁器

SwitchNro2NspPack.exe --pack --mode=Base --source="源目录" --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --keys="prod.keys" --fw=18.1.0 --gen=0x11

SwitchNro2NspPack.exe --pack --mode=Update --source="改动文件目录" --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --version=65536 --displayver=1.0.1 --keys="prod.keys" --baseprogramnca="本体.nsp"

SwitchNro2NspPack.exe --pack --mode=Dlc --source="data目录" --out="输出目录" --tid=0100ABCD00001001 --name=MyDLC --keys="prod.keys"

SwitchNro2NspPack.exe --pack --mode=DlcUnlocker --out="输出目录" --tid=0100ABCD00000000 --name=MyGame --dlc=1 --count=10 --keys="prod.keys"



# 生成插件前端 / 全能模拟器 ROM 前端

SwitchNro2NspPack.exe --forwarder "sdmc:/switch/game/game.nro" "输出目录" "prod.keys" MyGame --cores=3 --bits=36

SwitchNro2NspPack.exe --romfrontend "playlist.lpl" "输出目录" "prod.keys" MyRoms --core="retroarch/cores/fbneo_libretro_libnx.nro" --args=--fullscreen



# 结构排查与换图工具

SwitchNro2NspPack.exe --nspdiag "补丁.nsp" "prod.keys"

SwitchNro2NspPack.exe --bktrdiag "补丁.nsp" "prod.keys"

SwitchNro2NspPack.exe --nspdump "本体.nsp" "导出目录" "prod.keys"

SwitchNro2NspPack.exe --replaceasset "源目录" icon "new_icon.png"

SwitchNro2NspPack.exe --nroinfo "game.nro"

```



| 参数 | 作用说明 |

| :--- | :--- |

| `--mode=<Base\|Update\|Dlc\|DlcUnlocker\|Forwarder\|RomFrontend>` | 选择打包模式 |

| `--keys=<路径>` / `--fw=<x.y.z>` / `--gen=<1-32 或 0xN>` | 密钥路径、系统版本、密钥世代（后两项互不影响） |

| `--baseprogramnca=<本体 NSP/XCI/NCA>` | UPD 开启 BKTR 增量打包时填入的本体文件 |

| `--version=<数字>` / `--displayver=<版本串>` | UPD 的内部数字版本 / 玩家看到的显示版本 |

| `--cores=<3\|4>` / `--bits=<36\|39>` | 前端的 CPU 核心数 / 内存地址空间预设 |

| `--sdmcpath=` / `--args=` / `--screenshot=<0\|1>` / `--videocapture=<0\|1>` | 前端的 TF 卡路径、启动参数以及截图/录像权限 |

| `--core=` / `--rompath=` / `--ranro=` | ROM 前端指定核心与 ROM 路径 |

| `--tidmode=<sequential\|stride\|custom\|scan>` / `--dlc=` / `--stride=` / `--count=` / `--tidSlots=` | DLC 解锁器的编号批量规则 |



### 2.4 使用前小提醒



- **UPD 不能单独运行**：必须先有对应的 BASE 本体。装新补丁前建议先卸载同编号的旧补丁，避免旧数据干扰。

- **TF 卡里的原文件别删**：生成的桌面前端图标只是一个“快捷方式”，TF 卡上的 `.nro`、模拟器核心、ROM 和配套资源必须保留在原路径。

- **系统版本 vs 密钥世代**：系统版本只影响 CNMT `0x28` 与 SDK 版本（最低 `11.0.0`）；密钥世代决定 NCA 加密头密钥，按需分开选即可。



---



## 3. 前端性能预设怎么选



「插件前端」和「ROM 前端」共用 **4 档性能预设**，用来告诉 Switch 给这个程序分多少 CPU 核心和地址空间（直接写入 `NPDM` 参数）：



| 预设名称 | CPU 核心 | 可用地址空间 | 对应 CLI 参数 | 底层 NPDM 值 | 什么时候选它 |

| :--- | :---: | :---: | :--- | :--- | :--- |

| **默认** | 3 | 36-bit（4 GiB） | `--cores=3 --bits=36` | flags `0x2C0003`、KAC `0x020073B7` | 大多数插件、自制程序、轻量模拟器核心；最稳最省心 |

| **高性能** | 4 | 36-bit（4 GiB） | `--cores=4 --bits=36` | flags `0x2C0003`、KAC `0x030073F7` | 吃 CPU 算力、但内存需求正常的移植游戏或核心 |

| **大内存** | 3 | 39-bit（512 GiB） | `--cores=3 --bits=39` | flags `0x2C0007`、KAC `0x020073B7` | 需要加载大 ROM 或大贴图缓存，同时留 1 核给系统 |

| **高性能力** | 4 | 39-bit（512 GiB） | `--cores=4 --bits=39` | flags `0x2C0007`、KAC `0x030073F7` | 吃配置的大型 3D 移植或重负载模拟器核心 |



> 拿不准时直接选「默认」；确实遇到卡顿或内存不够再一档一档往上调，少数老自制程序可能不兼容 4 核或 39 位模式。



| 区别项 | 插件前端 | 全能模拟器 ROM 前端 |

| :--- | :--- | :--- |

| 启动程序路径（`nextNroPath`） | `sdmc:/switch/.../xxx.nro` | `sdmc:<corePath>` |

| 启动参数（`nextArgv`） | `sdmc:/switch/.../xxx.nro [附加参数]` | `sdmc:<corePath> "sdmc:<romPath>" [附加参数]` |

| 默认开关 | 允许截图、允许录像 | 默认不全屏（可勾选追加 `--fullscreen`）、允许截图、允许录像 |

| NACP 权限写入 | `0x30FA` 截图、`0x30FB` 录像 | 同左，可额外带全屏启动参数 |

| 显示版本号来源 | 手动填写 > NRO 内置 > `1.0.0` | 同左 |



---



## 4. 实现原理（进阶参考）



### 4.1 整体架构



- **打包核心（`src/`）**：纯 C# 原生实现 PFS0 / NCA / CNMT / NACP / NPDM / RomFS / IVFC / AES-CTR / LZ4，不依赖外部 `hacpack` / `hactool`。由 `Builder.cs` 负责拼装，`PackService.cs` 调度六种模式。

- **桌面界面（`gui/`）**：Win32 原生窗口 + GDI+ 自绘，体积小、启动快，自动跟随系统浅色/深色主题。

- **内嵌资源（`assets/`）**：`hbl_main.nso`（54085 B）和 `hbl_main.npdm`（1016 B）直接打进单文件 exe 里。



### 4.2 CNMT 写入规则



| 模式 | CNMT 类型 | `0x18` | `0x28` | 扩展头 |

| :--- | :--- | :---: | :--- | :--- |

| BASE | `0x80` Application | `0` | `RequiredSystemVersion` | 无 |

| UPD | `0x81` Patch + `0x18` | `0` | `RequiredSystemVersion` | `ApplicationId = baseId` |

| DLC / 解锁器 | `0x82` AddOnContent + `0x10` | `0` | 固定 `0x00010000` | `LinkedId = baseId`，`RequiredApplicationVersion = 0` |



### 4.3 多 Program 目录结构约定



```text

源目录/

├── exefs/  romfs/  logo/  control/  htmldoc/  legalinfo/   ← idOffset 0

├── program1/{exefs,romfs,logo}/  control1/  htmldoc1/  legalinfo1/  ← idOffset 1

├── program2/{exefs,romfs,logo}/  control2/  htmldoc2/  legalinfo2/  ← idOffset 2

└── …（最多 program63）

```



<details>

<summary><strong>BKTR 增量补丁、LegalInformation 与前端注入细节（点击展开）</strong></summary>



- **Program NCA 区段**：`sections[0]` 为 ExeFS PFS0（无 `main.npdm` 时跳过）、`sections[1]` 为 BKTR 间接 RomFS（`EncryptionType = 4`）、`sections[2]` 为 Logo；并同步生成 Control / HtmlDoc / LegalInfo（`NcaContentType.Manual`，CNMT `ContentType = 5`）。

- **BKTR 关键字段**：

  - `NcaFsHeader`：`0x100` indirect、`0x120` aes_ctr_ex（均按 `0x200` 对齐）

  - `NcaAesCtrUpperIv`：`0x140` `upperIv = 0x0000000200000000`（`generation = 0`、`secure_value = 2`）

  - Indirect 区间虚拟起点与长度按 `0x10` 对齐；`BucketTree` 节点头严格匹配 `index == node_index`（避免 `2002-4038`）。

- **前端注入方式**：ExeFS 放入内嵌 `nx-hbloader` 与按预设修补好的 NPDM（`META 0x0C` 地址空间位、KAC 核心描述符、ACID/ACI0 TID、RSA 公钥 modulus）；RomFS 只写入 `nextNroPath` 和 `nextArgv`。

- **素材与缓存**：图标按 256×256 JPEG 逐级压至 `<= 100 KB`，Logo 为 160×40 PNG，启动动画为 256×80 GIF；`FileSource` 支持从大体积 NSP 里零拷贝按需读取嵌入的 NCA 片段。



</details>



---



## 5. 自己编译源码



环境要求：**Windows x64** + **.NET 10 SDK**（`global.json` 指定 `10.0.301`，`rollForward: latestPatch`）。



```bash

cd SwitchNro2NspPack

dotnet build -c Release --nologo

dotnet publish -c Release -o publish --nologo

```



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



- 编译范围包含 `gui\*.cs` + `src\**\*.cs`（排除原 CLI/TUI 入口 `src/Program.cs`、`src/Tui.cs`、`src/TuiInside.cs`）以及内嵌的 `assets/hbl_main.{nso,npdm}`。

- 未开启 NativeAOT（本机缺少 MSVC / Windows SDK 的 `advapi32.lib`），目前的 SelfContained 单文件已经可以做到免运行时直接跑。



---



## 6. 致谢与免责声明



- **作者主页**：https://space.bilibili.com/36010

- **直接代码来源**：[hacBrewPackLZ](https://gitlab.com/ismaellozanoperezserrano/hacbrewpacklz)（中文 GUI 版 `hacbrewpacklz_zh`，GNU GPL-2.0-only）—— 提供了 NCA/NSP/PFS0/RomFS/CNMT 核心与 Win32 GDI+ 界面框架。

- **内嵌二进制**：[nx-hbloader](https://github.com/switchbrew/nx-hbloader)（ISC License）—— 用于生成前端所需的 `assets/hbl_main.nso` / `assets/hbl_main.npdm`。



| 参考项目 / 文档 | 参考内容 |

| :--- | :--- |

| [sphaira](https://github.com/NaGaa95/sphaira) | forwarder 结构、`forwarder_id` 哈希与 NPDM/NACP 补丁思路 |

| [Vita3K-nx](https://github.com/NaGaa95/Vita3K-nx) | forwarder 与性能预设方向 |

| [TooTallNate/switch-tools](https://github.com/TooTallNate/switch-tools) / [NSP Forwarder Generator](https://nsp-forwarder.n8.io/retroarch) | RetroArch ROM 前端路径格式、规范化与 NACP 权限标志 |

| [Switchbrew Wiki](https://switchbrew.org/wiki/NCA) / [switch-tools](https://github.com/switchbrew/switch-tools) | NCA / CNMT / NSO / NRO / ASET 格式定义 |

| [Atmosphère](https://github.com/Atmosphere-NX/Atmosphere) | BKTR、`BucketTree` 结构与错误码定义 |

| [LZ4 Block Format](https://github.com/lz4/lz4/blob/dev/doc/lz4_Block_format.md) | `src/Lz4Block.cs` 块压缩算法参考 |



> **免责声明**：本工具仅供个人备份、自制软件与合法学习研究使用，不含任何 `prod.keys`、系统固件或受版权保护的游戏/ROM 文件；因使用本工具产生的任何后果由使用者自行承担。
