from pathlib import Path as P
import sys,hashlib,shutil,zipfile,py_compile
src=P('..')
out=P(sys.argv[1])/'payload'
def digest(p):
 with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest().upper()
def datafile(p):
 return p.suffix.lower() in ('.dll','.exe','.pyd','._pth') or p.name.lower().startswith(('license','authors','third-party-licenses','notice'))
for root in ['runtime','tools']:
 for p in (src/root).rglob('*'):
  if not p.is_file() or '__pycache__' in p.parts:continue
  rel=p.relative_to(src)
  dst=out/rel
  dst.parent.mkdir(exist_ok=True,parents=True)
  if p.suffix=='.py':
   py_compile.compile(str(p),str(dst.with_suffix('.pyc')),dfile=rel.as_posix(),doraise=True,invalidation_mode=py_compile.PycInvalidationMode.UNCHECKED_HASH)
  elif p.name=='python312.zip':
   with zipfile.ZipFile(p) as z,zipfile.ZipFile(dst,'w',zipfile.ZIP_DEFLATED) as d:
    for n in z.namelist():
     if n.endswith(('.pyc','.pickle','.txt')):d.writestr(n,z.read(n))
  elif datafile(p):shutil.copyfile(p,dst)
items=[p for n in ('runtime','tools') for p in (out/n).rglob('*') if p.is_file()]
P('src/runtime.sha256').write_bytes(''.join(digest(p)+' '+p.relative_to(out).as_posix()+'\n' for p in sorted(items)).encode())
print('runtime files',len(items))
