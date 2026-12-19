# Changelog

## 1.4.0-beta — Guided practice

- Separate resumable transfer and recovery practice, bilingual button help and safety reminders.
- Explicit read confirmations, machine-readable controls and private download instructions. No new transfer engine.

## 1.3.17-beta — Adaptive UI

- Home, File Transfer and recovery controls adapt to available workspace. Narrow windows reflow controls; short windows scroll.
- System DPI determines the initial scale. Resize does not restart workers or rebuild the file selection.
- Transfer, verification and recovery algorithms are unchanged.

## 1.3.16-beta — Simple and Advanced recovery output

- Simple Mode groups recovered files by their original folder structure. Reports and resume data are kept under `_DiskRescue`.
- Advanced Mode retains separate categories for originals, repairs, partial results, review and reports.
- Keep the Windows desktop release separate from the optional Rust 1.4.0-alpha transfer experiments. No performance advantage over Robocopy is guaranteed.

## 1.3.15-beta — Long recovery paths

- Shorten generated output paths before Windows directory or partial-file limits. Preserve original logical paths in recovery journals and Smart reports.
- Add a read-only USB retry command for ERROR rows on the matching volume. Verify the copy before publication.

## 1.3.14-beta — Adaptive source concurrency

- Tune eligible small-only source opens independently of USB writes. Keep the previous mixed policy.
- Report time to the first 64 successful prepared opens, concurrency changes and per-size phase times.
- Cover concurrency floors, caps and mixed-mode isolation.

## 1.3.13-beta — Adaptive single-handle reads

- Reuse the locked source handle for eligible warm small-file transfers. Pool aligned buffers per job and release them after dispatch.
- Keep Windows copy for unsupported streams and special attributes. Keep mixed workloads on the previous default after regressions in repeat runs.
- Test stream preservation, exact pooled reads, verified-mode isolation and guard reuse.

## 1.3.12-beta — USB batch publication

- Validate eligible small-file transfers by directory enumeration and publish with a no-replace folder rename. Preserve source guard checks and destination volume checks.
- Count staged completions for adaptive writer scheduling. Cover locked files and existing directory collisions in simulation.
- Add -RepeatSource for repeated access with independent worker processes and fresh destinations.

## 1.3.11-beta — Bounded source concurrency

- Prepare eligible small-file runs inside directory trees while keeping each source path pinned separately.
- Reduce simultaneous opens, sample prepared writer performance every 350 ms, and measure the 95th percentile of successful prepared opens.
- Add grouped hash and manual concurrency limit tests, plus a local-only benchmark sweep option.

## 1.3.10-beta — USB source preparation

- Overlap bounded source opens with USB writes, retaining share guards and per-file checks.
- Track prepared opens, fallback and writer wait. Exercise exclusive locks, retry, cancellation and handle cleanup.

## 1.3.9-beta — USB Turbo Engine

- Schedule eligible removable Fast Copy transfers by file size and adapt concurrency to throughput and latency.
- Use unbuffered guard opens for small NTFS system-drive sources, retaining the same share restrictions and metadata checks.
- Add preview-only scheduler simulation, buffered guard controls and phase tests. No physical USB speed claim.

## 1.3.8-beta — Folder planning and publication

- Bound destination enumeration, reuse ancestor guards for flat merges and keep no-overwrite moves.
- Count validated entries and directory commits; handle competing directory creation at publication.
- Add existing-directory benchmarks and collision, retry and batch-count tests.

## 1.3.7-beta — Source guard scheduling

- Prepare optional Robocopy source locks with bounded dedicated workers and report slow opens and peak delay.
- Tune eligible flat small-file folder copies and add old/new guarded comparisons. See docs/performance.md for measured limitations.

## 1.3.6-beta — Optional guarded Robocopy

- Added an opt-in Windows copy backend for eligible flat folder transfers and separate timing for source locks and native copying.
- Increased default parallelism for large small-file folder batches. See docs/performance.md for tradeoffs.

## 1.3.5-beta — First-open diagnostics and small-file transfer

- Split native source-open wait from metadata checks and report slow opens and peak latency.
- Optimize the protection handle for eligible local NTFS small files without relaxing source sharing or changing data reads. See [measurements](docs/performance.md).

## 1.3.4-beta — Multi-selection and first-copy diagnostics

- Reuse metadata for eligible same-parent selections. Revalidate each opened source, check the destination before each copy and keep exclusive publication.
- Measure source opening, native copy, and individual publication separately. The benchmark now uses 1.3.3-beta as its default baseline.
- Add exact content, restart and collision tests for 320 explicitly selected files. See [first-use results](docs/performance.md).

## 1.3.3-beta — Startup and small files

- Show the workspace before loading recent transfers. Deduplicate large selections in input order and stop obsolete selection scans.
- Use checked directory handles for eligible batches with per-file fallback, combine metadata queries under the source read lock, and shorten successful fast-copy journal entries.
- Check late collisions and keep existing files. Verified Copy still rereads the destination. See [timings and limits](docs/performance.md).

## 1.3.2-beta — Small-file batches

- Fast Copy can stage a flat folder of many small files and publish it with one directory rename after checking names and lengths. Existing folders, Verified Copy and recovery keep their original paths.
- Prepare completion records on the copy lanes. Record success only after publication. Keep the eight-worker ceiling.
- Add regression tests for Unicode, mixed sizes, locked inputs, pause/retry, existing folders and late collisions. Add post-timing SHA-256 auditing to the benchmark.

## 1.3.1-beta — File Transfer performance

- Reuse directory metadata and worker lanes, and serialize transfer records outside the shared write lock.
- Start parallel work on low-seek-cost volumes without a WMI inventory. Keep conservative limits for unknown devices.
- Extend native Fast Copy below 16 MiB, preserve exclusive output publication, and request allocation without extending file length for fresh large copies when space permits.
- Add mixed batch, hash, collision, journal and preallocation regression tests. See [measurements and limitations](docs/performance.md).

## 1.3.0-beta — File Transfer

- English-first workspace with a persisted language choice and separate transfer and recovery screens.
- Non-elevated local copy worker, adaptive scheduling, collision-safe names, optional SHA-256 and resumable checkpoints.
- Transfer history, live rate chart, pause, cancel, skip and retry. No source deletion.
- Bounded exFAT read merging with error fallback. Background indexing and search; existing recovery journals remain compatible.
- Synthetic benchmark script, additional transfer regressions and offline screenshots.

## 1.2.0-beta — local release candidate

- Public source layout, author and version metadata, bilingual documentation.
- Pinned PDF dependencies and a Windows build, test and packaging workflow.
- Synthetic tests instead of user-specific samples. Legacy 1.1 job markers retained for compatibility.
- Safety regression checks for archive paths, active extensions, remote paths and CSV cells.

## 1.1

Smart Recovery, local copy inspection and offline repair candidates.

## 1.0

Read-only USB/image diagnostics and exFAT extraction.
