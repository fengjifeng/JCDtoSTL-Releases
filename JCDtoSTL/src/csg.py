"""JewelCAD 0100 surface CSG. Only temporary geometry is exported for operands.
Use the native raw export as an exact anchor before changing any triangles.
"""
import re
import struct
import os
import time
import datetime
from pathlib import Path
from collections import Counter

class Unsupported(ValueError):
    pass

class BudgetExceeded(ValueError):
    pass

# ---- 诊断日志 -----------------------------------------------------------
# 路径由 C# 通过环境变量提供；未设置时静默，保证模块独立可用。
_LOG_PATH = os.environ.get("JCD_DEBUG_LOG", "")
_LOG_TAG = os.environ.get("JCD_DEBUG_TAG", "")

_LOG_CTX_DONE = False

def _log_context(f, stamp):
    """每个 Python 子进程首次写日志时，补一行源文件的绝对路径，方便 AI 直接定位。"""
    src = os.environ.get("JCD_DEBUG_SRC", "")
    if src:
        f.write("[%s] %s源文件: %s\n" % (stamp, _LOG_TAG, src))

def dlog(msg=""):
    global _LOG_CTX_DONE
    if not _LOG_PATH:
        return
    try:
        with open(_LOG_PATH, "a", encoding="utf-8") as f:
            stamp = datetime.datetime.now().strftime("%H:%M:%S")
            if not _LOG_CTX_DONE:
                _log_context(f, stamp)
                _LOG_CTX_DONE = True
            f.write("[%s] %s%s\n" % (stamp, _LOG_TAG, msg))
    except OSError:
        pass

_PLAN_DIAG = []       # 布尔解析过程中收集的可读诊断项
_PLAN_DEGRADED = ""   # 非空表示布尔规划降级，值为原因
_BUDGET_DEADLINE = 0.0   # monotonic 截止时间；0 表示不限
_BUDGET_SECONDS = 0

def check_budget():
    """超过单件布尔预算就中止，让调用方报告超时，绝不把界面卡死十几分钟。"""
    if _BUDGET_DEADLINE and time.monotonic()>_BUDGET_DEADLINE:
        raise BudgetExceeded("布尔重算超过 %d 秒预算"%_BUDGET_SECONDS)

def _mat_name(b, pos):
    """尽力读出记录 [141] 处的材质名，供日志辨认记录类型。"""
    try:
        n = struct.unpack_from('<I', b, pos + 141)[0]
        if 0 < n <= 64 and pos + 145 + n <= len(b):
            return b[pos + 145:pos + 145 + n].decode('latin1', 'replace')
    except (struct.error, IndexError):
        pass
    return ""

def get_surface(b,pos):
    # 2 frames, material string, 4 floats per CV, U/V tessellation settings.
    nmat=struct.unpack_from('<I',b,pos+141)[0]
    if nmat>1024:raise Unsupported()
    k=pos+145+nmat
    n=struct.unpack_from('<I',b,k)[0]
    cfg=k+4+n*16
    end=cfg+58
    if not 4<=n<=2000000 or end>=len(b) or b[end] not in (58,37,35):raise Unsupported()
    opts=struct.unpack_from('<13i',b,cfg)
    if opts[0]*opts[1]!=n or min(opts[0],opts[1])<2:raise Unsupported()
    return (b[pos:end],opts),end

def get_polygon_mesh(b,pos):
    material_size=struct.unpack_from('<I',b,pos+141)[0]
    if material_size>1024:
        raise Unsupported()
    start=pos+145+material_size
    vertices=struct.unpack_from('<I',b,start)[0]
    if not 3<=vertices<=2000000:
        raise Unsupported()
    count_offset=start+4+vertices*16
    faces=struct.unpack_from('<I',b,count_offset)[0]
    if not 1<=faces<=4000000:
        raise Unsupported()
    end=count_offset+4+faces*16
    if end>=len(b) or b[end] not in (58,37,35):
        raise Unsupported()
    sizes=np.frombuffer(b,dtype='<u4',count=faces,offset=count_offset+4)
    if not np.all(sizes==3):
        raise Unsupported()
    indices=np.frombuffer(b,dtype='<u4',count=3*faces,offset=count_offset+4+faces*4)
    if indices.max()>=vertices:
        raise Unsupported()
    return (b[pos:end],None),end


def get_planar_outline(b,pos,scan_only=False):
    # Type 5 has a third frame, contour descriptors and packed XYZ points.
    size=struct.unpack_from('<I',b,pos+141)[0]
    k=pos+145+size+64
    if size>1024 or k+32>len(b):raise Unsupported()
    count=struct.unpack_from('<I',b,k)[0]
    start=k+32+8*count
    if not 1<=count<=4096 or start>=len(b):raise Unsupported()
    desc=np.frombuffer(b,'<u4',2*count,k+32).reshape(-1,2)
    # Flag 8 occurs in detached template curves. It is safe only for
    # locating record boundaries, never as a visible mesh operand.
    if np.any(desc[:,0]<3) or np.any(~np.isin(desc[:,1],(0,8) if scan_only else (0,))):raise Unsupported()
    n=int(desc[:,0].sum())
    end=start+12*n
    if end>=len(b) or b[end] not in (58,37,35):raise Unsupported()
    points=np.frombuffer(b,'<f4',3*n,start).reshape(-1,3)
    if not np.isfinite(points).all() or np.any(points[:,2]):raise Unsupported()
    return (b[pos:end],None),end

def parse_node(b,pos,leaves,depth=0,allow_gems=False,outline_tool=False):
    if depth>=120 or b[pos]!=58:raise Unsupported()
    kind=struct.unpack_from('<I',b,pos+1)[0]
    if kind==5 and (outline_tool or allow_gems=="hidden"):
        leaf,pos=get_planar_outline(b,pos,scan_only=allow_gems=="hidden")
        leaves.append(leaf)
        return len(leaves)-1,pos
    if kind in (3,4):
        leaf,pos=(get_surface if kind==3 else get_polygon_mesh)(b,pos)
        leaves.append(leaf)
        return len(leaves)-1,pos
    if kind==99 and allow_gems:
        # Gem records store a short type name between their two frames.
        # Visible diamonds are accepted only through their native STL mesh.
        length=struct.unpack_from('<I',b,pos+141)[0]
        end=pos+213+length
        if not 1<=length<=128 or end>=len(b) or b[end] not in (58,37,35):
            raise Unsupported()
        if allow_gems=="hidden":
            return None,end
        if b[pos+145:pos+145+length] not in (b'Diamond','钻石'.encode('gbk')):
            raise Unsupported()
        leaves.append((b[pos:end],None))
        return len(leaves)-1,end
    if kind!=32:
        _PLAN_DIAG.append("未支持的记录 kind=%d @%d [%s]"%(kind,pos,_mat_name(b,pos)))
        raise Unsupported()
    op=struct.unpack_from('<H',b,pos+209)[0]
    if op not in (2,3,4):raise Unsupported()
    pos+=211
    nodes=[]
    while b[pos]!=37:
        # Only a subtractive tool (possibly a union of tools) may be a
        # planar outline. read_operands requires native evidence of zero
        # triangles before such a cutter can be treated as empty.
        outline=(outline_tool and op==2) or (
            op==4 and len(nodes)>0)
        child,pos=parse_node(b,pos,leaves,depth+1,allow_gems,outline)
        nodes.append(child)
    # JewelCAD writes unary union groups after editing grouped curves.
    # A union with one operand has the same geometry as that operand.
    if len(nodes)==1 and op==2:return nodes[0],pos+1
    if len(nodes)<2:raise Unsupported()
    return (op,nodes),pos+1

def plan(data, details=False):
    global _PLAN_DEGRADED
    _PLAN_DEGRADED=""
    del _PLAN_DIAG[:]
    roots=[]
    leaves=[]
    covered=set()
    hidden=0
    dlog("文件签名=%r 大小=%d 字节"%(_mat_tag(data),len(data)))
    # Look for typed CSG object records. A group containing a gem or block may still
    # have an independently readable subtraction further down.
    starts=[]
    for m in re.finditer(rb':\x20\0\0\0',data):
        i=m.start()
        if data[i+209:i+211] not in (b'\2\0',b'\3\0',b'\4\0') or data[i+211:i+212]!=b':':continue
        starts.append((i,data[i+209]))
    _OP={2:"并集",3:"交集",4:"差集"}
    dlog("扫描到布尔组 %d 个: %s"%(len(starts),
        ", ".join("#%d @%d %s"%(n,p,_OP.get(op,str(op))) for n,(p,op) in enumerate(starts)) or "无"))
    required=[p for p,op in starts if op in (3,4)]
    if not required:
        dlog("没有差集/交集组 (op 3/4)，无需布尔复核")
        return ([],[],0,0) if details else ([],[])
    require(data[:16]==b'SILKIDEASIGN0100',"JCD 版本不支持布尔解析")
    end=0
    for pos,op in starts:
        if pos<end or pos>required[-1]:continue
        before=len(leaves)
        is_hidden=bool(struct.unpack_from('<I',data,pos+5)[0]&2)
        dlog("解析组 @%d %s%s"%(pos,_OP.get(op,str(op))," [隐藏]" if is_hidden else ""))
        try:
            tree,last=parse_node(data,pos,leaves,allow_gems="hidden" if is_hidden else False)
            dlog("  -> 成功, 结束于 @%d, 新增叶子 %d"%(last,len(leaves)-before))
        except (IndexError,struct.error,Unsupported) as exc:
            note="组 @%d %s %s"%(pos,_OP.get(op,str(op)),type(exc).__name__)
            _PLAN_DIAG.append(note)
            dlog("  -> 失败: %s"%note)
            del leaves[before:]
            if is_hidden or op not in (3,4):
                continue
            try:
                tree,last=parse_node(data,pos,leaves,allow_gems="diamond")
                dlog("  -> 宝石模式重试成功, 结束于 @%d"%last)
            except (IndexError,struct.error,Unsupported) as exc:
                note="组 @%d %s 宝石模式重试失败 %s"%(pos,_OP.get(op,str(op)),type(exc).__name__)
                _PLAN_DIAG.append(note)
                dlog("  -> %s"%note)
                del leaves[before:]
                continue
        end=last
        contained={p for p in required if pos<=p<end}
        if contained:
            covered.update(contained)
        if contained and not is_hidden:
            roots.append(tree)
        else:
            if contained:
                hidden+=1
            del leaves[before:]
    unresolved=len(set(required)-covered)
    dlog("汇总: 可算组=%d 叶子=%d 未解析=%d 隐藏=%d"%(
        len(roots),len(leaves),unresolved,hidden))
    if not roots and unresolved:
        _PLAN_DEGRADED="未能读取可见布尔运算记录"
        dlog("判定: 无完整可见组，停止自动输出")
        for note in dict.fromkeys(_PLAN_DIAG):
            dlog("  诊断: "+note)
        return ([],[],0,0) if details else ([],[])
    if unresolved:
        dlog("注意: 有 %d 个布尔组未解析, 但已有可算组, 继续"%unresolved)
    return (roots,leaves,unresolved,hidden) if details else (roots,leaves)

