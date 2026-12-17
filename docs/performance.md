# 1.3.5-beta · First-open latency

2026-12-17, local Windows x64, C: to C:, synthetic 4–256 KiB files. Fast Copy with explicit paths vs Robocopy /MT:8 with the equivalent folder. Wall time includes worker launch and scanning, not the file picker. Each first-only run used fresh files, not a reboot or cache flush. Output counts and total bytes checked; content tests separate.

| First use (seconds) | Candidate | 1.3.4 | Robocopy |
|---|---:|---:|---:|
| 10,000 files, final preview | 29.152 | 35.230 | 8.245 |
| 1,280 files, early prototype before compatibility fallback | 3.134 / 2.983 | 6.062 / 4.528 | 0.835 |

These are individual runs, not a stable win. Reproduce the larger case with scripts/benchmark.ps1 -Case Small -SelectFiles -Preview -RoboThreads 8 -FirstOnly DiskRescue and repeat with Previous and Robocopy. Requires the preview and build/baseline-134 binaries.

**Where time went.** The historic 56.745 s folder run spent 56.070 s copying but had no split open timers. Repeating the instrumented original path on the same 1,280 files in new processes gave 6.661 / 1.588 / 1.555 s. Across eight workers CreateFileW for source protection accumulated 30,545 / 88 / 91 ms versus 41 / 19 / 19 ms for metadata validation. Opens taking at least 10 ms: 1,195 / 0 / 0; peak 1,154.5 / 0.8 / 1.6 ms. The delay reproduced at open, not metadata lookup. The data do not identify a particular driver, cache or antivirus, or prove the exact cause of the historical run.

