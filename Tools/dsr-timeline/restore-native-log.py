"""Reassemble a long native observation from the logger's original rotated segments."""
import argparse
from datetime import datetime, timedelta
import gzip
import hashlib
import json
from pathlib import Path
import re


HEADER = re.compile(rb"# AnoMech build=([0-9A-Fa-f]+) started=(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)")
ARCHIVE = re.compile(r"AnoMech-Debug-(\d{8}-\d{6})-([A-Fa-f0-9]+)(?:-\d+)?\.log\.gz")
ARCHIVES = Path(__file__).resolve().parents[2] / 'Tools/NativeHostCN/Profile/pluginConfigs/Moniqi.Practice/anomech-logs'


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def segment_start(raw, build):
    header = HEADER.fullmatch(raw.removeprefix(b'\xef\xbb\xbf').splitlines()[0].strip())
    if not header or len(header[1]) < 12 or not build.startswith(header[1].decode().lower()):
        raise ValueError('Native log build does not match the observed DLL')
    return datetime.strptime(header[2].decode(), '%Y-%m-%d %H:%M:%S')


def restore(run):
    summary = json.loads((run / 'summary.json').read_bytes())
    build = summary['plugin'].lower()
    path = run / 'full-native.log'
    receipt = run / 'log-segments.json'
    if receipt.exists():
        previous = json.loads(receipt.read_bytes())
        if digest(path.read_bytes()) != previous['assembledSha256']:
            raise ValueError('Previously recorded assembled observation changed')
        return
    # Leave rotates the logger too. Use the confirmed start request to stop before crossing that boundary.
    starts = [p for p in sorted(run.glob('*-request.json')) if (r := json.loads(p.read_bytes()))['args'][:1] == ['--start'] and r['code'] == 0]
    if len(starts) != 1:
        raise ValueError('Expected one acknowledged start')
    began = datetime.fromtimestamp(starts[0].stat().st_mtime)
    original = path.read_bytes()
    first = segment_start(original, build)
    if first <= began:
        return
    archives = []
    for file in ARCHIVES.glob('AnoMech-Debug-*.log.gz'):
        match = ARCHIVE.fullmatch(file.name)
        if match and build.startswith(match[2].lower()):
            archives.append((datetime.strptime(match[1], '%Y%m%d-%H%M%S'), file))
    chunks = []
    while first > began:
        # The logger names a gzip immediately before compression and opens its successor immediately afterwards.
        candidates = [(stamp, file) for stamp, file in archives if timedelta(0) <= first-stamp <= timedelta(seconds=3)]
        if len(candidates) != 1:
            raise ValueError(f'Cannot identify a unique archive preceding {first}: {candidates}')
        _, file = candidates[0]
        compressed = file.read_bytes()
        raw = gzip.decompress(compressed)
        preceding = segment_start(raw, build)
        if preceding >= first or len(raw) < 10*1024*1024:
            raise ValueError(f'{file.name} is not an in-run size rotation')
        chunks.append((file, compressed, raw)); first = preceding
    chunks.reverse()
    data = b''.join(raw for _, _, raw in chunks) + original
    if not all(raw.endswith(b'\n') for _, _, raw in chunks):
        raise ValueError('Truncated log segment')
    # Keep the untouched end-of-observation snapshot and source archives alongside the assembled view.
    sources = run / 'log-segments'
    sources.mkdir(exist_ok=True)
    pieces = [(file.name, compressed) for file, compressed, _ in chunks] + [('end-of-observation.log', original)]
    for name, raw in pieces:
        dest = sources / name
        if dest.exists() and dest.read_bytes() != raw:
            raise ValueError(f'Existing evidence differs: {name}')
        if not dest.exists():
            dest.write_bytes(raw)
    manifest = dict(plugin=build, startRequest=starts[0].name, startRequestSha256=digest(starts[0].read_bytes()), startAcknowledged=began.isoformat(), sources={name:digest(raw) for name,raw in pieces}, decompressedSha256={file.name:digest(raw) for file,_,raw in chunks}, assembledSha256=digest(data))
    temp = run / 'full-native.assembled.tmp'
    temp.write_bytes(data); temp.replace(path)
    receipt.write_text(json.dumps(manifest, indent=2), encoding='utf8')
    print(f'{run.name}: recovered {len(chunks)} rotated segment(s)')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run', type=Path, nargs='+')
    for folder in parser.parse_args().run:
        restore(folder)
