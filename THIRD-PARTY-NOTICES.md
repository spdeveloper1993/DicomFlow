# Third-party notices

Dicom Flow is released under the [MIT License](LICENSE). It uses the following third-party components, which keep
their own licences. Their copyright notices and licence terms must be kept when Dicom Flow is redistributed.

| Component | Use in Dicom Flow | Licence | Project |
|---|---|---|---|
| fo-dicom (Fellow Oak DICOM) 5.2.6 - Copyright (c) fo-dicom contributors | DICOM files, networking (C-ECHO, C-FIND, C-MOVE, C-GET, C-STORE), DICOMDIR | Microsoft Public License (MS-PL) | https://github.com/fo-dicom/fo-dicom |
| fo-dicom.Codecs 6.0.0 - Copyright (c) fo-dicom contributors and Efferent Health, Inc. | JPEG, JPEG-LS, JPEG 2000 and RLE image decoding / encoding (native codec libraries) | Microsoft Public License (MS-PL); the bundled native codec libraries keep their own licences - see the project | https://github.com/Efferent-Health/fo-dicom-codecs |
| .NET 8 runtime and Windows Forms - Copyright (c) .NET Foundation and Contributors | Application runtime (included in DicomFlow.exe) | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/winforms |
| Microsoft Visual C++ 2015-2022 Redistributable (x64) | Runtime for the native image codecs; installed by DicomFlow-Setup.exe | Microsoft Software License Terms (redistributable) - not open source, not stored in this repository (downloaded by the build script) | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |
| WiX Toolset 5 | Builds the installers (build tool only; its licence does not apply to Dicom Flow) | Microsoft Reciprocal License (MS-RL) | https://wixtoolset.org |

The Microsoft Public License (MS-PL) allows use, modification and redistribution in open-source and commercial
software. When distributing the compiled program, include this file (or equivalent notices) and keep the licence of
the MS-PL components; the source code of MS-PL components may only be distributed under the MS-PL.

DICOM is the registered trademark of the National Electrical Manufacturers Association (NEMA) for its standards
publications relating to digital communications of medical information.
