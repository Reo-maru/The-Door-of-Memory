"""Verify release parts and restore original files without replacing different local files."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import tarfile
import tempfile
from pack_large_sources import PROJECT, safe_relative, safe_target


def file_digest(path):
    digest = hashlib.sha256()
    with Path(path).open('rb') as stream:
        for block in iter(lambda: stream.read(4 * 1024**2), b''):
            digest.update(block)
    return digest.hexdigest()


def validate_record(record, name_key):
    name = record[name_key]
    safe_relative(name)
    if type(record['bytes']) is not int or record['bytes'] < 0:
        raise ValueError('Invalid size: ' + name)
    if not re.fullmatch('[0-9a-f]{64}', record['sha256']):
        raise ValueError('Invalid checksum: ' + name)


def validate_manifest(manifest):
    if manifest.get('format') != 'memory-door-large-sources-v1' or manifest.get('archive_format') != 'tar.gz':
        raise ValueError('Unsupported manifest format.')
    if not manifest['parts'] or not manifest['files']:
        raise ValueError('Empty archive manifest.')
    names, files = set(), set()
    for record in manifest['parts']:
        validate_record(record, 'name')
        if len(safe_relative(record['name']).parts) != 1 or record['name'] in names:
            raise ValueError('Part filenames must be unique basenames.')
        if record['bytes'] >= 2 * 1024**3:
            raise ValueError('A release part exceeds the supported limit.')
        names.add(record['name'])
    for record in manifest['files']:
        validate_record(record, 'path')
        if record['path'] in files:
            raise ValueError('Duplicate source path.')
        files.add(record['path'])
    if sum(p['bytes'] for p in manifest['parts']) != manifest['archive_bytes']:
        raise ValueError('Archive size does not match parts.')


class JoinedReader:
    def __init__(self, paths):
        self.paths, self.stream = iter(paths), None

    def read(self, count):
        blocks, remaining = [], count
        while remaining:
            if self.stream is None:
                path = next(self.paths, None)
                if path is None:
                    break
                self.stream = path.open('rb')
            block = self.stream.read(remaining)
            if not block:
                self.stream.close()
                self.stream = None
                continue
            blocks.append(block)
            remaining -= len(block)
        return b''.join(blocks)

    def close(self):
        if self.stream is not None:
            self.stream.close()


def restore_sources(manifest_path, parts_dir, project, verify_only=False):
    manifest = json.loads(Path(manifest_path).read_text(encoding='utf-8'))
    validate_manifest(manifest)
    parts_dir, project = Path(parts_dir).resolve(), Path(project).resolve()
    paths, total_hash = [], hashlib.sha256()
    for part in manifest['parts']:
        path = safe_target(parts_dir, part['name'])
        if not path.is_file() or path.stat().st_size != part['bytes']:
            raise ValueError('Missing or wrong-sized release part: ' + part['name'])
        digest = hashlib.sha256()
        with path.open('rb') as stream:
            for block in iter(lambda: stream.read(4 * 1024**2), b''):
                digest.update(block)
                total_hash.update(block)
        if digest.hexdigest() != part['sha256']:
            raise ValueError('Corrupt release part: ' + part['name'])
        paths.append(path)
        print('Verified part:', part['name'], flush=True)
    if total_hash.hexdigest() != manifest['archive_sha256']:
        raise ValueError('Combined archive checksum does not match.')
    records = {item['path']: item for item in manifest['files']}
    existing = set()
    if not verify_only:
        if not project.is_dir():
            raise ValueError('Project directory must already exist.')
        for name, record in records.items():
            target = safe_target(project, name)
            if target.exists():
                if not target.is_file() or target.stat().st_size != record['bytes'] or file_digest(target) != record['sha256']:
                    raise FileExistsError('A different local file exists; preserve it before restoring: ' + name)
                existing.add(name)
    # Verification mode does not extract payloads to disk. Restore mode stages inside
    # the project so installation uses atomic, same-filesystem hard links.
    with tempfile.TemporaryDirectory(prefix='.memorydoor-restore-', dir=project if not verify_only else None) as temporary:
        temporary = Path(temporary)
        reader, seen = JoinedReader(paths), set()
        try:
            with tarfile.open(fileobj=reader, mode='r|gz', bufsize=1024*1024) as archive:
                for member in archive:
                    name = member.name
                    if name not in records or name in seen or not member.isfile():
                        raise ValueError('Unexpected archive member: ' + name)
                    record = records[name]
                    if member.size != record['bytes']:
                        raise ValueError('Wrong payload size: ' + name)
                    output = None
                    if not verify_only and name not in existing:
                        destination = safe_target(temporary, name)
                        destination.parent.mkdir(parents=True, exist_ok=True)
                        output = destination.open('xb')
                    digest, size = hashlib.sha256(), 0
                    try:
                        stream = archive.extractfile(member)
                        for block in iter(lambda: stream.read(4*1024**2), b''):
                            digest.update(block)
                            size += len(block)
                            if output is not None:
                                output.write(block)
                    finally:
                        if output is not None:
                            output.close()
                    if size != record['bytes'] or digest.hexdigest() != record['sha256']:
                        raise ValueError('Original-file checksum failed: ' + name)
                    seen.add(name)
                    print('Verified original:', name, flush=True)
        finally:
            reader.close()
        if seen != set(records):
            raise ValueError('Archive is missing required files.')
        if not verify_only:
            for name, record in records.items():
                target = safe_target(project, name)
                if target.exists():
                    if not target.is_file() or target.stat().st_size != record['bytes'] or file_digest(target) != record['sha256']:
                        raise FileExistsError('Local file changed during restore: ' + name)
                    continue
                target.parent.mkdir(parents=True, exist_ok=True)
                # link() refuses to overwrite a concurrently created file.
                os.link(str(safe_target(temporary, name)), str(target))
                print('Restored:', name, flush=True)
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--manifest', type=Path, default=Path(__file__).with_name('large_sources_manifest.json'))
    parser.add_argument('--parts', type=Path, required=True, help='Folder containing all downloaded .part files.')
    parser.add_argument('--project', type=Path, default=PROJECT)
    parser.add_argument('--verify-only', action='store_true')
    args = parser.parse_args()
    manifest = restore_sources(args.manifest, args.parts, args.project, args.verify_only)
    print('PASS:', len(manifest['files']), 'original files verified byte-for-byte.')


if __name__ == '__main__':
    main()
