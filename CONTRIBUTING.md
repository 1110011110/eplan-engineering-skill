# Contributing

When real engineering work encounters a page type, schematic topology, `EplanSchematicDsl` primitive, detailed 2D macro style, catalog device, gate check, or EPLAN API capability that this skill does not yet support, feel free to build and verify it locally first and then open a Pull Request to `https://github.com/SuperWater925/eplan-engineering-skill` once sanitized and approved by the user.

Use a small, anonymized fixture for each change. Describe the input, expected result, and the EPLAN or Python version used to verify the behavior. Include a before-and-after result when a change corrects an existing workflow.

## Verified parts

Add or update records in the shared catalog using the exact manufacturer and order number. Cite a manufacturer manual or official product page and identify the revision, section, table, or drawing supporting the dimensions or pin definitions. For connector pin maps, record both connector sides and preserve pin labels, numbering direction, shielding, and all documented unassigned positions. [Verified parts catalog](catalog/verified-parts.json)

- Keep width, height, and depth in millimeters. Record any mounting orientation that affects the dimension order. Use `null` or omit individual properties when the source leaves them unresolved.
- Use `exact: true` for the exact order number. Mark a family-level entry as `exact: false` and describe which variants the data covers. Store project-specific part IDs and confirmed local paths in your local catalog overlay.
- Set `verified2d: true` when the exact article's native 2D representation has been verified. Record the representation and variant in the evidence. An illustration or a dimensional drawing can substantiate dimensions.
- Use a concise paraphrase and link to the official source. Keep project identifiers, local paths, and third-party drawings or macros outside the contribution.

Query the catalog locally to check the identity and returned data.

```sh
python -B scripts/query_catalog.py --brand Siemens --order-number 6GK5008-0BA10-1AB2
```

## Testing a change

Python 3.10 or later runs the offline workflow. Install the project dependencies when your change needs workbook or PDF support. Add tests that cover the changed behavior and any failure case it introduces. For native changes, include the installed EPLAN build, a sanitized reproduction, and the reopen or restore result from a dedicated working copy.

```sh
python -m pip install -r requirements.txt
python -B -m unittest discover -s tests
python -B scripts/privacy_audit.py --root .
```

The repository audit checks public files, documentation links, and the prebuilt manifest. Run it with `--blocklist-file` pointing to a local file when a project supplies additional private identifiers to screen. Keep that file and all generated projects, libraries, reports, and local runtime files outside the contribution. [Security and build verification](SECURITY.md)
