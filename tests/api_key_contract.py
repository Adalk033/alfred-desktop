"""Two disposable loopback servers using real Desktop services, no installed profiles."""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request

server, contract, output = map(lambda arg: Path(arg).resolve(), sys.argv[1:])
if output.exists():
    raise FileExistsError(output)
env = {k:v for k,v in os.environ.items() if not k.startswith('ALFRED_')}
env['PATH'] = 'C:/Program Files/NVIDIA GPU Computing Toolkit/CUDA/v13.5/bin/x64;' + env['PATH']
processes = []
local = urllib.request.build_opener(urllib.request.ProxyHandler({}))
with tempfile.TemporaryDirectory() as folder:
    root = Path(folder)
    credentials = {}
    try:
        for label in ['A','B']:
            data = root/label
            key = json.loads(subprocess.check_output(
                [server,'keys','bootstrap','--data-dir',data],env=env,timeout=30))['key']
            with socket.socket() as sock:
                sock.bind(('127.0.0.1',0))
                port = sock.getsockname()[1]
            base = f'http://127.0.0.1:{port}'
            child = subprocess.Popen([server,'serve','--data-dir',data,'--backend','cpu',
                '--port',str(port),'--offline'],env=env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
            processes.append(child)
            for _ in range(600):
                if child.poll() is not None:
                    raise RuntimeError('Isolated listener exited')
                try:
                    with local.open(base+'/health',timeout=1):
                        break
                except OSError:
                    time.sleep(.1)
            else:
                raise TimeoutError('Isolated listener not ready')
            credentials['ALFRED_TEST_URL_'+label] = base+'/v1'
            credentials['ALFRED_TEST_KEY_'+label] = key
            if label=='A':
                for i in range(100):
                    req = urllib.request.Request(base+'/api/v1/keys',
                        data=json.dumps(dict(name=f'Client {i}',scopes=['models:read'])).encode(),
                        headers={'Authorization':'Bearer '+key,'Content-Type':'application/json'})
                    with local.open(req,timeout=10) as response:
                        assert response.status==201
        result = subprocess.run(['dotnet',contract,'keys'],capture_output=True,timeout=90,
            env=dict(env,**credentials,ALFRED_DESKTOP_DATA_DIR=str(root/'desktop')))
        if result.returncode:
            raise RuntimeError(f'Desktop contract failed (exit {result.returncode})')
        report=json.loads(result.stdout)
        assert report['status']=='PASS'
        output.write_text(json.dumps(report,indent=2))
    finally:
        for child in processes:
            if child.poll() is None:
                child.terminate()
            child.wait(timeout=15)
