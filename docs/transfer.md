# File Transfer / 文件传输

**1.3.14 beta — Source scheduling.** Eligible small-only USB Turbo groups start with four active openers. Each 64 successful opens, reduce concurrency by two if at least eight took 40 ms or longer or if writers spent little time waiting. Otherwise increase by two up to the existing group limit. The single-handle gate still requires 60 opens within 2 ms each. Mixed jobs keep their former source budget. No extra file probes or changes to write limits, checks or retry rules.

纯小文件任务从 4 路预打开开始，每 64 次成功打开根据延迟和写入线程等待情况调整，最多 8 路。混合任务保留原有预打开策略。此优化不改变校验、重试和写入上限。

**1.3.13 beta — Adaptive single-handle reads.** On eligible small-only USB Turbo runs, each group begins with the normal source guard plus Windows copy. When at least 60 of 64 successful opens finish within 2 ms, upcoming ordinary files may be read from the same protected handle. The next slow window switches future opens back. Empty or unaligned files use exact lengths. Special attributes, named streams or unsupported stream queries retain Windows copy. Verified Copy, mixed workloads and USB sources retain the prior default paths. This is a Fast Copy optimization, not content verification.

仅在符合条件的纯小文件任务中自动启用。每 64 次打开有至少 60 次不超过 2 毫秒时，后续普通文件才会共用保护和读取句柄。混合任务、从 U 盘读取、SHA-256 验证仍使用原路径。

**1.3.12 beta — USB batch publication.** In Fast Copy from the system NTFS drive, a single new flat folder with at least 64 files, all below 1 MiB, may appear only after the batch finishes. DiskRescue checks names and lengths before moving its private staging directory. Normal pause/cancel can publish completed files; disconnects or failures may leave a .dr-*.partial directory. Do not edit staging files or unplug during the transfer. Resume may recopy unpublished files. This is not a power-loss guarantee. Existing destinations, mixed sizes, explicit worker limits and SHA-256 jobs retain individual publication on USB.

从系统 NTFS 盘快速复制到 U 盘时，符合条件的新建单层文件夹会在批量核对后出现。暂停或取消可能保留已完成副本；掉盘后可能留下 .dr-*.partial 目录，恢复时可能重复制未提交文件。请勿编辑临时目录或中途拔盘。重要数据请选择 SHA-256 验证。

**Mixed workload exception / 混合任务例外:** If the queue also contains files of at least 1 MiB, groups of 128+ small files retain the 1.3.10 limit of 12 source openers and one-second tuning. USB writes remain capped at four. 含至少 1 MiB 文件的混合任务中，128 个以上的小文件组保留旧版 12 路预打开、每秒调整一次的策略，写入仍最多 4 路。

**1.3.11 beta** — Uncapped USB Turbo prepares consecutive groups of small files from the same pinnable directory on the NTFS system drive, including groups inside a tree. It uses four open workers for 64–127 files and eight for 128+, eight queued handles and at most four writers. Shorter groups use normal scheduling. Source edits can be blocked slightly earlier; pause and cancellation wait for outstanding OS calls. Fast Copy is size-checked, not content-verified.

复制多层文件夹时，同一目录连续 64–127 个小文件使用 4 路预打开，128 个以上使用 8 路，最多 4 路写入。仅限系统 NTFS 盘且可锁定源目录、未手动限速的快速复制任务。部分文件会提前禁止编辑；暂停或取消需等待正在进行的系统调用结束。重要文件请用 SHA-256 验证。

**1.3.9 beta — USB Turbo** runs automatically in Fast Copy across drives when Windows reports a removable drive and the normal device limit is four. Look for USB Turbo in the active transfer details. Small files (<1 MiB) use 1–4 lanes tuned by completions and latency; medium files use up to two lanes; files from 64 MiB run individually. Verified Copy, same-drive removable copies and devices reported as fixed do not opt in. Use Verified Copy for important data. Never use a damaged device for benchmarking.

快速复制跨盘传输时，符合条件的可移动设备会自动显示 USB Turbo。先处理小文件，再处理中等文件，最后逐个传输大文件。重要资料请选择 SHA-256 验证模式。