def _mat_tag(data):
    return data[:16]

def delimiter():
    # A tiny reference plane outside the normal jewellery bounds. The full 128
    # triangle binary pattern must match at every boundary. Never copied to output.
    ident=np.eye(4,dtype='<f4').tobytes()
    corners=np.array([[999,y,z,0] for y in (3,4) for z in (1,2)],dtype='<f4')
    return (b':'+struct.pack('<2i',3,1)+ident+b'\0'*4+ident+
            struct.pack('<i4si',4,b'Gold',4)+corners.tobytes()+
            struct.pack('<13ihi',2,2,0,0,0,8,8,0,0,0,8,8,1,2,-1))

def without_detached_groups(data,target):
    """Propose excluding detached groups. The caller must verify native STL equality."""
    if data[:16]!=b'SILKIDEASIGN0100':
        return 0
    chunks=[]
    last=0
    end=0
    for match in re.finditer(rb':\x20\0\0\0',data):
        start=match.start()
        if start<end or data[start+211:start+212]!=b':':
            continue
        # Consume supported outer groups whole, so children are never stripped
        # from a visible operation that references them.
        try:
            _,end=parse_node(data,start,[],allow_gems="hidden")
        except (Unsupported,IndexError,struct.error):
            continue
        if data[start+7:start+9]==b'\xff\xff':
            chunks.append(data[last:start])
            last=end
    if chunks:
        chunks.append(data[last:])
        with open(target,'xb') as stream:
            stream.writelines(chunks)
    return len(chunks)-1 if chunks else 0


def prepare(path,target,filtered=None):
    data=Path(path).read_bytes()
    if filtered is not None and b'\xff\xff' in data:
        excluded=without_detached_groups(data,filtered)
        if excluded:
            return "FILTER "+str(excluded)
    roots,leaves=plan(data)
    if _PLAN_DEGRADED:return "FALLBACK"
    if not roots:return "NONE"
    mark=delimiter()
    with open(target,"xb") as f:
        f.write(data[:16]+mark)
        for rec,_ in leaves:
            f.write(rec[:5]+b'\1\0\0\0'+rec[9:])
            f.write(mark)
        f.write(b'#')
    return "READY"

def read_operands(path,n,outline_ids=()):
    raw=Path(path).read_bytes()
    require(len(raw)>6484 and raw.startswith(b"JewelCAD") and
            84+50*int.from_bytes(raw[80:84],"little")==len(raw),"布尔操作数文件不完整")
    body=raw[84:]
    marker=body[:6400]
    ref=np.frombuffer(marker,dtype=DT)["v"]
    require(np.all(np.abs(ref[:,:,0]-999)<.005),"无法识别布尔分隔面")
    chunks=body.split(marker)
    require(len(chunks)==n+2 and not chunks[0] and not chunks[-1] and
            all((x or i in outline_ids) and len(x)%50==0
                for i,x in enumerate(chunks[1:-1])),"布尔分组与曲面数量不匹配")
    return [np.frombuffer(x,dtype=DT) for x in chunks[1:-1]]

def reflected_diamonds(data):
    if data[:16]!=b'SILKIDEASIGN0100':
        return []
    records=[]
    for match in re.finditer(rb':\x63\0\0\0',data):
        start=match.start()
        material=start+145
        end=material+75
        if (data[start+141:material]!=b'\7\0\0\0' or
                data[material:material+7]!=b'Diamond' or data[end:end+1] not in (b':',b'%',b'#')):
            continue
        if data[start+5]&2:
            continue
        frame=np.frombuffer(data,dtype='<f4',count=16,offset=material+7).reshape(4,4)
        if np.isfinite(frame).all() and np.linalg.det(frame[:3,:3].astype(float))<0:
            records.append(data[start:end])
    return records


def prepare_diamonds(jcd,target):
    data=Path(jcd).read_bytes()
    records=reflected_diamonds(data)
    if not records:
        return "NONE"
    mark=delimiter()
    with open(target,'xb') as stream:
        stream.write(data[:16]+mark)
        for record in records:
            stream.write(record[:5]+b'\1\0\0\0'+record[9:])
            stream.write(mark)
        stream.write(b'#')
    return "DIAMONDS "+str(len(records))


def orient_diamonds(source,operands,target,count):
    # Only complete, byte-matched native gem shells qualify. Leave other
    # inverted shells alone, since they may bound an intentional cavity.
    jewels=read_operands(operands,int(count))
    spans={}
    with open(source,'rb') as stream:
        header=stream.read(84)
        raw=stream.read()
    for jewel in jewels:
        vertices,faces=index_triangles(jewel['v'])
        if len(groups(vertices,faces))!=1:
            continue
        directed,counts=edge_table(faces)
        if not np.all(counts==2) or signed_volume(vertices.astype(float),faces)>=-1e-10:
            continue
        try:
            checked=solid(vertices,faces)
        except ValueError:
            continue
        if checked.volume()>=-1e-10:
            continue
        wanted=jewel.tobytes()
        pos=raw.find(wanted)
        if pos<0:
            continue
        oriented=jewel.copy()
        oriented['v']=jewel['v'][:,[0,2,1]]
        oriented['n']=-jewel['n']
        fixed=oriented.tobytes()
        while pos>=0:
            if pos%50==0:
                spans[pos]=fixed
            pos=raw.find(wanted,pos+len(wanted))
    if not spans:
        return "NONE"
    cursor=0
    view=memoryview(raw)
    with open(target,'xb') as stream:
        stream.write(header)
        for offset,fixed in sorted(spans.items()):
            require(offset>=cursor,"宝石定位重叠，未更改网格")
            stream.write(view[cursor:offset])
            stream.write(fixed)
            cursor=offset+len(fixed)
        stream.write(view[cursor:])
    return "已校正 %d 颗镜像宝石的面朝向，顶点位置保持一致"%len(spans)


def edge_table(f):
    oriented=np.vstack([np.roll(f,-i,axis=1)[:,:2] for i in range(3)])
    # Pack each unordered pair of STL vertex indices for a scalar sort.
    pairs=np.sort(oriented,axis=1)
    keys=(pairs[:,0].astype(np.uint64)<<32)|pairs[:,1].astype(np.uint64)
    _,index,counts=np.unique(keys,return_counts=True,return_inverse=True)
    return oriented,counts[index.ravel()]

def seam(v,f,stats):
    # T junctions on straight cap borders: split the long edge at existing vertices.
    edges,cnt=edge_table(f)
    bad=edges[cnt==1]
    ids=np.unique(bad)
    if not len(ids):return f
    require(len(ids)<=4000,"曲面开放边过多")
    if np.linalg.norm(np.ptp(v[ids],axis=0))<.003:
        # Rounded pole of a closed surface. Only merge a single sub-3-micron cluster.
        f=f.copy()
        f[np.isin(f,ids)]=ids[0]
        stats["pole"]+=1
        return f[(f!=np.roll(f,1,axis=1)).all(1)]
    for i,j in sorted(bad,key=lambda row:-np.linalg.norm(v[row[0]]-v[row[1]])):
        axis=v[j]-v[i]
        w=v[ids]-v[i]
        t=w@axis/(axis@axis)
        mid=np.where((t>0)&(t<1)&(np.linalg.norm(w-t[:,None]*axis,axis=1)<.000001))[0]
        if not len(mid):continue
        path=[i]+list(ids[mid[np.argsort(t[mid])]])+[j]
        if not all(np.any((bad[:,0]==y)&(bad[:,1]==x)) for x,y in zip(path,path[1:])):continue
        pos=np.where(((f==i)&(np.roll(f,-1,axis=1)==j)).any(axis=1))[0]
        if len(pos)!=1:continue
        k=next(q for q in f[pos[0]] if q not in (i,j))
        f=np.vstack([np.delete(f,pos[0],axis=0),np.array([[x,y,k] for x,y in zip(path,path[1:])])])
        stats["split"]+=1
    return f

