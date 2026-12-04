"""Isolated visual regression session for model navigation and HTTP failures.

The loopback HTTP fixture is not inference. No real profile, credentials, model
files, installed application or running Server are changed.
"""
import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import tempfile
import threading
import time

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--desktop', required=True, type=Path)
parser.add_argument('--scenario', choices=['unauthorized', 'available', 'offline'], required=True)
parser.add_argument('--info', required=True, type=Path)
parser.add_argument('--stop-file', required=True, type=Path)
args = parser.parse_args()
root = Path(tempfile.mkdtemp(prefix='model-navigation-', dir=Path(__file__).resolve().parents[1] / 'out'))
report = {'scenario': args.scenario, 'root': str(root), 'fixture': 'loopback HTTP, no inference', 'requests': []}


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *unused):
        pass

    def do_GET(self):
        status = 200
        if self.path == '/health':
            value = {'status': 'healthy'}
        elif args.scenario == 'unauthorized':
            status = 401
            value = {'error': {'code': 'invalid_api_key', 'message': 'API key missing or invalid.', 'type': 'authentication_error'}}
        elif self.path == '/api/v1/session':
            value = {'scopes': ['inference:execute', 'models:read'], 'key_id': 'synthetic-ui-fixture'}
        elif self.path == '/v1/models':
            value = {'object': 'list', 'data': [self.public_model()]}
        elif self.path.startswith('/v1/models/'):
            value = self.public_model()
        elif self.path == '/api/v1/models':
            value = {'data': [{'id': 'local/ui-fixture', 'admin_id': 'ui-fixture', 'loaded': False, 'resources': {}, 'total_size_bytes': 1024}]}
        else:
            status = 403
            value = {'error': {'code': 'insufficient_permissions', 'message': 'Permission denied.', 'type': 'permission_error'}}
        report['requests'].append({'path': self.path, 'status': status})
        body = json.dumps(value).encode()
        self.send_response(status)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    @staticmethod
    def public_model():
        return {'id': 'local/ui-fixture', 'object': 'model', 'alfred': {'provider': 'local',
                'capabilities': {'chat': True}, 'defaults': {}, 'configured_resources': {'n_ctx': 4096}}}


server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
port = server.server_address[1]
if args.scenario == 'offline':
    server.server_close()
else:
    threading.Thread(target=server.serve_forever, daemon=True).start()
env = {name: value for name, value in os.environ.items() if not name.startswith('ALFRED_')}
env.update({'ALFRED_DESKTOP_DATA_DIR': str(root / 'profile'), 'ALFRED_BASE_URL': f'http://127.0.0.1:{port}/v1',
            'ALFRED_MODEL': 'local/ui-fixture'})
if args.scenario == 'available':
    env['ALFRED_API_KEY'] = 'synthetic-ui-fixture'
child = subprocess.Popen([str(args.desktop.resolve())], env=env, creationflags=subprocess.CREATE_NO_WINDOW)
report.update({'desktop_pid': child.pid, 'running': True, 'profile_isolated': True})


def save():
    args.info.parent.mkdir(parents=True, exist_ok=True)
    args.info.write_text(json.dumps(report, indent=2), encoding='utf-8')


try:
    deadline = time.monotonic() + 900
    while child.poll() is None and not args.stop_file.exists() and time.monotonic() < deadline:
        save()
        time.sleep(0.25)
finally:
    report['exit_code_before_cleanup'] = child.poll()
    if child.poll() is None:
        child.terminate()
        child.wait(timeout=15)
        report['terminated_owned_test_process'] = True
    report['running'] = False
    if args.scenario != 'offline':
        server.shutdown()
        server.server_close()
    save()
print(json.dumps({'scenario': args.scenario, 'exit_code_before_cleanup': report['exit_code_before_cleanup']}))
