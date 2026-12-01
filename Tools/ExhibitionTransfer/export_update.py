"""Export verified changed files relative to a previously exported exhibition ZIP."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile
import zlib
from export_project import collect


def crc(path):
    value = 0
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(4 * 1024 * 1024), b''):
            value = zlib.crc32(chunk, value)
    return value


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--readme', type=Path, help='Optional Japanese instructions to place at archive root.')
    args = parser.parse_args()
    project = Path(__file__).resolve().parents[2]
    output = args.output.resolve()
    partial = output.with_suffix(output.suffix + '.partial')
    if output.exists() or partial.exists():
        raise ValueError('Choose a new output filename; existing exports are preserved.')
    output.parent.mkdir(parents=True, exist_ok=True)
    files = collect(project)
    with zipfile.ZipFile(args.base) as base:
        old = {entry.filename: entry for entry in base.infolist()}
    changed = []
    for path in files:
        name = 'Graduationwork/' + path.relative_to(project).as_posix()
        before = path.stat()
        checksum = crc(path)
        after = path.stat()
        if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
            raise RuntimeError('Save Unity and stop Play before exporting: ' + name)
        if name not in old or old[name].file_size != before.st_size or old[name].CRC != checksum:
            changed.append((path, name, before.st_size, before.st_mtime_ns, checksum))
    print('Packing', len(changed), 'new or changed files.', flush=True)
    with zipfile.ZipFile(partial, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path, name, size, mtime, checksum in changed:
            archive.write(path, name)
            info = archive.getinfo(name)
            if info.CRC != checksum or path.stat().st_mtime_ns != mtime:
                raise RuntimeError('Source changed during export: ' + name)
        archive.writestr('Graduationwork/UPDATE_MANIFEST.json', json.dumps({
            'base_archive': args.base.name,
            'changed_files': [dict(path=name, bytes=size, crc32=f'{checksum:08x}')
                              for _, name, size, _, checksum in changed]
        }, ensure_ascii=False, indent=2) + '\n')
        archive.writestr('APPLY_UPDATE_JA.txt', args.readme.read_text(encoding='utf-8') if args.readme else
            'ぴーちゃん音声追加：既存の展示用プロジェクトへの更新\n\n'
            'このZIPだけではUnityプロジェクトを起動できません。\n'
            '対象：' + args.base.name + 'から展開したGraduationwork。\n\n'
            '1. 展示PCのUnityを閉じます。既存のGraduationworkを別名でコピーして保管します。\n'
            '2. このZIPを別の場所に「すべて展開」します。\n'
            '3. 中のGraduationworkフォルダの中身を、既存のGraduationworkへコピーします。\n'
            '   Assetsは既存Assetsに統合し、同名ファイルを置き換えます。.metaも一緒にコピーします。\n'
            '   Assetsの中にもう一つAssetsができないようにしてください。\n'
            '4. Unity Hubから既存プロジェクトを開き直し、demo2を開いてPlayします。\n'
            '5. 「会話をはじめる」で録音音声が流れます。\n\n'
            '詳細：Docs/PICHAN_RECORDED_VOICE_JA.txt\n'
            '初回導入：Docs/EXHIBITION_PC_SETUP_JA.txt\n'
            '更新には保存済みDemo2を含みます。展示PCでドア配置などを変更していた場合は、\n'
            '保管したコピーの設定を確認してから使用してください。\n')
    with zipfile.ZipFile(partial) as archive:
        if archive.testzip() is not None:
            raise RuntimeError('Update archive verification failed.')
    partial.rename(output)
    digest = hashlib.sha256(output.read_bytes()).hexdigest()
    output.with_suffix(output.suffix + '.sha256.txt').write_text(digest + '  ' + output.name + '\n')
    print('PASS:', output, round(output.stat().st_size / 1e6, 2), 'MB; every entry verified.', flush=True)


if __name__ == '__main__':
    main()
