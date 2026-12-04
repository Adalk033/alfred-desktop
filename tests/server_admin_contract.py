"""Real CPU Server and separate client keys for Desktop global administration.

Uses an isolated registry and profiles; never stops or unloads the installed
Server. Existing GGUF are imported in place. CPU-only QA does not use its GPU.
"""
import argparse
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--server', required=True, type=Path)
parser.add_argument('--contract', required=True, type=Path)
parser.add_argument('--models-dir', required=True, type=Path)
parser.add_argument('--output', required=True, type=Path)
args = parser.parse_args()
repo = Path(__file__).resolve().parents[1]
root = Path(tempfile.mkdtemp(prefix='server-admin-contract-', dir=repo / 'out'))
data = root / 'server'
exe = args.server.resolve()
env = {name: value for name, value in os.environ.items() if not name.startswith('ALFRED_')}
models = {'local/admin-inkling': args.models_dir.resolve() / 'Inkling-2-Mini-UD-IQ1_S.gguf',
          'local/admin-qwen': args.models_dir.resolve() / 'Qwen3.5-9B-Q5_K_M.gguf'}
before = {str(path): (path.stat().st_size, path.stat().st_mtime_ns) for path in models.values()}
subprocess.run([str(exe), 'config', 'init', '--data-dir', str(data), '--backend', 'cpu', '--offline'],
    env=env, capture_output=True, check=True)
config_path = data / 'server.json'
config = json.loads(config_path.read_text(encoding='utf-8-sig'))
config['resources'].update({'n_ctx': 512, 'n_threads': 2, 'n_batch': 128, 'n_ubatch': 64, 'n_gpu_layers': 0})
config['sampling']['max_completion_tokens'] = 64
config_path.write_text(json.dumps(config), encoding='utf-8')
admin = json.loads(subprocess.check_output([str(exe), 'keys', 'bootstrap', '--data-dir', str(data)], env=env, text=True))['key']
with socket.socket() as listener:
    listener.bind(('127.0.0.1', 0))
    port = listener.getsockname()[1]
base = f'http://127.0.0.1:{port}'
report = {'schema_version': 1, 'fixture': 'real CPU Server, distinct keys, production Desktop services, original GGUF',
          'production_server_used': False, 'gpu_inference_used': False, 'cases': []}
args.output.parent.mkdir(parents=True, exist_ok=True)
log = (root / 'server.log').open('w', encoding='utf-8')
child = None


def api(route, body=None, key=None):
    request = urllib.request.Request(base + route, data=None if body is None else json.dumps(body).encode(),
        headers={'Authorization': 'Bearer ' + (key or admin), 'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=300) as response:
        return json.load(response)


def start():
    global child
    child = subprocess.Popen([str(exe), 'serve', '--data-dir', str(data), '--port', str(port),
        '--import-root', str(args.models_dir.resolve())], env=env, stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW)
    for attempt in range(300):
        try:
            api('/health')
            return
        except OSError:
            if child.poll() is not None:
                raise RuntimeError('Isolated Server exited during startup')
            time.sleep(0.1)
    raise TimeoutError('Isolated Server did not become healthy')


try:
    start()
    registered = {identity: api('/api/v1/models/import', {'id': identity, 'path': str(path)}) for identity, path in models.items()}

    def create_key(name, scopes):
        return api('/api/v1/keys', {'name': name, 'scopes': scopes, 'rpm': 10000})['key']

    desktop_key = create_key('isolated Desktop administration', ['models:read', 'models:manage', 'system:read', 'system:manage'])
    external_key = create_key('isolated external client', ['models:read', 'models:manage', 'inference:execute'])
    reader_key = create_key('isolated read-only administration', ['models:read', 'system:read'])
    inference_key = create_key('isolated inference client', ['models:read', 'inference:execute'])
    api('/api/v1/models/' + registered['local/admin-qwen']['admin_id'] + '/load', {}, key=external_key)
    assert api('/api/v1/system/status')['loaded_model'] == 'local/admin-qwen'
    env.update({'ALFRED_DESKTOP_DATA_DIR': str(root / 'desktop'), 'ALFRED_TEST_URL': base + '/v1',
        'ALFRED_TEST_DESKTOP_KEY': desktop_key, 'ALFRED_TEST_EXTERNAL_KEY': external_key,
        'ALFRED_TEST_READER_KEY': reader_key, 'ALFRED_TEST_INFERENCE_KEY': inference_key})
    result = subprocess.run(['dotnet', str(args.contract.resolve()), 'server-admin'], env=env,
        capture_output=True, text=True, encoding='utf-8', timeout=600)
    client = json.loads(result.stdout)
    report['cases'].extend(client['cases'])
    assert result.returncode == 0, 'Desktop admin contract failed: ' + json.dumps(client)
    api('/api/v1/system/stop', {})
    child.wait(timeout=30)
    start()
    assert api('/api/v1/system/settings')['model_idle_timeout_seconds'] == 3600
    assert api('/api/v1/system/status')['state'] == 'idle'
    assert len(api('/api/v1/models')['data']) == 2
    report['cases'].append({'test': 'shared-idle-policy-and-registry-survive-server-restart', 'status': 'PASS'})
    after = {str(path): (path.stat().st_size, path.stat().st_mtime_ns) for path in models.values()}
    assert before == after and not list(data.rglob('*.gguf'))
    report['cases'].append({'test': 'original-weights-unchanged-and-not-copied', 'status': 'PASS'})
    report['status'] = 'PASS'
except BaseException as error:
    report['status'] = 'FAIL'
    report['error'] = str(error)
    raise
finally:
    if child is not None and child.poll() is None:
        try:
            api('/api/v1/system/stop', {})
            child.wait(timeout=30)
        except Exception:
            child.terminate()
            child.wait(timeout=15)
    log.close()
    args.output.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
print(json.dumps({'status': report['status'], 'cases': len(report['cases'])}))
