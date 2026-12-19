# Signing readiness — disabled

Only local, unsigned preflight runs in the manual private candidate workflow.
The example outside workflows is not executed. No signing secret is needed.
Never grant signing credentials to a PR, arbitrary ref or general build job.

Before activation:

1. Obtain explicit owner approval for any visibility change or publication.
   Check [Foundation terms](https://signpath.org/terms), including prior
   distribution, licensing, project eligibility and MFA. Apply separately.
   Only after acceptance, add the required provider attribution to the
   [policy](../docs/code-signing.md) and identify the actual signer.
2. Review [GitHub integration](https://docs.signpath.io/trusted-build-systems/github)
   and recheck action pins. Restrict the service to the approved repository,
   trusted build, protected release refs and exact DiskRescue.exe metadata.
   Require manual approval in SignPath and a protected GitHub environment.
   If those controls are unavailable, keep submission disabled.
3. Use a separate workflow_dispatch signing job with read-only contents and
   actions access. Verify the approved commit and successful CI, download the
   same run's artifact and repeat preflight. Keep the scoped submitter token
   in the protected environment, not repository files. Pin the SHA-256 of
   the approved leaf certificate from an independent trusted source.
4. Test the example in a provider test policy before production. Check the
   signed PE against the approved input using Authenticode-aware comparison,
   verify timestamp and chain, run control tests, then repackage with
   unchanged vendor files and new checksums. Reject changes to any other file.
   Publishing always requires a separate decision. Never reuse unsigned hashes.
