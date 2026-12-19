# DiskRescue Windows transfer lab

The default diskrescue-lab worker is **not a recovery tool**. The production app does not
invoke it. Use synthetic data in a private C: temporary directory. Do not use
the worker on untrusted trees. It has no recovery journal or resume support,
and only handles flat benchmark files, their data and modification times.

With the current preview built, run from the repository root (PowerShell 7):

    cargo test --offline --manifest-path rust-engine/Cargo.toml
    cargo build --offline --release --manifest-path rust-engine/Cargo.toml
    ./scripts/benchmark.ps1 -Preview -CompareRust -FreshSources -Case Small1000 -RoboThreads 8 -Rounds 3 -Audit -AuditWorkers 8

Each method gets freshly generated inputs. Order rotates. SHA-256 checks
run outside the copy timer. Fresh inputs do not imply cold disk caches.
The worker locks each source against writing and deletion, checks handle
metadata, writes exclusively into a staging directory and checks names and
sizes before publishing without replacement. The harness cleans fixtures.
Only 4 KiB multiples qualify for unbuffered reads; unsupported open flags
fall back to buffered reads. The timing fields are summed across workers;
open includes source metadata validation, not just the Windows open call.

## Local observations (2026-12-18)

Median seconds for 1,000 files (4 to 256 KiB), three rounds per series:

| Source strategy | Rust (8) | Preview (14) | Robocopy /MT:8 |
| --- | ---: | ---: | ---: |
| Buffered single handle (prior experiment) | 7.904 | 3.446 | 0.746 |
| Aligned single handle | 5.562 | 3.315 | 0.837 |

All 18,000 output hashes matched. The series were separate runs, not
paired samples. Neither result warrants switching production engines.
Aligned Rust cumulative open/validation times were 34.263, 29.808 and
31.970 worker-seconds. Separate handle creation from metadata timing
before attributing the delay to any Windows component.

## Split timing and native copy experiment

Append `-RustWorkers 14 -RoboFirst -RustMode aligned` or replace aligned
with `kernel` for the optional Windows 11 native copy worker. It uses
relative synchronous opens with copy intent on both ends, preallocation,
and NtCopyFileChunk in chunks up to 4 MiB. An unavailable API, short
transfer or failed validation stops publication. No production fallback
is implied. The default remains aligned with eight workers.

| 1,000 files, three rotations | Rust (14) | Preview (14) | Robocopy /MT:8 |
| --- | ---: | ---: | ---: |
| Aligned | 5.016 | 3.415 | 0.820 |
| Kernel | 2.907 | 3.263 | 0.848 |

18,000 additional output hashes matched. Kernel Rust times: 3.147,
2.907, 2.427 seconds. The new open timer excludes metadata checks.
Median summed worker-seconds for source open fell from 47.299 to
0.831; metadata and destination path preparation took 0.128 and 0.094.
Destination creation rose from 8.394 to 16.925. Kernel read and write
are a single operation, reported together with timestamp preservation.
Several factors changed together; these figures do not isolate a driver
or prove a language advantage.

## Destination creation controls (2026-12-18)

Use the Small1000 command above with four rounds instead of three and
append `-RustWorkers 14 -RoboFirst -RustMode allocation` or substitute
`contention`. Each method occupies each order position once. Rust is the
kernel baseline. RustGrow passes a null AllocationSize but retains exclusive
FILE_CREATE. RustSerial gates only destination creation, not data copying.
The queue field is cumulative worker time, not elapsed wall time.

| Control | Kernel | Variant | Preview | Robocopy /MT:8 |
| --- | ---: | ---: | ---: | ---: |
| Allocation | 2.591 | 2.561 | 3.317 | 1.000 |
| Contention | 3.933 | 4.729 | 3.924 | 1.080 |

Median seconds, 32,000 output hashes matched across both series. Grow
won 2/4 against kernel; serial won 1/4 with 31.867–66.928 summed seconds
in the queue. Kernel beat Robocopy in only 1/8 rotations (Robocopy took
5.070 seconds that round). Neither variant warrants automatic selection.
Compare only within a series given the large baseline drift.

## Bounded handoff (2026-12-18)

