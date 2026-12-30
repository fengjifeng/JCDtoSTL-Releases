"""Read the native mesh as separate solids, identify a sizing mandrel and subtract it.
Only original input triangles define the cutter. No fitting, resampling, or remeshing.
"""
import sys
import math
import os
import numpy as np
import manifold3d as mf

DT = np.dtype([("n", "<f4", 3), ("v", "<f4", (3, 3)), ("attr", "<u2")])

def require(test, message):
    if not test:
        raise ValueError(message)

def index_triangles(tri):
    pts = np.array(tri.reshape(-1,3), dtype=np.float32, order="C", copy=True)
    pts[pts == 0] = 0  # canonical signed zero for indexing only
    _, first, rev = np.unique(pts.view("V12").ravel(), return_index=True, return_inverse=True)
    return pts[first], rev.reshape(-1,3).astype(np.int32)

def groups(vertices, faces):
    # Hook adjacent vertices into trees, then compress until every triangle has one root.
    parent = np.arange(len(vertices), dtype=np.int32)
    edges = faces
    while len(edges):
        p = parent[edges]
        low = np.minimum(np.minimum(p[:,0],p[:,1]),p[:,2])
        high = np.maximum(np.maximum(p[:,0],p[:,1]),p[:,2])
        active = low != high
        if not active.any():
            break
        np.minimum.at(parent,high[active],low[active])
        edges = edges[active]
        while True:
            other = parent[parent]
            if np.array_equal(parent,other):
                break
            parent = other
    labels = parent[faces[:,0]]
    order = labels.argsort(kind="stable")
    sep = np.flatnonzero(np.diff(labels[order]))+1
    return np.split(order,sep)

def solid(pts, faces):
    obj = mf.Manifold(mf.Mesh64(np.array(pts,dtype=np.float64,order="C",copy=True),
                                np.array(faces,dtype=np.uint64,order="C",copy=True)))
    require(obj.status()==mf.Error.NoError and not obj.is_empty(),
            "操作数未闭合或存在非流形边，无法进行可靠布尔运算")
    return obj

def caps(t):
    # A mandrel has two planar, triangulated caps on a principal axis.
    for axis in (1,0,2):
        u = t[:,:,axis]
        flat = (u[:,0]==u[:,1]) & (u[:,0]==u[:,2])
        vals, counts = np.unique(u[flat,0],return_counts=True)
        planes = vals[counts>=10]
        if len(planes)>=2 and np.ptp(planes)>=2:
            yield axis,planes

def candidates(v,f,cc,axes):
    for i,ids in enumerate(cc):
        if len(ids)<44:continue
        vi = np.unique(f[ids])
        pts = v[vi].astype(float)
        lo,hi = pts.min(0),pts.max(0)
        span = hi-lo
        for axis,planes in axes:
            if lo[axis] not in planes or hi[axis] not in planes:continue
            ix = [(axis+1)%3,(axis+2)%3]
            diameter = span[ix].mean()
            if not (10 <= diameter <= 30 and np.ptp(span[ix])<.02*diameter and
                    .22*diameter <= span[axis] <= 5*diameter):continue
            center = (hi+lo)*.5
            r = diameter/2
            radial = np.linalg.norm(pts[:,ix]-center[ix],axis=1)
            lateral = (pts[:,axis]!=lo[axis]) & (pts[:,axis]!=hi[axis])
            if np.any(abs(radial[lateral]-r)>.012*r) or radial.max()>1.012*r:continue
            rim = abs(radial-r)<.012*r
            if any(np.count_nonzero(rim & (pts[:,axis]==side))<12 for side in (lo[axis],hi[axis])):continue
            # Require near-full disk area on both ends, then near-cylindrical solid volume.
            t = v[f[ids]].astype(float)
            def disk(side):
                cap = t[np.all(t[:,:,axis]==side,axis=1)]
                area = np.abs(np.cross(cap[:,1]-cap[:,0],cap[:,2]-cap[:,0])[:,axis]).sum()*.5
                return .95 < area/(math.pi*r*r) < 1.025
            if not (disk(lo[axis]) and disk(hi[axis])):continue
            # A ring band must actually encircle the bar at close range.
            keep = np.ones(len(v),bool)
            keep[vi] = False
            keep &= (v[:,axis]>lo[axis]) & (v[:,axis]<hi[axis])
            around = v[keep][:,ix]-center[ix]
            rad2 = (around**2).sum(axis=1)
            band = around[(rad2>(.985*r)**2) & (rad2<(1.42*r)**2)]
            if len(band)<48:continue
            angles=np.sort(np.arctan2(band[:,1],band[:,0]))
            if np.diff(np.r_[angles,angles[0]+2*np.pi]).max()>np.pi/5:continue
            obj,rev = make_component(v,f,ids)
            if .95 < obj.volume()/(math.pi*r*r*span[axis]) < 1.025:
                yield i,axis,ix,lo,hi,center,r,obj

