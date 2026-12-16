# Verification

Run ./scripts/build.ps1 -Test in PowerShell 7 on Windows x64. The suite uses generated fixtures in a unique RescueTest directory. No physical disks, private sample directory or credentials are required.

Coverage: MBR/exFAT metadata, fragmented reads, bad sectors, simulated removal, resume, reserved space, 64-bit addressing, control selection, document salvage, PDF rendering, damaged ZIP entries and path traversal, CSV neutralization and remote journal rejection.

This does not constitute a security audit, hardware certification, clean-machine test or complete desktop interaction test. Before any public binary release, verify the downloaded artifact on a clean Windows VM with prerequisites, review upstream redistribution terms and test on expendable media. Never use irreplaceable originals for experiments.