def align_collinear_boundaries(v,f,by_loop):
    """Split exact collinear T-junctions at existing vertices.
    This leaves the swept surface in place and never invents a cap.
    """
    edges,counts=edge_table(f)
    boundary=edges[counts==1]
    if not 3<=len(boundary)<=1000:
        return f,0
    # The native end seam lies along a model axis. Collect all segments on
    # each exact line, even when native rounding split it into several loops.
    lines={}
    if by_loop:
        loops=trace_boundary(boundary,1000) or []
        for j,loop in enumerate(loops):
            ids=np.unique(loop)
            fixed=np.flatnonzero(np.ptp(v[ids],axis=0)==0)
            if len(fixed)==2:
                lines[(3-int(fixed.sum()),j)]=list(zip(loop,loop[1:]+loop[:1]))
    else:
        for a,b in boundary:
            fixed=np.flatnonzero(v[a]==v[b])
            if len(fixed)!=2:
                continue
            axis=3-int(fixed.sum())
            key=(axis,v[a,fixed[0]],v[a,fixed[1]])
            lines.setdefault(key,[]).append((int(a),int(b)))
    splits={}
    for key,segments in lines.items():
        axis=key[0]
        ids=sorted({i for edge in segments for i in edge},key=lambda i:v[i,axis])
        for a,b in segments:
            lo,hi=sorted((v[a,axis],v[b,axis]))
            mid=[int(i) for i in ids if lo<v[i,axis]<hi]
            if mid:
                if v[a,axis]>v[b,axis]:
                    mid.reverse()
                splits[frozenset((a,b))]=(a,[a]+mid+[b])
    if not splits:
        return f,0
    result=[]
    for face in f.tolist():
        pieces=[face]
        for i in range(3):
            a,b=face[i],face[(i+1)%3]
            entry=splits.get(frozenset((a,b)))
            if entry is None:
                continue
            start,path=entry
            if start!=a:
                path=path[::-1]
            for j,piece in enumerate(pieces):
                if a in piece and b in piece:
                    third=next((x for x in piece if x!=a and x!=b),None)
                    if third is None:
                        return f,0
                    pieces[j:j+1]=[[x,y,third] for x,y in zip(path,path[1:])]
                    break
        result.extend(pieces)
    return np.asarray(result,dtype=f.dtype),len(splits)


def collapse_poles(v,f,stats,limit=.05,vertex_map=None):
    # JewelCAD sometimes ends a swept surface in a few sub-hair-width triangles
    # whose vertices were split by float rounding. Collapse each isolated bad
    # cluster to one existing vertex; never touch a full-size boundary loop.
    edges,cnt=edge_table(f)
    bad=edges[cnt!=2]
    if not len(bad):return v,f
    ids=np.unique(bad)
    parent={int(x):int(x) for x in ids}
    def root(x):
        while parent[x]!=x:
            parent[x]=parent[parent[x]]
            x=parent[x]
        return x
    for a,b in bad:
        a,b=int(a),int(b)
        if a in parent and b in parent:parent[root(a)]=root(b)
    groups={}
    for x in ids:groups.setdefault(root(x),[]).append(int(x))
    changed=False
    remap=np.arange(len(v),dtype=f.dtype)
    for members in groups.values():
        if len(members)>32 or np.ptp(v[members],axis=0).max()>limit:continue
        keep=min(members)
        if vertex_map is not None:
            affected=np.isin(vertex_map,members)
            if np.linalg.norm(v[affected]-v[keep],axis=1).max()>.15:
                continue
            vertex_map[affected]=keep
        remap[members]=keep
        stats["pole"]=stats.get("pole",0)+1
        changed=True
    if not changed:return v,f
    f=remap[f]
    f=f[(f!=np.roll(f,1,axis=1)).all(1)]
    _,first=np.unique(np.sort(f,axis=1),axis=0,return_index=True)
    return v,f[np.sort(first)]

def cutter_caps(v,f,config,stats):
    # Self-overlapping end fans from JewelCAD. Keep the native sampled side grid
    # and both boundary rings. Only allow this on a small end of a cutting tool.
    # 批量实测发现部分模型的端面扇面并非标准两环结构（非流形侧壁 / 端面过大 /
    # 边界无法配对）。这类情形一律跳过局部重算、原样返回，让调用方继续走
    # pinch_knife_edges / solid 等通用修复，避免一个坏端面让整组布尔抛错。
    original=v
    nu,nv=config[:2]
    count=2*(nu-1)*config[5]*nv*config[10]
    if not (config[4]==0 and config[9]==1 and 0<count<len(f)):return v,f
    faces=f[:count]
    edges,cnt=edge_table(faces)
    if cnt.max()!=2:return v,f
    boundary=edges[cnt==1]
    links={int(x):int(y) for x,y in boundary}
    if not (len(links)==len(boundary) and set(links)==set(links.values()) and
            np.isin(f[count:],list(links)).all()):return v,f
    triangles=[]
    loops=0
    while links:
        start=next(iter(links))
        loop=[start]
        while True:
            k=links.pop(loop[-1])
            if k==start:break
            loop.append(k)
        pts=v[loop]
        if np.linalg.norm(np.ptp(pts,0))>=.35:return original,f
        mid=len(v)
        v=np.vstack([v,pts.mean(0)])
        triangles.extend([[b,a,mid] for a,b in zip(loop,loop[1:]+loop[:1])])
        loops+=1
    if loops!=2:return original,f
    stats["cap"]+=loops
    return v,np.vstack([faces,triangles])

def trace_boundary(boundary,limit):
    # Walk open edges into loops. Some knife edges arrive with reversed winding
    # around a collapsed ring, so trace the border as an undirected graph.
    links={}
    for a,b in boundary:
        links.setdefault(int(a),[]).append(int(b))
        links.setdefault(int(b),[]).append(int(a))
    loops=[]
    while links:
        start=next(iter(links));loop=[start];cur=start;prev=None
        while True:
            nxt=links.get(cur)
            if not nxt:return None
            b=next((x for x in nxt if x!=prev),None)
            if b is None:return None
            nxt.remove(b)
            if not nxt:del links[cur]
            rev=links.get(b)
            if rev is not None and cur in rev:
                rev.remove(cur)
                if not rev:del links[b]
            loop.append(b);prev,cur=cur,b
            if cur==start:break
            if len(loop)>limit:return None
        loops.append(loop[:-1])
    return loops

def pinch_knife_edges(v,f,stats,limit=4000):
    # Last-resort cap for a small cutting tool whose open border pinches to a
    # line. Fold collinear rings into one vertex and fan the remaining loops.
    edges,cnt=edge_table(f)
    boundary=edges[cnt==1]
    if not len(boundary) or len(boundary)>limit:return v,f
    loops=trace_boundary(boundary,limit)
    if loops is None:return v,f
    points=[];triangles=[]
    for loop in loops:
        if len(loop)<3:return v,f
        pts=v[loop]
        span=np.ptp(pts,axis=0).max()
        u,s,vt=np.linalg.svd(pts-pts.mean(0),full_matrices=False)
        if span<1e-9 or s[1]<1e-7:
            f=f.copy()
            f[np.isin(f,loop)]=min(loop)
            f=f[(f!=np.roll(f,1,axis=1)).all(1)]
            _,first=np.unique(np.sort(f,axis=1),axis=0,return_index=True)
            stats["pinch"]=stats.get("pinch",0)+1
            return pinch_knife_edges(v,f[np.sort(first)],stats,limit)
        points.append(pts.mean(0))
        mid=len(v)+len(points)-1
        triangles.extend([[b,a,mid] for a,b in zip(loop,loop[1:]+loop[:1])])
        stats["cap"]+=1
    if not triangles:return v,f
    return np.vstack([v,np.array(points)]),np.vstack([f,np.array(triangles)])

def signed_volume(vertices,faces):
    triangles=vertices[faces]-vertices[faces[0,0]]
    return float(np.einsum('ij,ij->i',triangles[:,0],
                np.cross(triangles[:,1],triangles[:,2])).sum()/6)

def cap_degenerate_fans(v,f,stats):
    """Repair self-overlapping end fans on JewelCAD swept surfaces.

    Some swept tools carry a fan of near-zero-area triangles at an end cap.
    They contribute no volume but create open / non-manifold edges, which makes
    manifold3d reject the operand. Dropping only those degenerate faces and
    re-capping the border with pinch_knife_edges restores the closed solid.
    Volume equality with the original (possibly non-manifold) shell is enforced
    so a real feature such as a pearl seat or a melee hole is never swallowed.
    """
    if not len(f):return None
    p=v[f]
    area=np.linalg.norm(np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0]),axis=1)
    source=abs(signed_volume(v,f))
    if source<=0:return None
    for tol in (1e-7,1e-6,1e-5):
        keep=area>=tol
        dropped=len(f)-int(keep.sum())
        if not dropped or dropped>len(f)*.25:continue
        trial=stats.copy()
        try:
            vv,ff=pinch_knife_edges(v,f[keep],trial)
            mm=mf.Manifold(mf.Mesh64(vv,ff.astype('uint64')))
        except (ValueError,IndexError):
            continue
        vol=mm.volume() if mm.status()==mf.Error.NoError else 0
        if vol<=0 or abs(vol-source)>max(1e-4,source*1e-4):continue
        stats.update(trial)
        stats['degen']+=dropped
        return vv,ff,mm
    return None


