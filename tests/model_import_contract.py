"""Real Server + production Desktop import services; weights stay in place.

Creates an isolated registry/key store and never touches the installed Server.
No model loading, inference, downloads, GUI interaction or production keys.
"""
import argparse
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--server', required=True, type=Path)
parser.add_argument('--contract', required=True, type=Path)
parser.add_argument('--models-dir', required=True, type=Path)
parser.add_argument('--output', required=True, type=Path)
args = parser.parse_args()
repo = Path(__file__).resolve().parents[1]
root = Path(tempfile.mkdtemp(prefix='model-import-contract-', dir=repo / 'out'))
paths = [args.models_dir.resolve() / name for name in ['Inkling-2-Mini-UD-IQ1_S.gguf', 'Qwen3.5-9B-Q5_K_M.gguf']]
before = {str(path): (path.stat().st_size, path.stat().st_mtime_ns) for path in paths}
env = {name: value for name, value in os.environ.items() if not name.startswith('ALFRED_')}
exe = args.server.resolve()
key = json.loads(subprocess.check_output([str(exe), 'keys', 'bootstrap', '--data-dir', str(root / 'server')], env=env, text=True))['key']
with socket.socket() as listener:
    listener.bind(('127.0.0.1', 0))
    port = listener.getsockname()[1]
base = f'http://127.0.0.1:{port}'
report = {'schema_version': 1, 'fixture': 'real CPU Server, production Desktop import services, existing GGUF in place', 'cases': []}
args.output.parent.mkdir(parents=True, exist_ok=True)


def api(route, body=None):
    request = urllib.request.Request(base + route, data=None if body is None else json.dumps(body).encode(),
        headers={'Authorization': 'Bearer ' + key, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=240) as response:
        return json.load(response)


log = (root / 'server.log').open('w', encoding='utf-8')
child = subprocess.Popen([str(exe), 'serve', '--data-dir', str(root / 'server'), '--port', str(port),
    '--backend', 'cpu', '--offline', '--import-root', str(args.models_dir.resolve())], env=env, stdout=log, stderr=log,
    creationflags=subprocess.CREATE_NO_WINDOW)
try:
    for attempt in range(300):
        try:
            api('/health')
            break
        except OSError:
            if child.poll() is not None:
                raise RuntimeError('Isolated Server exited during startup')
            time.sleep(0.1)
    else:
        raise TimeoutError('Isolated Server did not become healthy')
    # Reproduce the exact old Desktop payload before testing the fix.
    try:
        api('/api/v1/models/import', {'path': str(paths[0])})
        raise AssertionError('Server unexpectedly accepted the old payload without id')
    except urllib.error.HTTPError as error:
        detail = json.load(error)
        assert error.code == 400 and 'explicit model id' in detail['error']['message']
        report['old_request_rejected'] = {'status': error.code, 'message': detail['error']['message']}
    env.update({'ALFRED_DESKTOP_DATA_DIR': str(root / 'desktop'), 'ALFRED_TEST_URL': base + '/v1',
                'ALFRED_TEST_DESKTOP_KEY': key, 'ALFRED_TEST_MODEL_FILES': json.dumps([str(path) for path in paths])})
    result = subprocess.run(['dotnet', str(args.contract.resolve()), 'import-models'], env=env,
        capture_output=True, text=True, encoding='utf-8', timeout=600)
    assert result.returncode == 0, result.stdout + result.stderr
    client_report = json.loads(result.stdout)
    report['cases'].extend(client_report['cases'])
    registry = api('/api/v1/models')['data']
    assert len(registry) == 2 and all(model['installed'] for model in registry)
    expected_hashes = {'Inkling-2-Mini-UD-IQ1_S.gguf': '17a7ff34acb0e1fe878309962458e0633172c7f93ffe3b1c4f5f6b317dc317db',
                       'Qwen3.5-9B-Q5_K_M.gguf': 'dc2a39aef291f91a9116ad214058da0d86eb648743a124bd8c333787c4b9c91c'}
    for model in registry:
        assert model['sha256'] == expected_hashes[model['filename']], 'GGUF identity changed'
    report['cases'].append({'test': 'both-original-gguf-hashes-and-registry', 'status': 'PASS'})
    after = {str(path): (path.stat().st_size, path.stat().st_mtime_ns) for path in paths}
    assert before == after
    assert not list((root / 'server').rglob('*.gguf')), 'Unexpected copy of model weights'
    report['cases'].append({'test': 'weights-unchanged-and-not-copied', 'status': 'PASS'})
    report['status'] = 'PASS'
except BaseException as error:
    report['status'] = 'FAIL'
    report['error'] = str(error)
    raise
finally:
    try:
        api('/api/v1/system/stop', {})
        child.wait(timeout=30)
    except Exception:
        child.terminate()
        child.wait(timeout=15)
    log.close()
    args.output.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
print(json.dumps({'status': report['status'], 'cases': len(report['cases'])}))
