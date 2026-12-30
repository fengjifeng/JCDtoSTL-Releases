"""Triangle-budget simplification on independent components of a binary STL.
The caller supplies the unchanged preview, never a prior reduction.
"""
def topology(points,faces):
    e=np.empty((3*len(faces),2),dtype='<i4')
    for j in range(3):
        e[j::3,0]=faces[:,j]
        e[j::3,1]=faces[:,(j+1)%3]
    forward=e[:,0]<e[:,1]
    e.sort(axis=1)
    keys=e.view('<i8').ravel()
    order=keys.argsort()
    keys=keys[order]
    start=np.r_[0,np.flatnonzero(keys[1:]!=keys[:-1])+1]
    count=np.diff(np.r_[start,len(keys)])
    pair=order[start[count==2]]
    second=order[start[count==2]+1]
    return (len(points)-len(start)+len(faces),int((count==1).sum()),
            int((count>2).sum()),int((forward[pair]==forward[second]).sum()))

def reduce_part(points,faces,ratio):
    import fast_simplification as fs
    signature=topology(points,faces)
    low,high=points.min(0),points.max(0)
    limit=max(.0001,float(np.max(high-low))*.005)
    for attempt in range(3):
        goal=max(16,int(round(len(faces)*ratio)))
        if goal>=len(faces):break
        ratio=(ratio+1)*.5
        coords,indices=fs.simplify(points.astype(float),faces.astype(np.int32),
                                   target_count=goal,agg=5,preserve_border=True)
        if not 0<len(indices)<len(faces) or not np.isfinite(coords).all():continue
        triangles=coords.astype(np.float32)[indices]
        p,f=index_triangles(triangles)
        if (np.max(abs(p.min(0)-low))>limit or np.max(abs(p.max(0)-high))>limit
                or np.any(f==np.roll(f,1,axis=1))):continue
        test=topology(p,f)
        if test[0]!=signature[0] or any(x>y for x,y in zip(test[1:],signature[1:])):continue
        if len(groups(p,f))!=1:continue
        t=triangles.astype(float)
        normals=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0])
        norm=np.linalg.norm(normals,axis=1)
        if np.any(norm==0):continue
        result=np.zeros(len(triangles),dtype=DT)
        result['v']=triangles
        result['n']=normals/norm[:,None]
        return result
    return None

def decimate(source,target,percent):
    try:
        import fast_simplification
    except ImportError:
        raise ValueError("未找到 fast_simplification 减面组件")
    percent=int(percent)
    require(1<=percent<100,"保留比例应为 1 到 99")
    mesh=np.memmap(source,mode='r',offset=84,dtype=DT)
    points,faces=index_triangles(mesh['v'])
    parts=groups(points,faces)
    written=0
    unchanged=0
    with open(target,'xb') as dest:
        dest.write(b"JCDtoSTL 3.0 | simplified binary STL".ljust(84,b' '))
        for ids in parts:
            piece=None
            if len(ids)>16:
                idx,f=np.unique(faces[ids].ravel(),return_inverse=True)
                f=f.reshape(-1,3)
                if not np.any(f==np.roll(f,1,axis=1)):
                    piece=reduce_part(points[idx],f,percent/100)
            if piece is None:
                unchanged+=1
                piece=mesh[ids]
            piece.tofile(dest)
            written+=len(piece)
        require(0<written<len(mesh),"无法在当前约束下降低面数，已保留原网格。")
        dest.seek(80)
        dest.write(written.to_bytes(4,'little'))
    # Rounding to float32 may collapse vertices belonging to different parts.
    reduced=np.memmap(target,mode='r',offset=84,dtype=DT)
    rv,rf=index_triangles(reduced['v'])
    require(len(groups(rv,rf))==len(parts),"减面改变了独立部件数量，已保留原网格。")
    print("部件 %d 个，保持原网格 %d 个"%(len(parts),unchanged))