def repair_polygon_seams(vertices, faces, stats):
    # Repair only isolated defects. Track displacement from the original
    # vertices across passes so adjoining clusters cannot move progressively.
    vertex_map=np.arange(len(vertices))
    changes=Counter()
    repaired=faces.copy()
    source_volume=abs(signed_volume(vertices,faces))
    for _ in range(4):
        before=changes['pole']
        _,repaired=collapse_poles(vertices,repaired,changes,.15,vertex_map)
        if before==changes['pole'] or not len(repaired):
            break
        mesh=mf.Manifold(mf.Mesh64(vertices,repaired.astype('uint64')))
        if mesh.status()!=mf.Error.NoError or mesh.is_empty():
            continue
        volume=mesh.volume()
        if volume<0:
            mesh=solid(vertices,repaired[:,::-1])
            volume=mesh.volume()
        max_shift=float(np.linalg.norm(vertices-vertices[vertex_map],axis=1).max())
        if (volume<=0 or source_volume<=0 or abs(volume-source_volume)>source_volume*.002
                or np.count_nonzero(vertex_map!=np.arange(len(vertices)))>len(vertices)*.02):
            break
        stats['local_poles']+=changes['pole']
        stats['local_shift']=max(stats['local_shift'],max_shift)
        return mesh
    return None


def balance_seams(v,f):
    e,c=edge_table(f)
    directed=(e[:,0].astype(np.int64)<<32)+e[:,1]
    opposite=(e[:,1].astype(np.int64)<<32)+e[:,0]
    es=e[(c!=2)|~np.isin(directed,opposite)]
    if not len(es) or len(es)>16000:return
    b=Counter(map(tuple,es.tolist()))
    b-=Counter(map(tuple,es[:,::-1].tolist()))
    if not b or sum(b.values())>4096:return
    adj={}
    for x,y in b.elements():adj.setdefault(x,[]).append(y)
    cap=[];extra=[]
    while adj:
        x=next(iter(adj));path=[x];used={x:0}
        while x in adj:
            y=adj[x].pop()
            if not adj[x]:del adj[x]
            if y in used:
                ids=path[used[y]:]
                p=v[ids]
                if len(ids)<3:return
                span=np.ptp(p,axis=0).max()
                if np.linalg.svd(p-p.mean(0),compute_uv=False)[1]>2e-4:return
                mid=len(v)+len(extra);extra.append(p.mean(0))
                cap.extend([[ids[(j+1)%len(ids)],ids[j],mid] for j in range(len(ids))])
                for z in ids[1:]:del used[z]
                path=path[:used[y]+1]
            else:
                used[y]=len(path);path.append(y)
            x=y
        if len(path)!=1:return
    ff=np.vstack([f,cap])
    m=mf.Manifold(mf.Mesh64(np.vstack([v,extra]),ff.astype('uint64')))
    if m.status()!=mf.Error.NoError:return
    target=signed_volume(v,f)
    tolerance=max(1e-7,abs(target)*1e-7)
    if abs(m.volume()-target)>tolerance:
        # Multi-contact edges can be paired ambiguously. Try spatial order,
        # keeping the same oriented faces and rejecting any volume loss.
        coords=np.vstack([v,extra])
        order=np.argsort(np.linalg.norm(coords[ff].mean(1),axis=1))
        m=mf.Manifold(mf.Mesh64(coords,ff[order].astype('uint64')))
        if m.status()!=mf.Error.NoError or abs(m.volume()-target)>tolerance:return
    return m

def repair_folded_seam(v,f,stats):
    # Restrict to a folded, internal plane with small closed boundary loops.
    edges,n=edge_table(f)
    if not (n>2).any() or not (n==1).any():return None
    bad=v[edges[n!=2].ravel()]
    axes=np.flatnonzero(np.ptp(bad,axis=0)==0)
    if len(axes)!=1:return None
    axis=axes[0]
    d=v[:,axis]-bad[0,axis]
    if not (d.min()<0<d.max()):return None
    flat=(d[f]==0).all(1)
    if not 0<flat.sum()<=len(f)*.02:return None
    if np.any(np.abs(v[f[flat]]-bad.mean(0))>1):return None
    shell=f[~flat]
    e,c=edge_table(shell)
    if (c>2).any():return None
    border=e[c==1]
    if len(border)>64 or np.any(d[border]):return None
    loops=trace_boundary(border,64)
    if loops is None:return None
    cap=[]
    for loop in loops:
        if not 3<=len(loop)<=4 or np.ptp(v[loop],axis=0).max()>.02:return None
        xy=np.delete(v[loop],axis,axis=1)
        tri=mf.triangulate([xy])
        if len(tri)!=len(loop)-2:return None
        cap.extend(np.array(loop)[tri[:,::-1]])
    ff=np.vstack([shell,cap]) if cap else shell
    if np.any(edge_table(ff)[1]!=2):return None
    m=mf.Manifold(mf.Mesh64(v,ff.astype('uint64')))
    if m.status()!=mf.Error.NoError or m.volume()<=0:return None
    if abs(m.volume()-signed_volume(v,f))>1e-9:return None
    stats['folded']+=1
    return m


def component(a,config,is_tool,stats,polygon=False):
    require(np.isfinite(a['v']).all(),"操作数坐标无效")
    v,f=index_triangles(a['v'])
    v=v.astype(float)
    mesh=mf.Manifold(mf.Mesh64(v,f.astype('uint64')))
    original=f.copy() if mesh.status()!=mf.Error.NoError else None
    original_faces=f.copy() if polygon and mesh.status()!=mf.Error.NoError else None
    initial_stats=stats.copy() if original_faces is not None else None
    if mesh.status()!=mf.Error.NoError:
        for by_loop in (True,False):
            aligned,count=align_collinear_boundaries(v,f,by_loop)
            if count:
                test_stats=Counter()
                aligned=seam(v,aligned,test_stats)
                test=mf.Manifold(mf.Mesh64(v,aligned.astype('uint64')))
                if test.status()!=mf.Error.NoError:
                    _,unique=np.unique(np.sort(aligned,axis=1),axis=0,return_index=True)
                    aligned=aligned[np.sort(unique)]
                    _,aligned=collapse_poles(v,aligned,test_stats,.005)
                    test=mf.Manifold(mf.Mesh64(v,aligned.astype('uint64')))
                if test.status()==mf.Error.NoError:
                    f,mesh=aligned,test
                    stats.update(test_stats)
                    stats["split"]+=count
                    break
    if mesh.status()!=mf.Error.NoError:
        f=seam(v,f,stats)
        mesh=mf.Manifold(mf.Mesh64(v,f.astype('uint64')))
        if mesh.status()!=mf.Error.NoError:
            # Swept surfaces can end in self-overlapping pole clusters far
            # larger than a rounding slip. Escalate the collapse radius only
            # as far as needed; the first step keeps prior behaviour.
            for limit in (.05,.15,.35,.6,1.0,1.5):
                vv,ff=collapse_poles(v.copy(),f.copy(),stats,limit)
                mm=mf.Manifold(mf.Mesh64(vv,ff.astype('uint64')))
                if mm.status()==mf.Error.NoError:
                    v,f,mesh=vv,ff,mm;break
    if is_tool and config is not None and len(f):
        _,cnt=edge_table(f)
        if cnt.max()>2 and config[4]==0 and config[9]==1:
            v,f=cutter_caps(v,f,config,stats)
            mesh=mf.Manifold(mf.Mesh64(v,f.astype('uint64')))
    if mesh.status()!=mf.Error.NoError:
        # A cutting tool can end in a knife edge whose border is wound
        # inconsistently and pinches to a line. Directed tracing cannot close
        # it; trace the border as an undirected graph and fold collinear rings.
        vv,ff=pinch_knife_edges(v,f,stats)
        mm=mf.Manifold(mf.Mesh64(vv,ff.astype('uint64')))
        if mm.status()==mf.Error.NoError:v,f,mesh=vv,ff,mm
    if mesh.status()!=mf.Error.NoError:
        fixed=cap_degenerate_fans(v,f,stats)
        if fixed is not None:v,f,mesh=fixed
    if mesh.status()!=mf.Error.NoError and original_faces is not None:
        repaired=repair_polygon_seams(v,original_faces,initial_stats)
        if repaired is not None:
            stats.clear()
            stats.update(initial_stats)
            return repaired
    if mesh.status()!=mf.Error.NoError and original is not None:
        fixed=repair_folded_seam(v,original,stats)
        if fixed is None:fixed=balance_seams(v,original)
        if fixed is not None and fixed.volume()>0:
            stats['directed']+=1
            return fixed
    obj=solid(v,f)
    if obj.volume()<0:obj=solid(v,f[:,::-1])
    require(obj.volume()>0,"操作数没有有效体积")
    return obj

def positive_indices(tree):
    if isinstance(tree,int):return [tree]
    op,children=tree
    return [idx for node in (children[:1] if op==4 else children) for idx in positive_indices(node)]

