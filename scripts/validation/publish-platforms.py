"""Append native-tested packages without replacing an earlier release asset or tag."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile

TAG = 'v1.0.0-public-preview.1'
SOURCE = '2b2cb261900390cfd407cc7c6ee89c4ec0d48763'
ORIGINAL = {
    "FaultWitness-1.0.0-public-preview.1-examples.zip": "f6624723d07ab2043dc1e216395cf9d9fcf3f4efee6cf5f8e2fa79dfb0931350",
    "FaultWitness-1.0.0-public-preview.1-win-x64.zip": "bf3266e728de6d38d98a13e1dd48a93c33ab06114633451b1c887e4fd603fcf0",
    "SHA256SUMS": "8cac373d804b05ec37c49b25681ad4b933d5277a1a9fd6a93e68d099462c747b"
}
TARGETS = ['win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64']


def check(ok, message):
    if not ok:
        raise RuntimeError(message)


def api(endpoint):
    return json.loads(subprocess.check_output(['gh', 'api', 'repos/ToroFede/FaultWitness/' + endpoint]))


def assets():
    release = api('releases/tags/' + TAG)
    check(release['id'] == 486973873 and release['prerelease'] and not release['draft']
          and release['name'] == 'FaultWitness 1.0 Preview 1', 'Unexpected release')
    check(api('git/ref/tags/' + TAG)['object']['sha'] == SOURCE, 'Original release tag changed')
    return release['body'].replace('\r\n', '\n').strip(), {a['name']: a['digest'] for a in release['assets']}


def notes(sha):
    path = 'repos/ToroFede/FaultWitness/contents/docs/1.0/PREVIEW.md?ref=' + sha
    raw = subprocess.check_output(['gh', 'api', '-H', 'Accept: application/vnd.github.raw+json', path])
    return raw.decode('utf-8-sig').replace('\r\n', '\n').strip()


def publish():
    sha = os.environ['GITHUB_SHA']
    check(os.environ['GITHUB_REPOSITORY'] == 'ToroFede/FaultWitness' and
          os.environ['GITHUB_REF'] == 'refs/heads/release/1.0-platforms.publish', 'Wrong publication context')
    runs = api('actions/runs?event=push&branch=release%2F1.0-platforms.1&status=success&head_sha=' + sha)
    passed = {r['path']: r['id'] for r in runs['workflow_runs'] if r['head_sha'] == sha}
    check('.github/workflows/build.yml' in passed, 'General tests pending or failed')
    run = passed['.github/workflows/platforms.yml']
    jobs = api(f'actions/runs/{run}/jobs?per_page=50')['jobs']
    check(len(jobs) == 10 and all(j['conclusion'] == 'success' for j in jobs), 'Incomplete native checks')
    files = api(f'actions/runs/{run}/artifacts')['artifacts']
    check({f['name'] for f in files if not f['expired']} == {'preview-' + rid for rid in TARGETS},
          'Unexpected package set')
    original = notes(SOURCE)
    body = notes(sha) + f'\n\n[Native validation on GitHub Actions](https://github.com/ToroFede/FaultWitness/actions/runs/{run})'
    with tempfile.TemporaryDirectory() as temp:
        dest = Path(temp)
        subprocess.run(['gh', 'run', 'download', str(run), '--pattern', 'preview-*', '--dir', temp], check=True)
        checksums = {n: d for n, d in ORIGINAL.items() if n != 'SHA256SUMS'}
        pending = []
        for rid in TARGETS:
            name = 'FaultWitness-1.0.0-public-preview.1-' + rid + ('.zip' if rid == 'win-arm64' else '.tar.gz')
            archive = dest / ('preview-' + rid) / name
            check(archive.is_file() and 15_000_000 < archive.stat().st_size < 180_000_000, 'Missing package')
            with archive.open('rb') as data:
                digest = hashlib.file_digest(data, 'sha256').hexdigest()
            check(archive.with_name(name + '.sha256').read_text('ascii').split() == [digest, name],
                  'Package digest mismatch')
            checksums[name] = digest
            pending.append(archive)
        all_sums = dest / 'SHA256SUMS-all'
        all_sums.write_text(''.join(f'{digest}  {name}\n' for name, digest in sorted(checksums.items())), encoding='ascii')
        pending.append(all_sums)
        expected = {name: 'sha256:' + digest for name, digest in {**ORIGINAL, **checksums}.items()}
        expected[all_sums.name] = 'sha256:' + hashlib.sha256(all_sums.read_bytes()).hexdigest()
        current, present = assets()
        check(current in (original, body) and ORIGINAL.keys() <= present.keys() and
              all(expected.get(key) == value for key, value in present.items()), 'Existing release has changed')
        missing = [str(p) for p in pending if p.name not in present]
        if missing:
            subprocess.run(['gh', 'release', 'upload', TAG, *missing], check=True)
        current, present = assets()
        check(present == expected and current in (original, body), 'Release changed during upload')
        if current == original:
            page = dest / 'notes.md'
            page.write_text(body, encoding='utf-8')
            subprocess.run(['gh', 'release', 'edit', TAG, '--notes-file', str(page)], check=True)
        check(assets() == (body, expected), 'Release postcondition failed')
        print(f'Added five native-tested packages, preserving the original three assets and tag {TAG}')


if __name__ == '__main__':
    publish()
