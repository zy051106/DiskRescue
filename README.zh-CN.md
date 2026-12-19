# DiskRescue · 文件传输与只读数据恢复

[中文官网](https://zy051106.github.io/DiskRescue/zh.html) · [English website](https://zy051106.github.io/DiskRescue/)

[下载 Windows x64 便携版 v1.4.0-beta](https://github.com/zy051106/DiskRescue/releases/tag/v1.4.0-beta) · 未签名测试版，请先用可丢弃的数据试用，不要拿唯一副本测试。

**第一次使用？** 核对校验值后，把整个压缩包解压到正常的 Windows x64 电脑。打开 DiskRescue.exe，保留旁边的 Tools 文件夹。程序使用 .NET Framework，PDF 工具可能需要 Microsoft Visual C++ v14 x64 运行库。不要关闭系统安全保护。

请点提示卡上的「下一步」，不用点高亮的按钮。「上一步」可回看，「跳过」或 Esc 退出。点「新手教程」可重看；传输和恢复页还有「模拟练习」。正常磁盘用传输；若系统要求格式化，请取消，使用恢复功能检查 exFAT 设备。另存到另一块正常磁盘并检查副本。

[智能体协助边界](AGENTS.md) · [按钮说明](controls.json) · [下载清单](download.json)

[Code signing policy（代码签名政策）](docs/code-signing.md) · 当前测试版未签名 · [第三方声明](THIRD_PARTY_NOTICES.md)

[![Windows 与 Rust 测试](https://github.com/zy051106/DiskRescue/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/zy051106/DiskRescue/actions/workflows/build.yml)

Windows x64 · 1.4.0-beta · 作者 zy051106 · Apache-2.0 · [English](README.md)

DiskRescue 是离线 Windows 桌面工具，可在健康磁盘间复制文件，也能从 exFAT 分区或镜像恢复数据，不会在原盘上修复分区。

- **健康磁盘**：使用[文件传输](docs/transfer.md)，保留原件，可选 SHA-256 复检。
- **受损分区**：先看[恢复指南](docs/recovery-guide.md)，将文件保存到另一块物理磁盘。如果设备反复断连，请停止使用。
- **源码压缩包**：不包含可执行程序，构建步骤见本页末尾。

## 使用便携版

1. 按[测试版说明](docs/releases/1.4.0-beta.md)核对 Windows x64 便携包的 SHA-256。
2. 完整解压到健康磁盘，保留与 `DiskRescue.exe` 同级的 `Tools` 文件夹。
3. 以普通用户身份启动，右上角可切换简体中文。健康磁盘选 **Start Transfer**，exFAT 恢复或本地文件检测选 **Start Recovery**。

![DiskRescue 1.4.0-beta 首页](docs/home.png)

### 一键检测与修复的输出方式

确认前可选模式。**简单模式（默认）** 完成后自动打开一个新总文件夹，按原文件夹整合，也包含电脑原件的校验副本。通过复检的修复件使用正式文件名，旧版和损坏文件以 .bak 保留，Office 锁文件标为 .tmp，部分内容标为 .salvaged 或 .partial.*。报告和续传记录在 _DiskRescue，仍可点「查看结果」。**高级模式** 保留五分类，电脑原件只读检测，正常文件不重复复制。两种模式均不改源文件，必要时缩短路径、禁用危险扩展名或给同名文件编号。简单模式（含续传）需要整批文件及修复件的空间，另预留 10 GiB。

### 长路径恢复与重试

请选择源盘以外的短保存文件夹。路径过长时会自动生成短名称；原路径与实际位置记录在 Recovery.tsv。仅使用自己的可信日志：运行 DiskRescue.exe --retry-journal "C:\backup\Recovery.tsv" "C:\backup" 1（将 1 替换为已核对的 USB 磁盘编号）。授权只读助手后，仅重试同一卷的 ERROR 项。文件 ID 变动时仅匹配路径和大小唯一的活动文件。副本校验不代表源内容无损。如出现重复读取不一致，请停止读盘并考虑专业镜像恢复。

首次默认英文，自动记住语言选择。

## 文件传输（仅限健康的本地磁盘和 U 盘）

点击 Start Transfer，拖入文件或文件夹，Browse 选择现有目标文件夹，再点击 Start Transfer 并确认清单。复制保留原件，同名自动编号。快速模式只核对大小，重要资料勾选 Verified Copy 做 SHA-256 内容校验。

![文件传输](docs/transfer.png)

[暂停和续传说明](docs/transfer.md) · [性能实测](docs/performance.md)

## 数据恢复（首页 Start Recovery）

可从非系统 USB 或原始镜像提取 exFAT 文件夹，也可以直接检查电脑上的副本。软件离线运行，不上传文件。

**测试版不等于硬件写保护。** 取消 Windows 格式化提示。不要在故障盘上安装软件或保存恢复结果。设备持续断开、容量异常时停止扫描。不可替代的数据请优先咨询专业机构。

1. 解压到正常磁盘，保留 Tools 文件夹。需要 .NET Framework 4.8 和 [微软 Visual C++ v14 x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。
2. 双击 DiskRescue.exe，优先选择电脑副本或镜像。连接 U 盘时核对型号、容量，批准只读助手后选分区，点击“诊断与索引”。
3. 勾选文件，选择另一块物理磁盘，额外预留 10 GiB。点击“一键检测与修复”，选择模式后确认一次。默认焦点在取消。
4. 重要文档建议抽查，保留原件。不要运行恢复出的脚本和宏。程序不支持 NTFS/FAT32 文件提取或原盘修复。

构建：安装 Visual Studio Build Tools 的 .NET 桌面组件、PowerShell 7 和 Windows tar。在仓库根文件夹运行 `./scripts/build.ps1 -Test`，打包用 `./scripts/build.ps1 -Package`。首次构建自动下载并校验依赖。测试只使用合成样本。

[Rust 实验程序](https://github.com/zy051106/DiskRescue/tree/main/rust-engine) 独立于 1.4.0-beta 桌面版。桌面版不需要安装 Rust，也不包含实验程序。发布前请查看[源码发布清单](docs/source-release.md)。

[恢复与续传说明](docs/recovery-guide.md) · [测试](docs/testing.md) · [安全说明](SECURITY.md)