def _without_empty_outlines(tree,empty):
    if isinstance(tree,int):return None if tree in empty else tree
    op,children=tree
    nodes=[_without_empty_outlines(child,empty) for child in children]
    if op==2:
        nodes=[node for node in nodes if node is not None]
        if not nodes:return None
    elif op==4:
        require(nodes[0] is not None,"缺少相减主体")
        nodes=nodes[:1]+[node for node in nodes[1:] if node is not None]
    else:
        require(None not in nodes,"交集缺少实体")
    return nodes[0] if len(nodes)==1 else (op,nodes)

def evaluate(tree,parts,leaves,stats,tool=False):
    check_budget()
    if isinstance(tree,int):
        try:
            record,config=leaves[tree]
            return component(parts[tree],config,tool,stats,polygon=record[1]==4)
        except ValueError as exc:
            label="减料曲面" if tool else "保留曲面"
            raise ValueError("%s %d（%d 面）：%s"%(label,tree+1,len(parts[tree]),exc)) from exc
    op,children=tree
    result=evaluate(children[0],parts,leaves,stats,tool)
    if len(children)<=3:
        # 少操作数节点保持原来的顺序运算（结果逐字节稳定）。
        for child in children[1:]:
            other=evaluate(child,parts,leaves,stats,tool or op==4)
            if op==2:result=result+other
            if op==3:result=result^other
            if op==4:result=result-other
            require(result.status()==mf.Error.NoError,"实体布尔运算失败")
    else:
        # 多操作数节点一次交给内核批量运算。原来逐项折叠，并集要拿不断长大的
        # 中间结果反复重算，上千个部件的组合会退化成平方级甚至几小时。
        others=[evaluate(child,parts,leaves,stats,tool or op==4) for child in children[1:]]
        check_budget()
        if op==2:
            result=mf.Manifold.batch_boolean([result]+others,mf.OpType.Add)
        if op==3:
            result=mf.Manifold.batch_boolean([result]+others,mf.OpType.Intersect)
        if op==4:
            result=mf.Manifold.batch_boolean([result]+others,mf.OpType.Subtract)
        require(result.status()==mf.Error.NoError,"实体布尔运算失败")
    stats[op]+=1
    return result

def unflatten(v,tri,stats):
    # A manifold boolean can leave a perfectly collinear sliver. Give one shared
    # vertex a single-float step sideways so every face keeps its neighbours.
    p=v[tri]
    normal=np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0])
    bad=np.flatnonzero(np.linalg.norm(normal,axis=1)==0)
    for face in bad:
        ids=tri[face]
        for vi in ids:
            moved=False
            for axis in range(3):
                old=v[vi,axis]
                nxt=np.nextafter(np.float32(old),np.float32(np.inf))
                if nxt==old:continue
                v[vi,axis]=nxt
                q=v[ids]
                n=np.cross(q[1]-q[0],q[2]-q[0])
                if np.linalg.norm(n)>0:
                    stats["flat"]=stats.get("flat",0)+1
                    moved=True
                    break
                v[vi,axis]=old
            if moved:break
    return len(bad)

def serialize_contact(result,pts,f):
    # Float32 collapse may leave exact edge contacts. Keep them explicit
    # for review, never separate entire coincident surfaces artificially.
    v,t=index_triangles(pts[f])
    t=t[(t!=np.roll(t,1,axis=1)).all(1)]
    original=v.copy()
    occupied=set(x.tobytes() for x in v)
    for step in range(5):
        check_budget()
        q=v[t].astype(float)
        normal=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])
        flat=np.flatnonzero((normal==0).all(1))
        if not len(flat):break
        for row in flat:
            ids=t[row]
            p=v[ids].astype(float)
            if np.any(np.cross(p[1]-p[0],p[2]-p[0])):continue
            j=ids[step%3]
            axis=int(np.argmin(np.ptp(p,axis=0)))
            for ax in np.argsort(np.ptp(p,axis=0)):
                candidate=v[j].copy()
                candidate[ax]=np.nextafter(v[j,ax],np.float32(np.inf))
                if candidate.tobytes() in occupied:continue
                original_point=v[j].copy()
                v[j]=candidate
                a,b,c=v[ids].astype(float)
                if np.any(np.cross(b-a,c-a)):
                    occupied.add(candidate.tobytes())
                    break
                v[j]=original_point
    else:raise ValueError("接触面包含退化三角形")
    require(np.max(abs(original-v))<=1e-5,"量化修正超限")
    require(np.unique(v.view('V12')).size==len(v),"量化后出现新的重合点")
    _,op,nm=topology_bad(t)
    require(not op,"量化网格仍有开边")
    m=solid(v,t)
    require(abs(m.volume()-result.volume())<max(1e-6,result.volume()*1e-6),"接触网格体积不符")
    a=np.zeros(len(t),dtype=DT)
    a['v']=v[t]
    a['n']=normal/np.linalg.norm(normal,axis=1)[:,None]
    return a.tobytes(),nm

def serialize(result):
    check_budget()
    require(not result.is_empty() and result.volume()>0,"布尔组结果为空")
    mesh=result.to_mesh64()
    pts=mesh.vert_properties.astype('f')
    f=mesh.tri_verts
    # Bit-exact dedup with repair keeps byte-for-byte stable output on ordinary
    # models. Large swept meshes can place many vertices closer than one float32
    # ULP; there, bit-exact dedup fuses them into false non-manifold edges even
    # though the geometry is sound. Try separating those vertices first.
    try:
        return _serialize_strict(result,pts,f)
    except BudgetExceeded:
        raise
    except ValueError:
        pass
    try:
        return _serialize_weld(result,pts,f)
    except BudgetExceeded:
        raise
    except ValueError as exc:
        dlog("STL 坐标修复失败，尝试容差写出："+str(exc))
        return _serialize_tolerant(result,pts,f)

def _face_normals(v,f):
    p=v[f].astype(np.float64)
    return np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0])

def _coord_repair(v,tri):
    # Keep the kernel's connectivity. Signed zeros must match index_triangles.
    from itertools import product
    v[v==0]=0
    occupied=Counter(row.tobytes() for row in v)
    steps=np.zeros(len(v),dtype=np.uint8)
    offsets=sorted(product((0,1,-1),repeat=3),key=lambda d:sum(map(abs,d)))[1:]
    for _ in range(30):
        check_budget()
        flat=~np.any(_face_normals(v,tri),axis=1)
        bad=np.unique(tri[flat])
        duplicates=np.empty(0,dtype=np.intp)
        if len(occupied)<len(v):
            _,first=np.unique(v.view('V12').ravel(),return_index=True)
            extra=np.ones(len(v),dtype=bool)
            extra[first]=False
            duplicates=np.flatnonzero(extra)
        targets=np.union1d(bad.astype(np.intp),duplicates)
        if not len(targets):return
        # Collect incident faces only for vertices that may move this pass.
        mask=np.zeros(len(v),dtype=bool)
        mask[targets]=True
        rows,cols=np.nonzero(mask[tri])
        adjacent={i:[] for i in targets}
        for r,c in zip(rows,cols):adjacent[tri[r,c]].append(r)
        changed=False
        for i in targets:
            check_budget()
            if steps[i]>=4:continue
            faces=tri[adjacent[i]]
            old=v[i].copy()
            key=old.tobytes()
            was_flat=~np.any(_face_normals(v,faces),axis=1)
            if not was_flat.any() and occupied[key]==1:continue
            with np.errstate(over='ignore',under='ignore'):
                options=np.stack((old,np.nextafter(old,np.float32(np.inf)),
                                  np.nextafter(old,np.float32(-np.inf))))
            for delta in offsets:
                candidate=options[delta,(0,1,2)]
                candidate[candidate==0]=0
                new=candidate.tobytes()
                if occupied[new] or not np.isfinite(candidate).all():continue
                v[i]=candidate
                now_flat=~np.any(_face_normals(v,faces),axis=1)
                if now_flat.any() and (occupied[key]==1 or np.any(now_flat & ~was_flat)):
                    v[i]=old
                    continue
                occupied[key]-=1
                if not occupied[key]:del occupied[key]
                occupied[new]+=1
                steps[i]+=1
                changed=True
                break
        if not changed:break

def _serialize_weld(result,pts,f):
    check_budget()
    require(np.isfinite(pts).all(),"非有限坐标")
    v=pts.copy(order='C')
    _coord_repair(v,f)
    check_budget()
    # Re-index the actual float32 coordinates before checking topology.
    out=np.zeros(len(f),dtype=DT)
    out['v']=v[f]
    vertices,faces=index_triangles(out['v'])
    require(len(vertices)==len(v),"仍有重合顶点")
    require((faces!=np.roll(faces,1,axis=1)).all(),"面顶点重复")
    normal=_face_normals(vertices,faces)
    length=np.linalg.norm(normal,axis=1)
    require(np.all(length>0),"仍有零面积面")
    require(np.all(edge_table(faces)[1]==2),"存在开边或非流形边")
    check_budget()
    rounded=solid(vertices,faces)
    volume=result.volume()
    require(abs(rounded.volume()-volume)<max(1e-4,volume*1e-4),"写出体积异常")
    out['n']=normal/length[:,None]
    check_budget()
    return out.tobytes()

