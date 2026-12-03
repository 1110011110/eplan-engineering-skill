# EPLAN 2027 prebuilt runtime

The SHA256 manifest covers the repository-built artifacts in this directory. The API launcher, CLI, merge launcher and workers are x64 .NET Framework assemblies. The Data Portal add-in is an x64 .NET 8 Windows assembly. The launcher configuration files come from the matching source directories.

The release build uses the EPLAN Platform 2027.0.3 API references and .NET SDK 10.0.400 Roslyn. Its Framework builds run without debug symbols and use deterministic compilation and path mapping. The add-in uses the SDK's deterministic build with debug symbols disabled. EPLAN and other vendor reference assemblies are resolved from the locally installed product. The manifest lists the only files this package distributes.

The API kit compiler includes the drawing, cache, release, geometry and command partials plus the standard page generator in the same runtime assembly. The native macro command uses the .NET Framework XML library from the local machine. The native merge worker uses the same Framework compiler for the isolated snapshot-and-stage operation. Store generated seeds, project reports and working caches outside the repository package.

The v2.1.1 build ran in two clean output directories. All nine repository-owned files produced identical SHA256 digests, recorded in [checksums.sha256](checksums.sha256). The package contains zero official EPLAN DLLs. The API kit also built with the Windows x64 .NET Framework C# compiler against EPLAN Platform 2025.0.3 and 2027.0.3 with zero compiler errors and warnings.

The v2.1.1 native regression used EPLAN 2027.0.3.27481. The 17-page R05 reference returned 0 for both `verify-all` and the design-review release gate. It retained 130 native connections and 27 of 27 matched enclosure-legend rows on `/800`. The native project check recorded zero errors. In a separate fixture, native verification returned 2 for graphic panel devices, a graphic equipment table, truncation text, out-of-frame lines, and blackbox breaker, motor and solenoid symbols. Power-supply, servo and PLC blackboxes were accepted.

Cold-start acceptance used EPLAN 2027.0.3.27481. An older installed IEC basic project was upgraded through a temporary copy. The seed reopened read-only with its project properties, dynamic plot frame, and four-column form. The offline `RT=1` switch macro returned four anchors for four native Ethernet connections. A new project-local switch part bound a normalized `RT=6` macro, and the enclosure legend matched the type number for all five placements. The C# 5 IEC fixture exercised all ten DSL helpers. Its read-only inspection found 18 symbols and 21 native connections, and the EPLAN project check returned zero errors and warnings. Both fixture projects passed `verify-all`.

EPLAN 2027.0.3.27481 was used for read-only reopen of the C# builder project, four RT=6 detailed macro exports, and negative release-gate tests. The 17-page R05 project used the bundled sanitized native IEC A4 plot frame. Native inspection, PDF visual checks and the design-review release gate succeeded. The native reference project status and reviewed preview images are recorded in the [R05 reference documentation](../../../examples/r05-reference/README.md).

From the repository root, rebuild with the same EPLAN build, Framework reference files and .NET SDK:

~~~powershell
.\setup.ps1 -EplanVersion 2027.0.3 -Rebuild
~~~

Compare SHA256 for the manifest files with the corresponding files in runtime/local-bin. The local output also contains the Starter assembly from your own installation and the registration script. Exact output hashes depend on the compiler and referenced product build. The installed runtime remains subject to the product's compatibility and license requirements.

Source locations are [API kit](../../eplan-api-kit), [Data Portal add-in](../../dataportal-bridge/download) and [library merge host](../../dataportal-bridge/native).
