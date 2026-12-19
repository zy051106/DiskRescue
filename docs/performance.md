# Local transfer investigation · 2026-12-18

Resume journal decoding only: six alternating passes over 10,000 in-memory compact Done rows. Legacy parser ms 502.95 / 572.24 / 302.42 / 643.98 / 413.62 / 305.21, exact round-trip parser 23.36 / 26.26 / 45.56 / 70.91 / 26.75 / 53.11. All 10,000 serialized results matched before timing. Other schemas, escapes and noncanonical lines fall back to the original parser. Excludes disk access, checking previously copied files and transfer time. No first-copy performance claim.

Flat new folders, preview: lower the guarded Windows copy threshold from 8,192 to 1,280 sub-MiB files (smallest compared sample, not an exact crossover). -Preview -Case SmallSample -CompareFlat -FreshSources -RoboThreads 8 -Rounds 3 compares previous buffered chunks / Windows copying / Robocopy. Reversed with -RoboFirst before integration: 3.690 / 1.560 / 1.015 s; normal order with new automatic policy: 1.008 / 0.983 / 0.685 s. Windows path wins all six against chunks but none against Robocopy. Includes 14 vs 8 lanes, substantial system variance. -Case Small -WindowsTarget -CompareLanes 4 -RoboFirst instead: 10,000 files, 8 / 4 / Robocopy medians 8.171 / 8.597 / 7.003 s. Each benchmark checked individual names and lengths, not full content hashes. Removable and verified copy policies unchanged.

Selection preview only (not transfer throughput). 10,000 files in one C: directory with lengths i modulo 257, six alternating passes comparing the former FileInfo loop with Shell.SelectionBytes from the preview assembly. Old 329.98 / 381.29 / 480.10 / 297.02 / 281.68 / 310.82 ms, batched 29.86 / 25.59 / 22.40 / 22.47 / 22.14 / 23.77 ms. Medians 320.40 vs 23.12 ms. Every sum matched. Excludes list rendering, process launch and copying; no estimate is reused for transfer validation.

10,000 fresh small files across 16 new module folders on the system SSD. Run -Preview -Case Small -CompareTree -TreeIntent -FreshSources -RoboThreads 8 -Rounds 3 -CompareSpread -SpreadLanes 16. Rotating orders, seconds including launch: default interleaved 8 lanes 3.869 / 3.534 / 3.545; Robocopy /MT:8 4.739 / 4.122 / 3.844; interleaved 16 lanes 5.602 / 6.361 / 5.686. Median 3.545 vs 4.122 vs 5.686 s. Default won all three on this layout only. Checks: count, aggregate length, module assignment, and DiskRescue batch validation; no SHA-256 audit in this run. Do not extrapolate to flat, merged, mixed or removable destinations.

Preview folder scheduling: round-robin the dispatch snapshot by exact destination parent for eligible guarded trees with 256+ sub-MiB files only. Keep each folder's input order and all planned destinations. No change for mixed batches or explicit source ordering. Run -Preview -Case SmallSample -CompareTree -TreeIntent -CompareSpread -FreshSources -RoboThreads 8 -Rounds 3. Prior / spread / Robocopy median seconds: new folders 1.043 / 0.945 / 0.612; reversed order before integration 1.065 / 0.781 / 0.651. Existing folders (-Existing) 1.769 / 1.147 / 0.636, including an unusually slow baseline launch in round one. Mixed (-Case Mixed -Existing -RoboFirst -Audit -AuditWorkers 8) 1.063 / 1.091 / 0.443; 4,797 hashes matched, keep off by default. Small-file spread won 8/9 against the previous scheduler, 0/9 against Robocopy.

Existing folder merge (preview, system NTFS SSD). For eligible fresh fast copies with at least 256 sub-MiB files, guard up to 129 distinct source parent paths, use buffered relative opens below 16 MiB, retain individual no-replace publication, and release pins before large streams. Index eligible existing subfolders. Run -Preview -Case SmallSample -CompareTree -TreeIntent -Existing -FreshSources -RoboThreads 8 -Rounds 3: prior / new / Robocopy medians 3.067 / 1.628 / 0.731 s. With -RoboFirst after integration: 2.764 / 1.533 / 0.584 s. Mixed before integration (-Case Mixed -RoboFirst -Audit -AuditWorkers 8): 1.611 / 1.023 / 0.461 s. All 4,797 hashes checked; all runs checked the unrelated sentinel in each of 16 directories. New faster than old and slower than Robocopy in all nine pairs. Regression tests cover collisions, retry after an exclusive lock and restart.

Nested project copies (preview, eligible new local NTFS trees). Pin source parents by exact path for the staged batch and use buffered relative source guards with Windows copying and up to eight lanes. Release parent handles before large checkpointed copies. Compare using -Preview -FreshSources -Case SmallSample -CompareTree -TreeIntent -RoboThreads 8 -Rounds 3: median elapsed seconds prior / new / Robocopy 3.399 / 1.499 / 1.015. After integration, -RoboFirst gave 3.492 / 1.516 / 0.982. New faster than prior 6/6, slower than Robocopy 6/6. Includes the change from 14 to 8 lanes. Mixed before integration (-Case Mixed -RoboFirst -Audit -AuditWorkers 8) 2.999 / 1.513 / 0.691, 4,797 hashes matched. Mixed prior publishes individually, new stages 532 files then uses normal checkpoints for 256 MiB. Existing destination merges are unchanged.

Preview only: the review dialog starts one isolated worker to prepare JSON handling. No job or file paths are sent until confirmation. Cancel closes the idle worker's stdin. If not ready within 250 ms of confirmation, the late worker is discarded and a normal worker receives the job instead. No retry after submission or sharing between jobs. Set DISKRESCUE_PREPARE_WORKER=0 for cold startup. Benchmark total time includes preparation; confirmToExitMs assumes the review lasted long enough to overlap all preparation.

2026-12-19: Mixed preview, fresh synthetic sources, 3 rotations per series,
8 workers and untimed SHA-256 audit (4,797 outputs per series):

* CompareReady: cold median 1.392 s, prepared 1.401 s including startup,
  1.158 s from readiness, Robocopy /MT:8 0.670 s. Preparation overlaps
  review time; it is not a throughput gain.
* CompareRanges with RangeIntent: baseline 1.365 s, paired relative handles
  with 64 native 4 MiB copies 1.867 s, Robocopy /MT:8 0.745 s. Large-file
  phases were 325/297/322 ms vs 873/893/1001 ms. Keep the normal async
  pump. This compares two complete strategies, not handle flags alone.
  The benchmark rejects fallback and retains 16 MiB journal checkpoints.

Mixed overlap (preview, opt-in only): run `scripts/benchmark.ps1 -Preview
-CompareOverlap -Case Mixed -FreshSources -RoboThreads 8 -Rounds 3 -Audit
-AuditWorkers 8`. One existing worker runs the asynchronous stream first,
then joins the shared queue. The large partial is a sibling of the staged
folder and is published separately without replacement. A pause test at
16 MiB checked resume traffic, output hashes and zero work on restart.
Only new flat local system NTFS batches with one large stream qualify;
USB, verification, resume and existing-folder merges keep their usual paths.