def _serialize_strict(result,pts,f):
    out=np.zeros(len(f),dtype=DT)
    out["v"]=pts[f]
    # Validate on the coordinates that will actually be serialized to binary STL.
    v,tri=index_triangles(out["v"])
    stats={}
    for _ in range(8):
        check_budget()
        keep=(tri!=np.roll(tri,1,axis=1)).all(1)
        if not keep.all():
            tri=tri[keep]
            out=np.zeros(len(tri),dtype=DT)
            out["v"]=v[tri]
            continue
        flat=unflatten(v,tri,stats)
        if flat:
            out=np.zeros(len(tri),dtype=DT)
            out["v"]=v[tri]
            continue
        _,cnt=edge_table(tri)
        if np.all(cnt==2):break
        old=tri
        v,tri=collapse_poles(v,tri,stats,.3)
        if tri is old:break
        out=np.zeros(len(tri),dtype=DT)
        out["v"]=v[tri]
        v,tri=index_triangles(out["v"])
    tri=tri[(tri!=np.roll(tri,1,axis=1)).all(1)]
    out=np.zeros(len(tri),dtype=DT)
    out["v"]=v[tri]
    v,tri=index_triangles(out["v"])
    require(unflatten(v,tri,stats)==0,"STL 精度下布尔结果出现零面积面")
    _,cnt=edge_table(tri)
    require(np.all(cnt==2),"布尔结果仍有开边或非流形边")
    out=np.zeros(len(tri),dtype=DT)
    out["v"]=v[tri]
    q=out["v"].astype(float)
    normal=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])
    length=np.linalg.norm(normal,axis=1)
    require(np.all(length>0),"STL 精度下布尔结果出现零面积面")
    out['n']=normal/length[:,None]
    rounded=solid(v,tri)
    require(abs(rounded.volume()-result.volume())<max(1e-6,result.volume()*1e-5),"布尔结果的写出体积异常")
    return out.tobytes()

def _serialize_tolerant(result,pts,f):
    check_budget()
    pts=pts.copy()
    q=pts[f].astype(float)
    normal=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])
    length=np.linalg.norm(normal,axis=1)
    # Lift collapsed faces by one float32 ULP where a single vertex can fix them.
    for done,fi in enumerate(np.flatnonzero(length==0)):
        if not done%256:check_budget()
        ids=f[fi]
        for vi in ids:
            for ax in range(3):
                old=pts[vi,ax]
                nxt=np.nextafter(np.float32(old),np.float32(np.inf))
                if nxt==old:continue
                pts[vi,ax]=nxt
                qq=pts[ids].astype(float)
                if np.linalg.norm(np.cross(qq[1]-qq[0],qq[2]-qq[0]))>0:break
                pts[vi,ax]=old
            else:continue
            break
    q=pts[f].astype(float)
    normal=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])
    length=np.linalg.norm(normal,axis=1)
    keep=length>0
    if not keep.all():
        f=f[keep];q=q[keep];normal=normal[keep];length=length[keep]
    rounded=mf.Manifold(mf.Mesh64(np.ascontiguousarray(pts.astype(np.float64)),
                                  np.ascontiguousarray(f.astype(np.uint64))))
    require(rounded.status()==mf.Error.NoError,"STL 精度下布尔结果无法保持流形")
    require(abs(rounded.volume()-result.volume())<max(1e-4,result.volume()*1e-4),
            "布尔结果的写出体积异常")
    out=np.zeros(len(f),dtype=DT)
    out["v"]=pts[f]
    out['n']=normal/length[:,None]
    return out.tobytes()

def check_repaired_output(result,output):
    vertices,faces=index_triangles(np.frombuffer(output,dtype=DT)['v'])
    edges,counts=edge_table(faces)
    require(np.all(counts>=2),"修复后的布尔组写出 STL 后仍有开边")
    _,edge_ids=np.unique(np.sort(edges,axis=1),axis=0,return_inverse=True)
    direction=np.where(edges[:,0]<edges[:,1],1,-1)
    require(not np.any(np.bincount(edge_ids,weights=direction)),
            "修复后的布尔组写出 STL 后有方向冲突")
    closed=solid(vertices,faces)
    require(abs(closed.volume()-result.volume())<=max(.0001,result.volume()*.0001),
            "修复后的布尔组写出 STL 后体积异常")
    return int(np.count_nonzero(np.bincount(edge_ids)>2))


def boolean_mesh(jcd,source,ops_path,target):
    global _BUDGET_DEADLINE,_BUDGET_SECONDS
    try:
        _BUDGET_SECONDS=int(float(os.environ.get("JCD_CALC_BUDGET","0") or 0))
    except ValueError:
        _BUDGET_SECONDS=0
    _BUDGET_DEADLINE=time.monotonic()+_BUDGET_SECONDS if _BUDGET_SECONDS>0 else 0.0
    try:
        return _boolean_mesh(jcd,source,ops_path,target)
    finally:
        _BUDGET_DEADLINE=0.0

def _boolean_mesh(jcd,source,ops_path,target):
    trees,leaves,unresolved,hidden=plan(Path(jcd).read_bytes(),details=True)
    outlines={i for i,(rec,_) in enumerate(leaves) if rec[1]==5}
    parts=read_operands(ops_path,len(leaves),outlines)
    empty={i for i in outlines if not len(parts[i])}
    if empty:
        dlog("原生导出无三角面的平面轮廓："+str(sorted(empty)))
        trees=[_without_empty_outlines(t,empty) for t in trees]
    raw=Path(source).read_bytes()[84:]
    stats=Counter()
    pos=0
    issues=[]
    completed=0
    with open(target,'xb') as dst:
        dst.write(b"JewelCAD | JCDtoSTL | CSG".ljust(84,b" "))
        for number,tree in enumerate(trees,1):
            # Standalone polygon with only empty lettering cutters stays
            # byte-for-byte in the native stream, including its placement.
            if isinstance(tree,int):continue
            anchor=b''.join(parts[i].tobytes() for i in positive_indices(tree))
            start=raw.find(anchor,pos)
            if start<pos or start%50:
                issues.append("组 %d 无法定位原生保留面"%number)
                continue
            group_stats=Counter()
            try:
                result=evaluate(tree,parts,leaves,group_stats)
                try:
                    output=None
                    if result.num_tri()>1000000:
                        tm=result.to_mesh64()
                        points=tm.vert_properties.astype('f')
                        if np.unique(points.view('V12')).size<len(points)*.96:
                            try:
                                output,nm=serialize_contact(result,points,tm.tri_verts)
                                group_stats['output_contacts']+=nm
                            except BudgetExceeded:raise
                            except ValueError:pass
                    if output is None:output=serialize(result)
                except BudgetExceeded:raise
                except ValueError:
                    for eps in (1e-6,5e-6,1e-5,5e-5):
                        trial=result.simplify(eps)
                        if abs(trial.volume()-result.volume())>max(1e-6,result.volume()*1e-6):continue
                        try:
                            output=serialize(trial)
                            group_stats['precision']+=1
                            break
                        except BudgetExceeded:raise
                        except ValueError:pass
                    else:raise
                if group_stats['local_poles']:
                    group_stats['output_contacts']=check_repaired_output(result,output)
            except BudgetExceeded:
                raise
            except ValueError as exc:
                issues.append("组 %d %s"%(number,exc))
                continue
            dst.write(raw[pos:start])
            dst.write(output)
            shift=group_stats.pop('local_shift',0)
            stats.update(group_stats)
            stats['local_shift']=max(stats['local_shift'],shift)
            completed+=1
            pos=start+len(anchor)
        dst.write(raw[pos:])
        count=(dst.tell()-84)//50
        dst.seek(80)
        dst.write(struct.pack('<I',count))
    report="相减 %d 组，并集 %d 组，交集 %d 组"%(stats[4],stats[2],stats[3])
    if empty:report+="，跳过 %d 个无网格平面轮廓"%len(empty)
    if stats["directed"]:report+="，修复定向接缝 %d 处"%stats["directed"]
    if stats["precision"]:report+="，复算写出精度 %d 组"%stats["precision"]
    if not completed and not issues and not unresolved:return "未做布尔 仅有无网格平面轮廓"
    if stats['split']:report+="，对齐 %d 条直边"%stats['split']
    if stats['pole']:report+="，闭合 %d 处微缝"%stats['pole']
    if stats['cap']:report+="，重算 %d 个减料端面"%stats['cap']
    if stats['degen']:report+="，剔除 %d 个端面退化微面"%stats['degen']
    if stats['local_poles']:
        report+="，局部修复 %d 处网格缺陷，顶点最大移动 %.4f 模型单位"%(stats['local_poles'],stats['local_shift'])
    if stats['output_contacts']:
        report+="，写出的布尔组仍有 %d 条非流形接触边"%stats['output_contacts']
    if hidden:report+="，跳过 %d 个隐藏组"%hidden
    if unresolved:
        issues.append("%d 个可见布尔记录无法完整读取"%unresolved)
    if issues:
        detail="；".join(issues[:6])
        if len(issues)>6:
            detail+="；另有 %d 项"%(len(issues)-6)
        if not completed:
            raise ValueError("无完整布尔组 "+detail)
        report+="，降级 %d 项：%s"%(len(issues),detail)
    return report

