"""Build and verify a local Zip64 delivery without changing installed games."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import time
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[2]
BLOCK = 4 * 1024 * 1024

def sha(path):
    with open(path, 'rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()

def write_json(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')

def safe_name(name):
    value = PurePosixPath(name.replace('\\', '/'))
    if value.is_absolute() or '..' in value.parts or ':' in name:
        raise ValueError(f'Unsafe archive entry {name}')
    return value.as_posix()

def prepare(stage):
    package = stage / 'package'
    if not (package / 'Laplacehub.exe').is_file():
        raise RuntimeError('Publish Laplacehub.exe before preparing the package')
    inputs = ROOT / '20_交付'
    expected = {
        'client/client-base-155.6.11.zip': 'd15c7642045c765267800eecf38175610073a8439220d70eb75c75b6894eb275',
        'client/client-patches-155.6.11.zip': 'eac186e57edec2a89813814429a7e92676ad7bb6ccd29339c1383246c68c7b90',
        'server/server-155.6.11.zip': '7e9e7c0841b97ad25bb8e19ce23969eb19093eb4af52720bd07f6de2985fd249',
    }
    for name, digest in expected.items():
        if sha(inputs / name) != digest:
            raise RuntimeError(f'Input SHA-256 mismatch {name}')
        print(f'INPUT OK {name}', flush=True)
    files = json.loads((inputs / 'client/client-files-155.6.11.json').read_text(encoding='utf-8-sig'))
    expected_files = {safe_name(x['path']): x for x in files['files']}
    for name, target in [('client/client-base-155.6.11.zip', 'client/NIKKEG'),
                         ('server/server-155.6.11.zip', 'server/EpinelPS')]:
        with zipfile.ZipFile(inputs / name) as archive:
            entries = [x for x in archive.infolist() if not x.is_dir()]
            if name.startswith('client/') and {safe_name(x.filename) for x in entries} != set(expected_files):
                raise RuntimeError('Client file manifest does not cover the archive')
            for item in entries:
                rel = safe_name(item.filename)
                dest = package / target / rel
                if dest.exists():
                    raise FileExistsError(f'Fresh extraction required {dest}')
                dest.parent.mkdir(parents=True, exist_ok=True)
                digest = hashlib.sha256()
                with archive.open(item) as src, dest.open('xb') as out:
                    while chunk := src.read(BLOCK):
                        out.write(chunk)
                        digest.update(chunk)
                if name.startswith('client/'):
                    record = expected_files[rel]
                    if dest.stat().st_size != record['size'] or digest.hexdigest() != record['sha256']:
                        raise RuntimeError(f'Client file mismatch {rel}')
            print(f'EXTRACT OK {name} {len(entries)} files', flush=True)
    patches = ROOT.parent / '双服切换/补丁'
    if len(list(patches.glob('*.patch'))) != 16:
        raise RuntimeError('Expected 16 server feature patches')
    for source in patches.iterdir():
        if source.is_file():
            dest = package / '补丁' / source.name
            dest.parent.mkdir(exist_ok=True)
            shutil.copy2(source, dest)
    shutil.copytree(ROOT / 'src/docs', package / 'docs', dirs_exist_ok=True)
    shutil.copy2(ROOT / 'src/CHANGELOG.md', package / 'docs/CHANGELOG.md')
    for relative in ['client/client-manifest.json', 'client/client-files-155.6.11.json',
                     'client/client-patches-155.6.11.zip', 'server/server-manifest.json']:
        dest = package / 'distribution' / relative
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(inputs / relative, dest)
    (package / 'portable.txt').write_text('Laplacehub portable package\n', encoding='utf-8')
    write_json(package / 'Laplacehub.json', {'SchemaVersion': 5, 'ClientRel': r'client\NIKKEG', 'ServerRel': r'server\EpinelPS'})
    launcher = '''@echo off
setlocal
cd /d "%~dp0"
if not exist "%~dp0.runtime\\temp" mkdir "%~dp0.runtime\\temp"
set "TEMP=%~dp0.runtime\\temp"
set "TMP=%TEMP%"
set "DOTNET_BUNDLE_EXTRACT_BASE_DIR=%~dp0.runtime\\bundle"
start "" "%~dp0Laplacehub.exe"
endlocal
'''
    (package / '启动工作台.cmd').write_bytes(launcher.replace('\n', '\r\n').encode('utf-8'))
    version = ET.parse(ROOT / 'src/Laplacehub.csproj').findtext('./PropertyGroup/Version')
    exe = package / 'Laplacehub.exe'
    write_json(package / 'manifest.json', {
        'schema': 1, 'product': 'laplacehub', 'channel': 'local', 'purpose': 'package',
        'version': version, 'minVersion': '1.16.0', 'patches': 16,
        'assets': [{'os': 'win-x64', 'entry': 'Laplacehub.exe', 'size': exe.stat().st_size, 'sha256': sha(exe)}],
    })
    write_json(stage / 'logs/inputs.json', {'checked': expected, 'clientFiles': len(expected_files)})

def pack(stage, resources, output):
    package = stage / 'package'
    if not (resources / 'core/catalog.ndb').is_file() or not (resources / '.patch_state.json').is_file():
        raise RuntimeError('Complete resource catalog and state are required')
    sources = []
    for file in sorted(package.rglob('*')):
        if file.is_file():
            sources.append((file, file.relative_to(package).as_posix()))
    for file in sorted(resources.rglob('*')):
        if file.is_symlink() or file.is_junction():
            raise RuntimeError(f'Resource links are unsupported {file}')
        if file.is_file():
            sources.append((file, 'client/NIKKEG/Unity/com_proximabeta_NIKKE/com.shiftup.patch/' + file.relative_to(resources).as_posix()))
    names = [name.casefold() for _, name in sources]
    if len(names) != len(set(names)):
        raise RuntimeError('Duplicate package paths')
    total = sum(path.stat().st_size for path, _ in sources)
    if shutil.disk_usage(output.parent).free < total + 2 * 1024**3:
        raise RuntimeError('Need full stored size plus 2 GiB free for this package')
    records, done, last = [], 0, time.monotonic()
    print(f'PACK START {len(sources)} files {total} bytes', flush=True)
    with zipfile.ZipFile(output, 'x', allowZip64=True) as archive:
        for source, name in sources:
            before = source.stat()
            digest = hashlib.sha256()
            info = zipfile.ZipInfo.from_file(source, name)
            info.compress_type = zipfile.ZIP_STORED if before.st_size >= 256 * 1024**2 or source.suffix.lower() in {'.zip', '.exe', '.mp4', '.jpg', '.png'} else zipfile.ZIP_DEFLATED
            info._compresslevel = 1
            with source.open('rb') as src, archive.open(info, 'w', force_zip64=True) as dest:
                while chunk := src.read(BLOCK):
                    dest.write(chunk)
                    digest.update(chunk)
                    done += len(chunk)
                    if time.monotonic() - last >= 10:
                        print(f'PACK {done / total:.1%} {done}/{total}', flush=True)
                        last = time.monotonic()
            after = source.stat()
            if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                raise RuntimeError(f'Source changed during packing {source}')
            records.append({'path': name, 'size': before.st_size, 'sha256': digest.hexdigest()})
        data = {'schema': 1, 'algorithm': 'SHA-256', 'files': records, 'totalFiles': len(records), 'totalSize': total}
        archive.writestr('package-files.json', json.dumps(data, ensure_ascii=False, indent=2))
    write_json(stage / 'logs/package-files.json', data)
    print(f'PACK COMPLETE {output.stat().st_size} bytes', flush=True)

def verify(stage, output):
    started = time.monotonic()
    with zipfile.ZipFile(output) as archive:
        data = json.loads(archive.read('package-files.json'))
        entries = {item.filename: item for item in archive.infolist()}
        if len(entries) != len(archive.infolist()):
            raise RuntimeError('Duplicate archive entries')
        expected = {item['path'] for item in data['files']} | {'package-files.json'}
        if set(entries) != expected:
            raise RuntimeError('Package file manifest mismatch')
        done, last = 0, time.monotonic()
        for record in data['files']:
            info = entries[record['path']]
            safe_name(info.filename)
            if info.file_size != record['size']:
                raise RuntimeError(f'Size mismatch {info.filename}')
            with archive.open(info) as stream:
                actual = hashlib.file_digest(stream, 'sha256').hexdigest()
            if actual != record['sha256']:
                raise RuntimeError(f'SHA-256 mismatch {info.filename}')
            done += record['size']
            if time.monotonic() - last >= 10:
                print(f'VERIFY {done / data["totalSize"]:.1%}', flush=True)
                last = time.monotonic()
    digest = sha(output)
    output.with_suffix(output.suffix + '.sha256').write_text(f'{digest}  {output.name}\n', encoding='ascii')
    result = {'archive': output.name, 'size': output.stat().st_size, 'sha256': digest,
              'verifiedFiles': len(data['files']), 'verifiedBytes': data['totalSize'],
              'seconds': round(time.monotonic() - started, 2), 'crcAndSha256': True}
    write_json(stage / 'logs/package-verification.json', result)
    print(json.dumps(result, ensure_ascii=False), flush=True)

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('phase', choices=['prepare', 'pack', 'verify'])
    parser.add_argument('--stage', type=Path, required=True)
    parser.add_argument('--resources', type=Path)
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    for path in [args.stage, args.output]:
        if path and path.resolve().drive.upper() != 'D:':
            parser.error('All output and staging paths must be on D')
    if args.phase == 'prepare':
        prepare(args.stage.resolve())
    elif args.phase == 'pack':
        pack(args.stage.resolve(), args.resources.resolve(), args.output.resolve())
    else:
        verify(args.stage.resolve(), args.output.resolve())
