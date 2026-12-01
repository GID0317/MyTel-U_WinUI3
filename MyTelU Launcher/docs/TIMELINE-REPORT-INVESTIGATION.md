# Timeline Report Investigation

Inspected on 2026-12-01. No live network requests were sent and no production
code was changed. Findings are from annotated ARM64 instructions in the local
MyTelU 2.0.6 APK, not recovered original Dart source.

## Evidence

Disassembly root: .tools/timeline-apk-analysis/asm/

Binary: C:/Users/User/Downloads/com.telu.puti.mytelu_2.0.6/_arch_extracted/lib/arm64-v8a/libapp.so

SHA-256: 21F17EC7F6899394875355DF9E21E14D7466EB6E63CFA50EC944D8BFF315CB26

This establishes what this APK constructs, not what the current production
server accepts or how moderation works.

## Request Contract

Both methods POST to /v2/feeds/reports/create on the application's mobile API
origin, using the account's Authorization: Bearer token.

| Target | Body fields |
| --- | --- |
| Post | feedId, reason, category |
| Comment | commentId, reason, category |

IDs are strings. Each method constructs only its own target field. The isFeed
flag is a mobile navigation parameter, not a body field.

The body is a string map passed to http.BaseClient.post, which routes maps to
Request.bodyFields. The content type is application/x-www-form-urlencoded,
not JSON or multipart. Neither method includes an attachment.

Illustrative encoded body with a fictional ID; never executed:

```text
feedId=123&reason=-&category=Spam
```

## Category and Reason Values

The category picker has five strings in this order:

1. Spam
2. Perkataan atau simbol kebencian
3. Penindasan atau pelecehan
4. Scam atau penipuan
5. Ketelanjangan atau Porno

The selected string is passed through navigation, event, use case, repository,
and request unchanged as category. It is not an integer ID. English labels in
Windows must retain these original wire values.

The reason editor is labelled optional. The submit handler substitutes a
single hyphen (-) for empty text, otherwise passing the editor text. A maximum
reason length was not established. The 280-character post limit must not be
assumed to apply to reporting.

## Response Handling

Both report methods check for exactly HTTP 200 and return the local string
Success. They do not parse a success JSON body; this is not evidence that the
server sends that string. Non-200 bodies are decoded into the APK error model
with the HTTP status, then thrown as a server exception.

The Windows TimelineApi.WriteAsync currently requires JSON with success=true.
Reusing it unchanged would not match this report contract. Do not automatically
retry a report after ambiguous timeouts: duplicate behavior remains unknown.

## UX and Privacy

The mobile flow is category selection, optional reason, explicit Send report,
then confirmation. Selecting a category does not submit the report.

The mobile UI calls reports anonymous, but requests carry the account's token.
This does not establish anonymity from the operator or recipient. Do not promise
anonymous reporting based on the UI label alone.

The Windows TimelineComment record currently has no server ID. Before exposing
comment reporting, preserve the real comment ID from the server/model. Never
substitute a feed ID, author name, or list index.

## Reproducible Code Locations

Paths below are relative to the disassembly root. Addresses are specific to
this binary, not stable public API identifiers.

| Evidence | File | Address |
| --- | --- | --- |
| Post request fields, auth, POST, status handling | mytelu/features/feed_report/data/datasources/feed_report_remote_data_source.dart | 0x899870 |
| Comment request fields, auth, POST, status handling | Same file | 0x899f80 |
| Category strings | mytelu/features/feed_report/presentation/views/feed_report_view.dart | 0x831da8-0x831de0 |
| Selected category passed to navigation | Same file | 0x832470-0x8324c0 |
| Empty reason substitution and event fields | mytelu/features/feed_report/presentation/views/send_report_view.dart | 0x7b2514-0x7b2580 |
| Optional reason label | Same file | 0x833238 |
| Event-to-use-case mapping | mytelu/features/feed_report/presentation/bloc/report_bloc.dart | 0x899540 |
| Use-case parameter mapping | mytelu/features/feed_report/domain/usecases/post_report_feed_usecases.dart | 0x899690 |
| Repository-to-request mapping | mytelu/features/feed_report/data/repositories/feed_report_repository_impl.dart | 0x8996f8 |
| Map passed to bodyFields | http/src/base_client.dart | 0x453500-0x45351c |
| Form content type | http/src/request.dart | 0x47a0cc-0x47a0f8 |

## Remaining Verification

- Test exact fields, encoding, HTTP errors, cancellation, and duplicate-click
  protection against mocked HTTP only.
- Confirm the real comment ID field from its APK model or a read-only response.
- A current intercepted-and-blocked mobile submission can verify whether this
  older APK contract still matches the currently installed app.
- Report delivery, current category acceptance, duplicate handling, moderation
  outcomes, and privacy guarantees remain untested. Do not send a real report
  merely to verify these findings.

No GitHub branch or release package was modified.