_ACTIONS=None
def curve_retry_copy(source,target):
    """Exclude standalone one-row construction curves only after native write failure."""
    data=Path(source).read_bytes()
    if not data.startswith(b'SILKIDEASIGN0100') or not data.endswith(b'#'):return "NONE"
    pos=16
    kept=0
    blocks=[]
    # Walk from a known record boundary. Never search through payload bytes
    # or modify a group, even if a child resembles a construction curve.
    while pos+9<len(data) and data[pos]==58:
        kind,flags=struct.unpack_from('<II',data,pos+1)
        skip=False
        try:
            if kind==90 and flags==2 and data[pos+141:pos+149] in (
                    struct.pack('<II',0,1),struct.pack('<II',0,2)):
                # Preserve the complete hidden marker, including its index.
                end=pos+149
            elif kind in (2,3):
                size=struct.unpack_from('<I',data,pos+141)[0]
                if size>1024:break
                k=pos+145+size
                n=struct.unpack_from('<I',data,k)[0]
                if not 1<=n<=2000000:break
                cfg=k+4+n*16
                end=cfg+(58 if kind==3 else 18)
                if kind==3:
                    u,v=struct.unpack_from('<II',data,cfg)
                    if u*v!=n or not u or not v:break
                    skip=(u==1 and v>=2 and flags in (0,2))
            else:
                _,end=parse_node(data,pos,[],allow_gems="hidden")
        except (Unsupported,IndexError,struct.error):
            break
        if end<=pos or end>=len(data) or data[end] not in (58,35):break
        if skip:
            blocks.append(data[kept:pos])
            kept=end
        pos=end
    if not blocks:return "NONE"
    with open(target,'xb') as f:
        f.writelines(blocks)
        f.write(data[kept:])
    return str(len(blocks))


def display_candidates(data):
    # A flag observed on independent display records is not, on its own,
    # evidence of a subtraction. Never classify operands of active groups.
    records=[]
    spans=[]
    for m in re.finditer(rb':\x20\0\0\0',data):
        i=m.start()
        if spans and i<spans[-1][1]:continue
        try:
            _,end=parse_node(data,i,[],allow_gems='hidden')
            spans.append((i,end))
        except (IndexError,struct.error,Unsupported):pass
    for m in re.finditer(rb':[\x03\x04]\0\0\0\0\0\0\0',data):
        i=m.start()
        if data[i+74:i+75]!=b'\x04' or any(a<=i<b for a,b in spans):continue
        kind=data[i+1]
        if (kind,_mat_name(data,i)) not in ((3,'J_White'),(4,'MACI')):continue
        try:(rec,_),end=(get_polygon_mesh if kind==4 else get_surface)(data,i)
        except (IndexError,struct.error,Unsupported):continue
        if kind==4:
            start=145+int.from_bytes(rec[141:145],'little')
            n=int.from_bytes(rec[start:start+4],'little')
            pos=start+4+16*n
            ct=int.from_bytes(rec[pos:pos+4],'little')
            pts=np.frombuffer(rec,'<f4',4*n,start+4).reshape(-1,4)[:,:3]
            faces=np.frombuffer(rec,'<u4',3*ct,pos+4+4*ct).reshape(-1,3)
            records.append((kind,pts[faces]))
        else:records.append((kind,np.frombuffer(rec,'<f4',3,57)))
    return records

def topology_bad(f):
    keys=np.empty((3,len(f)),dtype=np.uint64)
    for j in range(3):
        x,y=f[:,j],f[:,j-1]
        keys[j]=(np.minimum(x,y).astype(np.uint64)<<32)+np.maximum(x,y)
    _,r,c=np.unique(keys.ravel(),return_inverse=True,return_counts=True)
    return (c[r].reshape(3,-1)!=2).any(0),int((c==1).sum()),int((c>2).sum())

def repair_shell(a):
    v,f=index_triangles(a['v'])
    v=v.astype(float)
    source=signed_volume(v,f)
    m=mf.Manifold(mf.Mesh64(v,f.astype('uint64')))
    if m.status()!=mf.Error.NoError:
        m=component(a,None,False,Counter())
    if m.volume()<0:m=solid(v,f[:,::-1])
    m=m.simplify(0)
    require(abs(m.volume()-abs(source))<=max(1e-6,abs(source)*1e-5),"独立部件体积变化")
    b=np.frombuffer(serialize(m),dtype=DT).copy()
    if source<0:
        b['v']=b['v'][:,::-1].copy()
        b['n']*=-1
    require(np.all(edge_table(index_triangles(b['v'])[1])[1]==2),"仍有重合边")
    return b

def finish(jcd,path,target,visibility):
    # Reference profile only. Keep inferred edits separate from explicit CSG.
    data=Path(jcd).read_bytes()
    refs=display_candidates(data) if visibility=="reference" else []
    a=np.memmap(path,dtype=DT,offset=84,mode='r')
    v,f=index_triangles(a['v'])
    bad,op,nm=topology_bad(f)
    seats,drills=seat_cut(a,data) if visibility=='reference' else ({},[])
    if not bad.any() and not refs and not seats:return 'NONE'
    skip=np.zeros(len(a),bool)
    for ids in drills:skip[ids]=True
    for ids,_ in seats.values():skip[ids]=True
    matches=[[] for _ in refs]
    repairs=list(seats.values())
    for ids in groups(v,f):
        if skip[ids].any():continue
        if refs:
            p=a['v'][ids]
            for j,(kind,ref) in enumerate(refs):
                if kind==4:
                    ok=p.shape==ref.shape and np.max(np.abs(p-ref))<.00006
                else:
                    lo=p.min((0,1));hi=p.max((0,1))
                    ok=np.max(np.abs((hi+lo)/2-ref))<.003 and np.ptp(hi-lo)<.01*(hi-lo).max()
                if ok and not bad[ids].any():matches[j].append(ids)
        if not bad[ids].any():continue
        segments=np.split(ids,np.flatnonzero(np.diff(ids)>1)+1)
        if len(segments)>32 or any(len(g)<4 for g in segments):segments=[ids]
        for group in segments:
            if not bad[group].any():continue
            try:
                b=repair_shell(a[group])
                repairs.append((group,b))
            except (ValueError,IndexError):pass
    hide=[x[0] for x in matches if len(x)==1]
    keep=np.ones(len(a),bool)
    for ids in hide+drills:keep[ids]=False
    for ids,_ in repairs:keep[ids]=False
    count=int(keep.sum())+sum(len(b) for _,b in repairs)
    require(count>0,"没有独立主体可导出")
    if not repairs and not hide:return "复核 开边 %d 非流形边 %d"%(op,nm)
    with open(target,'xb') as dst:
        dst.write(b'JewelCAD | verified components'.ljust(80,b' ')+struct.pack('<I',count))
        for i in range(0,len(a),100000):a[i:i+100000][keep[i:i+100000]].tofile(dst)
        for _,b in repairs:b.tofile(dst)
    del v,f,bad
    v,f=index_triangles(np.memmap(target,dtype=DT,offset=84,mode='r')['v'])
    _,op,nm=topology_bad(f)
    return ("复核" if op or nm or hide or drills else "通过")+" 修复部件 %d 隐藏独立展示件 %d 镶位减体 %d 开边 %d 非流形边 %d"%(len(repairs),len(hide),len(drills),op,nm)

def seat_records(data):
    stones=[];tools=[]
    for match in re.finditer(rb':[\x63\x03]\0\0\0',data):
        i=match.start()
        if i+145>=len(data) or data[i+5]&2:continue
        pos=np.frombuffer(data,'<f4',3,i+57).astype(float)
        if not np.isfinite(pos).all():continue
        if data[i+1]==99:
            n=int.from_bytes(data[i+141:i+145],'little')
            if 0<n<=64 and data[i+213+n:i+214+n] in (b':',b'%',b'#'):stones.append(pos)
        elif data[i+74]==4 and data[i+5]==0:
            try:get_surface(data,i)
            except (Unsupported,IndexError,struct.error):continue
            tools.append(pos)
    return np.array(stones),np.array(tools)

def seat_cut(a,data):
    # Candidate seats require a real gem, a separate marked surface,
    # matching position, scale, and substantial contact with the metal.
    stones,marks=seat_records(data)
    if len(stones)<2 or len(marks)<2:return {},[]
    v,f=index_triangles(a['v'])
    cc=sorted(groups(v,f),key=lambda x:x[0])
    gems={};shapes=[]
    for i,ids in enumerate(cc):
        q=v[np.unique(f[ids])]
        c=q.mean(0);scale=np.ptp(q,0).max()
        shapes.append((q,c,scale))
        if len(ids)>500 or len(ids)<20 or scale<=0:continue
        if np.min(np.linalg.norm(stones-c,axis=1))<scale*.09:
            gems[i]=(c,scale)
    tools={};pairs=set()
    for i,(c,s) in gems.items():
        j=i+1
        if j>=len(cc) or j in gems or cc[i][-1]+1!=cc[j][0]:continue
        q,p,w=shapes[j]
        if not (.65*s<w<1.6*s and np.linalg.norm(c-p)<.24*s):continue
        if np.min(np.linalg.norm(marks-p,axis=1))>.26*s:continue
        if len(cc[j])<len(cc[i])*2:continue
        try:m,_=make_component(v,f,cc[j])
        except ValueError:continue
        if not .05*s**3<m.volume()<.8*s**3:continue
        tools[j]=m;pairs.add(i)
    # A separate through-drill must span two coaxial sockets and match
    # their diameter. Require an actual near-cylindrical closed body.
    for i,(q,p,w) in enumerate(shapes):
        if i in gems or i in tools or len(q)<24 or len(q)>20000:continue
        if np.ptp(q,0).min()>.5*w:continue
        _,_,axes=np.linalg.svd(q-p,full_matrices=False)
        span=np.ptp((q-p)@axes.T,axis=0);diam=span[1:].mean()
        if span[0]<3*diam or diam<=0 or abs(span[1]-span[2])>.03*diam:continue
        aligned=[]
        for g,(c,s) in gems.items():
            z=(c-p)@axes.T
            if .8*s<diam<1.05*s and np.linalg.norm(z[1:])<.06*s and abs(z[0])<span[0]*.48:aligned.append((g,z[0]))
        if len(aligned)!=2 or aligned[0][1]*aligned[1][1]>=0 or len(pairs)<2:continue
        try:m,_=make_component(v,f,cc[i])
        except ValueError:continue
        if abs(m.volume()/(np.pi*(diam/2)**2*span[0])-1)<.025:tools[i]=m
    if len(tools)<2:return {},[]
    edits={};used=set()
    for i,ids in enumerate(cc):
        if i in tools or i in gems:continue
        q,p,w=shapes[i];lo=q.min(0);hi=q.max(0)
        hits=[j for j in tools if (lo<shapes[j][0].max(0)).all() and (hi>shapes[j][0].min(0)).all() and w>shapes[j][2]*.24]
        if not hits:continue
        try:
            m,rev=make_component(v,f,ids)
        except ValueError:
            continue
        hits=[j for j in hits if (m^tools[j]).volume()>1e-6]
        if not hits:continue
        obj=mf.Manifold.batch_boolean([m]+[tools[j] for j in hits],mf.OpType.Subtract)
        require(obj.status()==mf.Error.NoError and .4*m.volume()<obj.volume()<m.volume(),"镶位减料需复核")
        b=np.frombuffer(serialize(obj),dtype=DT).copy()
        if rev:b['v']=b['v'][:,::-1].copy();b['n']*=-1
        edits[i]=(ids,b);used.update(hits)
    return edits,[cc[j] for j in used]

