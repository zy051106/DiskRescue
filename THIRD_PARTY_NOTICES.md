# Windows runtime dependencies

The Git source tree contains no vendor binaries. scripts/download-dependencies.ps1 pins upstream archive SHA-256 values. The portable package includes:

- [qpdf 12.4.3](https://github.com/qpdf/qpdf/releases/tag/v12.4.3), qpdf.exe and qpdf30.dll, unmodified. Copyright (c) 2005–2021 Jay Berkenbilt; 2022–2026 Jay Berkenbilt and Manfred Holger. Apache License 2.0; see LICENSE and Tools/qpdf-12.4.3-msvc64/LICENSE.txt. Run qpdf --copyright for upstream notices.
- [PDFium, Chromium 8206, Windows x64 without V8](https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium%2F8206). See Tools/LICENSE and Tools/licenses for PDFium and its bundled components. Retain these notices when redistributing.
- The .NET Framework and Microsoft Visual C++ v14 x64 runtime are platform prerequisites, not redistributed by this project. Microsoft terms apply.

No commercial data-recovery application, disk image or private recovery sample is included.

## Binary redistribution credits

This software is based in part on the work of the Independent JPEG Group.
This software is based in part on the work of the [FreeType Team](https://freetype.org/).
See Tools/licenses/libjpeg_turbo.md, libjpeg_turbo.ijg and freetype.txt for the full terms and disclaimers.

The PDFium packaging files are copyright 2014–2025 Benoit Blanchon (MIT);
PDFium is copyright 2014 The PDFium Authors (BSD-style terms). Keep the
entire Tools/licenses directory and Tools/LICENSE, including all disclaimers.
No endorsement by these authors is implied.

For qpdf, LICENSE.txt contains the full Apache 2.0 text; the upstream
statement is in share/doc/qpdf/manual-html/_sources/license.rst.txt under
Tools/qpdf-12.4.3-msvc64. Keep both, the project LICENSE, NOTICE and this file.
Do not re-sign upstream executables or libraries as DiskRescue.
