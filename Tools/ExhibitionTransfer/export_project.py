"""Create a local, verified Unity project archive for the exhibition Windows PC."""
import argparse
from datetime import datetime
import hashlib
from pathlib import Path
import shutil
import time
import zipfile

INCLUDE = ('Assets', 'Packages', 'ProjectSettings', 'Tools', 'Docs', 'ArtSource')
SKIP_NAMES = {'.DS_Store', '__pycache__', '.git', '.venv-t265'}


def collect(project):
    paths = []
    for name in INCLUDE:
        folder = project / name
        if not folder.exists():
            continue
        for path in folder.rglob('*'):
            relative = path.relative_to(project)
            if any(part in SKIP_NAMES or part.startswith('._') for part in relative.parts):
                continue
            if path.is_symlink():
                raise RuntimeError('External symbolic link must be reviewed before transfer: ' + str(relative))
            if path.is_file():
                paths.append(path)
    required = ('Assets/Scenes/demo2.unity', 'Assets/Scenes/MemoryWorld.unity',
                'Packages/manifest.json', 'Packages/packages-lock.json', 'ProjectSettings/ProjectVersion.txt')
    for name in required:
        if not (project / name).is_file():
            raise RuntimeError('Required project file is missing: ' + name)
    return sorted(paths)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    project = Path(__file__).resolve().parents[2]
    output = args.output.resolve()
    if output.exists():
        raise RuntimeError('Output already exists; choose a new archive name.')
    output.parent.mkdir(parents=True, exist_ok=True)
    paths = collect(project)
    total = sum(p.stat().st_size for p in paths)
    if shutil.disk_usage(output.parent).free < total + 1024 ** 3:
        raise RuntimeError('Not enough free disk space for a safe export.')
    partial = output.with_suffix(output.suffix + '.partial')
    if partial.exists():
        raise RuntimeError('A partial export already exists. Choose a new output name.')
    print('Exporting', len(paths), 'files;', round(total / 1024 ** 3, 2), 'GiB before compression.', flush=True)
    print('Including Assets, Packages, ProjectSettings, Tools, Docs and ArtSource. Library/Temp/accounts/chat history excluded.', flush=True)
    manifest = []
    processed = 0
    last_log = time.monotonic()
    with zipfile.ZipFile(partial, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=1, allowZip64=True) as archive:
        for path in paths:
            before = path.stat()
            relative = path.relative_to(project).as_posix()
            archive.write(path, 'Graduationwork/' + relative)
            after = path.stat()
            if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                raise RuntimeError('Source changed while exporting: ' + relative + '. Export again after saving Unity.')
            manifest.append(str(before.st_size) + '\t' + relative)
            processed += before.st_size
            if time.monotonic() - last_log > 15:
                print('Packed', round(processed / max(1, total) * 100), '%', flush=True)
                last_log = time.monotonic()
        archive.writestr('Graduationwork/TRANSFER_MANIFEST.txt',
            'Unity exhibition transfer\nCreated ' + datetime.now().isoformat(timespec='seconds') + '\n'
            + 'Includes existing project API settings; keep within the intended exhibition PCs.\n'
            + '\n'.join(manifest) + '\n')
        archive.writestr('Graduationwork/START_HERE_JA.txt',
            '記憶の扉：展示PCで最初に読むファイル\n\n'
            '1. ZIPを展開し、Unity HubでこのGraduationworkフォルダを追加します。\n'
            '2. Unity 6000.4.3f1で開き、Windows向けへ切り替えます。\n'
            '3. Assets/Scenes/demo2.unityを開きます。現在は実物ドアの展示モードです。\n'
            '   PCだけならTools > Memory Demo > PC Experience > Setup PC Experience Modeを選びます。\n'
            '   初期UIは隠れています。スタッフ用操作画面はF2で開閉します。\n'
            '4. MemoryWorldは自動で追加ロードされます。\n'
            '5. Quest/T265を使う前にPC体験の往復を確認してください。\n\n'
            '詳しい導入手順：Docs/EXHIBITION_PC_SETUP_JA.txt\n'
            'ぴーちゃんと実物ドアの展示：Docs/PICHAN_DOOR_EXHIBITION_JA.txt\n'
            'ドアの校正：Tools/T265Door/OPENING_PORTAL_JA.txt\n'
            '開発の引き継ぎ：Docs/SCENE_SPLIT_HANDOFF_JA.txt\n'
            '既存のAPI設定を含む展示用コピーです。\n')
    print('Verifying archive CRC for every file...', flush=True)
    with zipfile.ZipFile(partial) as archive:
        bad = archive.testzip()
        if bad:
            raise RuntimeError('Archive CRC failed: ' + bad)
    partial.rename(output)
    digest = hashlib.sha256()
    with output.open('rb') as stream:
        for chunk in iter(lambda: stream.read(8 * 1024 * 1024), b''):
            digest.update(chunk)
    output.with_suffix(output.suffix + '.sha256.txt').write_text(digest.hexdigest() + '  ' + output.name + '\n', encoding='utf-8')
    print('PASS: every archive entry verified.', flush=True)
    print('Archive:', output, flush=True)
    print('Size:', round(output.stat().st_size / 1024 ** 3, 2), 'GiB', flush=True)


if __name__ == '__main__':
    main()
