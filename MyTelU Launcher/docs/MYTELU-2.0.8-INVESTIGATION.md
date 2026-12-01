# MyTelU 2.0.8 Inspection

Inspected offline on 2026-12-01 using a matching Blutter Dart 3.12.2 decoder.
No Android application code was executed. No write request was sent during
inspection or verification. Existing release packages were not replaced.

## Input

- Supplied directory: C:/Users/User/Downloads/Scedule/My-TelU_2.0.8_apkcube
- Architecture split: split_config.arm64_v8a.apk
- Extracted libraries: .tools/mytelu-2.0.8/arm64/
- libapp.so SHA-256: 84B021285AE6C01B75E2FD3173CD1FE1AFF63A4474FAC715C835A83B6A32E0ED
- Dart runtime identified from libflutter.so: 3.12.2
- Snapshot hash: ace654289f5abc240509fc941453ebc5

The version label comes from the supplied directory. Android manifest version
metadata has not yet been independently decoded.

## Confirmed Compiled Behavior

Disassembly is in `.tools/mytelu-2.0.8/analysis/asm/mytelu/features/`.

### Schedule Dates

- `student_schedule/presentation/views/schedule_view.dart` at `0x85e6ac`
  reads the current device date. At `0x85e7d8` it subtracts `(weekday - 1)`
  days to obtain Monday. The day-builder adds the column index at `0x85ea88`.
- `student_schedule/presentation/widgets/container_day_widget.dart` at
  `0x9a08e4` compares the column date with today. At `0x9a0b4c` it reads the
  date parts for display.
- This is a recurring timetable annotated with **this week's dates**. It is
  not evidence of an API giving dated individual class meetings, exceptions,
  holidays, or historical semester occurrences.
- The launcher shows these dates only for the active semester, in List,
  Table, Week, and the Timeline day picker. Historical semesters retain days
  without attaching unrelated current dates.
- `More > Dates` offers native `Show dates` and `Hide dates` submenu choices.
  The display preference is remembered without refetching academic data or
  changing the selected day and layout.

### Timeline Author Profiles

- `feeds/presentation/views/feeds_view.dart` at `0x7e7794` passes the feed
  author's `username` into the `career_profile` route with `isSelf: false`.
  The feed model reads `username` at `0x887054`.
- `career_profile/data/datasources/career_profile_remote_datasource.dart`,
  `getCareerProfile` at `0x887b38`, appends that username to
  `/v2/career/profile/get/` (`0x887bf8`). It uses GET at `0x887cb8`, Bearer
  authorization, and expects HTTP 200.
- `CareerProfileModel.fromJson` at `0x887da4` reads an object in `data`.
  `CareerProfileDataModel.fromJson` at `0x887e50` reads the profile fields.
- The launcher implements a native read-only profile dialog for the author's
  name, username, approved photo, role, study program, entry year, work status,
  and about text. Missing optional fields are omitted. Contact details and
  birth data are not retained in the model. Profiles are not persisted.
- Career editing, resume, and other career subfeatures are outside this change.

### Post and Comment Reports

- `feed_report/data/datasources/feed_report_remote_data_source.dart` confirms
  POST `/v2/feeds/reports/create` at `0x8b652c` and `0x8b6c28`.
- Post reports contain `feedId`, `reason`, `category` (`0x8b65cc` onward).
  Comment reports contain `commentId`, `reason`, `category` (`0x8b6cc8` onward).
  Both pass a string map as the HTTP form body with Bearer authorization.
- Both accept exactly HTTP 200 (`0x8b663c`, `0x8b6d38`) without requiring a
  JSON success body. These match the earlier 2.0.6 findings and implementation.
- No live report was submitted. Category encoding, targets, failures and
  no-retry behavior were tested with a mocked HTTP handler.

## Toolchain

- Decoder: `.tools/toolchains/blutter/bin/blutter_dartvm3.12.2_android_arm64.exe`.
- Dart VM snapshot matched `ace654289f5abc240509fc941453ebc5`.
- Project-local Microsoft Windows SDK NuGet packages were signature-verified;
  nothing was installed into the system SDK or trust store.
- `.tools/toolchains/environment.ps1` selects the centralized native tools,
  SDK headers/libraries, .NET SDK, NuGet store, and project-local temporary files.
- The legacy `.tools/dotnet` and `.tools/blutter` paths remain junctions for
  existing scripts. Visual Studio and the shared NuGet cache remain in place.
- Deleting 265 MiB of obsolete 3.9.2 build intermediates was blocked by the
  execution policy. They remain on disk; no alternative deletion was attempted.

## Verification

- 180 mocked Timeline API, sharing, link, report, profile and schedule-date
  checks passed. They make no live network requests.
- 72 schedule layout checks and 10 academic refresh checks passed. The
  self-contained Windows App Runtime folder was added to the test process's
  DLL search path; no system runtime was installed for this test.
- Managed and Native AOT self-contained x64 publishes succeeded. Existing
  experimental-control and unrelated project warnings remain.
- Live UI: the author profile loaded successfully in both managed and Native
  AOT builds. Report dialogs opened and cancelled without submission.
- Live managed UI: List, Week and Table displayed the correct current-week
  dates. The original List layout was restored afterward.
- Historical semester suppression and cross-month, cross-year and leap-day
  week calculations were verified by deterministic tests, not by changing
  the user's selected historical semester during live QA.
- No live posts, comments, reactions, reports or attendance were submitted.
  No source push, release upload, MSIX installation, certificate change or
  release-version change was performed.