**Change.** Use [FILE_FLAG_NO_BUFFERING](https://learn.microsoft.com/en-us/windows/win32/fileio/file-buffering) only on the metadata and protection handle for sub-MiB Fast Copy files on the NTFS system volume with eight-worker eligibility. No data reads on that handle. Keep read-only sharing, reparse and change checks, separate CopyFileW data handles and no-overwrite behavior. Retry ordinary opening only for unsupported function, unsupported operation or invalid parameter.

On 10,000 files, summed worker milliseconds (not wall time) for open + validation fell from 236,100 to 129,667, while native copy rose from 21,926 to 62,885 and finish from 11,724 to 25,698. Of 10,000 opens, 4,899 still took at least 10 ms. Wall time fell 17.3%; this does not establish a USB speedup.

# 1.3.4-beta · Explicit selection and first-use diagnostics

2026-12-17, local Windows x64, synthetic 4–256 KiB files. Fast Copy checks size. Robocopy /MT:8 receives the equivalent directory instead of individual paths. Includes worker launch, not manual file selection. All timed outputs checked for count and total size. Separate tests compare exact file contents.

| Scenario (seconds) | 1.3.4 | 1.3.3 | Robocopy |
|---|---:|---:|---:|
| 1,280, rotating order on one dataset | 7.333 / 2.352 / 2.278 | 2.823 / 2.770 / 2.727 | 0.938 / 0.970 / 1.035 |
| Median | 2.352 | 2.770 | 0.970 |
| 1,280, first access only | 7.333 | 6.738 | 0.956 |
| 10,000, first access only | 40.385 | 37.920 | 8.033 |

The 1,280 first-access comparison reuses the new build's initial round and separate fresh fixtures for the others. The 10,000 comparison used one new set per tool, in table order. No cache reset. Median scan time fell from 473 to 187 ms for 1,280 and the single 10k scan from 1,848 to 488 ms. Total first-use time did not improve. The previous 56.745 s folder result is not a direct baseline for explicit selection.

For 10k, 38.010 s elapsed in the new copy phase. Summed across concurrent lanes: 222.256 s opening and checking source handles, 51.840 s native copy, 20.404 s size check and publication. These overlap; do not add them to elapsed time. For 1,280, aggregate source open time dropped from 23.871 s to 0.228 and 0.209 s on repeat. This localizes the slowdown, but does not identify a driver or prove what caused the historical outlier. No protection was disabled. Extra pre-open concurrency failed to improve consistently and was removed.

Reproduce with the prior executable in build/baseline-133: ./scripts/benchmark.ps1 -Case SmallSample -SelectFiles -Baseline -RoboThreads 8. For fresh fixtures run -Case Small -SelectFiles -RoboThreads 8 -FirstOnly with each of DiskRescue, Previous and Robocopy separately. No USB speed claims.

多选扫描更快，首次复制仍落后。打开并核对源文件是本次首读的主要耗时点，不能据此认定某个系统服务是原因。

---

# File Transfer and startup · 1.3.3-beta

Windows x64, 2026-12-17. Same system volume, synthetic 4–256 KiB files with distinct file IDs in their content. Each tool runs in a new process, with an empty destination. Order rotates (new, Robocopy, previous; then Robocopy, previous, new; then previous, new, Robocopy). Fast Copy includes job logging and size checks. Robocopy /E /R:0 /W:0 /NFL /NDL /NJH /NJS /NP /MT:8. Times include startup and scanning, exclude creation, output count/size checks and cleanup. No cache flush, physical USB or Explorer measurements.

| Workload | 1.3.3-beta seconds | 1.3.2-beta seconds | Robocopy seconds |
|---|---|---|---|
| 10,000 folder | 56.745 / 11.933 / 8.927 | 15.765 / 14.840 / 12.850 | 16.696 / 13.358 / 9.309 |
| Median | 11.933 | 14.840 | 13.358 |
| 1,280 folder | 4.413 / 1.581 / 1.546 / 1.487 / 1.425 | 2.044 / 2.098 / 2.058 / 1.897 / 1.770 | 1.274 / 1.116 / 1.389 / 1.292 / 1.328 |
| Median | 1.546 | 2.044 | 1.292 |
| 1,280 individually selected | 8.160 / 2.861 / 2.915 | 3.902 / 4.979 / 3.826 | 1.122 / 1.306 / 1.102 |
| Median | 2.915 | 3.902 | 1.122 |

The 10,000-file median beat /MT:8, but the first pass was much worse (56.070 s in the copy phase). Robocopy won every 1,280-file round. The explicit-selection benchmark sends all paths to DiskRescue but Robocopy gets the equivalent entire directory. The first tool to read a new dataset may be disadvantaged. In a separate single run per tool, each with newly generated 1,280 files, Robocopy took 1.086 s, previous 6.788 s and new 6.277 s. No consistent win or cold-start guarantee. First progress for the 10,000-file runs: 279 / 258 / 237 ms; scan: 180 / 182 / 180 ms; final batch publication: 170 / 114 / 144 ms.

Startup probe: fresh .NET Framework process to initial form refresh, isolated history, five alternating launches per version. Empty history, old 460/473/366/357/379 ms vs new 340/405/380/357/346 ms (medians 379 → 357 ms). 100 jobs, old 1621/321/411/344/435 ms vs new 369/353/270/267/245 ms (411 → 270 ms). History loads asynchronously; this is not time to history completion or an OS cold boot.

Reproduce: place the previous EXE under build/baseline-132. Run ./scripts/startup.ps1 and ./scripts/benchmark.ps1 -Case Small -Baseline -RoboThreads 8. Use -Case SmallSample -Rounds 5 for folder and -Case SmallSample -SelectFiles for individual selection. -FirstOnly DiskRescue, Previous or Robocopy runs one tool on a fresh fixture. -Audit adds post-run SHA-256 comparison. These final timings check output counts and total bytes; separate regression tests check hashes. A development run audited 11,520 outputs before the final directory-lock changes.

一万文件中位时间比旧版少约 20%，比 Robocopy 八线程少约 11%，但首轮显著较慢。1,280 文件的两种方式均未超过 Robocopy。首页历史记录改为异步读取；启动测试计到界面首次刷新。以上不代表 U 盘实测。

---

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
