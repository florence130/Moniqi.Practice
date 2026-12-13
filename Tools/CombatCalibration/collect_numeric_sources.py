"""Retain public numerical sources without updating any pinned runtime dependency."""
import argparse
import concurrent.futures
from datetime import datetime, timezone
import hashlib
from html.parser import HTMLParser
import io
import json
from pathlib import Path
import re
import subprocess
import zipfile

JOBS = {
    'PLD': ('tanks', 'paladin'), 'WAR': ('tanks', 'warrior'), 'DRK': ('tanks', 'dark-knight'),
    'GNB': ('tanks', 'gunbreaker'), 'WHM': ('healers', 'white-mage'), 'SCH': ('healers', 'scholar'),
    'AST': ('healers', 'astrologian'), 'SGE': ('healers', 'sage'), 'MNK': ('melee', 'monk'),
    'DRG': ('melee', 'dragoon'), 'NIN': ('melee', 'ninja'), 'SAM': ('melee', 'samurai'),
    'RPR': ('melee', 'reaper'), 'VPR': ('melee', 'viper'), 'BRD': ('ranged', 'bard'),
    'MCH': ('ranged', 'machinist'), 'DNC': ('ranged', 'dancer'), 'BLM': ('casters', 'black-mage'),
    'SMN': ('casters', 'summoner'), 'RDM': ('casters', 'red-mage'), 'PCT': ('casters', 'pictomancer'),
}
REPOSITORIES = {
    'xivgear': ('xiv-gear-planner/gear-planner', '3391e719f3cf68d1479c060d1f6bc6135445102d'),
    'ama': ('Amarantine-xiv/Amas-FF14-Combat-Sim_source', 'a176df9360a4a15bb2bd3aad744138c76c2a4622'),
    'ffxiv-stats': ('ffxiv-acerola/ffxiv_stats', '1c2cf777ecbc1951ad7e4be52e745fbd922f987e'),
    'bis-registry': ('xiv-gear-planner/static-bis-sets', '337c9c0a27d7095ec8c83fe69b817d0564cea893'),
}


def download(url):
    return subprocess.run(['curl.exe', '--fail', '--silent', '--show-error', '--location',
        '--max-time', '50', '--user-agent', 'Moniqi-Public-Numerical-Research/1.0', url],
        capture_output=True, check=True).stdout


def retain(path, url):
    receipt_path = path.with_suffix(path.suffix + '.receipt.json')
    if path.exists():
        receipt = json.loads(receipt_path.read_text(encoding='utf-8'))
        if receipt['url'] != url or receipt['sha256'] != hashlib.sha256(path.read_bytes()).hexdigest():
            raise ValueError('Retained source identity changed: ' + str(path))
        return receipt
    content = download(url)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content)
    receipt = dict(url=url, fetchedAt=datetime.now(timezone.utc).isoformat(), bytes=len(content),
                   sha256=hashlib.sha256(content).hexdigest(), path=path.as_posix())
    receipt_path.write_text(json.dumps(receipt, indent=2), encoding='utf-8')
    return receipt


def repository(output, name, repo, commit):
    archive = output / 'archives' / (name + '.zip')
    receipt = retain(archive, f'https://codeload.github.com/{repo}/zip/{commit}')
    paths = []
    with zipfile.ZipFile(io.BytesIO(archive.read_bytes())) as z:
        for member in z.infolist():
            if member.is_dir():
                continue
            relative = Path(*Path(member.filename).parts[1:])
            if '..' in relative.parts or relative.is_absolute():
                raise ValueError('Unsafe archive path')
            path = relative.as_posix()
            wanted = (path.lower().startswith(('license', 'readme')) or path in ('package.json', 'pyproject.toml', 'setup.py')
                or name == 'xivgear' and path.startswith('packages/xivmath/')
                or name == 'ama' and path.startswith('ama_xiv_combat_sim/')
                or name == 'ffxiv-stats' and path.startswith(('ffxiv_stats/', 'tests/'))
                or name == 'bis-registry' and path.endswith('.json'))
            if not wanted:
                continue
            content = z.read(member)
            target = output / 'repositories' / name / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            if target.exists() and target.read_bytes() != content:
                raise ValueError('Refusing to overwrite retained source: ' + str(target))
            target.write_bytes(content)
            paths.append(dict(path=target.as_posix(), sha256=hashlib.sha256(content).hexdigest()))
    return dict(name=name, repository=repo, commit=commit, archive=receipt, files=paths,
                role='Independent research source, not a runtime dependency update')


class PageText(HTMLParser):
    def __init__(self):
        super().__init__()
        self.parts = []
        self.links = []

    def handle_data(self, data):
        self.parts.append(data.strip())

    def handle_starttag(self, tag, attrs):
        href = dict(attrs).get('href', '')
        if tag == 'a' and any(domain in href for domain in ('xivgear.app', 'etro.gg', 'docs.google.com', 'fflogs.com')):
            self.links.append(href)


def guide(output, job, family, slug, kind):
    url = f'https://www.thebalanceffxiv.com/jobs/{family}/{slug}/{kind}/'
    path = output / 'guides' / f'{job}-{kind}.html'
    try:
        receipt = retain(path, url)
        parser = PageText()
        parser.feed(path.read_text(encoding='utf-8'))
        text = ' '.join(x for x in parser.parts if x)
        date = re.search(r'Last Updated:\s*(\d+ \w+?,? \d{4})', text)
        patch = re.search(r'Patch Applicable:\s*([\d.]+)', text)
        return dict(job=job, kind=kind, receipt=receipt, lastUpdated=date.group(1) if date else None,
                    patch=patch.group(1) if patch else None, referenceLinks=sorted(set(parser.links)))
    except (subprocess.CalledProcessError, ValueError, OSError) as error:
        return dict(job=job, kind=kind, url=url, error=str(error), accepted=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--repositories-only', action='store_true')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    results = []
    for name, (repo, commit) in REPOSITORIES.items():
        results.append(repository(args.output, name, repo, commit))
        print(f'Retained {name} at {commit}', flush=True)
    guides = []
    if not args.repositories_only:
        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
            futures = [pool.submit(guide, args.output, job, *data, kind)
                       for job, data in JOBS.items() for kind in ('basic-guide', 'best-in-slot')]
            for future in concurrent.futures.as_completed(futures):
                item = future.result()
                guides.append(item)
                print(f"{item['job']} {item['kind']}: {'retained' if 'receipt' in item else 'unavailable'}", flush=True)
    (args.output / 'source-index.json').write_text(json.dumps(dict(repositories=results,
        guides=sorted(guides, key=lambda x: (x['job'], x['kind'])), requestedRecentWindow=['2024-10-31', '2026-10-31'],
        limits=['A retrieval date is not a publication date. Undated or older pages are explicitly retained as such.',
                'Global patch potency and published gear are separate from installed CN2026.10.06 data and actual-player equipment.',
                'GitHub unauthenticated REST API was rate-limited; public git ls-remote supplied the fixed HEAD identities.',
                'Raw FFLogs cohort is retained separately under Sources/Combat/FFLogs/PublicExports; no parser multiplier is promoted to a formula.']),
        indent=2), encoding='utf-8')


if __name__ == '__main__':
    main()
