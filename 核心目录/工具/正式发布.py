"""Prepare release assets and stream a rebased Zip64 archive to GitHub assets.

Uses Python's zipfile and urllib. Credentials stay in memory. Existing remote
assets are only reused when their size and SHA-256 match. No assets are deleted.
"""
import argparse
import copy
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[2]
REPO = 'theifxzx666-blip/Nikke_Laplacehub'
API = 'https://api.github.com/repos/' + REPO
BLOCK = 4 * 1024 * 1024


def digest(path):
    with Path(path).open('rb') as src:
        return hashlib.file_digest(src, 'sha256').hexdigest()


def save(path, value):
    path = Path(path)
    if path.resolve().drive.upper() != 'D:':
        raise ValueError('Output must be on D')
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def version():
    return ET.parse(ROOT / 'src/Laplacehub.csproj').findtext('./PropertyGroup/Version')


class GitHub:
    def __init__(self):
        token = os.environ.get('GH_TOKEN') or os.environ.get('GITHUB_TOKEN')
        if not token:
            result = subprocess.run(['git', 'credential', 'fill'],
                input='protocol=https\nhost=github.com\n\n', text=True,
                capture_output=True, check=True, cwd=ROOT,
                env={**os.environ, 'GIT_TERMINAL_PROMPT': '0', 'GCM_INTERACTIVE': 'never'})
            token = dict(x.split('=', 1) for x in result.stdout.splitlines() if '=' in x).get('password')
        if not token:
            raise RuntimeError('GitHub credential unavailable')
        proxy = os.environ.get('HTTPS_PROXY') or os.environ.get('https_proxy')
        if not proxy:
            with socket.socket() as probe:
                probe.settimeout(1)
                if probe.connect_ex(('127.0.0.1', 7897)) == 0:
                    proxy = 'http://127.0.0.1:7897'
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({'https': proxy} if proxy else {}))
        self.headers = {'Authorization': 'Bearer ' + token, 'User-Agent': 'Laplacehub-Release',
                        'Accept': 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28'}

    def request(self, url, method='GET', value=None):
        if not url.startswith('https://api.github.com/'):
            raise ValueError('Unexpected API host')
        data = None if value is None else json.dumps(value, ensure_ascii=False).encode('utf-8')
        headers = {**self.headers, 'Content-Type': 'application/json'}
        for attempt in range(5):
            try:
                with self.opener.open(urllib.request.Request(url, data, headers, method=method), timeout=90) as response:
                    return json.load(response)
            except urllib.error.HTTPError as exc:
                if exc.code not in (429, 500, 502, 503, 504) or attempt == 4:
                    raise
            except (OSError, TimeoutError):
                if attempt == 4:
                    raise
            time.sleep(2 ** (attempt + 1))

    def assets(self, release_id):
        result, page = [], 1
        while True:
            batch = self.request(f'{API}/releases/{release_id}/assets?per_page=100&page={page}')
            result.extend(batch)
            if len(batch) < 100:
                return result
            page += 1

    def upload(self, release_id, name, source, size, sha256):
        match = next((x for x in self.assets(release_id) if x['name'] == name), None)
        if match:
            if match.get('state') == 'starter':
                self.preserve_incomplete(match)
            elif match['size'] != size or match.get('digest') != 'sha256:' + sha256:
                raise RuntimeError(f'Remote asset conflict, preserved existing asset {name}')
            else:
                print(f'REUSE {name}', flush=True)
                return match
        query = urllib.parse.urlencode({'name': name})
        url = f'https://uploads.github.com/repos/{REPO}/releases/{release_id}/assets?{query}'
        for attempt in range(5):
            source.seek(0)
            req = urllib.request.Request(url, source, {**self.headers,
                'Content-Type': 'application/octet-stream', 'Content-Length': str(size)}, method='POST')
            started = time.monotonic()
            try:
                with self.opener.open(req, timeout=1200) as response:
                    asset = json.load(response)
                if asset['size'] != size or asset.get('digest') != 'sha256:' + sha256:
                    raise RuntimeError(f'Uploaded asset digest mismatch {name}')
                seconds = time.monotonic() - started
                print(f'UPLOAD {name} {size} bytes {seconds:.1f}s {size / max(seconds, .1) / 1048576:.2f} MiB/s', flush=True)
                return asset
            except (OSError, TimeoutError, urllib.error.HTTPError) as exc:
                print(f'RETRY {name} {attempt + 1} {type(exc).__name__}', flush=True)
                time.sleep(2 ** (attempt + 1))
                match = next((x for x in self.assets(release_id) if x['name'] == name), None)
                if match:
                    if match['size'] == size and match.get('digest') == 'sha256:' + sha256:
                        return match
                    if match.get('state') == 'starter':
                        self.preserve_incomplete(match)
                    else:
                        raise RuntimeError(f'Incomplete remote asset retained {name}') from exc
                if attempt == 4:
                    raise

    def preserve_incomplete(self, asset):
        new_name = asset['name'] + '.incomplete-' + str(asset['id'])
        self.request(API + '/releases/assets/' + str(asset['id']), 'PATCH', {'name': new_name})
        print(f'PRESERVED incomplete asset {new_name}', flush=True)

    def upload_file(self, release_id, path, name=None):
        path = Path(path)
        with path.open('rb') as source:
            return self.upload(release_id, name or path.name, source, path.stat().st_size, digest(path))


def prepare(stage):
    ver = version()
    package = stage / 'standard'
    if package.exists():
        raise FileExistsError('Use a fresh release staging directory')
    package.mkdir(parents=True)
    exe = stage / 'publish/Laplacehub.exe'
    shutil.copy2(exe, package / exe.name)
    shutil.copytree(ROOT / 'src/docs', package / 'docs')
    shutil.copy2(ROOT / 'src/CHANGELOG.md', package / 'docs/CHANGELOG.md')
    shutil.copytree(ROOT.parent / '双服切换/补丁', package / '补丁')
    if len(list((package / '补丁').glob('*.patch'))) != 16:
        raise RuntimeError('Expected 16 patches')
    published = datetime.now(timezone.utc).replace(microsecond=0).isoformat().replace('+00:00', 'Z')
    url = f'https://github.com/{REPO}/releases/download/v{ver}/Laplacehub-v{ver}-win-x64.zip'
    notes = '拉普拉斯主题与纯黑夜间模式，独立下载管理和实时日志，存档体验、GM 分类、155 资源索引及竞技场检查更新。'
    metadata = {'schema': 1, 'product': 'laplacehub', 'channel': 'stable',
        'version': ver, 'minVersion': '1.16.0', 'publishedAt': published, 'notes': notes}
    save(package / 'manifest.json', {**metadata, 'purpose': 'package', 'patches': 16,
        'assets': [{'os': 'win-x64', 'url': url, 'entry': 'Laplacehub.exe',
                    'size': exe.stat().st_size, 'sha256': digest(exe)}]})
    archive = ROOT / f'20_交付/Laplacehub-v{ver}-win-x64.zip'
    with zipfile.ZipFile(archive, 'x', zipfile.ZIP_DEFLATED, compresslevel=6) as output:
        for file in sorted(package.rglob('*')):
            if file.is_file():
                output.write(file, file.relative_to(package).as_posix())
    sha = digest(archive)
    asset = {'os': 'win-x64', 'url': url, 'entry': 'Laplacehub.exe',
        'size': archive.stat().st_size, 'sha256': sha,
        'mirrors': ['https://ghfast.top/' + url, 'https://gh-proxy.com/' + url]}
    save(stage / 'manifest.json', {**metadata, 'assets': [asset]})
    shutil.copy2(stage / 'manifest.json', ROOT / f'20_交付/manifest-{ver}.json')
    (ROOT / f'20_交付/{archive.name}.sha256').write_text(f'{sha}  {archive.name}\n', encoding='ascii')
    save(stage / 'prepared.json', {'version': ver, 'archive': str(archive),
        'size': archive.stat().st_size, 'sha256': sha, 'publishedAt': published})
    print(json.dumps({'archive': archive.name, 'size': archive.stat().st_size, 'sha256': sha}), flush=True)


def replacements(stage, original):
    files = {}
    for file in (stage / 'standard').rglob('*'):
        if file.is_file():
            files[file.relative_to(stage / 'standard').as_posix()] = file.read_bytes()
    files['docs/正式版本说明.md'] = (stage / 'release-notes.md').read_bytes()
    files['使用说明.md'] = (stage / 'full-readme.md').read_bytes()
    launcher = original.read('启动工作台.cmd').replace(b'\r\r\n', b'\r\n')
    files['启动工作台.cmd'] = launcher
    manifest = json.loads(original.read('package-files.json').decode('utf-8-sig'))
    records = {x['path']: x for x in manifest['files']}
    for name, data in files.items():
        records[name] = {'path': name, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()}
    manifest['files'] = [records[name] for name in sorted(records)]
    manifest['totalFiles'] = len(manifest['files'])
    manifest['totalSize'] = sum(x['size'] for x in manifest['files'])
    manifest['workbenchVersion'] = version()
    files['package-files.json'] = (json.dumps(manifest, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
    save(stage / 'full-package-files.json', manifest)
    return files


def rebase(original_path, output, updates, timestamp):
    """Copy untouched compressed ZIP records and replace selected files once.

    Central directory records are regenerated by zipfile, including Zip64
    offsets. Local records retain their original CRC and compressed payload.
    """
    with zipfile.ZipFile(original_path) as source, zipfile.ZipFile(output, 'w',
            zipfile.ZIP_DEFLATED, allowZip64=True, compresslevel=6) as target:
        ordered = sorted(source.infolist(), key=lambda x: x.header_offset)
        for index, item in enumerate(ordered):
            if item.filename in updates:
                continue
            end = ordered[index + 1].header_offset if index + 1 < len(ordered) else source.start_dir
            left = end - item.header_offset
            source.fp.seek(item.header_offset)
            offset = target.fp.tell()
            while left:
                data = source.fp.read(min(BLOCK, left))
                if not data:
                    raise EOFError(item.filename)
                target.fp.write(data)
                left -= len(data)
            cloned = copy.copy(item)
            cloned.header_offset = offset
            target.filelist.append(cloned)
            target.NameToInfo[cloned.filename] = cloned
            target.start_dir = target.fp.tell()
            target._didModify = True
        for name in sorted(updates):
            info = zipfile.ZipInfo(name, timestamp)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16
            target.writestr(info, updates[name])


class UploadSink(io.RawIOBase):
    def __init__(self, github, release_id, stage, name, part_size):
        self.github, self.release_id, self.stage = github, release_id, stage
        self.name, self.part_size = name, part_size
        self.buffer = io.BytesIO()
        self.position = 0
        self.hasher = hashlib.sha256()
        self.parts = []
        self.pending = []
        self.number = 0
        self.executor = ThreadPoolExecutor(max_workers=4)
        self.first = b''
        self.tail = b''

    def writable(self):
        return True

    def seekable(self):
        return False

    def tell(self):
        return self.position

    def write(self, data):
        if len(self.first) < 4096:
            self.first += data[:4096 - len(self.first)]
        self.tail = (self.tail + data)[-1048576:]
        view = memoryview(data)
        self.hasher.update(view)
        self.position += len(view)
        while view:
            take = min(len(view), self.part_size - self.buffer.tell())
            self.buffer.write(view[:take])
            view = view[take:]
            if self.buffer.tell() == self.part_size:
                self.send()
        return len(data)

    def send(self):
        size = self.buffer.tell()
        if not size:
            return
        self.number += 1
        number = self.number
        name = f'{self.name}.{number:03d}'
        sha = hashlib.sha256(self.buffer.getbuffer()).hexdigest()
        source = self.buffer
        self.buffer = io.BytesIO()
        future = self.executor.submit(self.github.upload, self.release_id, name, source, size, sha)
        self.pending.append((future, name, size, sha))
        if len(self.pending) >= 4:
            self.drain()

    def drain(self):
        future, name, size, sha = self.pending.pop(0)
        asset = future.result()
        self.parts.append({'name': name, 'size': size, 'sha256': sha,
            'url': asset['browser_download_url'], 'assetId': asset['id']})
        save(self.stage / 'full-upload-progress.json', {'parts': self.parts,
            'uploadedBytes': sum(x['size'] for x in self.parts)})

    def finish(self):
        self.send()
        while self.pending:
            self.drain()
        self.executor.shutdown(wait=True)
        result = {'schema': 1, 'product': 'laplacehub-full', 'version': version(),
            'clientVersion': '155.6.11', 'launcherVersion': '0.0.6.935',
            'name': self.name, 'format': 'raw-split-zip64', 'size': self.position,
            'sha256': self.hasher.hexdigest(), 'parts': self.parts}
        save(self.stage / 'full-manifest.json', result)
        (self.stage / 'full-first.bin').write_bytes(self.first)
        (self.stage / 'full-tail.bin').write_bytes(self.tail)
        return result


def stream_full(stage, github, release_id, base):
    expected = 'd2e2cb0c8ed2e6c1ada861f5023fc3712abc7e901bea5b3a8d3a3fd5c992b300'
    if digest(base) != expected:
        raise RuntimeError('Validated base archive changed')
    prepared = json.loads((stage / 'prepared.json').read_text(encoding='utf-8'))
    stamp = datetime.fromisoformat(prepared['publishedAt'].replace('Z', '+00:00'))
    timestamp = (stamp.year, stamp.month, stamp.day, stamp.hour, stamp.minute, stamp.second)
    with zipfile.ZipFile(base) as source:
        updates = replacements(stage, source)
    sink = UploadSink(github, release_id, stage,
        f'Laplacehub-Full-v{version()}-935-win-x64.zip', 512 * 1024 * 1024)
    rebase(base, sink, updates, timestamp)
    result = sink.finish()
    print(json.dumps({'fullBytes': result['size'], 'parts': len(result['parts']),
                      'sha256': result['sha256']}), flush=True)
    return result


def selftest(stage):
    base = stage / 'zip-rebase-test-input.zip'
    target = stage / 'zip-rebase-test-output.zip'
    with zipfile.ZipFile(base, 'x', zipfile.ZIP_DEFLATED) as out:
        out.writestr('preserved.bin', bytes(range(256)) * 10000)
        with out.open('zip64.bin', 'w', force_zip64=True) as stream:
            stream.write(b'zip64' * 100)
        out.writestr('replace.txt', b'old')
    with target.open('xb') as out:
        rebase(base, out, {'replace.txt': b'new', 'new.txt': '拉普拉斯'.encode()}, (2027, 1, 2, 0, 0, 0))
    with zipfile.ZipFile(target) as check:
        assert check.testzip() is None
        assert len(check.namelist()) == len(set(check.namelist())) == 4
        assert check.read('preserved.bin') == bytes(range(256)) * 10000
        assert check.read('zip64.bin') == b'zip64' * 100
        assert check.read('replace.txt') == b'new'
        assert check.read('new.txt').decode() == '拉普拉斯'
    print('PASS ZIP raw-copy, Zip64 local record, replacements, new entry, CRC and contents')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('phase', choices=['prepare', 'selftest', 'inspect', 'draft', 'upload-standard', 'upload-full'])
    parser.add_argument('--stage', type=Path, required=True)
    parser.add_argument('--release-id', type=int)
    parser.add_argument('--base', type=Path)
    args = parser.parse_args()
    stage = args.stage.resolve()
    if stage.drive.upper() != 'D:':
        parser.error('Staging must be on D')
    if args.phase == 'prepare':
        prepare(stage)
    elif args.phase == 'selftest':
        selftest(stage)
    else:
        github = GitHub()
        if args.phase == 'inspect':
            release = github.request(API + '/releases/latest')
            print(json.dumps({k: release[k] for k in ['id', 'tag_name', 'html_url']}, ensure_ascii=False))
        elif args.phase == 'draft':
            sha = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip()
            data = {'tag_name': 'v' + version(), 'target_commitish': sha, 'name': 'Laplacehub v' + version(),
                    'body': (stage / 'release-notes.md').read_text(encoding='utf-8'),
                    'draft': True, 'prerelease': False}
            result = github.request(API + '/releases', 'POST', data)
            save(stage / 'github-draft.json', result)
            print(json.dumps({k: result[k] for k in ['id', 'tag_name', 'draft', 'html_url']}))
        elif args.phase == 'upload-standard':
            prepared = json.loads((stage / 'prepared.json').read_text(encoding='utf-8'))
            for path in [Path(prepared['archive']), stage / 'manifest.json', stage / 'release-notes.md']:
                github.upload_file(args.release_id, path)
        elif args.phase == 'upload-full':
            stream_full(stage, github, args.release_id, args.base)


if __name__ == '__main__':
    main()