**1.3.8 beta** — Existing folders stay in place. For fresh single-folder Fast Copy jobs on eligible system NTFS storage, DiskRescue indexes up to 32,768 destination entries for name planning only. If listing fails or exceeds the limit it uses individual probes. Flat merges of 64+ small files can hold parent guards while checking the final folder per file. Each copy is still size-checked and moved without replacement. New flat folders can instead use one checked directory rename. Neither mode is a transactional backup.

合并到已有目录时，只用文件名快照预判冲突，仍逐个核对大小并禁止覆盖；合适的新目录可批量核对后一次提交。重要文件请使用 SHA-256 验证。

**1.3.7 beta — Prefer Robocopy /MT:8** is opt-in. Use + Folder, not + Files. Eligible: a fresh flat folder on the low-seek system NTFS drive, a new output subfolder on that drive, 64+ sub-MiB files, all files under 16 MiB, ordinary literal names. Other jobs including SHA-256, USB, existing destinations and direct selections use DiskRescue. The status line reports the actual backend. DiskRescue remains recommended for small files. For eligible batches of 256+ exclusively sub-MiB files its default folder scheduler uses up to 14 lanes, explicit selection up to 16.

Only the installed Windows system executable is used. Explicit names (up to 1,024 per batch), no mirroring or source removal. Keep the staging folder private and untouched. Sources are locked during their batch. Size and expected paths are checked before publication, not file contents. Use Verified Copy for important data. Progress advances per batch. No individual skip during a Robocopy batch. Pause/cancel or an error may leave a .dr-*.partial folder; resume can repeat unpublished work. Inspect partials separately. Do not run on a damaged drive.

**优先 Robocopy /MT:8** 默认关闭。使用「添加目录」，在系统 NTFS SSD 上选择单层文件夹，复制到尚不存在的同名子目录；至少 64 个小于 1 MiB 的文件，全部小于 16 MiB。复杂名称、已有目标、U 盘、直接多选及 SHA-256 校验等使用自主引擎。实际后端见任务状态。进度按批更新，Robocopy 批内不支持单文件跳过。暂停、取消或出错可能留下 .dr-*.partial 暂存目录，继续时可能重新复制未提交内容。请勿改动暂存目录。快速模式只核对文件名与大小；重要资料建议勾选完整校验。


For healthy, mounted local drives only. Local folders and USB disks work in either direction. No network shares, disk roots, symlinks or junction traversal. Windows must support the destination filesystem. FAT32 cannot store files of 4 GiB or larger. RAW drives belong in Data Recovery. Never run from failing media.

**Copy, not move.** Select files or folders, or drop them on the list. Swap requires a single folder. Existing folders merge, existing files are kept and new files receive numbers. The destination cannot be inside the source. Review all inputs before confirming. Files keep their names (including executable suffixes) and modification times where supported. Do not run untrusted files. ACLs, alternate data streams, encryption, extended metadata and folder timestamps are not guaranteed.

**Verification.** Fast Copy compares byte counts, not content. Verified Copy hashes the source stream and rereads the output. Recovery always retains its stronger verification and 10 GiB reserve. Transfer checks available space separately. Progress and ETA are estimates, especially when retrying, scanning or verifying.

**Resume.** Keep the source, partials and job records. Pause and Cancel both retain existing output, not roll it back. Reconnect the same disks with the same letters. On Home select a recent transfer → Resume / retry selected → review and confirm. Each run scans the selected source paths again, so new files may be included. Completed files are checked against their record. In Fast Copy, equal length and unchanged source timestamps do not rule out modified bytes. Use Verified Copy for important data.

Large files checkpoint every 16 MiB. On resume, compare partial content against source chunks before appending; mismatches start a fresh partial. Small interrupted files restart. To switch destinations on an unfinished job choose Browse, keep the old disk connected and select Yes to carry over finished files. Otherwise a new full copy starts. A second destination change starts a new job. Never edit or import other people's task files. Task names, paths and hashes under %LOCALAPPDATA%/DiskRescue/Jobs are private. Show logs opens that directory. Do not share logs unredacted.

