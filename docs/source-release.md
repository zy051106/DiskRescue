# Source release checklist

Maintainer: zy051106. License: Apache-2.0. Publish the reviewed source only.

Before committing, check both author and committer with `git var GIT_AUTHOR_IDENT` and `git var GIT_COMMITTER_IDENT` locally. Use your verified GitHub no-reply address if you want to keep your personal email private. Do not paste those command outputs into an issue.

1. Review `git status --short --untracked-files=all` and `git diff --check`. Include the Rust manifest, lock file and both worker sources. Keep build artifacts, local benchmark logs, private scripts, recovered files, disk identifiers, credentials and personal paths out of Git. Inspect screenshots and the history that would be pushed.
2. In a clean Windows checkout run `./scripts/build.ps1 -Test` and, separately on Windows 11 x64 with Rust installed, `cargo test --manifest-path rust-engine/Cargo.toml --locked --offline --all-targets`. Use local synthetic fixtures on C:. No USB drive is needed.
3. Review LICENSE, NOTICE, THIRD_PARTY_NOTICES.md and SECURITY.md. Confirm authorship, the destination repository and its visibility before pushing. Check the staged file list and diff; never bulk-add a recovery workspace.
4. After approval, push the reviewed branch. Check both Windows jobs, enable private vulnerability reporting if available and review the public README and screenshots. Do not publish an experimental worker as a desktop release.
5. Binary distribution is a separate decision. Check [verification requirements](testing.md), dependency notices, package contents and hashes first. The manual packaging workflow produces a candidate only.