| Seconds, 2026-12-19 | R1 | R2 | R3 | Median |
| --- | ---: | ---: | ---: | ---: |
| Preview | 0.907 | 0.922 | 0.869 | 0.907 |
| Overlap | 0.978 | 0.690 | 1.533 | 0.978 |
| Robocopy /MT:8 | 0.501 | 0.624 | 0.878 | 0.624 |

All 4,797 output hashes matched. Overlap write waits were 501/63/786 ms
vs 30/118/90 ms sequentially. Overlap batch time includes stream work;
do not sum BatchMs and LargeMs. Keep overlap disabled by default.

Adaptive overlap (preview only, 2026-12-19). Add `-AdaptiveOverlap`
and use four rounds with CompareOverlap. The first series required two
successive 16 MiB windows with at least 10 ms of write submission and wait
time. No reductions fired. The second series also reacts to a single
40 ms window and reverses the initial order with -RoboFirst. Each reduction
removes two lanes (minimum three); two fast windows restore one lane,
and the stream always releases the cap on exit. No active I/O is cancelled.

| Median seconds | Default | Fixed overlap | Adaptive | Robocopy /MT:8 |
| --- | ---: | ---: | ---: | ---: |
| Sustained only | 1.133 | 0.844 | 0.909 | 0.513 |
| Plus long stall | 0.949 | 0.839 | 0.916 | 0.662 |

Second series adaptive peaks: 61.82/10.57/74.90/200.18 ms. Reductions:
1/0/2/3; no gradual restores before stream exit. Adaptive beat Robocopy
in 2/4, fixed overlap in 2/4. All 17,056 output SHA-256 checks matched.
Do not enable adaptive mode by default; elapsed time did not consistently
improve and the two series do not isolate the threshold change.

Warm overlap (experimental preview, 2026-12-19): use CompareOverlap
with -WarmOverlap -Rounds 4. Each DiskRescue worker prepares JSON before
the job. Precompiled also prepares 12 transfer methods, including async
state machines, without running the transfer. 8,528 output hashes matched.

| Mixed median seconds | Full harness time | Ready to process exit |
| --- | ---: | ---: |
| Preview | 0.993 | 0.773 |
| Fixed overlap | 0.820 | 0.615 |
| Fixed overlap + prepared code | 0.847 | 0.524 |
| Robocopy /MT:8 | 0.464 | n/a |

Ready-to-exit assumes the user spent enough time reviewing the dialog.
Preparation took 214/262/311/418 ms for the last DiskRescue variant;
immediate confirmation can trigger the GUI's 250 ms fallback. The full
harness column includes diagnostic parsing after worker exit in this run;
subsequent runs stop the timer at process exit, before diagnostics.
Neither experimental mode is automatically selected.

Reverse rotation (-RoboFirst) after fixing the timing boundary, 8,528
additional output hashes matched. Seconds through process exit:

| Mixed | R1 | R2 | R3 | R4 | Median | Ready-to-exit median |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Preview | 0.907 | 0.783 | 0.977 | 1.046 | 0.942 | 0.727 |
| Fixed overlap | 0.731 | 0.995 | 0.765 | 0.719 | 0.748 | 0.619 |
| Fixed + prepared code | 1.319 | 0.823 | 0.659 | 0.690 | 0.757 | 0.530 |
| Robocopy | 0.511 | 0.473 | 0.583 | 0.535 | 0.523 | n/a |

Fixed overlap beat preview in 3/4 but Robocopy in 0/4. Preparing code
reduced the median after readiness but not the full median vs fixed.
These are synthetic local tests, not USB or interactive confirmation times.

Run -Preview -Case Mixed -FreshSources -CompareReady -RoboThreads 8 -Rounds 3, then reverse with -RoboFirst. Overall median seconds normal / prepared / Robocopy: 0.817 / 1.189 / 0.967 and 0.931 / 1.005 / 0.777. Ready-to-first-status 8/21/12 and 27/10/10 ms, versus ordinary launch-to-first-status 152/178/181 and 288/155/151 ms. No user think time simulated. Prepared totals include preparation and were slower in five of six rounds. No throughput claim. Standalone process tests check EOF cancellation, waiting for a request and a confirmed copy by hash.

Large native range copy (preview, off by default). -Preview -CompareRanges -FreshSources -RoboThreads 8 -Rounds 3. Median elapsed seconds default / native 4 MiB synchronous ranges / Robocopy: -Case Mixed 0.919 / 1.088 / 1.789 (256 MiB stage 210 / 414 ms); -Case 1GiB -RoboFirst -Audit 1.054 / 1.413 / 0.909, all nine output hashes matched. Both mixed arms require 532 staged intent copies. Range progress keeps 16 MiB checkpoint boundaries and uses normal prefix checking on restart. Three new regressions cover a short tail, pause and resume.

After rebuilding the preview, -Case Mixed -Preview -FreshSources -RoboThreads 8 -Rounds 3: time through process start (including setup) 2003 / 6 / 10 ms, request parse 58 / 105 / 66 ms, engine construction 4 / 4 / 5 ms, actual copy phase 570 / 615 / 613 ms. Parent start/sent fields are cumulative; worker input/parse/engine are intervals. Whole job median 0.941 vs Robocopy 0.782 s. This does not identify the cause of the first process delay.

Mixed flat folder, preview default on eligible new system SSD folders: 256+ sub-MiB files and at least one larger file. Keep the guarded buffered relative read open across CopyFileW for staged files below 16 MiB. Larger transfers retain normal checkpointing. Run -Preview -Case Mixed -CompareMixIntent -FreshSources -RoboThreads 8 -Rounds 3 (DiskRescue = previous; Alternate = new). Median elapsed seconds prior / new / Robocopy: 2.497 / 2.013 / 1.220. With -RoboFirst -Audit -AuditWorkers 8: 1.707 / 1.173 / 1.465, 4,797 SHA-256 matches. New batch stage faster in 6/6 paired rounds; whole job faster than previous in 5/6 and Robocopy in 3/6. High variance, including launch and large file timing. BatchMs measures 500 small and 32 medium files together before folder publication; LargeMs measures the separate 256 MiB stream.

Selection publication follow-up (preview; 1,280 fresh synthetic files, system SSD, existing target). Add -ComparePublish -Audit -AuditWorkers 8 to -Preview -Case SmallSample -RoboThreads 8 -FreshSources -SelectFiles -Existing -Rounds 3. Current / buffered relative source + NtCopyFileChunk + exclusive output handle rename / Robocopy medians: 1.597 / 1.548 / 0.564 s. All 3,840 experimental copies used handle rename. All 11,520 outputs matched SHA-256 outside the timer. Keep experimental: second round slower, small overall difference. Rename is included in the native copy interval here.

With -CompareLanes 4 -Audit instead, 8 / 4 / Robocopy medians were 1.484 / 1.341 / 0.620 s (11,520 SHA-256 matches). Reversed rotation with -RoboFirst and no audit: 1.506 / 1.487 / 0.692 s. Four lanes won 4 of 6 pairs, but the reversed median difference was only 19 ms. Retain the 8-lane default pending larger workloads. These are end-to-end elapsed times, not sums of overlapping worker timings.

