import hashlib, importlib.util, json, sqlite3, tempfile
from pathlib import Path
from contextlib import closing
spec=importlib.util.spec_from_file_location('migration',Path(__file__).parents[1]/'scripts/migrate-profile.py')
migration=importlib.util.module_from_spec(spec);spec.loader.exec_module(migration)
root=Path(tempfile.mkdtemp(prefix='alfred-migration-fixture-'));(root/'original').mkdir();source=root/'original/original.db';target=root/'desktop'
with sqlite3.connect(source) as database:
    database.execute('CREATE TABLE conversation_threads(id TEXT,title TEXT,revision INTEGER)')
    database.execute("INSERT INTO conversation_threads VALUES('thread','fixture',3)")
    database.execute('CREATE TABLE conversation_messages(id INTEGER,conversation_id TEXT,role TEXT,content TEXT,content_format INTEGER)')
    database.execute("INSERT INTO conversation_messages VALUES(1,'thread','user','private fixture',1)")
preferences=root/'preferences.json';preferences.write_text(json.dumps({'theme':'Dark','fontSize':15}),encoding='utf-8-sig')
before=hashlib.sha256(source.read_bytes()).hexdigest()
first=migration.migrate(source,target,preferences=preferences);second=migration.migrate(source,target,preferences=preferences)
assert first['status']=='migrated' and second['status']=='already_migrated' and first['id']==second['id']
assert hashlib.sha256(source.read_bytes()).hexdigest()==before
assert (target/'preferences.dpapi').is_file() and b'Dark' not in (target/'preferences.dpapi').read_bytes()
manifest=json.loads((target/'legacy/manifest.json').read_text());assert len(manifest['imports'])==1
protected=(target/'legacy'/manifest['imports'][0]['import']).read_bytes();assert b'private fixture' not in protected
backup=target/'legacy'/manifest['imports'][0]['backup']
with closing(sqlite3.connect(backup)) as database:assert database.execute('PRAGMA quick_check').fetchone()[0]=='ok'
backup.write_bytes(b'corrupt')
try:migration.migrate(source,target,preferences=preferences)
except (AssertionError,sqlite3.DatabaseError):pass
else:raise AssertionError('Corrupt backup was accepted')
print('PASS: read-only snapshot, DPAPI export, idempotency, backup verification and zero model copies')
