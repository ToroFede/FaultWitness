"""Assemble and verify one self-contained FaultWitness desktop publish (Python 3.12+)."""
import argparse
import base64
import csv
import gzip
import hashlib
import json
from pathlib import Path
import plistlib
import re
import shutil
import struct
import tarfile
import xml.etree.ElementTree as ET
import zipfile

REPO = Path(__file__).resolve().parents[1]
ASSETS = REPO / 'src/FaultWitness.App/Assets'
NUGET = 'https://api.nuget.org/v3/index.json'


def check(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def write(path, data):
    path.write_text(json.dumps(data, sort_keys=True, indent=2) + '\n', encoding='utf-8', newline='\n')


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def files(root):
    for path in sorted(root.rglob('*')):
        check(not path.is_symlink() and not path.is_junction(), f'Unexpected link {path}')
        if path.is_file():
            yield path.relative_to(root).as_posix(), path


def verify_host(path, rid):
    os_name, arch = rid.split('-')
    with path.open('rb') as stream:
        h = stream.read(4096)
    if os_name == 'win':
        offset = struct.unpack_from('<I', h, 60)[0]
        check(h[:2] == b'MZ' and h[offset:offset+4] == b'PE\0\0', 'Invalid PE host')
        actual = struct.unpack_from('<H', h, offset+4)[0]
        expected = 0x8664 if arch == 'x64' else 0xaa64
    elif os_name == 'linux':
        check(h[:5] == b'\x7fELF\x02', 'Invalid ELF64 host')
        actual = struct.unpack_from('<H', h, 18)[0]
        expected = 62 if arch == 'x64' else 183
    else:
        check(h[:4] == b'\xcf\xfa\xed\xfe', 'Invalid Mach-O host')
        actual = struct.unpack_from('<I', h, 4)[0]
        expected = 0x1000007 if arch == 'x64' else 0x100000c
    check(actual == expected, f'Wrong architecture for {path.name}')


def verify_payload(base, args):
    windows = args.rid.startswith('win-')
    name = 'FaultWitness'
    host = name + ('.exe' if windows else '')
    verify_host(base / host, args.rid)
    config, spec = name + '.runtimeconfig.json', name + '.deps.json'
    deps = read(base / spec)
    target = deps['runtimeTarget']['name']
    check(target.endswith('/' + args.rid), 'Wrong runtime target')
    libs = deps['targets'][target]
    check(name + '/' + args.version in libs, 'Product version mismatch')
    framework = read(base / config)['runtimeOptions']['includedFrameworks'][0]
    runtime = 'runtimepack.Microsoft.NETCore.App.Runtime.' + args.rid + '/' + framework['version']
    check(runtime in libs, 'Runtime pack missing')
    allowed = {host, config, spec}
    for key, entry in libs.items():
        check(re.fullmatch(r'[\w.-]+/[\w.+-]+', key), 'Unsafe package identity')
        for category in ('runtime', 'native', 'resources'):
            for file, metadata in entry.get(category, {}).items():
                leaf = Path(file).name
                if leaf.endswith('.pdb'):
                    continue
                relative = metadata['locale'] + '/' + leaf if category == 'resources' else leaf
                allowed.add(relative)
    actual = {name for name, _ in files(base)}
    check(allowed == actual, f'Unexpected or missing payload files: {allowed ^ actual}')
    return deps['libraries'], libs


def license_metadata(key, info, folders, destination):
    name, version = key.removeprefix('runtimepack.').split('/')
    folder = next(base / name.lower() / version for base in folders
                  if (base / name.lower() / version / '.nupkg.metadata').exists())
    source = read(folder / '.nupkg.metadata')
    check(source.get('source') == NUGET, f'Unexpected restore source for {key}')
    if info.get('sha512'):
        check(info['sha512'] == 'sha512-' + source['contentHash'], f'Restore hash mismatch for {key}')
    # The lockfile describes NuGet content. The signed .nupkg has a separate byte-for-byte hash.
    archive = next(folder.glob('*.nupkg'))
    with archive.open('rb') as stream:
        package_hash = hashlib.file_digest(stream, 'sha512').digest()
    check(package_hash == base64.b64decode(archive.with_suffix('.nupkg.sha512').read_text(encoding='ascii')),
          f'Package hash mismatch: {key}')
    nuspec = ET.parse(next(folder.glob('*.nuspec'))).getroot().find('{*}metadata')
    check(nuspec.findtext('{*}id').lower() == name.lower() and nuspec.findtext('{*}version') == version,
          f'Package identity mismatch: {key}')
    license_tag = nuspec.find('{*}license')
    license_id = license_tag.text
    if license_tag.get('type') == 'file':
        check((folder / license_id).is_file() and name == 'Avalonia.Angle.Windows.Natives', key)
        license_id = 'BSD-3-Clause'
    check(license_id in {'MIT', 'BSD-3-Clause', 'Apache-2.0'}, f'Unreviewed license: {key} {license_id}')
    notices = []
    for path in sorted(folder.iterdir()):
        if path.is_file() and re.search(r'licen[cs]e|notice|copyright|copying', path.name, re.I):
            new_path = destination / (name + '-' + version) / path.name
            new_path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, new_path)
            notices.append(new_path.relative_to(destination.parent).as_posix())
    url = f'https://www.nuget.org/packages/{name}/{version}'
    return {
        'name': name, 'version': version, 'purl': f'pkg:nuget/{name}@{version}',
        'licenses': [{'license': {'id': license_id}}],
        'copyright': nuspec.findtext('{*}copyright', ''),
        'externalReferences': [{'type': 'distribution', 'url': url}],
        'hashes': [{'alg': 'SHA-512', 'content': package_hash.hex()}],
        'properties': [{'name': 'nuget:contentHash', 'value': source['contentHash']}],
    }, notices


