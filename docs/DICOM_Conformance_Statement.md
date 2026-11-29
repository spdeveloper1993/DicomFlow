# Dicom Flow 2.1 - DICOM Conformance Statement

| | |
|---|---|
| Product | Dicom Flow (Windows desktop application) |
| Version | 2.1.0 |
| Manufacturer | SP |
| Document | DICOM Conformance Statement, structured after DICOM PS3.2 |
| DICOM toolkit | fo-dicom 5.2.6 (Implementation Class UID `1.3.6.1.4.1.30071.8`, Implementation Version Name `fo-dicom 5.2.6`) |
| Date | 2026-11-29 |

## 1 Overview

Dicom Flow imports DICOM objects from folders and CD/DVD media, lets the user correct patient identification
(Patient ID, Patient's Name, Birth Date, Accession Number), and sends the objects to a PACS. It queries a PACS
and a Modality Worklist for patient details, transfers studies from one PACS to another, and creates DICOM
CD/DVD media (or ISO images / USB copies) of studies retrieved from a PACS.

### 1.1 Network services

| SOP Class | SOP Class UID | User of Service (SCU) | Provider of Service (SCP) |
|---|---|---|---|
| Verification | 1.2.840.10008.1.1 | Yes | Yes (optional listener, see 3.2.4) |
| Storage SOP Classes (all standard and private storage SOP classes - images, SR, KO, PR, encapsulated documents, waveforms, RT, ...) | see 3.2.1 | Yes | Yes (only for C-MOVE retrieves started by Dicom Flow) |
| Study Root Query/Retrieve Information Model - FIND | 1.2.840.10008.5.1.4.1.2.2.1 | Yes | No |
| Study Root Query/Retrieve Information Model - MOVE | 1.2.840.10008.5.1.4.1.2.2.2 | Yes | No |
| Study Root Query/Retrieve Information Model - GET | 1.2.840.10008.5.1.4.1.2.2.3 | Yes | No |
| Modality Worklist Information Model - FIND | 1.2.840.10008.5.1.4.31 | Yes | No |

### 1.2 Media services

| Media Storage Application Profile | File-set Creator (FSC) | File-set Reader (FSR) | File-set Updater (FSU) |
|---|---|---|---|
| STD-GEN-CD - General Purpose CD-R Interchange | Yes (default "Uncompressed" option) | Yes (import) | No |
| General Purpose DVD / USB interchange, uncompressed (Explicit VR Little Endian) | Yes (default "Uncompressed" option) | Yes (import) | No |

With the *Uncompressed* option switched off, objects are written in the transfer syntax in which the PACS
delivered them. The resulting media are valid PS3.10 file-sets with a DICOMDIR, but **no PS3.11 Application
Profile is claimed** for them.

Import (FSR) reads any folder or medium: the DICOMDIR is not required (all files are scanned), non-DICOM files
(viewers, autorun, HTML, ...) are skipped.

## 2 Table of contents

1. Overview
2. Table of contents
3. Networking - 3.1 Implementation model, 3.2 AE specifications, 3.3 Network interfaces, 3.4 Configuration
4. Media interchange
5. Support of character sets
6. Security
7. Annexes - IOD contents, attributes modified, data dictionary of private attributes, limitations

## 3 Networking

### 3.1 Implementation model

Dicom Flow has a single Application Entity, **DICOMFLOW** (configurable). It acts as SCU for all user-initiated
activities and runs an SCP listener only

- while a C-MOVE retrieve is in progress (to receive the moved objects), and
- when *Listen for C-ECHO* is enabled in PACS Settings.

| Real-world activity | DICOM activity |
|---|---|
| Test Connection | Verification SCU (C-ECHO) |
| Send to PACS (DICOM Upload) | Storage SCU (C-STORE) |
| Query PACS / patient lookup | Study Root C-FIND SCU (STUDY and SERIES level) |
| Query Modality Worklist | MWL C-FIND SCU |
| DICOM Transfer (PACS to PACS) | C-FIND SCU + C-MOVE SCU (with Storage SCP) or C-GET SCU, then Storage SCU to the destination |
| DICOM CD/DVD Burn | From a PACS: C-FIND SCU + C-MOVE SCU (with Storage SCP) or C-GET SCU, then media FSC; from files on this PC: media FSC only |
| DICOM Download | C-FIND SCU + C-MOVE SCU (with Storage SCP) or C-GET SCU; objects saved as received (PS3.10 files) |

### 3.2 AE specifications

#### 3.2.1 Storage SCU

- **SOP classes**: the SOP class of each object being sent - every standard storage SOP class and private SOP classes.
  Objects are sent unchanged except for the attributes the user edits (Annex 7.2).
- **Transfer syntaxes proposed**, per presentation context: the object's own transfer syntax **and** Implicit VR Little
  Endian (1.2.840.10008.1.2). If the PACS accepts only Implicit VR Little Endian, the object is decompressed / converted
  before sending (verified pixel-identical for lossless syntaxes). Supported codecs: JPEG Baseline / Extended /
  Lossless (Process 1, 2&4, 14 SV1), JPEG-LS, JPEG 2000 (lossless and lossy), RLE Lossless, Deflate.
- **Association policy**: up to 100 objects or 300 MB per association; a new association is opened for the next batch.
  The Asynchronous Operations Window is proposed; if the PACS does not accept it, operations are synchronous.
- **Status handling**: Success and any Warning status count as sent; any Failure status, or a missing response, marks
  the object failed and is logged with the status. Per-study result: Sent / Partial / Failed.

#### 3.2.2 Query SCU (Study Root FIND, MWL FIND)

Study Root C-FIND, **STUDY level** - matching keys: Patient ID, Patient's Name (wildcards `*` `?` passed to the PACS),
Accession Number, Patient's Birth Date, Study Date (range). Return keys: Patient's Sex, Study Time, Study Description,
Modalities in Study, Study Instance UID, Number of Study Related Instances, SOP Classes in Study (optional).

Study Root C-FIND, **SERIES level** (used before retrieving, to know how many objects to expect): Study Instance UID
(matching); Series Instance UID, Modality, Series Description, Series Number, Number of Series Related Instances
(return keys).

Modality Worklist C-FIND - matching keys: Patient ID, Patient's Name, Accession Number, Scheduled Procedure Step
Sequence > Modality, Scheduled Procedure Step Start Date (range). Return keys: Patient's Birth Date, Patient's Sex,
Study Instance UID, Requested Procedure ID / Description, Referring Physician's Name, Scheduled Station AE Title,
Scheduled Procedure Step Start Time / Description / ID.

Relational queries are not used. Pending responses are collected; a Failure status ends the query with an error
message. When the user cancels, the association is released / aborted (no C-CANCEL is sent).

#### 3.2.3 Retrieve SCU (Study Root MOVE / GET)

- Retrieve at **STUDY level** by Study Instance UID.
- **C-MOVE**: the Move Destination is Dicom Flow's own AE title; the PACS must know that AE title, the PC's IP address
  and the listener port. Status A801 (Move Destination unknown) is reported with this hint.
- **C-GET**: the association proposes, in SCP role (SCP/SCU Role Selection), up to 126 storage SOP classes: first the
  SOP classes reported in *SOP Classes in Study*, then all non-image storage classes (SR, KO, PR, encapsulated
  documents, waveforms, RT, segmentation), then image classes. Transfer syntaxes offered: Explicit and Implicit VR
  Little Endian, JPEG Lossless SV1, JPEG Baseline, JPEG Extended, JPEG-LS Lossless, JPEG 2000 (lossless, lossy),
  RLE Lossless, Deflated Explicit VR Little Endian.
- **Completeness check**: a study is only forwarded (Transfer) or written to media (Burn) when the number of objects
  received equals the number the PACS reported (series-level C-FIND) and the final status has no failures.
  Otherwise the missing series are named and nothing is sent / written.

#### 3.2.4 Storage SCP and Verification SCP (listener)

- Listens on the configured port (default 11112) for the configured AE title. Associations addressed to another
  Called AE Title are rejected (Permanent, Service User, Called AE not recognized).
- **Verification**: accepted with Explicit or Implicit VR Little Endian.
- **Storage**: presentation contexts are accepted **only while a C-MOVE started by Dicom Flow is running** (otherwise
  rejected: abstract syntax not supported), for any storage SOP class including private ones. The first transfer
  syntax proposed by the sending PACS is accepted and objects are stored as received. A C-STORE for a study that no
  running retrieve is waiting for is refused with status 0110 (Processing Failure).
  Received objects are kept in a temporary folder and deleted when the transfer / burn finishes, fails or is cancelled.

### 3.3 Network interfaces

TCP/IP per PS3.8 (tested with IPv4). No TLS. Maximum PDU size received: 262 144 bytes. Association request timeout: configurable
(default 30 s).

### 3.4 Configuration

Configured in **Settings** (changes require the Dicom Flow administrator sign-in) and stored in the shared configuration
`<install folder>\Config\settings.json` (all Windows users of the PC):

| Parameter | Default |
|---|---|
| Local AE title | DICOMFLOW |
| Local listener port | 11112 |
| Remote nodes (name, AE title, host, port) | none |
| Send-to / Query / Worklist node | first node |
| Retrieve method (Transfer, Burn) | C-MOVE |
| Timeout | 30 s |
| Keep original Patient ID when changed | on |

## 4 Media interchange

### 4.1 File-set Creator (DICOM CD/DVD Burn)

- **File-set**: `DICOMDIR` (Media Storage Directory Storage, Explicit VR Little Endian) at the root, objects under
  `DICOM\Pnnnnnnn\Snnnnnnn\Ennnnnnn\Innnnnnn` - File IDs of at most 8 characters from A-Z, 0-9 (PS3.10 8.2,
  ISO 9660 Level 1 names). File-set ID = the disc label (A-Z 0-9 _, max 16 characters).
- **Directory records**: PATIENT > STUDY > SERIES > instance records with the record type matching the object:
  IMAGE, SR DOCUMENT (with Content Date/Time, Completion Flag, Verification Flag, Concept Name Code Sequence),
  KEY OBJECT DOC, PRESENTATION, ENCAP DOC, WAVEFORM, and PRIVATE (with Private Record UID) for private SOP classes.
  Referenced Transfer Syntax UID in File matches each file.
- **Transfer syntax** (option *Uncompressed*, default on): every object is written as **Explicit VR Little Endian**.
  Implicit VR, Deflate, JPEG, JPEG-LS, JPEG 2000 and RLE objects are decompressed; lossy images keep
  Lossy Image Compression (0028,2110) = 01. Objects that cannot be decoded (e.g. MPEG-2 / H.264 / HEVC video) are
  written unchanged so the study stays complete; the user is told how many.
- **Media**: CD-R, DVD±R/RW, BD written with Windows IMAPI2 as a single session with ISO 9660 + Joliet + UDF file
  systems; the capacity is checked before writing. Alternatively an ISO 9660 image file or a copy to a folder / USB
  stick is created with the same layout.
- A `README.TXT` (ASCII) lists patients and studies. No DICOM viewer or autorun is placed on the media.
- Only complete studies are written (3.2.3).

### 4.2 File-set Reader (Import)

Reads any DICOM PS3.10 files from folders and media (with or without DICOMDIR) in all transfer syntaxes listed in
3.2.1. The medium is first copied to a local cache, which is deleted after a successful upload (configurable).

## 5 Support of character sets

- Reading: all character sets supported by fo-dicom, including ISO 2022 code extensions (Japanese, Korean, Chinese)
  and UTF-8 (ISO_IR 192), GB18030, GBK.
- Writing edited values (Patient ID, Patient's Name, Accession Number):
  - no Specific Character Set declared and the new value is ASCII: unchanged (default repertoire);
  - no Specific Character Set declared and the new value is non-ASCII: `ISO_IR 192` (UTF-8) is declared;
  - declared character set can represent the new value: kept;
  - declared character set cannot represent it (e.g. Cyrillic name in an ISO_IR 100 object, or ISO 2022
    multi-term sets): the object is converted to `ISO_IR 192` and every text value (SH, LO, ST, LT, UT, UC, PN,
    including those in sequences) is re-encoded.
- Query requests are sent without Specific Character Set (default repertoire).

## 6 Security

- No DICOM TLS, no user identity negotiation. Use on a trusted hospital network or a VPN.
- The listener only answers its own AE title and only stores objects of studies that Dicom Flow is retrieving.
- The network configuration (AE title, port, remote nodes) can only be changed in Dicom Flow by a signed-in
  administrator; other users can view it.
- Temporary copies of patient data (CD cache, transfer and burn work folders under `%LOCALAPPDATA%\DicomFlow`)
  are deleted after use; the activity log (`%LOCALAPPDATA%\DicomFlow\Logs`) contains patient names and IDs for
  traceability and is protected by the Windows user profile.
- Objects are not de-identified.

## 7 Annexes

### 7.1 IOD contents

Dicom Flow does not create new image IODs. It sends, transfers and writes the objects it receives unchanged, except
for the attributes in 7.2 and, for media, the transfer syntax (4.1). SOP Instance UIDs, Study / Series Instance UIDs
and all other attributes are preserved, so corrected objects replace (not duplicate) the originals in a PACS that
supports patient information reconciliation.

### 7.2 Attributes modified by the user (DICOM Upload)

| Attribute | Tag | Change |
|---|---|---|
| Patient ID | (0010,0020) | New value |
| Other Patient IDs Sequence | (0010,1002) | Item added with the replaced Patient ID, Issuer of Patient ID (0010,0021) and Issuer of Patient ID Qualifiers Sequence when present, Type of Patient ID = TEXT (option, default on) |
| Other Patient IDs (retired) | (0010,1000) | Replaced Patient ID appended - written in addition, for PACS that still read it (option, default on) |
| Patient's Name | (0010,0010) | New value |
| Patient's Birth Date | (0010,0030) | New value (DA) |
| Accession Number | (0008,0050) | New value; automatic format `I` + first letter of the name + `ddMMyyHHmmss` (14 characters, VR SH max 16), unique per PC |
| Specific Character Set | (0008,0005) | See section 5 |

Source files are never modified; changes are applied in memory while sending.

### 7.3 Private attributes

Dicom Flow defines no private attributes. Private attributes and private SOP classes in received objects are
preserved.

### 7.4 Limitations

- Conformance was verified with an automated test suite (simulated PACS: C-ECHO, C-FIND study / series, C-MOVE,
  C-GET, C-STORE, transfer syntax negotiation, DICOMDIR contents, character sets) and with production PACS uploads.
  It has **not** been validated with an independent tool (e.g. dciodvfy / DVTk) or at an IHE Connectathon.
- Writing to physical CD/DVD/BD media uses Windows IMAPI2 and has not yet been tested on disc-writer hardware;
  the identical file-set written as an ISO image and to a folder is covered by the tests.
- TLS, Storage Commitment, MPPS and Instance Availability Notification are not supported; IPv6 is not tested.
