# Changelog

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
