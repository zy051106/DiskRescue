# Code signing policy

**Status: unsigned beta.** No certificate, provider approval or signing service
is claimed. SHA-256 checks integrity against a trusted reference, not publisher
identity. Do not install a root certificate or disable Windows protections.

## Roles and review

- Maintainer, committer, reviewer and proposed release approver: [zy051106](https://github.com/zy051106).
  This is a single-maintainer project, not independent two-person review.
- Review external changes, build scripts, pinned dependencies and workflows
  before merging. Require MFA on both services before activation. Signing
  requires explicit approval of each commit and artifact, separately from publication.
- Only DiskRescue.exe from a reviewed Windows build is eligible. Never sign
  qpdf, PDFium, experiment binaries, user files or externally supplied ZIPs.
  Stop on any unexpected change; revoke access and investigate suspected
  compromise before signing again. See [security reporting](../SECURITY.md).

## Privacy and removal

DiskRescue processes files locally. It does not upload file contents, paths,
reports or telemetry. A user-selected sync folder may be uploaded by other
software. Reports and job history can contain sensitive paths. The developer
build process downloads dependencies; future signing would send only our
build artifact and build provenance, never recovery inputs.

No installer is required. Close the app after all jobs finish. To uninstall,
remove only the extracted application directory after moving any personal
files out. Keep reports, backups and %LOCALAPPDATA%\DiskRescue until you no
longer need history or resume data.

## Verification

Compare the downloaded ZIP with SHA256SUMS.txt. After signing is enabled,
also use Get-AuthenticodeSignature on the extracted DiskRescue.exe and check
the published signer identity and a valid timestamp. No signed build is
available under this policy yet.