def make_component(v,f,ids):
    index,tri=np.unique(f[ids].ravel(),return_inverse=True)
    tri=tri.reshape(-1,3)
    pts=v[index]
    try:
        obj=solid(pts,tri)
    except ValueError:
        # Only the same local T-junction and sub-0.003 seam repair used by CSG.
        pts=pts.astype(float)
        tri=seam(pts,tri,Counter())
        obj=solid(pts,tri)
    reverse=obj.volume()<0
    if reverse:
        obj=solid(pts,tri[:,::-1])
    require(obj.volume()>0,"待切部件体积无效")
    return obj,reverse

def encode(obj,reverse,near):
    """Recheck quantized cuts. Retry minor interference by a radial
    clearance of 0.00001 model units, without opening the solid."""
    if near and not isinstance(near[0],dict):near=[{"cutter":c} for c in near]
    cutters=[t["cutter"] for t in near]
    mesh=obj.to_mesh64()
    pts=np.asarray(mesh.vert_properties,dtype=np.float32)
    tri=np.asarray(mesh.tri_verts)
    data=np.zeros(len(tri),dtype=DT)
    data["v"]=pts[tri[:,::-1] if reverse else tri]
    volume=abs(obj.volume())
    tol=max(1e-5,volume*1e-5)
    limit=max(2e-3,volume*3e-3)
    def residual_of(payload):
        raw=payload["v"] if payload.dtype.names else payload
        rv,rf=index_triangles(np.asarray(raw,dtype=float))
        rounded=solid(rv,rf)
        if rounded.volume()<0:rounded=solid(rv,rf[:,::-1])
        total=0.0
        for cutter in cutters:
            crossing=rounded ^ cutter
            require(crossing.status()==mf.Error.NoError,"孔内残留体积计算失败")
            total+=abs(crossing.volume())
        return total
    def check(payload):
        residual=residual_of(payload)
        if residual<tol:return payload

        require(residual<limit,"切孔后仍有几何进入戒圈")
        retry=obj
        for t in near:
            scale=np.ones(3)
            scale[t["ix"]]=1+1e-5/t["r"]
            center=t["center"]
            larger=t["cutter"].translate(-center).scale(scale).translate(center)
            retry=retry-larger
        require(abs(retry.volume()-volume)<limit,"精度重算体积不符")
        out=np.frombuffer(serialize(retry),dtype=DT).copy()
        require(residual_of(out)<tol,"精度重算后仍有孔内残留")
        if reverse:
            out['v']=out['v'][:,::-1].copy();out['n']*=-1
        return out
    q=data["v"].astype(float)
    n=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])
    norm=np.linalg.norm(n,axis=1)
    data["n"]=np.divide(n,norm[:,None],out=np.zeros_like(n),where=norm[:,None]>0)
    data=check(data)
    if np.all(data["n"]!=0):return data
    # STL float32 can fuse distinct vertices of a valid double mesh.
    # Keep the same strict topology and volume checks used for CSG;
    # additionally recheck that no repaired face enters the cutter.
    try:
        payload=_serialize_strict(obj,pts,tri)
    except ValueError:
        payload=_serialize_weld(obj,pts,tri)
    repaired=np.frombuffer(payload,dtype=DT).copy()
    repaired=check(repaired)
    if reverse:
        repaired["v"]=repaired["v"][:,::-1].copy()
        repaired["n"]*=-1
    return repaired

