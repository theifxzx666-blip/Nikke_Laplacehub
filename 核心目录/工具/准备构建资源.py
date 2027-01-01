"""Restore pinned build inputs without copying local settings or dependencies."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import urllib.request
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[2]
MANIFEST = Path(__file__).with_name('构建资源.json')


def digest(path):
    with Path(path).open('rb') as file:
        return hashlib.file_digest(file, 'sha256').hexdigest()


def matches(path, item):
    return path.is_file() and path.stat().st_size == item['size'] and digest(path) == item['sha256']


def target_path(workspace, relative):
    path = PurePosixPath(relative)
    if path.is_absolute() or not path.parts or any(part in ('..', '.') or ':' in part or '\\' in part for part in path.parts):
        raise ValueError('Unsafe resource path')
    target = (workspace / Path(*path.parts)).resolve()
    if not target.is_relative_to(workspace.resolve()):
        raise ValueError('Resource target is outside the workspace')
    return target


def restore(workspace, manifest, offline=False):
    workspace = Path(workspace).resolve()
    files = manifest['files']
    targets = [(item, target_path(workspace, item['path'])) for item in files]
    missing = [(item, target) for item, target in targets if not matches(target, item)]
    if not missing:
        return {'verified': len(files), 'restored': 0, 'networkUsed': False}
    conflicts = [item['path'] for item, target in missing if target.exists()]
    if conflicts:
        raise ValueError('Existing resources differ from the pinned release. Retain and review them before retrying ' + ', '.join(conflicts))
    if offline:
        raise FileNotFoundError('Missing pinned build resources ' + ', '.join(item['path'] for item, _ in missing))
    if not manifest['url'].startswith('https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/'):
        raise ValueError('Unexpected resource source')
    cache = workspace / '临时车间/build-resources-cache'
    cache.mkdir(parents=True, exist_ok=True)
    archive = cache / (manifest['sha256'] + '.zip')
    network = False
    if not matches(archive, manifest):
        partial = cache / (manifest['sha256'] + '-' + uuid.uuid4().hex + '.partial')
        request = urllib.request.Request(manifest['url'], headers={'User-Agent': 'Laplacehub-Build'})
        with urllib.request.urlopen(request, timeout=180) as response, partial.open('xb') as output:
            shutil.copyfileobj(response, output)
        if not matches(partial, manifest):
            raise ValueError('Build archive checksum mismatch, retained partial ' + str(partial))
        if archive.exists():
            archive.rename(cache / (archive.name + '.invalid-' + uuid.uuid4().hex))
        partial.rename(archive)
        network = True
    with zipfile.ZipFile(archive) as package:
        if package.namelist() != [item['path'] for item in files]:
            raise ValueError('Unexpected build archive entries')
        for item, _ in targets:
            info = package.getinfo(item['path'])
            if info.file_size != item['size']:
                raise ValueError('Build archive resource size mismatch')
            with package.open(info) as source:
                if hashlib.file_digest(source, 'sha256').hexdigest() != item['sha256']:
                    raise ValueError('Build archive resource checksum mismatch')
        for item, target in missing:
            target.parent.mkdir(parents=True, exist_ok=True)
            with package.open(item['path']) as source, target.open('xb') as output:
                shutil.copyfileobj(source, output)
            if not matches(target, item):
                raise ValueError('Restored resource checksum mismatch ' + item['path'])
    return {'verified': len(files), 'restored': len(missing), 'networkUsed': network}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--workspace', type=Path, default=ROOT)
    parser.add_argument('--offline', action='store_true')
    args = parser.parse_args()
    manifest = json.loads(MANIFEST.read_text(encoding='utf-8'))
    print(json.dumps(restore(args.workspace, manifest, args.offline), ensure_ascii=False))


if __name__ == '__main__':
    main()
