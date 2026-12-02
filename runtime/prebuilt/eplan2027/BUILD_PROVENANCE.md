# EPLAN 2027 prebuilt runtime

The SHA256 manifest covers the repository-built artifacts in this directory. The API launcher, CLI, merge launcher and workers are x64 .NET Framework assemblies. The Data Portal add-in is an x64 .NET 8 Windows assembly. The launcher configuration files come from the matching source directories.

The release build uses the EPLAN Platform 2027.0.3 API references and .NET SDK 10.0.400 Roslyn. Its Framework builds run without debug symbols and use deterministic compilation and path mapping. The add-in uses the SDK's deterministic build with debug symbols disabled. EPLAN and other vendor reference assemblies are resolved from the locally installed product. The manifest lists the only files this package distributes.

The API kit compiler includes the drawing, cache, release, geometry and command partials plus the standard page generator in the same runtime assembly. The native macro command uses the .NET Framework XML library from the local machine. The native merge worker uses the same Framework compiler for the isolated snapshot-and-stage operation. Rebuild twice and compare every manifest entry before replacing the publishable files. Store generated seeds, project reports and working caches outside the repository package.

From the repository root, rebuild with the same EPLAN build, Framework reference files and .NET SDK:

~~~powershell
.\setup.ps1 -EplanVersion 2027.0.3 -Rebuild
~~~

Compare SHA256 for the manifest files with the corresponding files in runtime/local-bin. The local output also contains the Starter assembly from your own installation and the registration script. Exact output hashes depend on the compiler and referenced product build. The installed runtime remains subject to the product's compatibility and license requirements.

Source locations are [API kit](../../eplan-api-kit), [Data Portal add-in](../../dataportal-bridge/download) and [library merge host](../../dataportal-bridge/native).
