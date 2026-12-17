# Verification

1.3.3-beta adds 10,000-item selection, explicit multi-file publication, writer exclusion, changed metadata, directory rename blocking, malformed history and legacy resume coverage. The rename test reports SKIP if the filesystem cannot pin directories. For the startup comparison, place the previous executable in build/baseline-132/DiskRescue.exe and run ./scripts/startup.ps1. The harness uses isolated synthetic jobs, not personal history. It loads the actual form in a separate .NET Framework process with an invisible window; this measures time to Shown plus Refresh, not a cold OS boot or completion of the background history list.

The 1.3 suite adds copy and resume tests using local fixtures. See [transfer benchmark](performance.md). The DISKRESCUE_CAPTURE=1 environment flag optionally generates screenshots of the empty English views during testing. Never include private paths in public images.

Run ./scripts/build.ps1 -Test in PowerShell 7 on Windows x64. The suite uses generated fixtures in a unique RescueTest directory. No physical disks, private sample directory or credentials are required.

Coverage: MBR/exFAT metadata, fragmented reads, bad sectors, simulated removal, resume, reserved space, 64-bit addressing, control selection, document salvage, PDF rendering, damaged ZIP entries and path traversal, CSV neutralization and remote journal rejection.

This does not constitute a security audit, hardware certification, clean-machine test or complete desktop interaction test. Before any public binary release, verify the downloaded artifact on a clean Windows VM with prerequisites, review upstream redistribution terms and test on expendable media. Never use irreplaceable originals for experiments.
