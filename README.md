# DiskRescue

**Windows x64 · 1.3.3-beta · Apache-2.0 · by zy051106** | [简体中文](README.zh-CN.md)

Copy files between healthy local disks, recover exFAT media read-only, or inspect existing copies offline. No sign-in or cloud upload.

![Home](docs/home.png)

## File Transfer — healthy disks only

Start Transfer → drop files or folders on Source → Browse for an existing destination → Start Transfer → review the full list. Originals stay in place; duplicate names receive a number. Fast Copy checks length. Select Verified Copy to compare SHA-256. English is the default; the language switch remembers your choice.

![Transfer](docs/transfer.png)

See [transfer and resume](docs/transfer.md) and [performance notes](docs/performance.md). Do not use ordinary copying on damaged media.

> Beta, not a hardware write blocker. Cancel Windows format prompts. Do not run repairs on the original disk. Stop if a device repeatedly disconnects or reports changing capacity. Seek professional help for irreplaceable files.

## Data Recovery · choose Start Recovery on Home

1. Extract the entire Windows ZIP on a healthy drive. Keep Tools next to DiskRescue.exe. Requires .NET Framework 4.8 and [Microsoft Visual C++ v14 x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).
2. Run DiskRescue.exe, switch to English, choose Local files / Local folder or open an image. For a non-system USB disk, verify the model and capacity before approving the separate read-only helper. Select the partition and Diagnose.
3. Check the selection and choose a destination on another physical disk for USB recovery. Keep 10 GiB spare. Smart Recovery shows a review list; Cancel is the default. Confirm to start.
4. Review Results, inspect important files and retain originals. A verified copy is not proof that the source was intact. Never run recovered scripts or macros.

Supports exFAT directory recovery, not NTFS/FAT32 extraction or in-place partition repair. Office Open XML, common ZIP, PDF, JPEG/PNG/BMP and selected text formats have best-effort checks. See [Recovery guide](docs/recovery-guide.md) for limits, reports and resume.

## Build from source

Install Visual Studio Build Tools with .NET desktop build tools, PowerShell 7 and Windows tar. From a fresh checkout:

~~~powershell
./scripts/build.ps1 -Test
./scripts/build.ps1 -Package
~~~

The first build downloads pinned qpdf and PDFium releases; use -Cache with a directory containing both upstream archives for offline builds. Tests generate synthetic input under a unique Windows temporary folder, never physical disks. Output: build/DiskRescue.exe and, with -Package, a ZIP after tests pass. The app itself works offline. The beta is unsigned.

[Changes](CHANGELOG.md) · [Contribute](CONTRIBUTING.md) · [Security](SECURITY.md) · [License](LICENSE) · [Dependency notices](THIRD_PARTY_NOTICES.md)
