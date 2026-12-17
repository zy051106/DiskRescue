# File Transfer benchmarks · 1.3.2-beta

2026-12-17, local Windows x64, same-volume temporary folders, fresh destination per run. Three rounds per scenario; order rotated (new / Robocopy / old, then Robocopy / old / new, then old / new / Robocopy). Fast Copy vs Robocopy /MT:8 /E /R:0 /W:0 /NFL /NDL /NJH /NJS /NP. Time in seconds includes startup, scanning and copy completion; excludes generation, cleanup and the independent SHA-256 audit of every output. All 16,317 output files across both workloads and all three programs passed. Fast Copy itself checks sizes; use Verified Copy for content verification.

| Case | Program | Round 1 | Round 2 | Round 3 | Median |
|---|---|---:|---:|---:|---:|
| 1,280 files of 4–256 KiB | 1.3.2-beta | 5.083 | 1.674 | 1.684 | 1.684 |
| | 1.3.1-beta | 2.366 | 2.392 | 2.294 | 2.366 |
| | Robocopy /MT:8 | 1.074 | 1.071 | 0.950 | 1.071 |
| 500 × 16 KiB + 32 × 8 MiB + 256 MiB | 1.3.2-beta | 2.863 | 1.520 | 1.521 | 1.521 |
| | 1.3.1-beta | 3.006 | 2.699 | 1.881 | 2.699 |
| | Robocopy /MT:8 | 2.227 | 2.147 | 1.048 | 2.147 |

Elapsed medians fell 29% and 44% versus the previous build. Small-file runs still lost to Robocopy; the mixed median was lower but only one paired round was faster. Caches were not flushed; background activity, order and slow first runs matter. Other development builds sometimes regressed. This is not a sustained speed claim. No USB, nested-tree or Verified Copy performance result.

Reproduce with the previous worker in build/baseline-131/DiskRescue.exe: ./scripts/benchmark.ps1 -Case SmallSample -RoboThreads 8 -Baseline -Audit and repeat with -Case Mixed. The measured preview worker uses the same sources as the release. Use -Preview for a preview build; -BaselineVersion 130 selects the older baseline for historical comparisons.

同卷合成测试，三轮中位耗时比 1.3.1-beta 分别减少约 29% 和 44%。小文件仍落后于 Robocopy /MT:8；混合组中位数领先，但逐轮仅一次更快。每个输出都在计时后额外核对 SHA-256，而快速模式日常只核对大小。无实体 U 盘测速结果。

---

# File Transfer benchmarks · 1.3.1-beta

Windows x64, 2026-12-17. Same local volume, generated files, empty destination each run. Three rounds, rotating the order of the three programs. Elapsed seconds (lower is better), including worker startup, scan and job logging, excluding fixture setup, post-run checks and cleanup. Fast Copy checks size; no extra hashing in these measurements. Robocopy /E /R:0 /W:0 /NFL /NDL /NJH /NJS /NP. All timed outputs checked for count and total bytes. Tests separately verify content by hash.

## Default Robocopy · staged scheduler development build

| Case | 1.3.0-beta | 1.3.1-beta | Robocopy | New build, individual runs |
|---|---:|---:|---:|---|
| SmallSample · 1,280 × 4–256 KiB | 3.978 | 2.368 | 2.767 | 5.032 / 2.247 / 2.368 |
| Mixed · 500 × 16 KiB + 32 × 8 MiB + 256 MiB | 3.355 | 2.114 | 1.728 | 3.531 / 1.701 / 2.114 |
| Quick · 160 × 256 KiB + 64 MiB | 1.033 | 0.719 | 0.417 | 1.385 / 0.708 / 0.719 |
| Medium · 128 × 4 MiB | 1.813 | 1.014 | 0.880 | 1.940 / 0.973 / 1.014 |
| 1GiB · one file | 7.960 | 5.232 | 5.305 | 5.232 / 6.813 / 4.549 |

Measurements above precede a change to dispatch large streams off a caller's UI context. A separate early Small run (10,000 × 4–256 KiB, before handle timestamp lookup and allocation changes) measured 26.316 / 17.618 / 25.540 s medians respectively. All three new timings: 50.255 / 17.618 / 16.997 s. Slow first runs matter; the median is not a promise.

An experimental overlapping scheduler was rejected: Mixed 3.788 vs old 3.398 vs default Robocopy 2.842 s. Varying system load and caches preclude attributing all differences to one change.

## Robocopy /MT:8 · final scheduler

| Case | 1.3.0-beta | 1.3.1-beta | Robocopy /MT:8 | New build, individual runs |
|---|---:|---:|---:|---|
| SmallSample | 4.219 | 2.337 | 1.061 | 6.692 / 2.254 / 2.337 |
| Mixed | 4.970 | 5.482 | 2.770 | 5.482 / 6.127 / 2.654 |

Small-file median improved over the previous release. Mixed performance was inconsistent, including a regression in this set. Neither beat multithreaded Robocopy. Do not compare seconds across sets as if they were simultaneous. No cache flush, physical USB or Explorer measurements, or sustained speed claims.

Reproduce with PowerShell 7: ./scripts/benchmark.ps1 -Case SmallSample -Baseline -RoboThreads 8. Omit -RoboThreads for default Robocopy. -Baseline requires a separate copy of the earlier worker at build/baseline-130/DiskRescue.exe; omit for a two-tool run. -CompareFour adds a four-lane cap; -Preview selects the preview build. Use only healthy test disks.

同卷合成测试，表内为三轮中位秒数。小文件中位时间缩短，但首轮较慢，混合任务受负载影响大，最后一组出现退步。未超过 Robocopy 八线程模式。未用故障盘或个人数据进行测速。

---

# Historical benchmark · 1.3.0-beta development build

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
