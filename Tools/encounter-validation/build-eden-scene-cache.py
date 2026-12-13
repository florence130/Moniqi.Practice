"""Build the local practice cache from a scene-only render and its mixed audio."""
import argparse
import json
import os
from pathlib import Path
import struct
import subprocess
from tempfile import TemporaryDirectory


def run(*args):
    subprocess.run(args, check=True, stdin=subprocess.DEVNULL)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--ffmpeg', type=Path, required=True)
    parser.add_argument('--video', type=Path, required=True)
    parser.add_argument('--audio', type=Path, required=True, help='Stereo scene effects')
    parser.add_argument('--voice', type=Path, help='Separate opening dialogue at the authored timestamps')
    parser.add_argument('--scene-data', type=Path, required=True)
    parser.add_argument('--row', type=int, choices=(3559, 3560), required=True)
    parser.add_argument('--expected-frames', type=int, required=True)
    parser.add_argument('--cache', type=Path, required=True, help='Root of the local scenes cache')
    args = parser.parse_args()
    data = json.loads(args.scene_data.read_bytes())
    scene = next(scene for duty in data['duties'] if duty['duty'] == 1006 for scene in duty['scenes'] if scene['row'] == args.row)
    version = data['version']
    if not all(part.isdigit() for part in version.split('.')):
        raise ValueError('Invalid game version')
    if (args.row == 3559) != (args.voice is not None):
        parser.error('Row 3559 needs an independent voice stem and row 3560 has effects only')
    count = args.expected_frames
    if not 0 < count <= 18000:
        raise ValueError('Invalid frame count')
    if args.row == 3559:
        route_frames = sum(part['durationFrames'] for part in scene['linearPrefix'])
    else:
        # The visible ending traverses the branch's joining node before the final shot.
        route = (0, 2, 4, 1)
        parts = {part['node']: part for part in scene['parts']}
        for current, successor in zip(route, route[1:]):
            if not any(successor in branch['next'] for branch in parts[current]['branches']):
                raise ValueError('Ending route differs from the recorded scene graph')
        if [parts[n]['kind'] for n in route] != [0, 1, 2, 1] or parts[route[-1]]['branches']:
            raise ValueError('Unexpected ending timeline or branch node')
        route_frames = sum(scene['timelines'][parts[n]['index']]['durationFrames']
                           for n in route if parts[n]['kind'] in (0, 1))
    if route_frames != count:
        raise ValueError(f'Expected {route_frames} frames along the authored route, got {count}')
    folder = args.cache / version
    folder.mkdir(parents=True, exist_ok=True)
    ff = (args.ffmpeg, '-nostdin', '-v', 'error')
    with TemporaryDirectory(dir=folder) as temp:
        stage = Path(temp)
        # The source is a fixed 30 fps render. Keep each authored frame exactly once.
        run(*ff, '-i', args.video, '-an', '-vf', 'scale=960:540', '-fps_mode', 'passthrough', '-q:v', '3', '-threads', '2', stage / 'frame%06d.jpg')
        paths = sorted(stage.glob('frame*.jpg'))
        if len(paths) != count:
            raise ValueError(f'Expected {count} frames, decoded {len(paths)}')
        duration = f'aresample=48000,aformat=channel_layouts=stereo,apad,atrim=end_sample={count*1600}'
        tracks = {'ogg': args.audio}
        if args.voice:
            tracks['voice.ogg'] = args.voice
        for suffix, source in tracks.items():
            run(*ff, '-i', source, '-af', duration, '-vn', '-c:a', 'libvorbis', '-q:a', '8', '-f', 'ogg', stage / suffix)
        with (stage / 'video.frames').open('wb') as stream:
            stream.write(struct.pack('<iii', 960, 540, count))
            offset = 12 + 12 * count
            for path in paths:
                length = path.stat().st_size
                if not 0 < length <= 8_000_000:
                    raise ValueError('Invalid encoded frame length')
                stream.write(struct.pack('<qi', offset, length))
                offset += length
            for path in paths:
                stream.write(path.read_bytes())
        # Frames act as the ready marker. Publish them after all required audio stems.
        linked = []
        try:
            for suffix in [*tracks, 'frames']:
                destination = folder / f'{args.row}.{suffix}'
                source = stage / ('video.frames' if suffix == 'frames' else suffix)
                os.link(source, destination)
                linked.append(destination)
        except BaseException:
            for destination in reversed(linked):
                destination.unlink()
            raise
        print(f'{folder}: scene {args.row}, {count} frames, {len(tracks)} stereo track(s)')


if __name__ == '__main__':
    main()