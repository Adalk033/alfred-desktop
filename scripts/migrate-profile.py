"""Read-only SQLite snapshot + DPAPI client import. Never copies GGUF or modifies legacy data."""
import argparse, base64, ctypes, hashlib, json, os, sqlite3, subprocess, tempfile
from pathlib import Path
from ctypes import wintypes
from contextlib import closing

class Blob(ctypes.Structure):_fields_=[('size',wintypes.DWORD),('data',ctypes.POINTER(ctypes.c_ubyte))]
def protect(value):
    if os.name!='nt':raise RuntimeError('This Desktop migration requires Windows user DPAPI')
    buffer=(ctypes.c_ubyte*len(value)).from_buffer_copy(value);source=Blob(len(value),buffer);result=Blob()
    crypt=ctypes.WinDLL('crypt32',use_last_error=True);kernel=ctypes.WinDLL('kernel32',use_last_error=True)
    crypt.CryptProtectData.argtypes=[ctypes.POINTER(Blob),wintypes.LPCWSTR,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_void_p,wintypes.DWORD,ctypes.POINTER(Blob)]
    crypt.CryptProtectData.restype=wintypes.BOOL;kernel.LocalFree.argtypes=[ctypes.c_void_p]
    if not crypt.CryptProtectData(ctypes.byref(source),'Alfred Desktop migration',None,None,None,1,ctypes.byref(result)):
        raise ctypes.WinError(ctypes.get_last_error())
    try:return ctypes.string_at(result.data,result.size)
    finally:kernel.LocalFree(result.data)
def secure(directory):
    directory.mkdir(parents=True,exist_ok=True)
    if directory.is_symlink() or directory.is_junction():raise RuntimeError('Reparse destination denied')
    user=os.environ['USERDOMAIN']+'\\'+os.environ['USERNAME']
    subprocess.run(['icacls',str(directory),'/inheritance:r','/grant:r',user+':(OI)(CI)F','SYSTEM:(OI)(CI)F'],check=True,capture_output=True)
def migrate(database,target,key_file=None,preferences=None):
    database=database.resolve(strict=True);target=target.resolve()
    if target==database.parent or database.parent in target.parents:raise RuntimeError('Use a separate Desktop destination')
    secure(target);legacy=target/'legacy';secure(legacy)
    tables=['conversation_threads','conversation_messages','conversation_agent_transcripts','memory','user_settings',
            'app_settings','model_settings','document_paths','documents_meta']
    payload={'schema_version':1,'tables':{}}
    with tempfile.NamedTemporaryFile(dir=legacy,suffix='.snapshot',delete=False) as temporary:snapshot=Path(temporary.name)
    try:
        with closing(sqlite3.connect(database.as_uri()+'?mode=ro',uri=True)) as source,closing(sqlite3.connect(snapshot)) as backup:
            source.backup(backup)
            assert backup.execute('PRAGMA quick_check').fetchone()[0]=='ok','Backup verification failed'
            existing={row[0] for row in backup.execute("SELECT name FROM sqlite_master WHERE type='table'")}
            backup.row_factory=sqlite3.Row
            for table in tables:
                if table in existing:payload['tables'][table]=[dict(row) for row in backup.execute('SELECT * FROM "'+table+'" ORDER BY rowid')]
        if preferences:
            payload['ui_preferences']=json.loads(preferences.read_text(encoding='utf-8-sig'))
        serialized=json.dumps(payload,sort_keys=True,separators=(',',':'),ensure_ascii=False).encode()
        identity=hashlib.sha256(serialized).hexdigest()
        manifest_path=legacy/'manifest.json'
        manifest=json.loads(manifest_path.read_text()) if manifest_path.exists() else {'schema_version':1,'imports':[]}
        existing=next((item for item in manifest['imports'] if item['id']==identity),None)
        if existing:
            assert hashlib.sha256((legacy/existing['backup']).read_bytes()).hexdigest()==existing['backup_sha256'],'Existing backup failed verification'
            assert (legacy/existing['import']).is_file(),'Existing import missing'
            return {'status':'already_migrated','id':identity,'verified_backup':True}
        if key_file:
            key=base64.b64decode(key_file.read_text().strip(),validate=True)
            if len(key)!=32:raise RuntimeError('Legacy key is invalid')
            (legacy/(identity+'.key.dpapi')).write_bytes(protect(key))
        encrypted=any(row.get('content_format')==2 or row.get('value_format')==2 or row.get('attachment_names_format')==2
            for rows in payload['tables'].values() for row in rows)
        if encrypted and not key_file:raise RuntimeError('Encrypted legacy records require --legacy-key-file; original is intact')
        backup_name=identity+'.db';import_name='import-'+identity+'.dpapi'
        if not (legacy/backup_name).exists():snapshot.replace(legacy/backup_name)
        (legacy/import_name).write_bytes(protect(serialized))
        if 'ui_preferences' in payload and not (target/'preferences.dpapi').exists():
            (target/'preferences.dpapi').write_bytes(protect(json.dumps(payload['ui_preferences'],ensure_ascii=False).encode()))
        manifest['imports'].append({'id':identity,'backup':backup_name,'backup_sha256':hashlib.sha256((legacy/backup_name).read_bytes()).hexdigest(),
            'import':import_name,'row_counts':{name:len(rows) for name,rows in payload['tables'].items()}})
        temporary_manifest=legacy/'manifest.tmp';temporary_manifest.write_text(json.dumps(manifest,indent=2),encoding='utf8');temporary_manifest.replace(manifest_path)
        return {'status':'migrated','id':identity,'verified_backup':True,'models_copied':0,'original_modified':False}
    finally:
        if snapshot.exists():snapshot.unlink()
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--database',required=True,type=Path);parser.add_argument('--destination',required=True,type=Path)
    parser.add_argument('--legacy-key-file',type=Path);parser.add_argument('--preferences',type=Path)
    args=parser.parse_args();print(json.dumps(migrate(args.database,args.destination,args.legacy_key_file,args.preferences)))