**Slow devices.** The UI updates every 250 ms. A stall notice after 10 seconds and options after 30 seconds do not mean a hardware write has stopped. Pause waits for pending I/O. Do not unplug while writes are pending. The session blocks destination disks already opened through Data Recovery, by disk number. This is not a system-wide lock. A device that repeatedly disappears needs diagnosis.

**Scheduling.** Fast Copy uses Windows file copying below 16 MiB. At 16 MiB and above, and for Verified Copy, the worker streams data and tracks checkpoints. Files of 64 MiB or more run one at a time and may request disk space in advance. Except for the eligible batches above, the worker starts up to eight lanes on low-seek-cost fixed drives. Transfers between volumes involving removable drives start at two and can grow to four. Unknown fixed drives and same-volume removable transfers use one. These are ceilings, not throughput guarantees.

The optional Robocopy backend prepares source guards on up to 12 dedicated workers (bounded by batch size and explicit worker limit). The copy subprocess still uses /MT:8. Timing includes a wall-clock lock phase and separate cumulative worker counters; never sum the two.

可选 Robocopy 后端使用最多 12 个专用线程准备源文件保护，实际复制仍为 /MT:8。符合条件的自主引擎单层小文件夹最多使用 14 路并发，直接多选仍最多 16 路。

**Batch publication (1.3.2-beta).** Fast Copy can batch a single flat folder copied to a new location on low-seek-cost fixed volumes, with at least 64 files below 1 MiB. Files below 16 MiB are copied into a fresh sibling directory named .dr-<id>.partial. The worker checks the expected names and byte counts before renaming the directory without replacement. Larger files follow separately. An existing directory, extra entries or copy failures can require individual publication; a conflict can also pause the job. Verified Copy still hashes files individually.

Keep the source until you verify the results. Do not open or modify staging directories. A pause can finish publishing already copied files. A crash or disconnection can leave a staging directory; unpublished files may need to be copied again. Resume uses recorded completions, not untrusted staging contents. Fast Copy cannot detect same-size corruption.

**Large selections (1.3.3-beta).** Selecting the parent folder is usually quicker than selecting every file. It creates a subfolder at the destination, while selecting individual files places them directly in the destination. On eligible local batches DiskRescue can hold directory handles until copying finishes; renaming a locked folder may need to wait. It uses the individual checks if directory locks cannot be obtained. Recent tasks load in the background after the home screen appears.

## 操作提示

大量小文件建议优先选择整个文件夹（目标下会多一层同名目录）。多选文件会直接放入目标目录。如复制期间文件夹暂时无法改名，请等任务结束。首页显示后会在后台读取最近任务。

1.3.2-beta：低寻道开销的固定盘之间，快速复制单个无子目录的文件夹到新位置，且至少有 64 个小于 1 MiB 的文件时，可将小于 16 MiB 的文件先放进独立的 .dr-编号.partial 临时目录，核对文件名和大小后整批改名。请不要打开或改动临时目录。暂停时会先处理已经复制的部分；意外断电或中断可能留下临时目录，尚未记为完成的文件可能需重传。快速模式无法发现大小不变的内容损坏，重要文件请勾选完整校验。

快速模式下，小于 16 MiB 的文件由 Windows 原生复制；更大文件及完整校验模式采用分块传输。单个文件达到 64 MiB 时按顺序处理，并在空间允许时尝试提前申请空间。并发由设备情况自动调节，最高 8 路。

仅支持正常挂载的本地文件夹、硬盘和 U 盘。不能选择盘符根目录、网络共享、目录链接或来源内部的目标目录。传输不删除原件，不修改扩展名。同名目录合并，同名文件编号保留。FAT32 目标遇到 4 GiB 及以上文件会报错。重要内容勾选完整校验；快速模式不保证内容相同。

暂停和取消都保留已有输出。重新连接原设备并保持盘符不变，首页选最近任务，点击继续并确认。重新扫描可能包含新增文件。每 16 MiB 记录进度，继续前分段校验；不匹配则重新复制。切换目标时保持旧目标在线，可选择只继续剩余文件。日志含私人路径，不要公开分享。等待设备响应时不要强行拔盘。已在恢复模块打开的磁盘在当前会话中禁止作为传输目标，不等于硬件写保护。