Preview, local SSD, fresh synthetic inputs, three rotating rounds per set (median seconds including launch). For 10,000 small files to a new folder, 8 lanes beat 14 in all rounds (8.587 vs 11.596; Robocopy /MT:8 6.552). The automatic Windows copy path now caps at 8; use -Preview -Case Small -RoboThreads 8 -FreshSources -Rounds 3 -WindowsTarget -CompareLanes 14 to compare.

Direct selection into an existing folder: reuse the pinned source parent with a buffered copy-intent guard, keeping temporary names and no-overwrite publication. At 16 lanes, 1,280 files took 1.809 vs 2.496 with the old path, then 1.734 vs 2.862 with reversed order. A separate lane comparison took 1.543 at 8 vs 1.860 at 16 (Robocopy 0.674). Use -Preview -Case SmallSample -RoboThreads 8 -FreshSources -SelectFiles -Existing -Rounds 3 -CompareLanes 16 for the new default vs 16. -CompareSelection instead compares the prior strategy with the new default. Benchmarks check lengths and a sentinel; regression tests separately check hashes, collisions and restart. No USB inference.

Large flat small-file batches (preview). Keep the relative buffered source guard open with read-only sharing, and copy via CopyFileW with fail-if-exists. Enabled for otherwise automatic batches of at least 8,192 files, a provisional threshold, not a measured crossover. `-Preview -Case Small -RoboThreads 8 -FreshSources -Rounds 3 -WindowsTarget`: 11.585 / 11.484 / 10.946 s vs 8.316 / 8.635 / 9.964 s. Separate automatic selection check: 9.793 s, 10,000 intent copies and 10,000 batch validations; counts and lengths checked, no full-batch hashing. Relative target creation and allocation (-AutoTarget) took 28.835 s standalone. No USB policy change. 241 tests passed, including locked-source isolation and hash-checked retry.

Physical USB exFAT, SSD to removable, preview experiment only. Source parent pinned, buffered relative opens with copy intent and up to four initial writers (DISKRESCUE_SINGLE_OPEN=1, DISKRESCUE_USB_INTENT=1). Three rotating orders D/R/S, R/S/D, S/D/R, same source per workload, unique destinations. Elapsed seconds including launch for DiskRescue and Robocopy /MT:8, Shell.Application CopyHere observed via 50 ms count/size polling (not Explorer GUI timing). Hash checks outside timer. Small 512 × 4–16 KiB: D 6.384/6.013/3.449, R 10.350/9.361/1.536, S 16.224/34.430/10.927. Mixed 256 small plus 1/2/4/17 MiB: D 3.742/30.852/3.014, R 4.051/1.319/12.497, S 26.313/12.344/9.676. All 6,948 output files matched SHA-256 on immediate readback; no remount test. High variance, keep off by default.

Local NTFS 10,000 small files, fresh sources, three rotations. Preview automatic up to 14 / alternate up to 8 / Robocopy MT:8 medians 21.644 / 23.408 / 4.836 s. A separate 17.448 s default run showed cumulative close times by thousand of 0.121, 15.113, 26.553, 20.102, 19.165, 24.409, 23.451, 23.070, 16.416, 20.458 worker seconds. Close stalls vary by run; not attributed to any specific driver.

Destination creation experiment (preview only). `./scripts/benchmark.ps1 -Preview -Case SmallSample -CompareTarget -RoboThreads 8 -FreshSources -Rounds 4`. Median wall seconds default / buffered source / buffered source + relative exclusive target with copy intent and allocation / Robocopy: 2.026 / 1.526 / 1.653 / 0.634. Earlier reverse rotation without allocation: 2.021 / 1.606 / 1.697 / 0.618. Keep destination experiment off. On buffered source alone in the final set, target creation took 8.90–13.94 cumulative worker seconds vs 0.71–1.25 data transfer, 0.51–0.93 checks plus timestamps, 0.28–0.56 close. These overlap across 14 lanes. All 1,280 target creates confirmed per Target pass. Separate byte, timestamp and collision checks from zero to 1 MiB minus one. A failed initial run lacked FILE_READ_ATTRIBUTES for the output size check and was excluded before retesting.

