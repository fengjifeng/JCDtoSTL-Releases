from pathlib import Path as P
import hashlib,sys,zipfile
w=P(sys.argv[1])
home=w/'payload'
files=['JCDtoSTL.exe']+[x[65:] for x in P('src/runtime.sha256').read_text().splitlines()]
for n in files:
 p=P(n)
 assert p.suffix.lower() in ('.dll','.pyd','.exe','.pyc','.zip','._pth') or p.name.lower().startswith(('license','authors','third-party-licenses','notice')),n
 if p.suffix=='.zip':
  with zipfile.ZipFile(home/p) as z:assert all(i.endswith(('.pyc','.txt','.pickle')) for i in z.namelist())
with zipfile.ZipFile(w/'payload.zip','w',zipfile.ZIP_DEFLATED,compresslevel=6) as z:
 for n in files:z.write(home/n,n)
(w/'files.sha256').write_bytes(''.join(hashlib.sha256((home/n).read_bytes()).hexdigest().upper()+' '+n+'\n' for n in files).encode())
print(len(files),sum((home/n).stat().st_size for n in files))
