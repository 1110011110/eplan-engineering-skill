"""Import freshly downloaded Data Portal files into a new isolated EPLAN library."""
from __future__ import annotations
import argparse
import hashlib
import json
import os
import re
from pathlib import Path, PureWindowsPath
import shutil
import sys
import xml.etree.ElementTree as ET
from urllib.parse import urlsplit

PREFIX_TYPES = {'$(MD_MACROS)': 'macro', '$(MD_IMG)': 'picture', '$(MD_DOCUMENTS)': 'document'}
IS_RESERVED = getattr(os.path, 'isreserved', lambda value: PureWindowsPath(value).is_reserved())

def resource_kind(attribute, value):
    """Identify file properties, never infer files from names/descriptions."""
    if attribute in ('P_ARTICLE_MACRO', 'symbolmacro') or re.fullmatch(
            r'P_ARTICLE_GROUPSYMBOLMACRO_(IEC|NFPA_MM|NFPA_INCH|GB_CCC|GOST|CUSTOM_MACRO)', attribute):
        return 'macro'
    if attribute == 'P_ARTICLE_PICTUREFILE':
        return 'picture'
    if attribute == 'P_ARTICLE_EXTERNAL_DOCUMENT_URL' or re.fullmatch(r'P_ARTICLE_EXTERNAL_DOCUMENT_[0-9]+', attribute):
        return 'document'
    if value.startswith('$('):
        prefix = next((p for p in PREFIX_TYPES if value.startswith(p)), None)
        require(prefix is not None, 'Unsupported EPLAN resource variable; no shared resource fallback')
        return PREFIX_TYPES[prefix]
    return None

def resolve_resource(attribute, value, resources_root, files):
    """Resolve every supported nonempty reference only to this verified download."""
    kind = resource_kind(attribute, value)
    if kind is None or not value.strip():
        return None
    first, separator, suffix = value.partition('\n')
    first = first.rstrip('\r')
    require(bool(first.strip()), 'Empty first line in resource reference')
    require(not separator or kind == 'document', 'Multiline non-document resource reference is ambiguous')
    suffix = separator + suffix if separator else ''
    parsed = urlsplit(first)
    if parsed.scheme.lower() in ('http', 'https'):
        require(kind == 'document' and bool(parsed.netloc), 'Only document properties support external HTTP(S) links')
        return {'property': attribute, 'url': first, 'value': value, 'downloaded': False,
                'status': 'external_document_link_not_in_manifest'}
    prefix = next((p for p in PREFIX_TYPES if first.startswith(p)), None)
    if first.startswith('$('):
        require(prefix is not None and PREFIX_TYPES[prefix] == kind, 'Unknown or mismatched EPLAN resource variable')
        target = safe_path(resources_root / kind, first[len(prefix):].lstrip('\\/'))
    else:
        windows = PureWindowsPath(first)
        if windows.is_absolute() or Path(first).is_absolute():
            # Reject external/UNC roots lexically before resolving; do not probe shares.
            require(windows.is_relative_to(PureWindowsPath(str(resources_root.resolve()))), 'External absolute resource path refused')
            target = Path(first).resolve()
            require(target.is_relative_to(resources_root.resolve()), 'External absolute resource path refused')
        else:
            require(not parsed.scheme, 'Unsupported resource URI scheme')
            target = safe_path(resources_root / kind, first)
    record = next((f for f in files if f['type'] == kind and Path(f['path']).resolve() == target), None)
    require(record is not None and target.is_file(), 'Referenced resource is absent from newly verified downloads')
    require(digest(target) == record['sha256'], 'Referenced resource checksum mismatch')
    return {'property': attribute, 'path': str(target), 'value': str(target) + suffix, 'sha256': record['sha256']}

def audit_resources(element, resources_root, files, rewrite=False):
    local, external = [], []
    for node in element.iter():
        for attribute, value in list(node.attrib.items()):
            ref = resolve_resource(attribute, value, resources_root, files)
            if ref is None:
                continue
            (external if 'url' in ref else local).append(ref)
            if rewrite and 'path' in ref:
                node.set(attribute, ref['value'])
    return local, external

def source_expectations(evidence, output):
    """Rebuild from unchanged source XML, including historical preparations."""
    parts, accessories = [], {}
    for item in evidence['files']:
        if item['type'] != 'partxml':
            continue
        root = ET.parse(item['path']).getroot()
        audit_resources(root, output / 'resources', evidence['files'])
        for part in root.findall('part'):
            local, external = audit_resources(part, output / 'resources', evidence['files'])
            parts.append({'number': part.get('P_ARTICLE_PARTNR'), 'variant': part.get('P_ARTICLE_VARIANT', ''),
                          'references': local, 'externalDocumentLinks': external})
        for accessory in root.findall('accessorylist'):
            name = accessory.get('P_PART_ACCESSORYLIST_NAME')
            require(bool(name), 'Accessory list lacks name')
            positions = []
            for pos in accessory.findall('accessorylistposition'):
                require(set(pos.attrib).issubset({'partnr', 'variant', 'pos'}), 'Unsupported accessory position fields require explicit verification')
                positions.append({'partNr': pos.get('partnr', ''), 'variant': pos.get('variant', ''), 'position': pos.get('pos', '')})
            require(all(p['position'].isdigit() for p in positions), 'Invalid accessory position order')
            positions.sort(key=lambda p: int(p['position']))
            require(len({p['position'] for p in positions}) == len(positions), 'Duplicate accessory positions')
            row = {'name': name, 'positions': positions}
            require(name not in accessories or accessories[name] == row, 'Conflicting accessory list content')
            accessories[name] = row
    return parts, list(accessories.values())