def inventory(args, stage, catalogs):
    assets = read(args.lab / 'build/obj/FaultWitness.App/project.assets.json')
    folders = list(map(Path, assets['packageFolders']))
    packages, edges = {}, {}
    for identities, libraries in catalogs:
        packages.update(identities)
        for key, item in libraries.items():
            edges.setdefault(key, set()).update(f'{n}/{v}' for n, v in item.get('dependencies', {}).items())
    root = 'FaultWitness/' + args.version
    components = []
    with (stage / 'DEPENDENCIES.csv').open('w', encoding='utf-8', newline='') as csvfile:
        writer = csv.writer(csvfile)
        writer.writerow(['Component', 'Version', 'License', 'Copyright', 'NuGet', 'Bundled notices'])
        for key, info in sorted(packages.items()):
            check(edges[key].issubset(packages), f'Unresolved dependency of {key}')
            if info['type'] == 'project':
                name, version = key.split('/')
                check(name.startswith('FaultWitness') and version == args.version, key)
                component = {'name': name, 'version': version, 'licenses': [{'license': {'id': 'MIT'}}]}
            else:
                component, notices = license_metadata(key, info, folders, stage / 'licenses')
                writer.writerow([component['name'], component['version'], component['licenses'][0]['license']['id'],
                                 component['copyright'], component['externalReferences'][0]['url'], ' | '.join(notices)])
            component['bom-ref'] = key
            component['type'] = 'application' if key == root else 'library'
            if key == root:
                application = component
            else:
                components.append(component)
    properties = [{'name': 'faultwitness:' + k, 'value': v} for k, v in
                  [('rid', args.rid), ('revision', args.revision), ('dirty', str(args.dirty).lower())]]
    write(stage / 'sbom.cdx.json', {
        'bomFormat': 'CycloneDX', 'specVersion': '1.5', 'version': 1,
        'metadata': {'component': application, 'properties': properties},
        'components': components,
        'dependencies': [{'ref': k, 'dependsOn': sorted(v)} for k, v in sorted(edges.items())],
    })


