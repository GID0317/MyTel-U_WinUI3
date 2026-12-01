# Application Updates

Startup and Settings use `Services/AppUpdateService.cs` to read the latest
published stable GitHub release from:

`https://api.github.com/repos/GID0317/MyTel-U_WinUI3/releases/latest`

## Publishing

1. Set the application and package version during the normal release build.
2. Publish a GitHub release with a numeric tag such as `v4.3.1` or `4.3.1`.
   Four-part MSIX versions such as `v4.3.1.1` are also supported.
3. Attach the signed packaged build and portable archive as usual. Mark the
   release as the latest stable release when it is ready for users.

No `Versions.config`, `HotUpdates.json`, shortened download link, or separate
current-version constant needs to be edited for this update checker. A Git tag
without a published release does not advertise an update. Drafts and prereleases
are not offered through the stable update channel.

Older installed builds still use their original update checker. This change
applies once the new application build is installed; it does not rewrite old
clients or delete their legacy server files.

## Behavior

- The current version comes from `App.AppVersion`, using package identity when
  packaged and assembly metadata when portable. `4.3.0` and `4.3.0.0` compare as
  equal; nonzero fourth components are retained.
- Startup performs one check. A simultaneous Settings check shares that
  in-flight task; a later manual check makes a fresh request.
- Requests have a 15-second timeout and a 2 MiB response limit. No account
  token, academic data, or credentials are used.
- Offline, invalid responses, rate limits and network failures are reported
  separately from successful checks. A failed check does not clear an already
  detected update banner.
- The action opens the matching HTTPS release page on the fixed project
  repository. Arbitrary response `html_url` values are not used.
- Downloading and installation remain user-controlled. This does not install
  certificates, bypass MSIX signature validation, or silently replace files.

## Verification

`tests/UpdateChecks` exercises version comparisons, stable-release selection,
HTTP headers, failures, cancellation, bounded responses, safe release URLs, and
the relevant XAML bindings using mocked HTTP. Run with `-- --live` to additionally
read the public GitHub release using the same client. No release is created or
changed by either test mode.