def add_accessory_plan(plan, accessories):
    for old in list(plan.findall('accessoryList')):
        plan.remove(old)
    for expected in accessories:
        element = ET.SubElement(plan, 'accessoryList', name=expected['name'])
        for position in expected['positions']:
            ET.SubElement(element, 'position', **position)

def digest(path: Path, algorithm='sha256') -> str:
    h = hashlib.new(algorithm)
    with path.open('rb') as stream:
        for data in iter(lambda: stream.read(1024 * 1024), b''):
            h.update(data)
    return h.hexdigest()

def require(condition, message):
    if not condition:
        raise ValueError(message)

def safe_path(base: Path, relative: str) -> Path:
    require(isinstance(relative, str) and bool(relative), 'Empty resource path')
    rel = PureWindowsPath(relative)
    require(not rel.is_absolute() and not rel.drive and not rel.root and '..' not in rel.parts, 'Unsafe resource path')
    require(all(p not in ('.', '..') and ':' not in p and not IS_RESERVED(p) for p in rel.parts), 'Unsafe resource filename')
    target = base.joinpath(*rel.parts).resolve()
    require(target.is_relative_to(base.resolve()), 'Resource escaped output boundary')
    return target

def save_json(path: Path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')

def prepare(result_paths: list[Path], output: Path):
    require(not output.exists(), 'Output directory must be new; existing directories are never overwritten')
    documents, main_numbers, items, source_reports, optional_packages = [], set(), {}, [], []
    for result_path in result_paths:
        report = json.loads(result_path.read_text(encoding='utf-8-sig'))
        require(report.get('success') is True and report.get('completeFilesDownloaded') is True, 'Download batch is not complete')
        require(report.get('manifestHttpStatus') == 200 and report.get('licenseHttpStatus') == 200, 'Successful online manifest/license evidence missing')
        download_root = Path(report['downloadDirectory']).resolve()
        require(download_root.is_dir(), 'Download directory missing')
        downloaded = {r['locator']: r for r in report['downloadedFiles']}
        require(len(downloaded) == len(report['downloadedFiles']), 'Duplicate downloaded locator records')
        packages = [p for p in report['packages'] if str(p.get('mainPart')) == '1']
        require(bool(packages), 'No requested main part packages')
        optional_packages.extend({'partNumber': p.get('partNumber'), 'itemCount': len(p.get('items', []))}
                                 for p in report['packages'] if str(p.get('mainPart')) != '1')
        source_reports.append({'path': str(result_path), 'sha256': digest(result_path), 'jobId': report.get('jobId')})
        for package in packages:
            main_numbers.add(package['partNumber'])
            require(bool(package.get('items')), 'Main part package is empty')
            for item in package['items']:
                locator = item['locator']
                require(locator in downloaded, 'Required main-package file not downloaded')
                row = downloaded[locator]
                source = safe_path(download_root, row['relativeFile'])
                require(source.is_file(), 'Downloaded file missing')
                require(row.get('manifestChecksumVerified') is True, 'Manifest checksum was not verified during download')
                require(source.stat().st_size == int(item['filesize']) == int(row['bytes']), 'Downloaded file length mismatch')
                sha = digest(source)
                require(sha == row['sha256'].lower(), 'Downloaded SHA256 mismatch')
                checksum = str(item['checksum'])
                algorithm = {32: 'md5', 40: 'sha1', 64: 'sha256'}.get(len(checksum))
                require(algorithm is not None and digest(source, algorithm) == checksum.lower(), 'Manifest checksum mismatch or unsupported algorithm')
                kind = str(item['type'])
                require(kind in ('partxml', 'macro', 'picture', 'document'), 'Unsupported resource type; no shared-directory fallback')
                key = (kind, locator.replace('\\', '/').casefold())
                if key in items:
                    require(items[key]['sha256'] == sha, 'Conflicting bytes for the same resource path across batches')
                    continue
                items[key] = {'locator': locator, 'type': kind, 'name': item.get('name'), 'source': str(source),
                              'bytes': source.stat().st_size, 'sha256': sha}
    output.mkdir(parents=True)
    resources_root = output / 'resources'
    for item in items.values():
        target = safe_path(resources_root / item['type'], item['locator'])
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(item['source'], target)
        require(digest(target) == item['sha256'], 'Copied resource checksum mismatch')
        item['path'] = str(target)
        if item['type'] == 'partxml':
            tree = ET.parse(target)
            require(tree.getroot().tag == 'partsmanagement', 'Unexpected part XML schema')
            documents.append((item, tree))
    require(bool(documents), 'No native part XML available')
    connection_patterns, rewrites = {}, []
    for item, tree in documents:
        for terminal in tree.getroot().findall('terminal'):
            name = terminal.get('P_PART_TERMINAL_NAME')
            if name:
                count = len(terminal.findall('terminalPosition'))
                require(name not in connection_patterns or connection_patterns[name] == count, 'Conflicting connection pattern definitions')
                connection_patterns[name] = count
        local, external = audit_resources(tree.getroot(), resources_root, list(items.values()), rewrite=True)
        rewrites.extend(dict(ref, sourceXml=item['locator']) for ref in local)
    expected_parts = []
    for item, tree in documents:
        for part in tree.getroot().findall('part'):
            number = part.get('P_ARTICLE_PARTNR')
            require(bool(number), 'Part XML lacks a part number')
            pattern = part.get('P_ARTICLE_REF_TERMINAL_NAME', '')
            require(not pattern or pattern in connection_patterns, 'Referenced connection pattern is absent from new downloads')
            refs, external = audit_resources(part, resources_root, list(items.values()))
            expected_parts.append({'number': number, 'variant': part.get('P_ARTICLE_VARIANT', ''),
                                   'orderNumber': part.get('P_ARTICLE_ORDERNR', ''),
                                   'functions': len(part.findall('.//functiontemplate')), 'connectionPattern': pattern,
                                   'connectionPoints': connection_patterns.get(pattern, 0), 'references': refs,
                                   'externalDocumentLinks': external})
    require({p['number'] for p in expected_parts} == main_numbers, 'Native XML part numbers differ from requested main packages')
    require(len({(p['number'], p['variant']) for p in expected_parts}) == len(expected_parts), 'Duplicate part/variant XML definitions')
    plan = ET.Element('onlineImportPlan', database=str(output / 'OnlineParts.alk'))
    prepared = output / 'prepared-xml'
    prepared.mkdir()
    def priority(document):
        children = {e.tag for e in document[1].getroot()}
        return (2 if 'part' in children else 1 if 'accessorylist' in children else 0, document[0]['locator'])
    prepared_files = []
    for index, (item, tree) in enumerate(sorted(documents, key=priority), 1):
        target = prepared / ('%04d-' % index + Path(item['path']).name)
        tree.write(target, encoding='utf-8', xml_declaration=True)
        entry = {'path': str(target), 'sha256': digest(target)}
        ET.SubElement(plan, 'file', **entry)
        prepared_files.append(entry)
    resources = [item for item in items.values() if item['type'] != 'partxml']
    for item in resources:
        ET.SubElement(plan, 'resource', path=item['path'], sha256=item['sha256'])
    for part in expected_parts:
        element = ET.SubElement(plan, 'part', **{k: str(v) for k, v in part.items() if k not in ('references', 'externalDocumentLinks')})
        for ref in part['references']:
            ET.SubElement(element, 'reference', **ref)
    evidence = {'sourceReports': source_reports, 'files': list(items.values()), 'preparedFiles': prepared_files,
                'expectedParts': expected_parts, 'connectionPatterns': connection_patterns, 'rewrites': rewrites,
                'optionalRelatedPackagesNotImported': optional_packages, 'sourceEdzUsed': False,
                'sharedResourceWrites': False, 'selectedDatabaseChangeRequested': False}
    _, accessories = source_expectations(evidence, output)
    evidence['expectedAccessoryLists'] = accessories
    add_accessory_plan(plan, accessories)
    ET.ElementTree(plan).write(output / 'import-plan.xml', encoding='utf-8', xml_declaration=True)
    save_json(output / 'preparation.json', evidence)
    return evidence

def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--result', type=Path, action='append', required=True)
    parser.add_argument('--output', type=Path, required=True)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--prepare-only', action='store_true', help='Prepare verified XML and resources (default).')
    mode.add_argument('--stage', action='store_true', help='Also import into a new isolated library using the setup runtime.')
    args = parser.parse_args(argv)
    output = args.output.resolve()
    try:
        evidence = prepare([path.resolve(strict=True) for path in args.result], output)
        summary = {'success': True, 'preparedXml': str(output / 'prepared-xml'),
                   'verification': str(output / 'preparation.json'),
                   'parts': len(evidence['expectedParts']), 'downloadedFiles': len(evidence['files'])}
        if args.stage:
            from merge_into_existing import native_job
            stage = output / 'native-stage'
            database = stage / 'Candidate.alk'
            native_job(stage, 'stage', database, [Path(row['path']) for row in evidence['preparedFiles']])
            summary.update(database=str(database), nativeSnapshot=str(stage / 'snapshot.xml'))
    except (OSError, ValueError, KeyError, RuntimeError, ET.ParseError) as error:
        print(json.dumps({'success': False, 'error': str(error)}, ensure_ascii=False), file=sys.stderr)
        return 1
    print(json.dumps(summary, ensure_ascii=False))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