Windows 11 single-handle chunk experiment (opt-in preview). Four rotations with `-Preview -Case SmallSample -FreshSources -RoboThreads 8 -Rounds 4 -CompareChunk -CopyIntent -BufferedChunk`. Median wall seconds default / direct single / buffered chunk / Robocopy 1.966 / 2.751 / 1.629 / 0.628. Slow opens >=10 ms default 639/555/592/641 vs chunk 3/0/0/1. Direct chunk with intent took 2.774 vs default 2.048; direct chunk without intent in reverse order 3.059 vs 2.077. Mixed with buffered intent and -RoboFirst: 1.559 / 1.839 / 1.431 / 0.646. Each buffered pass confirmed 1,280 or 500 relative opens and chunk copies. Counts/lengths checked during benchmarks, separate byte/lock/retry regressions. No USB test. See [copy intent](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/ns-wdm-extended_create_information) and [chunk completion](https://learn.microsoft.com/en-us/windows-hardware/drivers/ifs/nf-ntifs-ntcopyfilechunk).

Local bounded source pipeline (preview opt-in only). Three rotations per set with `-Preview -RoboThreads 8 -FreshSources -Rounds 3`. Median seconds default / pipeline / Robocopy: SmallSample with `-CompareOpeners 16` 3.356 / 7.024 / 0.974; `-CompareOpeners 6 -RoboFirst` 2.877 / 2.846 / 0.673; Mixed with `-CompareOpeners 8` 1.498 / 2.034 / 0.555. Eight writers maximum, eight queued handles, one pinned source folder. All 1,280 or 500 small opens confirmed each pass; counts and lengths checked. Six openers won only one round against default. Do not enable automatically. Separate mixed regression checks hashes, exclusive reopen and restart.

Mixed access-mask follow-up: `-Case Mixed -CompareAccess -RoboThreads 8 -FreshSources -RoboFirst -Preview -Rounds 3` checked all 500 narrow opens per experimental pass, output counts and sizes. Median seconds default / narrow / Robocopy: 2.545 / 2.461 / 0.794. No change to defaults.

Source access mask (preview only). `./scripts/benchmark.ps1 -Preview -Case SmallSample -CompareAccess -RoboThreads 8 -FreshSources -Audit -Rounds 3` compared GENERIC_READ with FILE_READ_DATA | FILE_READ_ATTRIBUTES | SYNCHRONIZE (both read sharing only). Medians default / narrow / Robocopy: 2.232 / 2.040 / 0.645 s. All nine outputs passed SHA-256 checks outside timing. Narrow copy phase 1.645 / 1.545 / 2.905 s versus 1.917 / 1.678 / 1.993 s; 988 narrow opens >=10 ms in round three. No stable advantage; keep off. This run preceded the per-file narrow access counter.

Existing nested folders (preview experiment only). `./scripts/benchmark.ps1 -Preview -Case SmallSample -CompareTree -RoboThreads 8 -Existing -CompareLanes 8 -FreshSources -Rounds 4` seeded one unrelated file per module (16 modules, 1,280 inputs). Median wall seconds baseline / indexed + pinned 8 / indexed + pinned 14 / Robocopy: 2.723 / 2.557 / 2.406 / 0.656. Replacing `-FreshSources` with `-RoboFirst` (shared inputs) gave 1.669 / 1.681 / 1.819 / 0.666. Keep nested merging opt-in: the higher concurrency helped fresh copies but increased rename contention on repeat reads.

Mixed nested tree (preview experiment only). `./scripts/benchmark.ps1 -Preview -Case Mixed -CompareTree -RoboThreads 8 -FreshSources -Rounds 5`: 16 modules, 500 small and 32 medium files validated and published together; remaining 256 MiB file copied with regular checkpoints. Median seconds prior / tree / Robocopy: 1.602 / 1.597 / 0.528. Earlier three rotations in reverse order: 1.661 / 1.864 / 0.604. Separate 14-lane small then 8-lane medium phases were rejected (1.561 / 1.893 / 0.487). Keep mixed trees on ordinary publication by default; the new comparison explicitly opts in only for Tree.

Fresh small-file queue ordering: `./scripts/benchmark.ps1 -Preview -Case SmallSample -RoboThreads 8 -CompareOrder -FreshSources -Rounds 4 -RoboFirst`. Median wall seconds default 2.018, newest first 2.112, oldest first 2.114, Robocopy 0.695. Copy-only medians 1.738 / 1.785 / 1.810. Sorting by last modification did not materially hide first-open latency; keep original enumeration order. Ordering, like cache comparison, is opt-in preview instrumentation only.

Fresh small-file cache comparison: `./scripts/benchmark.ps1 -Preview -Case SmallSample -RoboThreads 8 -CompareCache -FreshSources -Rounds 4`. Median seconds (default direct guard with Windows copy / direct single handle / sequential buffered single handle / Robocopy): 2.189 / 2.851 / 7.224 / 0.647. Excluding startup, scan and publication, median copy phases 1.819 / 2.530 / 6.882. Each single-handle worker used its intended strategy on all 1,280 files, with 1,170–1,256 sequential opens >=10 ms per run. Do not select buffered sequential reads automatically for small files. This does not establish which component delayed opens.

Nested project folders, C: only. Preview batches a single new tree of 256+ sub-MiB files across at most 128 subdirectories on the eligible system NTFS SSD. No merge, manual cap, verification mode, prior journal, protected device list, or external backend. Directories are pinned during copying and checked against the planned tree before the exclusive rename. Existing targets use individual no-overwrite publication.

`./scripts/benchmark.ps1 -Preview -Case SmallSample -CompareTree -RoboThreads 8 -FreshSources -RoboFirst -CompareLanes 8 -Rounds 4`: 1,280 files across 16 modules, separate generated sources per method. Median wall seconds: DiskRescue (prior per-file, 8) 2.828, Alternate (batch, 8) 2.473, Tree (batch, 14) 2.045, Robocopy 0.586. Tree won all four pairs against prior but not Robocopy. Shared fixture three-round medians prior 1.657, Tree 1.550, Robocopy 0.670. Benchmarks checked counts, locations and total length; separate regression tests check hashes.

Rejected CopyFileEx prototype (removed). Three 1 GiB rotations, median wall seconds (automatic threaded / tracked / Robocopy MT:8): 3.305 / 3.275 / 1.718. Reversed, with SHA-256 outside timing: 2.273 / 2.384 / 2.252. All nine outputs matched, but the 16 MiB STOP test did not retain a partial with either FAIL_IF_EXISTS alone or FAIL_IF_EXISTS plus RESTARTABLE. Do not use this path for resumable transfers.

Small-file source path isolation (opt-in preview). `./scripts/benchmark.ps1 -Preview -Case SmallSample -CompareRelative -RoboThreads 8 -FreshSources`: three rounds, median wall seconds 1.925 default / 1.945 relative NTFS opens / 0.642 Robocopy. Every relative run opened all 1,280 files through the pinned parent. Copy-only medians 1.520 vs 1.561. Do not enable automatically. Replacing `-CompareRelative` with `-FixtureAgeSeconds 5 -RoboFirst` delayed both methods equally after fixture creation, outside timing: 2.254 vs 0.667 seconds, with 637 / 644 / 774 protected opens taking >=10 ms. Five seconds of settling did not eliminate the stalls. Not a cold boot or proof of filter attribution.

Preview auto policy: one new file >=1 GiB, same eligible system NTFS SSD, Fast Copy, no cap, no previous journal, no Robocopy preference. Two buffered slots, one ordered submission thread. Resume uses the established prefix validation and stream pump. The release build is unchanged. Compare via `./scripts/benchmark.ps1 -Preview -Case 1GiB -RoboThreads 8 -CompareQueue -SubmitThread` (DiskRescue column forces the prior stream pump). Three rotation medians in seconds, prior / threaded / Robocopy: 4.602 / 2.624 / 0.845. Reversed with `-RoboFirst -Audit`: 4.078 / 2.656 / 1.088, all nine hashes matched. All six threaded wall times beat the prior engine; first old-engine launch took 1.858 s to first status. Mixed with `-FreshSources`: 1.903 / 3.733 / 1.574; do not auto-select for mixed jobs. No USB measurements or consistent Robocopy win.

Windows two-slot OVERLAPPED writes, preview only. `./scripts/benchmark.ps1 -Preview -Case 1GiB -RoboThreads 8 -CompareQueue`: median seconds over three rotations default / queued / Robocopy 3.348 / 3.036 / 1.083. Queued wall times 3.001 / 3.036 / 5.538; default first status took 1.790 s on first launch. With `-RoboFirst -DirectWrites -Audit`: 2.229 / 3.681 / 0.793, all nine SHA-256 comparisons passed. The direct path spent 0.931–2.308 s submitting writes including aligned-buffer copies, but only 2–4 ms draining completions. This moves much of the wait into submission. No stable win; neither experiment enabled by default. These timings predate per-chunk fixture offsets. Separate tests use distinct blocks, an unaligned tail and an aligned short tail.

Checkpoint read-ahead (preview only, disabled by default). Run `./scripts/benchmark.ps1 -Preview -Case 1GiB -RoboThreads 8 -CompareReadAhead`. Three rotating rounds on C:, median wall seconds, default / Ahead / Robocopy: 3.462 / 2.919 / 3.918. Reversed with `-RoboFirst -Audit`: 2.348 / 2.421 / 1.774; SHA-256 matched for all nine outputs outside timing. Hashing between runs changes cache and writeback conditions. All Ahead passes issued 63 reads across 16 MiB checkpoints. Worst Ahead run: 6.187 s total, 5.232 s awaiting writes versus 0.034 s in checkpoint processing. No reliable throughput gain. No physical USB benchmark.

Mixed queue experiment, preview only: `./scripts/benchmark.ps1 -Preview -Case Mixed -RoboThreads 8 -CompareMixed -FreshSources`, then add `-RoboFirst` to reverse the method order. Median seconds across three rotations (default / Split / Robocopy): 3.158 / 1.809 / 0.760, then 1.674 / 1.828 / 0.611. Each pass uses its own 533-file C: fixture. Split prioritizes medium files on two of fourteen lanes, shares idle capacity, validates 532 staged files before publication, then processes the 256 MiB file with normal checkpoints. Not a consistent improvement: the first default launch alone took 1.648 s to first status and large-file write waits ranged from 56 to 1511 ms across workers. Keep off by default. The final worker count resets to eight after batch processing; the benchmark separately asserts fourteen mixed lanes were used.

Handle publication experiment (preview only, default off). Run `./scripts/benchmark.ps1 -Preview -Case SmallSample -RoboThreads 8 -SelectFiles -CompareCommit -Rounds 4`. Each method rotates through all four positions, with shared C: fixtures. Median wall seconds, default / single source handle / single source plus handle rename / Robocopy: **1.845 / 1.917 / 1.962 / 0.717**. Earlier reversed order before buffer reuse and pinned-parent check optimization: 1.987 / 2.008 / 2.072 / 0.702. All 1,280 handle publications succeeded per Handle pass; no end-to-end gain. Handle rename time is nested in native copy time, not additive. Keep the current default. First runs had 544 (default first) and 709 (Handle first) opens >=10 ms. Neither test isolates a specific filter driver.

Direct selection, C: only, 1,280 files, three rounds, median seconds (DiskRescue / Robocopy MT:8). Empty destination before compact logging 2.826 / 1.177, after 2.027 / 0.786. Both changed; this does not isolate a logging speedup. With an unrelated file already present and Robocopy first: 1.930 / 0.761. The worker indexed once per run and preserved the unrelated file. Reproduce with `-Preview -Case SmallSample -SelectFiles -Existing -RoboThreads 8 -RoboFirst`. Robocopy receives the equivalent whole folder, not individual paths.

Fresh-source folder comparisons (alternative / default 14 / Robocopy MT:8): 6 lanes 2.672 / 2.271 / 0.668; 24 lanes 2.548 / 2.172 / 0.755. Keep 14. The benchmark rejects paths outside C: and linked fixture roots.

1 GiB, same worker binary with rotating submission policies (`./scripts/benchmark.ps1 -Preview -Case 1GiB -RoboThreads 8 -CompareWrites -RoboFirst`). The reversed three-way order starts with Inline. Wall seconds: adaptive 4.083 / 4.755 / 3.437; inline 5.725 / 6.262 / 4.829; Robocopy 2.007 / 4.953 / 1.836. Copy-only times excluding startup for adaptive 3.895 / 4.513 / 3.227 vs inline 4.182 / 6.012 / 4.640. A separate three-round -Audit pair passed SHA-256, medians 3.866 vs 2.049 seconds. No consistent win over Robocopy.

On fast same-system NTFS SSD transfers of at least 64 MiB, a write submission taking >=2 ms switches later submissions to a pool thread. The next read can overlap a blocking submission; only one write may be outstanding. The pump waits at every 16 MiB checkpoint and before reusing each buffer. No new USB, verified-copy or HDD policy. Timings are aggregate worker time; the submit and wait fields shift when the write moves to another thread.

Windows x64, C: to C:, preview worker, three rounds alternating order, generated files, launch through publication. Same sources reused within each row; no cache flush. Robocopy /E /MT:8 /R:0 /W:0. A separate USB write test was running; no benchmark files went to that drive.

| Workload / policy | DiskRescue median s | Robocopy median s |
|---|---:|---:|
| 1,280 small, default 14 lanes | 1.518 | 0.711 |
| Mixed, default | 1.643 | 0.997 |
| 1 GiB, default | 4.601 | 2.668 |
| 1,280 small, buffered single handle (rejected) | 1.794 | 0.674 |
| 1,280 small, 8 lanes direct single handle, Robocopy first | 1.794 | 0.781 |
| 1,280 small, 8 lanes standard, Robocopy first | 1.367 | 0.746 |
| 1 GiB, 1 MiB reads without sequential hint (rejected) | 6.354 | 3.027 |

Independent inputs (-FreshSources -Audit, 1,280 files per run): DiskRescue 2.048 / 2.103 / 2.025 s versus Robocopy 0.662 / 0.663 / 0.592 s. SHA-256 audits passed for all six outputs. Guard opens >=10 ms: 751 / 784 / 799. Scan 75–117 ms and publish 14–16 ms do not account for most of the elapsed gap.

The first run after compiling included up to 2 seconds before the first worker status. First opens also varied widely. These are paired measurements, not proof of a particular filter driver. No stable win. The resume change compares prefix blocks directly, accumulating the verified hash in the same pass; fresh copies do not benefit from this change.

For separate fresh paths per tool and round use PowerShell 7: `./scripts/benchmark.ps1 -Preview -Case SmallSample -FreshSources -RoboThreads 8 -Audit`. Audit reads both copies outside timed sections. Add -RoboFirst to reverse the starting order. -WorkerLimit is an upper bound, not a forced concurrency level; limits below 8 also affect batch eligibility.

# 1.3.14-beta · Adaptive preparation

Local system SSD, fresh synthetic inputs per tool, simulated USB scheduling. No physical USB (D: not ready), Explorer timing or cache flush. 1,280 files, version order below then reversed. Seconds including launch, copy+publish shown separately. P95 covers successful prepared opens, not first-file latency.

| Version | Wall | Copy + publish | P95 ms | Peak ms |
|---|---|---|---|---|
| 1.3.13 | 7.075 / 6.714 | 5.494 / 6.216 | 67 / 59 | 120.6 / 139.8 |
| Adaptive | 5.112 / 6.924 | 3.769 / 6.438 | 35 / 47 | 111.9 / 65.8 |
| Robocopy /MT:8 | 0.933 / 1.406 | — | — | — |

Mean copy + publish fell 12.8%, but second run regressed. First 64 completions took 296 / 392 ms; no baseline counter. Both adaptive runs used zero single-handle reads. A separate final repeat-source check after mixed rollback and instrumentation took 7.618 / 5.065 / 4.297 s wall with 0 / 1216 / 1216 shared reads. Slowdowns varied; no stable win or driver attribution.

Rejected mixed adaptation: 8.313 / 7.140 s wall vs prior 7.730 / 4.080 and standalone 6.117 / 5.597. Mixed jobs retain the former policy. Standalone final SHA-256 audit on 533 mixed files passed (3.716 s excluding hashes, 12 openers, no changes; 1829 / 672 / 597 ms small / medium / large). Do not compare that isolated check to earlier trials.

PowerShell 7: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture. Use Previous -BaselineVersion 1313 for the saved worker, or Robocopy -RoboThreads 8 without simulation. Add -RepeatSource for repeat runs, or use -Case Mixed -Audit for content checks.

# 1.3.13-beta · Adaptive single-handle reads

Local C: SSD, simulated USB scheduling, not physical USB. D: not ready; no Explorer result. New synthetic source per tool, reused for three passes with new destinations and processes. No cache flush. Wall seconds include startup. Fast Copy count and size checks, separate content tests.

| 1280 small | First | Repeat 1 | Repeat 2 |
|---|---:|---:|---:|
| 1.3.12 | 4.429 | 1.213 | 1.162 |
| Adaptive | 3.717 | 1.033 | 1.186 |
| Robocopy /MT:8 | 0.945 | 0.685 | 0.714 |

Adaptive read 0 / 1216 / 1216 files via their source guard. No first-pass win can be attributed to it. Repeat copy-only times 760/731 vs 962/930 ms before (21.2% lower mean); wall mean fell 6.6%, with one regression. This small set does not show stable wins. Small measurements before the mixed-only exclusion.

Rejected: unconditional direct single reads took 10.552/10.113 s in first-access copy phase vs 2.589/3.048 s baseline. Buffered forced reads 10.417 s then 0.617/0.648 s. First-pass delays concentrated in source opens, not sufficient to implicate any driver. Forced buffered mixed fixture passed SHA-256 audit on 533 files (500 single reads).

Mixed adaptive experiment wall 5.511/2.183/2.147 vs previous 7.927/1.567/1.818 and Robocopy 1.372/1.160/0.713. Retained prior mixed strategy after slower repeats. Separate final mixed check 4.409/1.533/2.073 with zero single reads as intended. Do not infer a mixed improvement.

PowerShell 7: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture -RepeatSource. Use -ForceSingle for the buffered experiment only, or substitute Previous -BaselineVersion 1312 for DiskRescue. Standalone: -FirstOnly Robocopy -RoboThreads 8 without simulation. Repeat with -Case Mixed.

# 1.3.12-beta · First access and USB folder publication

C: SSD, generated fixtures only, simulated USB scheduling; D: not ready. No Explorer or physical USB result. No cache flush, driver attribution or security setting changes. For 1,280 files: fresh sources for each worker, previous/new/Robocopy then reverse. Wall seconds include startup. Fast Copy checks sizes, benchmark checks count and total bytes; separate tests check content.

| Worker | Wall seconds | Copy plus publication seconds |
|---|---|---|
| 1.3.11 | 6.026 / 6.924 | 4.247 / 6.556 |
| 1.3.12 | 3.724 / 5.718 | 3.501 / 5.362 |
| Robocopy /MT:8 | 0.666 / 1.279 | — |

Mean copy including publication fell 18.0%. Old first startup 1.678 s. Old cumulative file rename costs 1265/1604 worker ms; new batch validation and publication 16/17 elapsed ms. These timers overlap differently. Open times also varied, so the entire improvement cannot be attributed to publication.

Same-source experiment (separate fixture per method, new destination and process per pass): preview wall 2.788 / 1.298 / 1.137 s vs Robocopy 1.501 / 0.941 / 0.865 s. Preview open p95 29 / 1 / 1 ms. Opens >=10 ms: 1044 / 0 / 0. Aggregate writer queue waits 4488 / 19 / 18 ms. Protective source opens precede separate CopyFileW data operations. First access clearly contributes to queue starvation; this does not isolate a filter or cache. Four writers maximum vs eight requested for Robocopy, plus per-file checks and journaling.

10,000 fresh files per tool, one run each: 38.277 s vs 10.550 s Robocopy. All 10,000 validated, one commit (84 ms), 6,625 guard opens >=10 ms; cumulative guard open 265.304 worker seconds, metadata 0.360, native copy 64.047. Do not add overlapping worker timings. The target of consistently beating Robocopy has not been met.

PowerShell 7: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture. Add -RepeatSource for three passes. Substitute Previous -BaselineVersion 1311 for DiskRescue for the old build. Standalone: -FirstOnly Robocopy -RoboThreads 8 without -UsbFixture. Use -Case Small for 10k.

# 1.3.11-beta · Source-open budget

2026-12-18, local C: SSD with simulated USB scheduling, not flash hardware. D: not ready. Fresh generated folders without cache flush. No Explorer run. Per workload: saved 1.3.10, candidate, standalone Robocopy /MT:8 then reverse. Wall includes startup. Phase excludes launch/scan/reporting. SHA-256 audit outside timing on second candidate mixed run; all runs check size and count.

| Workload / version | Wall seconds | Copy phase seconds | Peak open ms |
|---|---|---|---|
| 1280 small / 1.3.10 | 6.546 / 4.028 | 2.949 / 3.837 | 226 / 306 |
| 1280 small / 1.3.11 | 2.657 / 3.579 | 2.457 / 3.268 | 70 / 145 |
| 1280 small / Robocopy | 0.689 / 0.729 | — | — |
| 533 mixed / 1.3.10 | 2.671 / 6.560 | 2.128 / 6.150 | 164 / 142 |
| 533 mixed / 1.3.11 | 5.035 / 2.872 | 2.845 / 2.592 | 89 / 77 |
| 533 mixed / Robocopy | 5.525 / 9.876 | — | — |

Small copy phase mean fell 15.6%; first old worker startup 3.512 s. Small measurements precede the mixed-only policy exception. Mixed uses the original 12-worker policy for 128+ small entries: mixed results vary too much to infer a speedup (new first status 2.079 / 0.204 s). Raw Robocopy won both small comparisons. Two runs cannot establish stability.

Exploratory 350 ms tuning sweep on 1280 small files (12,8,6 then reverse). Copy seconds and p95 successful prepared handle open latency (rounded up to ms, capped at 1000):
- 12: 3.996 / 3.346 s; 123 / 88 ms
- 8: 3.462 / 3.575 s; 63 / 54 ms
- 6: 3.254 / 4.037 s; 34 / 43 ms

Eight balanced tail latency and overall time here. Rejected across-the-board eight: mixed phase 4.094 / 5.786 s vs previous 3.537 / 4.769. No security setting changes. No driver attribution from this experiment.

Reproduce: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture (optional -OpenBudget 6, 8 or 12). Use Previous -BaselineVersion 1310 for the saved worker, or -FirstOnly Robocopy -RoboThreads 8 without simulation. Repeat for Mixed. Use -Audit to check hashes.

# 1.3.10-beta · Overlapping source waits

2026-12-18. C: SSD only; new synthetic fixtures, no cache flush, USB scheduler simulation for both previews. D: was not ready. Not a physical USB or Windows Explorer result. Per workload: previous, new, standalone Robocopy /MT:8 and reverse. Seconds, wall includes startup. Copy excludes scan, startup and final reporting.

| Workload / version | Wall (two runs) | Copy phase | Peak source open ms |
|---|---|---|---|
| 1280 small / 1.3.9 | 7.445 / 5.369 | 5.126 / 5.051 | 32.6 / 39.0 |
| 1280 small / 1.3.10 | 5.532 / 2.927 | 3.875 / 2.638 | 238.6 / 220.5 |
| 1280 small / Robocopy | 0.636 / 0.842 | — | — |
| 533 mixed / 1.3.9 | 3.656 / 5.725 | 3.323 / 5.279 | 29.1 / 106.5 |
| 533 mixed / 1.3.10 | 3.647 / 4.897 | 3.355 / 4.594 | 340.3 / 283.1 |
| 533 mixed / Robocopy | 4.136 / 4.157 | — | — |

Mean copy phase fell 36.0% small and 7.6% mixed. Mixed first copy phase slightly regressed. Robocopy won both small trials and one mixed trial. Startup to first status 2240 vs 1585 ms on first small runs. All trials checked file count and total bytes. Second new mixed trial SHA-256 audited outside timing.

Opening guards still dominates worker time. Small new runs accumulated 44337 / 22264 ms opening vs 37 / 36 ms metadata and 6338 / 572 ms waiting for prepared files across writers. Worker times overlap. Peak open latency increased: this hides waits, not faster individual opens. No fallback opens in these samples. Filter services running and prior ETW callbacks do not establish causation; per-volume filter listing denied. No new driver-level trace or security setting changes.

PowerShell 7: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture. Substitute Previous -BaselineVersion 139 for DiskRescue with the saved 1.3.9 executable. For standalone use -FirstOnly Robocopy -RoboThreads 8 without -UsbFixture. Repeat for Mixed. Use -Audit for content verification.

# 1.3.9-beta · USB Turbo scheduler simulation

2026-12-18. Local C: SSD, generated fixtures only. The removable device was not ready. No physical USB or Explorer measurement. Preview simulation selects the scheduler, not USB hardware, volume checks or flash write behavior. Both guard modes use the same new scheduler, not an old-version comparison. Fresh fixtures, no forced cache flush, launch included in wall time.

| Workload / mode | Wall seconds | Copy phase seconds | Cumulative guard open / metadata ms |
|---|---|---|---|
| 1280 small, buffered guard | 8.503 / 7.135 | 6.654 / 6.818 | 18840/43, 18715/47 |
| 1280 small, unbuffered guard | 5.494 / 4.924 | 5.254 / 4.698 | 13012/34, 11310/33 |
| 1280 small, Robocopy /MT:8 | 0.682 / 0.781 | — | — |
| 533 mixed, buffered guard | 4.448 | 4.048 | 7834/18 |
| 533 mixed, unbuffered guard | 4.018 | 3.657 | 4785/15 |
| 533 mixed, Robocopy /MT:8 | 1.462 | — | — |

Small order as listed then reversed. First buffered startup 1.761 s. Mean copy phase fell 26.1%; mixed 9.7% in one trial. Mixed unbuffered outputs SHA-256 audited outside timing. Other benchmark runs check count and total bytes. These results fall short of Robocopy. Timings overlap across workers. Guard opening dominates measured worker time, not metadata validation. Unbuffered applies to the protective handle only, not CopyFileW. Existing ETW shows callbacks but cannot identify a responsible filter. Per-volume filter query denied; service state is not causality. No protection settings changed.

Reproduce in PowerShell 7: scripts/benchmark.ps1 -Preview -Case SmallSample -FirstOnly DiskRescue -UsbFixture (add -BufferedGuard for control). Use -Case Mixed -Audit for mixed content checks. For comparison replace -FirstOnly DiskRescue -UsbFixture with -FirstOnly Robocopy -RoboThreads 8. Use default local temp paths. The final preview also explicitly excludes simulated USB from SSD-only lane expansion; these new-folder runs did not trigger expansion.

# 1.3.8-beta · Folder planning and publication

2026-12-18, system SSD, Fast Copy. Fresh synthetic SmallSample (1,280 files, 4–256 KiB) per run. No cache flush. Existing means an empty directory created before timing, not a populated merge. Each group ran top to bottom then in reverse. Times in seconds include startup and scan. Size/count checked; separate tests compare hashes and preserve conflicting files and directories.

| Destination / method | First | Reverse | Mean |
|---|---:|---:|---:|
| Existing / 1.3.7 | 4.227 | 2.832 | 3.530 |
| Existing / 1.3.8 | 2.391 | 2.569 | 2.480 |
| Existing / Robocopy /MT:8 | 0.697 | 0.726 | 0.712 |
| New / 1.3.8 | 2.131 | 2.008 | 2.070 |
| New / Robocopy /MT:8 | 0.632 | 0.647 | 0.640 |

Existing: first status 1617/189 ms before vs 163/225 ms after. Do not attribute startup variance to the optimization. Scan 110/251 vs 88/102 ms. Copy 2456/2394 vs 2129/2259 ms (9.5% lower mean with indexing, ancestor reuse and 14 vs 8 lanes combined). One folder indexed per run. No bulk replacement of existing folders.

New: 1,280 validated and one folder commit per run, 13/10 ms in publication including bookkeeping. Source opens dominate cumulative worker time (18.86/17.55 worker-seconds vs native copy 5.88/6.15); workers overlap. These measurements do not isolate the cause of open delays. Neither case beats standalone Robocopy. Two trials do not establish stability or predict USB performance.

Reproduce: scripts/benchmark.ps1 -Case SmallSample -Preview -RoboThreads 8 -FirstOnly DiskRescue (or Robocopy); add -Existing for existing folders. Previous requires -BaselineVersion 137 and the saved baseline executable.

# 1.3.7-beta · Source lock scheduling

2026-12-17, local system SSD. New generated 1,280-file directories per method (4–256 KiB), no cache flush. Fast Copy, new output directory, size/count checked. Separate safety tests check contents. Wall times include launch and scan. Order below then reversed. Baseline is the saved 1.3.6 preview.

| Seconds | First | Reverse | Mean |
|---|---:|---:|---:|
| Guarded 1.3.6 | 8.327 | 7.984 | 8.156 |
| Guarded 1.3.7 | 9.570 | 7.301 | 8.436 |
| Default 1.3.6 | 3.538 | 2.593 | 3.066 |
| Default 1.3.7 | 2.749 | 2.321 | 2.535 |
| Standalone Robocopy /MT:8 | 0.899 | 0.998 | 0.949 |

Default elapsed dropped 17.3% in this pair. Guard preparation changed from 6.694 / 6.178 s to 6.490 / 5.882 s (3.9% lower mean), but guarded end-to-end time increased 3.4%. First status latency was 1.729 / 0.151 s on new guarded vs 0.157 / 0.150 s on old. First startup is not excluded. New guarded Robocopy processes took 1.188 / 1.137 s. Source-open peak 266.5 / 228.4 ms. The high variance and two trials do not support a stable speedup claim. No USB performance inference.

Tested and rejected: 20 default lanes, 16 or 24 simultaneous guard opens and 256-file batches. The chosen 14 default lanes apply only to large eligible flat small-file folder copies. The optional backend caps dedicated guard workers at 12 and waits for them before copying. No change to file sharing, reparse checks, size/time validation, publication or verified copy. Cumulative open times overlap; do not add them to wall times.

Repeat scripts/benchmark.ps1 -Case SmallSample -Preview -RoboThreads 8 -BaselineVersion guard136 -FirstOnly Guarded with OldGuarded, Previous, DiskRescue, and Robocopy; baseline comparisons need build/baseline-guard136/DiskRescue.exe.

# 1.3.6-beta · Optional Robocopy backend

2026-12-17, local system SSD. Independent newly generated single folders per run, 1,280 files (4–256 KiB), new destination, Fast Copy. First pass in table order, second reversed. Includes worker launch and scan, not generation or cleanup. Count and total bytes checked. Separate tests hash Unicode files. No forced cache flush, USB results or stable win claim.

| Seconds | First | Reverse | Mean |
|---|---:|---:|---:|
| DiskRescue with Robocopy | 7.569 | 7.273 | 7.421 |
| Standalone Robocopy /MT:8 | 1.042 | 1.011 | 1.027 |
| DiskRescue default | 3.221 | 3.527 | 3.374 |
| Prior preview | 4.468 | 3.752 | 4.110 |

Default saved 17.9% on average vs prior preview. The optional backend took 6.395 s longer than standalone. Source protection took 5.276 / 5.331 s, Robocopy subprocesses 1.747 / 1.475 s, staged validation and publication 0.021 / 0.021 s. The difference includes process startup, explicit filename batches and job tracking, not just validation. Lock wait includes protection, do not add them. Lookahead locking was tested and removed because overlap did not establish a reliable benefit.

Run scripts/benchmark.ps1 -Case SmallSample -Preview -RoboThreads 8 -FirstOnly Guarded. Repeat with Robocopy, DiskRescue, and Previous -BaselineVersion pre136 (requires saved previous binary). Guarded rejects fallback for timing.

# Deep ETW follow-up · Scheduling and close (2026-12-17)

8 s isolated WPR kernel collection with FilterIO/Init, FileIO/Init, CSwitch and ReadyThread. Pre-change 16-lane preview, then Robocopy /MT:8, separate 512 × 32 KiB local fixtures. Trace removed after local aggregation. File spans pair tracked starts and operation ends by IRP. Include directory probes; late closes on other threads may be missing. Summed milliseconds overlap across threads and must not be added to wall time.

| Cumulative matched spans (ms) | Preview | Robocopy |
|---|---:|---:|
| Source create/open | 1087.95 | 8.63 |
| Source cleanup / close | 37.25 / 3.32 | 2.36 / 2.94 |
| Destination create/open | 339.22 | 174.10 |
| Destination cleanup / close | 223.13 / 103.95 | 80.36 / 2.78 |

The preview copy phase took 915 ms; its guard-open API plus validation accumulated 9659 ms, much more than the kernel source-create spans. Source opens included 512 extra read-only-share guards. Tracked scheduling transitions suggest roughly 726 ms switched out before wake during preview source opens, and about 531 vs 21 ms ready-to-run delay across tracked operations (approximate thread association, not exclusive CPU time). Filter callbacks were present; proximity to a context switch cannot assign the delay to a driver. No filter or protection was disabled.

Rejected experiments: overlapped guard opens and direct MoveFileExW publication. With the latter, 1,280 fresh files took 2.854 / 3.865 s vs 1.3.5 at 2.965 / 3.833 and Robocopy at 0.876 / 1.417. Guard disposal accumulated 45 / 42 ms, rename 6166 / 5207 ms and guard opening 22595 / 36334 ms. No consistent win. Retain separate guard-close and rename counters, existing no-overwrite publication, and previous scheduling policy. No claim of speedup over prior preview.

# ETW follow-up · Selected small files (2026-12-17)

14 s Microsoft-Windows-Kernel-File trace (0x3C0), separate 320 × 16 KiB fixtures, baseline first, then Robocopy /MT:8. Paired Create (12) with OperationEnd (24) by IRP, filtering starts by process and fixture path. No pending tracked requests at end. Raw trace removed for privacy.

| Per 320 files | DiskRescue 1.3.5 | Robocopy |
|---|---:|---:|
| Source opens / cumulative ms | 960 / 50.13 | 320 / 4.44 |
| Destination opens / cumulative ms | 1280 / 93.81 | 960 / 102.59 |
| Destination creation subset / cumulative ms | 320 / 77.56 | 320 / 77.88 |

The extra source opens are measurable, but kernel event spans are not whole API calls. These timings alone do not explain the 589 ms DiskRescue copy phase. This profile does not isolate filter drivers, scheduler delays or rename cost. Narrowing requested access did not improve timings and was reverted.

Preview: bound the shared-parent enumeration to twice the selection count, use only exact selected paths and retain individual lookup fallback and copy-time validation. Allow 16 lanes only on uncapped, pinned flat selections of at least 256 queued sub-MiB files in Fast Copy on the same eligible system NTFS drive. No single-open experiment enabled during timing.

| Fresh 1,280 files (4–256 KiB), seconds | Run 1 | Run 2 |
|---|---:|---:|
| Preview | 2.774 | 2.654 |
| 1.3.5 | 3.121 | 3.462 |
| Robocopy /MT:8 | 0.749 | 1.203 |

Order: preview/baseline/Robocopy then baseline/preview/Robocopy. Each used a separate generated set. Explicit paths vs equivalent Robocopy directory; counts and sizes checked, not timed SHA. First status 181/242 ms vs 281/188 ms. Copy phase 2468/2258 ms vs 2721/3106 ms. Mean total elapsed fell 17.5%, but peak source-open wait rose to 447/102 ms vs 53/70 ms. An earlier prototype took 4.421 s including 2.027 s to first status. Higher concurrency overlaps waits, not a fix for their origin. 108 tests passed including exact contents, resume, collision and worker cap. No USB or stable superiority claim.

# Preview experiment · Single-open NTFS copy (2026-12-17)

Decision: **keep 1.3.5-beta as default**. Separate fresh C: fixtures per run, 1,280 synthetic files (4–256 KiB), process startup included. Explicit selection vs equivalent directory for Robocopy. SHA-256 comparison after timing passed for all 7,680 output files. Not a USB or reboot test.

| Seconds | Run 1 | Run 2 |
|---|---:|---:|
| 1.3.5-beta | 3.199 | 2.979 |
| Single-open preview | 3.619 | 3.449 |
| Robocopy /MT:8 | 0.765 | 0.663 |

Both preview runs used the locked handle for all 1,280 source reads. 877 and 875 initial opens took at least 10 ms. Accumulated open time across eight lanes was 17.959 and 16.719 s, versus 15.411 and 14.530 s on baseline. Removing the second path-based open did not solve first-open latency. These samples cannot attribute delays to a specific filter or device. 108 preview tests passed including tail bytes, timestamps, no overwrite and named-stream fallback.

Reproduce from PowerShell 7 with build/baseline-135/DiskRescue.exe and the standard build present. Only preview builds honor this opt-in. Use a disposable shell.

```powershell
./scripts/build.ps1 -Preview
$env:DISKRESCUE_SINGLE_OPEN='1'
foreach ($tool in 'Previous','DiskRescue','Robocopy','DiskRescue','Previous','Robocopy') {
    ./scripts/benchmark.ps1 -Case SmallSample -SelectFiles -Preview -RoboThreads 8 -Audit -FirstOnly $tool
}
```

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