def assemble(args, stage):
    apple = args.rid.startswith('osx-')
    windows = args.rid.startswith('win-')
    app = stage / ('FaultWitness.app/Contents/MacOS' if apple else 'app' if args.rid == 'win-x64' else '.')
    app.mkdir(parents=True)
    for rel, file in files(args.lab / 'publish'):
        check('elevatedhelper' not in rel.casefold() and not rel.casefold().startswith('helper/'),
              'Elevated capture must not ship in this preview')
        target = app / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(file, target)
    catalogs = [verify_payload(app, args)]
    if windows:
        if args.rid == 'win-x64':
            shutil.copyfile(args.lab / 'launcher/FaultWitness.exe', stage / 'FaultWitness.exe')
        verify_host(stage / 'FaultWitness.exe', args.rid)
    elif apple:
        resources = app.parent / 'Resources'
        resources.mkdir()
        shutil.copyfile(ASSETS / 'FaultWitness.icns', resources / 'FaultWitness.icns')
        check((resources / 'FaultWitness.icns').read_bytes()[:4] == b'icns', 'Invalid bundle icon')
        build = args.version.split('-')[0]
        plist = {'CFBundleName': 'FaultWitness', 'CFBundleDisplayName': 'FaultWitness',
                 'CFBundleExecutable': 'FaultWitness', 'CFBundleIdentifier': 'io.github.torofede.FaultWitness',
                 'CFBundlePackageType': 'APPL', 'CFBundleIconFile': 'FaultWitness.icns',
                 'CFBundleShortVersionString': build, 'CFBundleVersion': build,
                 'NSHighResolutionCapable': True, 'FaultWitnessVersion': args.version + '+' + args.revision}
        (app.parent / 'Info.plist').write_bytes(plistlib.dumps(plist))
    else:
        shutil.copyfile(ASSETS / 'FaultWitness.png', stage / 'FaultWitness.png')
    docs = ['README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'SECURITY.md',
            'docs/capture-next-crash-security.md', 'docs/code-signing-policy.md']
    docs.extend(p.relative_to(REPO).as_posix() for p in (REPO / 'docs/1.0').glob('*.md') if p.name not in {'STATUS.md', 'REGULATORY.md', 'VALIDATION.md', 'DESIGN.md'})
    for rel in docs:
        target = stage / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(REPO / rel, target)
    inventory(args, stage, catalogs)
    entry = 'FaultWitness.exe' if windows else (app / 'FaultWitness').relative_to(stage).as_posix()
    manifest = {'version': args.version, 'revision': args.revision, 'dirty': args.dirty, 'rid': args.rid,
                'entryPoint': entry, 'files': {s: digest(p) for s, p in files(stage)}}
    write(stage / 'manifest.json', manifest)
    return manifest


def mode(path):
    return 0o755 if path.name in ('FaultWitness', 'createdump') else 0o644


def pack(args, stage, manifest):
    windows = args.rid.startswith('win-')
    archive = args.output / (stage.name + ('.zip' if windows else '.tar.gz'))
    extracted = args.lab / 'extracted'
    extracted.mkdir()
    if windows:
        with zipfile.ZipFile(archive, 'x') as out:
            for rel, path in files(stage):
                zi = zipfile.ZipInfo(stage.name + '/' + rel, date_time=(2000, 1, 1, 0, 0, 0))
                out.writestr(zi, path.read_bytes(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=5)
        with zipfile.ZipFile(archive) as check_zip:
            check_zip.extractall(extracted)
    else:
        with gzip.GzipFile(archive, 'xb', compresslevel=5, mtime=0) as compressed, \
                tarfile.open(fileobj=compressed, mode='w') as out:
            for rel, path in files(stage):
                item = tarfile.TarInfo(stage.name + '/' + rel)
                item.mode, item.size = mode(path), path.stat().st_size
                with path.open('rb') as stream:
                    out.addfile(item, stream)
        with tarfile.open(archive, 'r:gz') as check_tar:
            for member in check_tar:
                check(member.isfile() and member.mode == mode(Path(member.name)), 'Incorrect Unix permissions')
            check_tar.extractall(extracted, filter='data')
    actual = extracted / stage.name
    check([actual] == list(extracted.iterdir()), 'Incorrect archive root')
    expected = manifest['files'] | {'manifest.json': digest(stage / 'manifest.json')}
    check(expected == {s: digest(p) for s, p in files(actual)}, 'Extracted file list or hash mismatch')
    verify_host(actual / manifest['entryPoint'], args.rid)
    if args.rid.startswith('osx-'):
        plist = plistlib.loads((actual / 'FaultWitness.app/Contents/Info.plist').read_bytes())
        check(plist['FaultWitnessVersion'] == args.version + '+' + args.revision, 'Bundle version mismatch')
    for rel in ('manifest.json', 'sbom.cdx.json', 'DEPENDENCIES.csv'):
        shutil.copyfile(actual / rel, args.output / (stage.name + '.' + rel))
    checksum = digest(archive)
    (args.output / (archive.name + '.sha256')).write_text(checksum + '  ' + archive.name + '\n', encoding='ascii')
    print(f'Verified {archive.name} ({len(expected)} files) SHA-256 {checksum}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('lab', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('rid')
    parser.add_argument('version')
    parser.add_argument('revision')
    parser.add_argument('--dirty', action='store_true')
    args = parser.parse_args()
    stage = args.lab / ('FaultWitness-' + args.version + '-' + args.rid + ('-dirty' if args.dirty else ''))
    pack(args, stage, assemble(args, stage))