Use `-RustMode handoff -RustWorkers 14 -Rounds 4 -RoboFirst` with
Small1000 (replace the original rounds argument). The parallel kernel
baseline and pipeline each have 14 workers. Ten prepare file pairs and
four consume them in pipeline mode. A bounded channel holds at most 14
additional pairs; ownership of both locked handles moves with each job.
Calls remain synchronous per thread; this is not IOCP. Publication
requires all workers to succeed and the staging inventory to match.

| Case | Pipeline | Kernel | Preview | Robocopy /MT:8 |
| --- | ---: | ---: | ---: | ---: |
| Small1000, 4 rotations | 3.977 | 3.812 | 6.082 | 1.064 |
| Mixed, 3 rotations | 3.494 | not run | 3.466 | 1.674 |

Median seconds. SHA-256 matched for 16,000 and 4,797 outputs respectively.
Small1000 pipeline won 2/4 against kernel, 0/4 against Robocopy.
Mixed used `-RustMode pipeline -RustWorkers 14 -RoboFirst` and the preview
selected eight workers. Pipeline lost 3/3 to Robocopy. Between series
the combined queue counter was split and unused kernel buffers removed.
Mixed send/receive worker-seconds were 7.665/3.507, 8.406/9.256 and
6.471/6.197; these include synchronization and end-of-batch waits.
Keep the fixed split experimental.

## Overlapped completion ports (2026-12-18)

Run Mixed with `-CompareRust -RustMode asyncCompare -RustWorkers 8 -RoboFirst
-Rounds 4 -FreshSources -RoboThreads 8 -Audit -AuditWorkers 8 -Preview`.
Each worker owns a completion port and up to four independent file pairs.
Idle slots draw from the common file index. Each outstanding packet owns
the source lock, exclusive output, offsets and a reusable 512 KiB buffer.
Windows ReadFile/WriteFile operations alternate within each file. On short
I/O or job failure, the lane drains already submitted operations and the
batch is not published. This is a lab worker only, not a recovery backend.

| Elapsed seconds | R1 | R2 | R3 | R4 | Median |
| --- | ---: | ---: | ---: | ---: | ---: |
| Rust IOCP | 6.364 | 5.540 | 6.414 | 5.334 | 5.952 |
| Rust kernel | 2.853 | 3.663 | 2.558 | 2.646 | 2.750 |
| Preview | 3.105 | 4.275 | 1.800 | 2.502 | 2.803 |
| Robocopy | 1.865 | 1.874 | 1.188 | 1.810 | 1.838 |

8,528 hashes matched. IOCP worker-seconds by rotation: source opens
30.371/23.699/23.322/25.736; creates 7.178/3.956/4.467/4.414; completion
waits 0.342/5.443/6.219/3.280. Kernel source opens took only
0.837/1.737/0.487/0.553. Open flags, copy APIs and scheduling differ;
this does not isolate IOCP overhead. Do not enable this combination by default.

## Largest file first (2026-12-18)

Run the Mixed asyncCompare command with `-RustMode leadCompare` instead.
RustLead moves the largest file (minimum 16 MiB) to the front while
preserving the remaining order. Kernel stays in directory order.
All 8,528 SHA-256 checks matched.

| Elapsed seconds | R1 | R2 | R3 | R4 | Median |
| --- | ---: | ---: | ---: | ---: | ---: |
| Lead | 5.107 | 3.440 | 3.819 | 3.209 | 3.629 |
| Kernel | 3.759 | 3.875 | 3.353 | 3.554 | 3.657 |
| Preview | 3.418 | 3.319 | 3.125 | 2.305 | 3.222 |
| Robocopy | 0.994 | 5.349 | 1.493 | 1.327 | 1.410 |

Time from the last smaller file to the 256 MiB file finishing fell
from 674/529/476/573 ms to 606/227/397/274 ms. Lead won only 2/4
on total time against kernel, 0/4 against Preview and 1/4 against
Robocopy. Keep directory order as the default.

## Bounded close queue (2026-12-19)

    ./scripts/benchmark.ps1 -Preview -Case Small1000 -CompareRust -FreshSources -RoboThreads 8 -RustMode closeCompare -Rounds 4 -Audit -AuditWorkers 8

RustClose uses seven copy workers and one closer with a 16-pair queue.
All threads join before stage validation and publication. Its close column
includes both producer handoff waits and receiver close time, summed.

