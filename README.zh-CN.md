# DiskRescue · 文件传输与只读数据恢复

Windows x64 · 1.3.1-beta · 作者 zy051106 · Apache-2.0 · [English](README.md)

![首页](docs/home.png)

首次默认英文，右上角切换简体中文，自动记住选择。将整个压缩包解压到正常磁盘，保留 Tools 目录。

## 文件传输（仅限健康的本地磁盘和 U 盘）

点击 Start Transfer，拖入文件或文件夹，Browse 选择现有目标目录，再点击 Start Transfer 并确认清单。复制保留原件，同名自动编号。快速模式只核对大小，重要资料勾选 Verified Copy 做 SHA-256 内容校验。

![文件传输](docs/transfer.png)

[暂停和续传说明](docs/transfer.md) · [性能实测](docs/performance.md)

## 数据恢复（首页 Start Recovery）

可从非系统 USB 或原始镜像提取 exFAT 目录，也可以直接检查电脑上的副本。软件离线运行，不上传文件。

**测试版不等于硬件写保护。** 取消 Windows 格式化提示。不要在故障盘上安装软件或保存恢复结果。设备持续断开、容量异常时停止扫描。不可替代的数据请优先咨询专业机构。

1. 解压到正常磁盘，保留 Tools 文件夹。需要 .NET Framework 4.8 和 [微软 Visual C++ v14 x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。
2. 双击 DiskRescue.exe，优先选择电脑副本或镜像。连接 U 盘时核对型号、容量，批准只读助手后选分区，点击“诊断与索引”。
3. 勾选文件，选择另一块物理磁盘，额外预留 10 GiB。点击“一键检测与修复”，逐项核对后手动确认。默认取消。
4. 查看分类结果，打开重要文档抽查，保留原件。不要运行恢复出的脚本和宏。程序不支持 NTFS/FAT32 文件提取或原盘修复。

构建：安装 Visual Studio Build Tools 的 .NET 桌面组件、PowerShell 7 和 Windows tar。在仓库根目录运行 `./scripts/build.ps1 -Test`，打包用 `./scripts/build.ps1 -Package`。首次构建自动下载并校验依赖。测试只使用合成样本。

[恢复与续传说明](docs/recovery-guide.md) · [测试](docs/testing.md) · [安全说明](SECURITY.md)
