# Security policy

## Report an issue

Use the private vulnerability form when GitHub shows **Report a vulnerability** in the repository's security tab. Include the affected revision, relevant Python and EPLAN versions, observed impact, and the smallest sanitized example that demonstrates the issue. Keep credentials, production libraries, customer projects, and identifying file paths private. [Repository security advisories](https://github.com/SuperWater925/eplan-engineering-skill/security/advisories) · [GitHub private reporting guide](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/report-privately)

If private reporting is unavailable, open a public issue asking the maintainers for a private contact and keep security details out of that request. Use public Issues for ordinary bugs with redacted examples. [Repository issues](https://github.com/SuperWater925/eplan-engineering-skill/issues)

## Verify the EPLAN 2027 runtime

The prebuilt directory ships nine project-owned files. The SHA256 manifest records the expected bytes for the corresponding checkout. Run the repository audit to check the distributed artifacts and rebuild with the matching EPLAN reference assemblies and .NET SDK listed in the build provenance. The setup script places the rebuild in `runtime/local-bin` and obtains vendor runtime prerequisites from the installed product. [Build provenance](runtime/prebuilt/eplan2027/BUILD_PROVENANCE.md) · [SHA256 manifest](runtime/prebuilt/eplan2027/checksums.sha256)

```powershell
python -B scripts/privacy_audit.py --root .
.\setup.ps1 -EplanVersion 2027.0.3 -Rebuild

$checks = Get-Content -LiteralPath 'runtime/prebuilt/eplan2027/checksums.sha256'
if ($checks.Count -ne 9) { throw 'Expected nine prebuilt manifest entries' }
foreach ($check in $checks) {
    if ($check -notmatch '^([0-9a-f]{64})  ([^/\\]+)$') { throw 'Malformed SHA256 entry' }
    $expectedHash = $Matches[1]
    $artifactName = $Matches[2]
    $artifactPath = Join-Path 'runtime/local-bin' $artifactName
    $actualHash = (Get-FileHash -LiteralPath $artifactPath -Algorithm SHA256).Hash
    if ($actualHash -ine $expectedHash) { throw ('Hash mismatch for ' + $artifactName) }
}
```

Run the rebuild and comparison again when preparing the public prebuilt package. Keep commercial vendor DLLs, debug symbols, and native project or manufacturer master data in licensed local installations or authorized delivery locations.

## Project and data boundaries

- Run write operations only on an explicitly authorized working copy. Use a separate destination for restore checks and keep an approved baseline and saved backup.
- Use the installed licensed EPLAN and local vendor prerequisites. Treat source projects, part libraries, backups, PDFs, and macros as project deliverables with their own distribution permissions.
- Data Portal lookup sends the requested manufacturer and order number to the selected region. Use an authorized local bridge session for authenticated downloads and an approved part library for writes.
- Inspect actual archive contents before sharing. The repository audit covers public repository files and the archive inspector checks manifest integrity. Review the artifacts themselves for protected or identifying content. [Native release workflow](references/04-native-workflow-and-qa.md)
