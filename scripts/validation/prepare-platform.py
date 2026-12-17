"""Add platform instructions to a pristine tag build, then recheck the complete archive."""
import argparse
from pathlib import Path
import runpy
import shutil
import subprocess
from types import SimpleNamespace


SOURCE = '2b2cb261900390cfd407cc7c6ee89c4ec0d48763'
VERSION = '1.0.0-public-preview.1'
CONTROL = Path(__file__).resolve().parents[2]


def git(folder, *command):
    return subprocess.check_output(['git', *command], cwd=folder, text=True).strip()


def require(value, message):
    if not value:
        raise ValueError(message)


def prepare(product, work, rid, revision):
    require(git(product, 'rev-parse', 'HEAD') == SOURCE and not git(product, 'status', '--porcelain'),
            'Expected the original, clean Preview 1 checkout')
    require(git(CONTROL, 'rev-parse', 'HEAD') == revision and not git(CONTROL, 'status', '--porcelain'),
            'Unexpected distribution revision')
    # Distribution changes must never mask application changes.
    require(git(CONTROL, 'rev-parse', 'HEAD:src') == git(product, 'rev-parse', 'HEAD:src'),
            'Application sources differ from the tag')
    api = runpy.run_path(str(product / 'scripts/desktop_package.py'))
    stage = work / 'build-work' / rid / f'FaultWitness-{VERSION}-{rid}'
    manifest = api['read'](stage / 'manifest.json')
    require(manifest['revision'] == SOURCE and manifest['version'] == VERSION and
            not manifest['dirty'] and manifest['rid'] == rid, 'Wrong tagged build')
    for item in ('README.md', 'SECURITY.md', 'docs/1.0/PLATFORMS.md', 'docs/1.0/RELEASE.md',
                 'docs/1.0/PREVIEW.md', 'docs/code-signing-policy.md'):
        require(item in manifest['files'], f'Missing packaged documentation {item}')
        shutil.copyfile(CONTROL / item, stage / item)
        manifest['files'][item] = api['digest'](stage / item)
    manifest['documentationRevision'] = revision
    api['write'](stage / 'manifest.json', manifest)
    lab, output = work / 'verify', work / 'verified'
    lab.mkdir()
    output.mkdir()
    api['pack'](SimpleNamespace(rid=rid, version=VERSION, revision=SOURCE, lab=lab, output=output), stage, manifest)
    # A Windows CR in the filename column is a literal character to shasum on Unix.
    extension = '.zip' if rid.startswith('win-') else '.tar.gz'
    archive = output / (stage.name + extension)
    checksum = output / (archive.name + '.sha256')
    line = api['digest'](archive) + '  ' + archive.name + '\n'
    require(checksum.read_text(encoding='ascii') == line, 'Packaging checksum mismatch')
    checksum.write_text(line, encoding='ascii', newline='\n')
    print(f'{rid} application {SOURCE}, instructions {revision}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('product', type=Path)
    parser.add_argument('work', type=Path)
    parser.add_argument('rid', choices=('win-arm64', 'osx-x64', 'osx-arm64', 'linux-x64', 'linux-arm64'))
    parser.add_argument('revision')
    args = parser.parse_args()
    prepare(args.product.resolve(), args.work.resolve(), args.rid, args.revision)
