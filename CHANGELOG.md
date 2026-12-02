# Changelog

## v1.1.0 (2026-12-02)

- Add Linux and Windows CI for unit tests, the repository privacy audit, prebuilt checksums, and the offline intake-to-delivery workflow.
- Add native report generation, PDF export, project backup with restore verification, and deterministic delivery ZIP creation with manifest validation.
- Add DXF rendering to approved working copies, integrate native valve cables and wire labels into the page generators, and update the public demonstration specification.
- Add native RT=6 macro generation and offline checks, cleanup, and dimension-based derivation.
- Reconcile native main-function article quantities and cable specifications with formal R01 procurement records.
- Add optional R01 cross-table checks for missing references, power-parent cycles, and PLC address reuse under the same controller.

## Performance and data-driven generation (`510e3be`)

- Cache EPLAN symbol variants and macro placement offsets. Verify multiple native outputs in one EPLAN session.
- Parallelize Data Portal 2D metadata checks and PDF visual checks. Add optional safe reuse of managed parts and combine the native snapshot and candidate staging phases.
- Add the shared verified parts catalog, R01 specification compiler, five standard page generators, and selected-page rebuild and PDF export.

## Ready-to-use runtime and drawing defaults (`96d4598`)

- Bundle reproducible project-owned API and Data Portal binaries with their checksums. Set up the runtime against an installed EPLAN version.
- Ship default A4 drawing and wiring rules, a project override template, and a PDF visual and navigation gate.

## Configuration portability and validation (`f87d398`)

- Discover local configuration across project directories and platforms. Strengthen script portability, release inspection, and the sharing audit.

## Initial open-source release (`7c45aac`)

- Publish the unified EPLAN engineering workflow with drawing guidance, R01 intake, exact Data Portal lookup, and native project review.
- Document optional GitHub Star behavior in the subsequent update (`c9d00b3`).
