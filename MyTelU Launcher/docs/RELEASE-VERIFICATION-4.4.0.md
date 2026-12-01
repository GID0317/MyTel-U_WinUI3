# 4.4.0 Verification

Verified on Windows x64 on 2026-12-02. No MSIX installation, certificate-store
change, or GitHub release publication was performed.

## Authentication Footprint

Playwright remains the authentication backend. The WebView2 prototype was not
promoted because its automatic session renewal did not pass live verification.
The interactive and silent Playwright implementations remain unchanged.

The separate self-contained authentication host now targets `net10.0-windows`
and links the shared JSON helper source instead of referencing the WinUI Core
project. This removes its unused Windows SDK projection. Framework assemblies
are partially trimmed; the complete Playwright assembly is explicitly rooted,
and reflection serialization remains enabled. The published Playwright DLL was
hash-identical to the original NuGet assembly. Only the Windows x64 driver is
included; Edge is reused from the machine and no browser distribution is shipped.

- Authentication folder: 206.6 MiB in 4.3.0, 132.7 MiB in 4.4.0.
- Complete portable folder: 605.9 MiB in 4.3.0, 531.8 MiB in 4.4.0.
- Signed MSIX: 245.6 MiB in 4.3.0, 217.3 MiB in 4.4.0.

These are binary MiB measurements, not compressed archive sizes. Node remains
an approximately 90 MiB component; its original signed executable is preserved.

## Dependency Checks

- .NET SDK 10.0.404 and runtime 10.0.15 remain on the current .NET 10 LTS line.
- Playwright was updated to 1.65.1; the NuGet repository signature was verified.
- Hosting, DependencyInjection and ProtectedData were updated to 11.0.0 using
  their compatible .NET 10 assets.
- Windows App SDK remains 2.6.6-experimental. The newer 2.7.0 stable package
  lacks the PagerControl used by this application.
- System.Drawing.Common remains 10.0.15 because the evaluated 11.0.0 assets
  produced unresolved framework assembly-version conflicts on .NET 10.
- Other central package versions were checked against NuGet and were current.
- NuGet vulnerability checks, including transitive dependencies, found no
  known vulnerable packages in the launcher or authentication host.

## Verification Results

- 68 release/storage/security and authentication-packaging checks passed.
- 60 mocked update checks, 29 tool-group checks, 180 Timeline/date checks and
  64 attendance QR checks passed without sending live write requests.
- 74 schedule layout checks and 20 academic refresh checks passed.
- The published authentication helper passed `--self-test`: encrypted storage,
  source-generated JSON, Edge startup, protocol serialization, synthetic form
  submission, request routing, cookies and JavaScript evaluation. All fixture
  requests were intercepted locally; no university credentials were used.
- The user completed a real sign-in through the reduced Playwright helper and
  confirmed that Edge closed automatically afterward.
- Real automatic renewal through the published helper exited successfully (0).
- Native AOT x64 portable publication succeeded. The MSIX identity is
  `DeNesisTeam.MyTelULauncher`, publisher `CN=DeNesis`, version `4.4.0.0`.
- The final portable application launched and displayed its native interface.
  The executable inside the MSIX was hash-identical to the verified portable
  Native AOT executable. Both release archives passed integrity checks.
- MSBuild's signing task rejected the existing certificate. The generated
  package was instead signed with Windows SDK SignTool using the same existing
  certificate as 4.3.0. Signature verification passed with no errors or warnings.
  No validation bypass or certificate replacement was used.
- Package inspection confirmed the authentication helper, Windows Node driver,
  widget provider and signature. No WebView2 prototype files or private keys
  were included. The helper contains no Windows SDK projection assembly.

## Remaining Limits

Playwright emits upstream reflection/trim-analysis warnings. Its assembly and
protocol types are preserved, the warnings are not suppressed, and the actual
published helper was exercised locally and against iGracias. This is not proof
of every unused Playwright API. Existing unrelated XAML, nullable-reference and
resource-qualifier warnings remain. Packaged installation and Widgets Board
activation were not tested, in accordance with the build-only request.
Removal of obsolete local trial builds was blocked by execution policy. They
remain outside the release exports; no alternative deletion was attempted.