def enters_cylinder_mask(tri, axis, ix, lo, hi, center, r):
    """Per-triangle projected distance test against a cylinder."""
    lower,upper=tri.min(1),tri.max(1)
    delta=np.maximum(np.maximum(lower[:,ix]-center[ix],center[ix]-upper[:,ix]),0)
    radius=r+1e-6
    near=(np.sum(delta**2,axis=1)<radius**2)&(lower[:,axis]<hi[axis])&(upper[:,axis]>lo[axis])
    mask=np.zeros(len(tri),bool)
    if not np.any(near):
        return mask
    points=tri[near][:,:,ix].astype(float)-center[ix]
    edges=np.roll(points,-1,axis=1)-points
    crosses=edges[:,:,0]*points[:,:,1]-edges[:,:,1]*points[:,:,0]
    inside=((crosses>=0).all(1)|(crosses<=0).all(1))&(np.abs(crosses.sum(1))>1e-15)
    length=(edges**2).sum(2)
    s=np.clip(-(points*edges).sum(2)/np.maximum(length,1e-30),0,1)
    closest=points+s[:,:,None]*edges
    hit=inside|(np.min(np.sum(closest**2,axis=2),axis=1)<radius**2)
    mask[np.flatnonzero(near)[hit]]=True
    return mask

def enters_cylinder(tri, axis, ix, lo, hi, center, r):
    """Use projected triangle distance after a fast box rejection.
    A cylinder enclosing the actual faceted cutter makes rejection conservative.
    """
    return bool(enters_cylinder_mask(tri,axis,ix,lo,hi,center,r).any())


def split_contact_blocks(v,f,ids):
    # Ordered CSG groups can touch a separate native part at shared vertices.
    # Use cancellation to find a possible closed suffix, then verify exactly.
    ff=f[ids]
    if len(ff)<4 or not np.any(edge_table(ff)[1]>2):return [ids]
    x=ff.astype(np.int64)
    y=np.roll(x,1,axis=1)
    key=(np.minimum(x,y)<<32)+np.maximum(x,y)
    key=(key^(key>>23))*6364136223846793005
    key=key^(key>>17)
    checksum=np.cumsum(np.where(x<y,key,-key).sum(1)[::-1])[::-1]
    for cutpoint in np.flatnonzero(checksum==0)[:32]:
        if not cutpoint or not np.all(edge_table(ff[cutpoint:])[1]==2):continue
        suffix=ids[cutpoint:]
        try:make_component(v,f,suffix)
        except ValueError:continue
        return [ids[:cutpoint][sub] for sub in groups(v,ff[:cutpoint])]+[suffix]
    return [ids]

