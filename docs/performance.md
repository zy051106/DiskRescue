# Local benchmark · 1.3.0-beta development build

2026-12-17, Windows x64, synthetic fixtures copied between temporary folders on the same local volume. Three runs per tool, alternating order. Fast Copy (length check) versus Robocopy /E /R:0 /W:0 (no extra hashes). Median elapsed seconds, including process start and scan; data generation, destination count/size checks and cleanup excluded.

| Scenario | DiskRescue | Robocopy |
|---|---:|---:|
| Quick, 160 × 256 KiB + 64 MiB | 1.210 | 0.403 |
| 10,000 files, 4–256 KiB | 31.437 | 24.210 |
| 128 × 4 MiB | 2.298 | 0.733 |
| 500 × 16 KiB + 32 × 8 MiB + 256 MiB | 2.846 | 1.795 |
| 1 GiB | 9.654 | 12.525 |

DiskRescue is slower here for small and mixed files. The 1 GiB run varied widely (DiskRescue 17.80 / 9.65 / 6.02 s; Robocopy 14.71 / 12.52 / 2.24 s). Caches were not flushed, other work occurred during the tests, and this is not a sustained hardware throughput guarantee. The UI and resume checks received additional changes after measurement. No Explorer or physical USB result, no 5 or 10 GiB run. Recovery read coalescing was checked on synthetic memory media: 128 contiguous 512-byte clusters in one call; this is a call count, not a measured speedup.

Reproduce from a built checkout in PowerShell 7: ./scripts/benchmark.ps1 -Case Quick. Cases: Quick, Small, Medium, Mixed, 1GiB, 5GiB, 10GiB. Use -Verify for hash checks and -Explorer for manual Explorer timing. To measure both directions, pass -From and -To pointing to expendable empty local test folders, then swap them. Use only healthy test disks with adequate space. Fixtures are generated under unique directories and removed after successful measurement. Interrupted runs may leave fixture folders. Never use a failing drive.

## 中文摘要

本机同卷三轮测试，快速模式与 Robocopy 对比，表内为秒数中位数。小文件和混合任务仍较慢，1 GiB 样本波动大，不能推断 U 盘表现。没有清空缓存，未测资源管理器、实体 U 盘双向传输、5 和 10 GiB。请仅用正常、可用于测试的设备测速。
