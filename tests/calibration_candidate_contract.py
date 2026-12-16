"""Run the Desktop HTTP calibration contract against an isolated native Server.

Requires the sibling Server test harness and existing local GGUF. No installed
profile, credentials database, model file, or application is modified.
"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from types import SimpleNamespace

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--server',type=Path,required=True)
p.add_argument('--model',type=Path,required=True)
p.add_argument('--client',type=Path,required=True)
p.add_argument('--server-tests',type=Path,required=True)
p.add_argument('--output',type=Path,required=True)
p.add_argument('--task',choices=['code_analysis','structured_output'],default='code_analysis')
a=p.parse_args()
if a.output.exists():p.error('Use a new output')
sys.path.insert(0,str(a.server_tests.resolve(strict=True)))
from advanced_inference_validation import Experiment,sha256,atomic_write_evidence

args=SimpleNamespace(server=a.server.resolve(strict=True),gguf=a.model.resolve(strict=True),
 backend='cpu',profile='auto',gpu_layers=0,batch=512,ubatch=64,threads=0,threads_batch=0,
 flash_attn=-1,cache_k='f16',cache_v='f16',context_limit=16384,timeout=240,max_tokens=96,
 thinking='off',reasoning_effort=None)
client=a.client.resolve(strict=True)
report=dict(server_binary_sha256=sha256(args.server),client_contract_sha256=sha256(client),
 desktop_source_revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=Path(__file__).resolve().parents[1],text=True).strip(),
 profile='temporary',backend='cpu',status='in_progress')
with tempfile.TemporaryDirectory(prefix='alfred-desktop-candidate111-') as root:
 s=Experiment(args,Path(root)/'server','desktop-calibration')
 try:
  s.start(8192,plan_only=True)
  status=s.api('/api/v1/system/status');assert status['calibration_api']>=3
  report['server_identity']={k:status.get(k) for k in ('version','source_revision','binary_sha256','calibration_api')}
  manifest=s.api(s.route)
  report['model_identity']={k:manifest.get(k) for k in ('sha256','hash_kind')}
  report['model_identity']['filename']=a.model.name
  reader=s.api('/api/v1/keys',dict(name='temporary desktop observer',scopes=['system:read','models:read'],
   allowed_models=[s.model_id]),expected=201)['key']
  s.secrets.append(reader)
  env=os.environ.copy();env.update(ALFRED_DESKTOP_DATA_DIR=str(Path(root)/'desktop'),
   ALFRED_TEST_URL=s.base,ALFRED_TEST_MODEL=s.model_id,ALFRED_TEST_ADMIN_ID=s.route.rsplit('/',1)[-1],ALFRED_TEST_CALIBRATION_WORKLOAD=a.task,
   ALFRED_TEST_DESKTOP_KEY=s.admin,ALFRED_TEST_READER_KEY=reader,DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_NOLOGO='1')
  done=subprocess.run(['dotnet',str(client),'calibration-candidate'],env=env,capture_output=True,text=True,
   timeout=240,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
  report['exit_code']=done.returncode
  try:report['contract']=json.loads(done.stdout)
  except ValueError:
   report['diagnostic']=s.redact(done.stderr)[:1000];raise RuntimeError('Client contract output invalid')
  assert done.returncode==0 and all(row['status']=='PASS' for row in report['contract']['cases'])
  report['status']='PASS'
 except Exception as error:
  report['status']='FAIL';report['error_type']=type(error).__name__;raise
 finally:
  try:report['calibration_snapshot']=s.api(s.route+'/calibration')
  except Exception:report['calibration_snapshot_unavailable']=True
  s.stop();atomic_write_evidence(a.output,report)
print(report['status'])