def inspect_en(exe,p):
 import subprocess,json
 r=subprocess.run([str(exe),'inspect','--json',str(p)],capture_output=True,timeout=300,check=True,creationflags=0x08000000)
 return json.loads(r.stdout)
def _resolve_weld_clusters(v,f):
 lo=v.min(0);hi=v.max(0)
 orig=v.copy()
 # Locate clusters at the slicer's weld radius by shifted cells.
 active=np.arange(len(v))
 for step in range(95):
  bad=np.zeros(len(v),bool)
  for mask in range(8):
   q=np.floor((v[active].astype(float)-lo)/.0000202+np.array([mask&1,(mask>>1)&1,mask>>2])*.5).astype('int64')
   key=(q[:,0]*(q[:,1].max()+1)+q[:,1])*(q[:,2].max()+1)+q[:,2]
   ix=key.argsort(kind='stable')
   j=np.flatnonzero(np.diff(key[ix])==0)
   if len(j) and step>0:
    for gap in range(2,6):
     jj=j[j+gap<len(ix)]
     jj=jj[key[ix[jj]]==key[ix[jj+gap]]]
     if not len(jj):break
     idx=active[ix[jj+gap]]
     bad[idx[np.linalg.norm(v[active[ix[jj]]]-v[idx],axis=1)<=.0000101]]=True
   if not len(j):continue
   ix=active[ix]
   near=np.linalg.norm(v[ix[j]]-v[ix[j+1]],axis=1)<=.0000101
   bad[ix[j[near]+1]]=True
  if step==0:
   thin=[]
   for k in range(0,len(f),250000):
    ids=f[k:k+250000]
    t=v[ids]
    n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0])
    thin.append(ids[np.linalg.norm(n,axis=1)<.00012*np.linalg.norm(t-np.roll(t,1,axis=1),axis=2).max(1)])
   thin=np.concatenate(thin)
  if len(thin):
   t=v[thin]
   n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0])
   low=np.linalg.norm(n,axis=1)<.000018*np.linalg.norm(t-np.roll(t,1,axis=1),axis=2).max(1)
   bad[thin[low,step%3]]=True
  count=bad.sum()
  if not count:break
  if not step:
   # Limit subsequent checks to cells within displacement range.
   q=np.floor((v.astype(float)-lo)/.0003).astype('int64')
   key=(q[:,0]*1000000+q[:,1])*1000000+q[:,2]
   k=np.unique(key[bad])
   offsets=np.array([x*10**12+y*10**6+z for x in [-1,0,1] for y in [-1,0,1] for z in [-1,0,1]])
   active=np.flatnonzero(np.isin(key,(k[:,None]+offsets).ravel(),kind='sort'))
  rng=np.random.default_rng(1024+step)
  u=rng.normal(size=(count,3))
  u=u/np.linalg.norm(u,axis=1)[:,None]*min(.000096,.00003+step*.000004)*rng.uniform(.62,1,(count,1))
  x=orig[bad]
  u=np.where(x==lo,abs(u),np.where(x==hi,-abs(u),u))
  v[bad]=np.clip(x+u,lo,hi)
 return np.linalg.norm(v-orig,axis=1).max(),count
def _export_checked_mesh(m,dst,bounds):
 mesh=m.to_mesh64()
 v=mesh.vert_properties[:,:3].astype('f')
 f=mesh.tri_verts
 dx,bad=_resolve_weld_clusters(v,f)
 require(dx<=.000105,"局部焊接调整超限")
 require(max(abs(v.min(0)-bounds[0]).max(),abs(v.max(0)-bounds[1]).max())<=.0001,"原始包围盒变化超限")
 vol=0.
 with open(dst,'xb') as fp:
  fp.write(struct.pack('<80sI',b'JCDtoSTL',len(f)))
  for i in range(0,len(f),150000):
   t=v[f[i:i+150000]]
   a=np.zeros(len(t),dtype=DT)
   a['v']=t
   t=t.astype(float)
   n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0])
   require(np.all(np.linalg.norm(n,axis=1)>0),"输出仍有零面积三角形")
   vol+=np.einsum('ij,ij->',t[:,0]-bounds[0],n)/6
   a['n']=n/np.maximum(np.linalg.norm(n,axis=1)[:,None],1e-40)
   fp.write(a.tobytes())
 return vol,dx,bad

def _closed_report(j):
 r=j['repair']
 return j['status']=='ok' and r['closed'] and not r['holes'] and not r['boundary_edges']
def compatible_export(exe,source,dst):
 before=inspect_en(exe,source)
 if _closed_report(before):return '通过'
 a=np.memmap(source,offset=84,mode='r',dtype=DT)
 v,f=index_triangles(a['v'])
 bounds=(v.min(0),v.max(0))
 m=solid(v,f)
 del v,f,a
 volume=m.volume()
 require(volume>0,"无法确定闭合实体体积")
 trial=m.simplify(.00003)
 require(trial.status()==mf.Error.NoError and not trial.is_empty(),"局部拓扑整理失败")
 vol,dx,bad=_export_checked_mesh(trial,dst,bounds)
 require(abs(volume-vol)<=volume*1e-5,"复检体积变化超限")
 del m,trial
 after=inspect_en(exe,dst)
 require(_closed_report(after),"Encrust 复检未通过")
 return '已修复：闭合复检通过，局部最大调整 %.8f mm，体积变化 %.9f%%'%(dx,100*(vol-volume)/volume)


def run_action(action,args):
    if action=="compat":return compatible_export(*args)
    """单次运算，返回写入 stdout 的文本。"""
    if action=="finish":return finish(*args)
    if action=="reduce":decimate(*args);return ""
    if action=="curve-retry":return curve_retry_copy(*args)
    if action=="plan":return str(prepare(*args))
    if action=="calc":return str(boolean_mesh(*args))
    if action=="gem-plan":return str(prepare_diamonds(*args))
    if action=="gem-fix":return str(orient_diamonds(*args))
    if action=="ring":return str(cut(*args) or "NONE")
    if action=="supports":return str(supports(*args))
    if action=="layer-preview":return str(layer_preview(*args))
    raise ValueError("未知运算")

def serve():
    """常驻进程：每行一条命令，避免每次运算重启 Python / 重载 numpy。
    命令: action \\t tag \\t src \\t arg1 \\t arg2 ...
    响应: OK \\t 结果   或   ERR \\t 异常文本（均为单行）
    """
    import io,contextlib
    global _LOG_TAG,_LOG_CTX_DONE
    for line in sys.stdin:
        line=line.rstrip("\r\n")
        if not line:continue
        parts=line.split("\t")
        act=parts[0]
        tag=parts[1] if len(parts)>1 else ""
        src=parts[2] if len(parts)>2 else ""
        args=parts[3:]
        _LOG_TAG=tag
        if src:os.environ["JCD_DEBUG_SRC"]=src
        _LOG_CTX_DONE=False
        captured=io.StringIO()
        try:
            with contextlib.redirect_stdout(captured):
                text=run_action(act,args)
            if not text:text=captured.getvalue().strip()
            text=str(text).replace("\t"," ").replace("\r"," ").replace("\n"," ")
            sys.stdout.write("OK\t"+text+"\n")
        except Exception as exc:
            msg=(str(exc) or type(exc).__name__).replace("\t"," ").replace("\r"," ").replace("\n"," ")
            sys.stdout.write("ERR\t"+msg+"\n")
        sys.stdout.flush()

if __name__=="__main__":
    try:
        action=sys.argv[1]
        args=sys.argv[2:]
        if action=="serve":serve();sys.exit(0)
        if action=="reduce":decimate(*args)   # 结果由 reduce.py 内部 print，保持原行为
        else:print(run_action(action,args))
    except Exception as exc:
        print(str(exc) or type(exc).__name__)
        sys.exit(1)
