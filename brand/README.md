# DiskRescue · zy051106

![DiskRescue](wordmark.svg)

**Recover files. Keep originals.** / **找回文件，保留原件。**

The open D traces a disk around its spindle. The returning arrow stops short of the original: recover to another disk. The mint arc on the site enlarges the same geometry.

## 使用规范

- [主图标](../website/mark.svg) 是矢量母版。浅色使用主图标或 [横向组合](wordmark.svg)，深蓝背景使用 [反白版](reverse.svg)。
- [透明 PNG](DiskRescue.png) 512 × 512。Windows [ICO](DiskRescue.ico) 内含 16、32、48、64、128、256 像素。由构建脚本嵌入 EXE 和应用窗口。
- 图标四周留出至少一个中心圆直径。最小 16 px，不拉伸、不旋转、不添加发光。文字标识使用 Segoe UI Bold，回退 Arial。中文用系统无衬线字体。
- 深蓝 #102940 用于文字和底色，青绿 #007D70 用于 Logo，按钮用 #007568，薄荷绿 #BAF4DF 用于强调背景，纸白 #F8FBFA 用于阅读。
- 先说明适用范围，再解释风险和下一步。不可承诺百分百恢复，不把校验称为数字签名。

## 下载站维护

双击 [English](../website/index.html) 或 [简体中文](../website/zh.html)。仅 website 是静态站点；不需要 npm、后端、数据库、统计服务、外部字体或密钥。主图为本项目生成的概念图，并非实际设备；截图来自本项目 docs。无外部素材或视频依赖。

目前只供本地预览。noindex 不是权限保护。不要部署仓库根目录、源码、历史档案或私有安装包。未经单独批准，不启用 Pages、公开仓库或发布 Release。

换版时同步核对 download.json、两页的版本、字节数换算、签名状态、访问权限、SHA-256、GitHub 草稿链接及 site.js 的长度检查。草稿地址可能变化。重新测试正确和错误的 ZIP。正式发布获批后，改为公开版本的确切附件地址并检查未登录下载，再单独决定是否上线网站。

## Design review

One motif · seed 647241080 · no redraw. Segoe UI and the desktop palette stay local. No stock footage: the switch and format-prompt rehearsal teach the actual workflow.

ROUND 1
Seen in one second: disk returning files.
Idea (one sentence): the D becomes a disk orbit.
Live thing: drive decision and local checksum.
Layout words by section: hero=orbit / features=switch / download=columns / FAQ=list
Scores: design 6.5 · usability 7 · creativity 7 · content 8 → overall 6.0
Caps applied: missing visual context, inspection failure.
Top three problems: desktop checksum orphan → 32ch; mobile option hierarchy → full-width controls; FAQ missing context → actual home view and simulated prompt.

ROUND 2
Seen in one second: photo and document rising from the disk.
Idea (one sentence): the D becomes a disk orbit.
Live thing: choose a drive symptom, practice cancelling format, verify the ZIP.
Layout words by section: hero=orbit / features=switch / download=columns / FAQ=practice
Scores: design 8 · usability 8 · creativity 7 · content 9 → overall 7.9
Caps applied: disk imagery is also familiar to other utilities.
Top three remaining constraints: screenshots are English in both languages; check narrow-screen screenshot details via enlargement; no public download until approved.
