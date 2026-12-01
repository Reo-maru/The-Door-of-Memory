"""Pack oversized source assets into checksummed GitHub Release parts (stdlib only)."""
import argparse
import gzip
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import tarfile

PROJECT = Path(__file__).resolve().parents[2]
DEFAULT_FILES = ['Assets/Osaka_Land/fbxOsaka.fbx', 'Assets/Osaka_Land/fbxOsaka.fbx.meta']
CHUNK_BYTES = 1_500_000_000  # Below GitHub's 2 GiB per release asset limit.
PREFIX = 'MemoryDoor_LargeSources.tar.gz'


def safe_relative(value):
    if not isinstance(value, str) or not value or '\\' in value or ':' in value:
        raise ValueError('Invalid relative path.')
    p = PurePosixPath(value)
    if p.is_absolute() or any(x in ('', '.', '..') for x in value.split('/')):
        raise ValueError('Invalid relative path: ' + value)
    return p


def safe_target(root, relative):
    p = safe_relative(relative)
    root = Path(root).resolve()
    target = root.joinpath(*p.parts)
    cursor = root
    for part in p.parts:
        cursor = cursor / part
        if cursor.is_symlink():
            raise ValueError('Symlinks are not accepted: ' + relative)
    target.resolve().relative_to(root)
    return target


class SplitWriter:
    def __init__(self, folder, chunk_bytes):
        self.folder, self.limit = Path(folder), chunk_bytes
        self.parts, self.stream = [], None
        self.archive_hash, self.total = hashlib.sha256(), 0

    def _open(self):
        self.name = PREFIX + '.part%04d' % (len(self.parts) + 1)
        self.partial = self.folder / (self.name + '.partial')
        self.stream = self.partial.open('xb')
        self.current_hash, self.current_bytes = hashlib.sha256(), 0

    def _finish_part(self):
        if self.stream is None:
            return
        self.stream.flush()
        os.fsync(self.stream.fileno())
        self.stream.close()
        self.partial.rename(self.folder / self.name)
        self.parts.append({'name': self.name, 'bytes': self.current_bytes,
                           'sha256': self.current_hash.hexdigest()})
        self.stream = None

    def write(self, data):
        view = memoryview(data)
        original = len(view)
        while view:
            if self.stream is None:
                self._open()
            count = min(len(view), self.limit - self.current_bytes)
            piece = view[:count]
            self.stream.write(piece)
            self.current_hash.update(piece)
            self.archive_hash.update(piece)
            self.current_bytes += count
            self.total += count
            view = view[count:]
            if self.current_bytes == self.limit:
                self._finish_part()
        return original

    def flush(self):
        if self.stream is not None:
            self.stream.flush()

    def close(self):
        self._finish_part()


class SourceReader:
    def __init__(self, stream):
        self.stream, self.digest = stream, hashlib.sha256()
        self.count = 0

    def read(self, count=-1):
        data = self.stream.read(count)
        self.digest.update(data)
        self.count += len(data)
        return data


def pack_sources(root, output, files=None, chunk_bytes=CHUNK_BYTES, level=3):
    root, output = Path(root).resolve(), Path(output).resolve()
    files = DEFAULT_FILES if files is None else list(files)
    if not files or len(files) != len(set(files)):
        raise ValueError('Source list must be nonempty and unique.')
    if not 1 <= chunk_bytes < 2 * 1024**3:
        raise ValueError('Chunk size must be positive and below 2 GiB.')
    sources = [(name, safe_target(root, name)) for name in files]
    if any(not p.is_file() for _, p in sources):
        raise ValueError('Every source must exist as a regular file.')
    if output.exists() and any(output.iterdir()):
        raise FileExistsError('Output must be new or empty; existing exports are preserved.')
    output.mkdir(parents=True, exist_ok=True)
    writer, records = SplitWriter(output, chunk_bytes), []
    try:
        with gzip.GzipFile(fileobj=writer, mode='wb', filename='', mtime=0, compresslevel=level) as gz:
            with tarfile.open(fileobj=gz, mode='w|', format=tarfile.PAX_FORMAT,
                              bufsize=1024*1024, copybufsize=1024*1024) as archive:
                for name, path in sources:
                    before = path.stat()
                    info = tarfile.TarInfo(name)
                    info.size, info.mode, info.mtime = before.st_size, 0o644, 0
                    with path.open('rb') as stream:
                        reader = SourceReader(stream)
                        archive.addfile(info, reader)
                    after = path.stat()
                    if reader.count != before.st_size or (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                        raise RuntimeError('Source changed during packing: ' + name)
                    records.append({'path': name, 'bytes': reader.count, 'sha256': reader.digest.hexdigest()})
                    print('Packed:', name, reader.count, 'bytes', flush=True)
    finally:
        writer.close()
    manifest = {'format': 'memory-door-large-sources-v1', 'archive_format': 'tar.gz',
                'chunk_bytes': chunk_bytes, 'archive_bytes': writer.total,
                'archive_sha256': writer.archive_hash.hexdigest(),
                'files': records, 'parts': writer.parts}
    path = output / 'large_sources_manifest.json'
    path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--project', type=Path, default=PROJECT)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--file', action='append', dest='files')
    parser.add_argument('--chunk-bytes', type=int, default=CHUNK_BYTES)
    parser.add_argument('--compression-level', type=int, choices=range(1, 10), default=3)
    args = parser.parse_args()
    path = pack_sources(args.project, args.output, args.files, args.chunk_bytes, args.compression_level)
    print('Manifest:', path)


if __name__ == '__main__':
    main()
