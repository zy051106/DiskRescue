# Windows runtime dependencies

The Git source tree contains no vendor binaries. scripts/download-dependencies.ps1 pins upstream archive SHA-256 values. The portable package includes:

- [qpdf 12.4.3](https://github.com/qpdf/qpdf/releases/tag/v12.4.3), qpdf.exe and qpdf30.dll, unmodified. Copyright (c) 2005–2021 Jay Berkenbilt; 2022–2026 Jay Berkenbilt and Manfred Holger. Apache License 2.0; see LICENSE and Tools/qpdf-12.4.3-msvc64/LICENSE.txt. Run qpdf --copyright for upstream notices.
- [PDFium, Chromium 8206, Windows x64 without V8](https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium%2F8206). See Tools/LICENSE and Tools/licenses for PDFium and its bundled components. Retain these notices when redistributing.
- The .NET Framework and Microsoft Visual C++ v14 x64 runtime are platform prerequisites, not redistributed by this project. Microsoft terms apply.

No commercial data-recovery application, disk image or private recovery sample is included.
