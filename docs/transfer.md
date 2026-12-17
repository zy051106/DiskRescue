# File Transfer / 文件传输

For healthy, mounted local drives only. Local folders and USB disks work in either direction. No network shares, disk roots, symlinks or junction traversal. Windows must support the destination filesystem. FAT32 cannot store files of 4 GiB or larger. RAW drives belong in Data Recovery. Never run from failing media.

**Copy, not move.** Select files or folders, or drop them on the list. Swap requires a single folder. Existing folders merge, existing files are kept and new files receive numbers. The destination cannot be inside the source. Review all inputs before confirming. Files keep their names (including executable suffixes) and modification times where supported. Do not run untrusted files. ACLs, alternate data streams, encryption, extended metadata and folder timestamps are not guaranteed.

**Verification.** Fast Copy compares byte counts, not content. Verified Copy hashes the source stream and rereads the output. Recovery always retains its stronger verification and 10 GiB reserve. Transfer checks available space separately. Progress and ETA are estimates, especially when retrying, scanning or verifying.

**Resume.** Keep the source, partials and job records. Pause and Cancel both retain existing output, not roll it back. Reconnect the same disks with the same letters. On Home select a recent transfer → Resume / retry selected → review and confirm. Each run scans the selected source paths again, so new files may be included. Completed files are checked against their record. In Fast Copy, equal length and unchanged source timestamps do not rule out modified bytes. Use Verified Copy for important data.

Large files checkpoint every 16 MiB. On resume, compare partial content against source chunks before appending; mismatches start a fresh partial. Small interrupted files restart. To switch destinations on an unfinished job choose Browse, keep the old disk connected and select Yes to carry over finished files. Otherwise a new full copy starts. A second destination change starts a new job. Never edit or import other people's task files. Task names, paths and hashes under %LOCALAPPDATA%/DiskRescue/Jobs are private. Show logs opens that directory. Do not share logs unredacted.

**Slow devices.** The UI updates every 250 ms. A stall notice after 10 seconds and options after 30 seconds do not mean a hardware write has stopped. Pause waits for pending I/O. Do not unplug while writes are pending. The session blocks destination disks already opened through Data Recovery, by disk number. This is not a system-wide lock. A device that repeatedly disappears needs diagnosis.

**Scheduling.** Fast Copy uses Windows file copying below 16 MiB. At 16 MiB and above, and for Verified Copy, the worker streams data and tracks checkpoints. Files of 64 MiB or more run one at a time and may request disk space in advance. For smaller files the worker starts up to eight lanes on low-seek-cost fixed drives. Transfers between volumes involving removable drives start at two and can grow to four. Unknown fixed drives and same-volume removable transfers use one. These are ceilings, not throughput guarantees.

## 操作提示

快速模式下，小于 16 MiB 的文件由 Windows 原生复制；更大文件及完整校验模式采用分块传输。单个文件达到 64 MiB 时按顺序处理，并在空间允许时尝试提前申请空间。并发由设备情况自动调节，最高 8 路。

仅支持正常挂载的本地文件夹、硬盘和 U 盘。不能选择盘符根目录、网络共享、目录链接或来源内部的目标目录。传输不删除原件，不修改扩展名。同名目录合并，同名文件编号保留。FAT32 目标遇到 4 GiB 及以上文件会报错。重要内容勾选完整校验；快速模式不保证内容相同。

暂停和取消都保留已有输出。重新连接原设备并保持盘符不变，首页选最近任务，点击继续并确认。重新扫描可能包含新增文件。每 16 MiB 记录进度，继续前分段校验；不匹配则重新复制。切换目标时保持旧目标在线，可选择只继续剩余文件。日志含私人路径，不要公开分享。等待设备响应时不要强行拔盘。已在恢复模块打开的磁盘在当前会话中禁止作为传输目标，不等于硬件写保护。
