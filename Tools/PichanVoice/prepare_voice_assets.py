"""Preserve the 23 supplied WAVs and make portable, mono PCM16 Unity copies."""
import argparse
import array
import hashlib
import json
import math
from pathlib import Path
import shutil
import struct
import sys
import wave


def read_float_wav(path):
    fmt = None
    samples = None
    with path.open('rb') as stream:
        header = stream.read(12)
        if header[:4] != b'RIFF' or header[8:] != b'WAVE':
            raise ValueError('Not a RIFF WAV: ' + path.name)
        while True:
            chunk = stream.read(8)
            if not chunk:
                break
            tag, size = struct.unpack('<4sI', chunk)
            if tag == b'fmt ':
                fmt = struct.unpack('<HHIIHH', stream.read(16))
                stream.seek(size - 16, 1)
            elif tag == b'data':
                samples = array.array('f', stream.read(size))
                if sys.byteorder != 'little':
                    samples.byteswap()
            else:
                stream.seek(size, 1)
            stream.seek(size % 2, 1)
    if fmt != (3, 1, 48000, 192000, 4, 32) or not samples:
        raise ValueError('Expected supplied 48 kHz mono float32 WAV: ' + path.name)
    if not all(math.isfinite(sample) for sample in samples):
        raise ValueError('Invalid audio sample: ' + path.name)
    return samples


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', required=True, type=Path)
    parser.add_argument('--gain-db', type=float, default=10.0)
    args = parser.parse_args()
    project = Path(__file__).resolve().parents[2]
    originals = project / 'ArtSource/PichanVoice/Originals'
    assets = project / 'Assets/Audio/PichanVoice'
    originals.mkdir(parents=True, exist_ok=True)
    assets.mkdir(parents=True, exist_ok=True)
    gain = 10 ** (args.gain_db / 20)
    manifest = []
    prepared = []
    for number in range(1, 24):
        matches = [p for p in args.source.glob('*.wav') if p.stem.endswith('_' + str(number))]
        if len(matches) != 1:
            raise ValueError('Expected one supplied recording for number ' + str(number))
        path = matches[0]
        samples = read_float_wav(path)
        peak = max(abs(sample) for sample in samples)
        if peak * gain >= 1:
            raise ValueError('Gain would clip: ' + path.name)
        prepared.append((number, path, samples, peak))
    # Validate every source before writing any converted asset. Originals stay untouched.
    for number, path, samples, peak in prepared:
        original = originals / path.name
        if original.exists() and original.read_bytes() != path.read_bytes():
            raise ValueError('Preserved original differs; review before replacing: ' + path.name)
        if not original.exists():
            shutil.copy2(path, original)
        output = assets / f'Pichan_{number:02}.wav'
        pcm = array.array('h', (round(sample * gain * 32767) for sample in samples))
        if sys.byteorder != 'little':
            pcm.byteswap()
        with wave.open(str(output), 'wb') as stream:
            stream.setparams((1, 2, 48000, 0, 'NONE', 'not compressed'))
            stream.writeframes(pcm.tobytes())
        manifest.append(dict(number=number, original=path.name,
            original_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
            asset=str(output.relative_to(project)), seconds=len(samples) / 48000,
            gain_db=args.gain_db, original_peak_db=20 * math.log10(peak),
            asset_sha256=hashlib.sha256(output.read_bytes()).hexdigest()))
    (project / 'ArtSource/PichanVoice/ImportManifest.json').write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print('Prepared 23 PCM16 WAVs; original files preserved; no clipping.')


if __name__ == '__main__':
    main()