def cut(source,target):
    buf=np.memmap(source,offset=84,mode="r",dtype=DT)
    axes=list(caps(buf["v"]))
    if not axes:return None
    v,f=index_triangles(buf["v"])
    cc=[part for ids in groups(v,f) for part in split_contact_blocks(v,f,ids)]
    found=list(candidates(v,f,cc,axes))
    if not found:return None
    # 多枚戒指（或多视角摆放）原图会有多根戒圈圆棒，逐一识别并正常扣除即可。
    tools=[]
    for idx,axis,ix,lo,hi,center,r,cutter in found:
        # The largest sampled cutter radius encloses its entire triangle mesh.
        cr=np.linalg.norm(v[np.unique(f[cc[idx]])][:,ix]-center[ix],axis=1).max()
        tools.append(dict(idx=idx,axis=axis,ix=ix,lo=lo,hi=hi,center=center,r=r,
                          cutter=cutter,cutter_radius=cr))
    blocks=[]
    touched=0
    enclosed=0
    for i,ids in enumerate(cc):
        if any(t["idx"]==i for t in tools):continue
        points=v[f[ids]].reshape(-1,3)
        low,high=points.min(0),points.max(0)
        near=[]
        for t in tools:
            axis,ix,lo,hi,center,r=t["axis"],t["ix"],t["lo"],t["hi"],t["center"],t["r"]
            delta=np.maximum(np.maximum(low[ix]-center[ix],center[ix]-high[ix]),0)
            if high[axis]<=lo[axis] or low[axis]>=hi[axis] or np.dot(delta,delta)>(r*1.015)**2:
                continue
            # Conservative triangle bounds include faces spanning the hole even if all corners lie outside.
            tri=points.reshape(-1,3,3)
            if enters_cylinder(tri,axis,ix,lo,hi,center,t["cutter_radius"]):near.append(t)
        if not near:continue
        try:
            part,rev=make_component(v,f,ids)
        except ValueError:
            part=component(buf[ids],None,False,Counter())
            rev=False
        amount=0.0
        for t in near:
            cutter=t["cutter"]
            overlap=part ^ cutter
            require(overlap.status()==mf.Error.NoError,"相交体积计算失败")
            a=overlap.volume()
            if a<1e-9:continue
            result=part-cutter
            # float32 STL 顶点量化会带来约 1e-7 量级的体积漂移；真正的孔内残留由
            # encode() 中的 rounded ^ cutter 严格检查，不必用过紧的体积恒等式误拦。
            require(result.status()==mf.Error.NoError and
                    abs(part.volume()-result.volume()-a)<max(1e-4,part.volume()*2e-6),
                    "扣除圆棒后体积异常，请检查原图")
            if result.is_empty():
                # A previous difference can split off a whole fragment inside the
                # mandrel. Accept only full containment, never an unexplained loss.
                require(abs(part.volume()-a)<=max(1e-12,part.volume()*1e-8) and
                        low[axis]>=t["lo"][axis] and high[axis]<=t["hi"][axis] and
                        np.linalg.norm(points[:,t["ix"]]-t["center"][t["ix"]],axis=1).max()<=t["r"]*1.012,
                        "圆棒内碎片无法验证，停止输出")
                part=result
                amount+=a
                break
            part=result
            amount+=a
        if amount<1e-9:continue
        if part.is_empty():
            blocks.append((ids,np.empty(0,dtype=DT)))
            enclosed+=1
        else:
            blocks.append((ids,encode(part,rev,near)))
            touched+=1
    require(enclosed==0 or touched>0,"未找到与圆棒交叠的戒身，无法确认切削范围")
    keep=np.ones(len(buf),bool)
    for t in tools:keep[cc[t["idx"]]]=False
    for ids,block in blocks:keep[ids]=False
    count=int(keep.sum())+sum(len(b) for ids,b in blocks)
    require(count>0,"没有剩余戒身")
    with open(target,"xb") as dst:
        dst.write(b"JewelCAD | JCDtoSTL | ring difference".ljust(80,b" "))
        dst.write(count.to_bytes(4,"little"))
        # Keep all unrelated native triangle records byte-for-byte.
        for start in range(0,len(buf),100000):
            buf[start:start+100000][keep[start:start+100000]].tofile(dst)
        for ids,block in blocks:block.tofile(dst)
    desc="、".join("已去除 %s 轴圆棒，直径约 %.4f"%("XYZ"[t["axis"]],2*t["r"]) for t in tools)
    return (desc+"，切削 %d 个部件" % touched
            + ("，扣除 %d 个完全位于棒内的碎片"%enclosed if enclosed else "")
            )