| Seconds | R1 | R2 | R3 | R4 | Median |
| --- | ---: | ---: | ---: | ---: | ---: |
| RustClose | 0.790 | 1.042 | 0.790 | 0.993 | 0.892 |
| Rust kernel | 1.109 | 1.027 | 0.809 | 0.933 | 0.980 |
| Preview (14 lanes) | 1.169 | 13.399 | 1.173 | 1.237 | 1.205 |
| Robocopy /MT:8 | 0.478 | 0.546 | 0.511 | 0.444 | 0.495 |

All 16,000 SHA-256 checks matched. RustClose won only 2/4 vs kernel
and 0/4 vs Robocopy. Kernel destination creation took 1.633–4.796 summed
worker seconds vs 0.151–0.309 for close. Investigate creation concurrency
before adopting a closer. The preview outlier is unexplained.

## Four concurrent destination creates (2026-12-19)

Repeat the close queue command with `-RustMode fourCompare`. RustFour
keeps eight workers but admits only four simultaneous destination opens.
The permit drops on create success or error, before copying bytes.

| Seconds | R1 | R2 | R3 | R4 | Median |
| --- | ---: | ---: | ---: | ---: | ---: |
| RustFour | 0.645 | 0.766 | 0.618 | 0.918 | 0.705 |
| Rust kernel | 1.172 | 0.823 | 0.865 | 0.939 | 0.902 |
| Preview (14 lanes) | 1.211 | 1.731 | 1.305 | 1.532 | 1.418 |
| Robocopy /MT:8 | 0.485 | 0.468 | 0.456 | 0.438 | 0.462 |

16,000 SHA-256 checks passed. RustFour beat kernel 4/4 but Robocopy
0/4. Summed queue waits: 1.542/2.058/1.534/1.945 s. Including those
waits, destination creation consumed less worker time only in rounds
1 and 3. Compare with four unrestricted workers before generalizing.
No change to the default or production engine.

## Worker count versus admission control (2026-12-19)

    ./scripts/benchmark.ps1 -Preview -Case Small1000 -CompareRust -FreshSources -RoboThreads 8 -RustMode widthCompare -Rounds 4 -Audit -AuditWorkers 8

This four-way rotation replaces Preview with a four-worker kernel control.
All 16,000 SHA-256 checks matched.

| Seconds | R1 | R2 | R3 | R4 | Median |
| --- | ---: | ---: | ---: | ---: | ---: |
| RustHalf (4 workers) | 0.741 | 0.683 | 0.912 | 0.642 | 0.712 |
| RustFour (8, 4 creates) | 0.889 | 0.832 | 0.995 | 0.905 | 0.897 |
| Rust (8 workers) | 1.237 | 0.760 | 0.810 | 0.911 | 0.861 |
| Robocopy /MT:8 | 0.529 | 0.528 | 0.422 | 0.423 | 0.475 |

Four workers beat the gate 4/4, unrestricted eight 3/4 and Robocopy
0/4. The gate advantage over eight did not reproduce. After this series
the worker gained wall-us counters for setup, work through thread join,
stage validation and publication. They exclude process startup and exit;
continue comparing the full elapsed time, not just worker counters.

## Phase comparison (2026-12-19)

Repeat widthCompare with `-RustMode phaseCompare`. For 1,000 files,
four-rotation median seconds were 0.977 (two workers), 0.759 (four),
0.961 (eight) and 0.458 (Robocopy /MT:8). All 16,000 hashes matched.
Eight-worker copy time alone was 620–785 ms. Setup, verification and
publication alone do not explain the gap. No production policy change.

## Separate tree-copy experiment

The optional Windows 11 x64 tree-copy binary copies a trusted local directory
to a new root-level Final-…-Rust8 directory on another drive using eight
native kernel workers. It is separate from the synthetic lab harness and
is not a recovery or backup utility. Check disk identity and free space
independently. It refuses existing destinations and reparse points. It
copies ordinary file contents and modification times, not permissions,
alternate streams or directory timestamps. Errors can leave a partial
tree. Never run against the only copy of important data. Validate names,
sizes and SHA-256 externally; no resume or automatic cleanup.
