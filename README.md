# DiskRescue

[Official website](https://zy051106.github.io/DiskRescue/) · [中文官网](https://zy051106.github.io/DiskRescue/zh.html)

[Download v1.4.0-beta for Windows x64](https://github.com/zy051106/DiskRescue/releases/tag/v1.4.0-beta) · Unsigned beta. Try disposable data first. Do not use on your only copy.

**First time?** Extract the entire verified ZIP to a healthy Windows x64 computer. Run DiskRescue.exe there. Keep Tools beside it. The app uses .NET Framework; PDF tools may need the Microsoft Visual C++ v14 x64 runtime. Never disable Windows safeguards.

Use **Next** on the card, not the highlighted control. Back revisits a step. Skip or Esc ends the tour. Choose Tutorial to replay; Practice inside Transfer or Recovery uses samples. Use Transfer for healthy drives. If Windows asks to format, cancel and use Recovery for exFAT. Save to another healthy disk and verify the copies.

[Assistant handoffs](AGENTS.md) · [Button map](controls.json) · [Package manifest](download.json)

[Code signing policy](docs/code-signing.md) · Unsigned beta · [Third-party notices](THIRD_PARTY_NOTICES.md)

[![Windows and Rust tests](https://github.com/zy051106/DiskRescue/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/zy051106/DiskRescue/actions/workflows/build.yml)

**Windows x64 · 1.4.0-beta · Apache-2.0 · by zy051106** | [简体中文](README.zh-CN.md)

DiskRescue is an offline Windows desktop tool for copying files between healthy disks and recovering data from exFAT volumes or images. It does not repair partitions in place.

- **Healthy disk:** use [File Transfer](docs/transfer.md) for copy-only transfers with optional SHA-256 verification.
- **Damaged volume:** read the [recovery guide](docs/recovery-guide.md) first. Save recovered files to a different physical disk. If a device repeatedly disconnects, stop using it.
- **Source ZIP:** [build from source](#build-from-source). The source archive does not contain a ready-to-run executable.

## Run the portable beta

1. Follow the [beta notes](docs/releases/1.4.0-beta.md) to check the Windows x64 ZIP against SHA256SUMS.txt.
2. Extract the entire folder on a healthy disk. Keep `Tools` beside `DiskRescue.exe`.
3. Start as a standard user. Choose **Start Transfer** for healthy disks or **Start Recovery** for exFAT recovery and local checks.

![DiskRescue 1.4.0-beta home](docs/home.png)

### Smart Recovery output

Choose a mode before confirming. **Simple Mode** (default) opens one new folder with the selected tree, including verified copies of local inputs. Repaired files take the intended name; replaced or damaged originals use .bak, Office locks .tmp, and partial content .salvaged or .partial.*. Reports and resume logs live in _DiskRescue. Results remains available. **Advanced Mode** retains the five categories and checks local originals in place. Both modes keep sources unchanged. Names may be shortened, disabled or numbered for safety. A new simple run, including resume, needs space for the selected data plus repairs and the 10 GiB reserve.

### Retrying long paths (1.3.15 beta)

Use a short, existing destination outside the source disk. Recovery may relocate long paths to compact hashed names. Refer to Recovery.tsv for original names. To retry ERROR records from your own trusted journal, run DiskRescue.exe --retry-journal "C:\backup\Recovery.tsv" "C:\backup" 1 (replace 1 with the verified USB disk number). The USB reader requests elevation. The command checks volume identity and matches entry IDs, falling back to unique active paths of the same size. It does not verify that the source data is intact. A changed index or inconsistent reads are reasons to stop, preserve the source and consider professional imaging.

## File Transfer — healthy disks only

Start Transfer → drop files or folders on Source → Browse for an existing destination → Start Transfer → review the full list. Originals stay in place; duplicate names receive a number. Fast Copy checks length. Select Verified Copy to compare SHA-256. English is the default; the language switch remembers your choice.

![Transfer](docs/transfer.png)

See [transfer and resume](docs/transfer.md) and [performance notes](docs/performance.md). Do not use ordinary copying on damaged media.

> Beta, not a hardware write blocker. Cancel Windows format prompts. Do not run repairs on the original disk. Stop if a device repeatedly disconnects or reports changing capacity. Seek professional help for irreplaceable files.

## Data Recovery · choose Start Recovery on Home

1. Extract the entire Windows ZIP on a healthy drive. Keep Tools next to DiskRescue.exe. Requires .NET Framework 4.8 and [Microsoft Visual C++ v14 x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).
2. Run DiskRescue.exe, choose Local files / Local folder or open an image. For a non-system USB disk, verify the model and capacity before approving the separate read-only helper. Select the partition and Diagnose.
3. Check the selection and choose a destination on another physical disk for USB recovery. Keep 10 GiB spare. Smart Recovery shows a review list; Cancel is the default. Confirm to start.
4. Review Results, inspect important files and retain originals. A verified copy is not proof that the source was intact. Never run recovered scripts or macros.

Supports exFAT directory recovery, not NTFS/FAT32 extraction or in-place partition repair. Office Open XML, common ZIP, PDF, JPEG/PNG/BMP and selected text formats have best-effort checks. See [Recovery guide](docs/recovery-guide.md) for limits, reports and resume.

## Build from source

The [Rust experiments](https://github.com/zy051106/DiskRescue/tree/main/rust-engine) are separate from the 1.4.0-beta Windows app. The desktop build does not require Rust or ship the experimental workers. See the [source release checklist](docs/source-release.md) before publishing.

Install Visual Studio Build Tools with .NET desktop build tools, PowerShell 7 and Windows tar. From a fresh checkout:

~~~powershell
./scripts/build.ps1 -Test
./scripts/build.ps1 -Package
~~~

The first build downloads pinned qpdf and PDFium releases; use -Cache with a directory containing both upstream archives for offline builds. Tests generate synthetic input under a unique Windows temporary folder, never physical disks. Output: build/DiskRescue.exe and, with -Package, a ZIP after tests pass. The app itself works offline. The beta is unsigned.

[Changes](CHANGELOG.md) · [Contribute](CONTRIBUTING.md) · [Security](SECURITY.md) · [License](LICENSE) · [Dependency notices](THIRD_PARTY_NOTICES.md)
