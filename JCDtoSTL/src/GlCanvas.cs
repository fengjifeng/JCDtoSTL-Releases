using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Hardware (OpenGL) viewport for the STL preview.
// Replaces the old CPU software rasteriser: vertices live in a GPU VBO,
// shading is done per-fragment, orbiting only updates one uniform matrix.
internal sealed class GlCanvas : Control {
    const int WS_CLIPSIBLINGS=0x04000000,WS_CLIPCHILDREN=0x02000000,CS_OWNDC=0x20;
    const uint PFD_DOUBLEBUFFER=0x00000001,PFD_SUPPORT_OPENGL=0x00000020,PFD_DRAW_TO_WINDOW=0x00000004;
    const uint GL_COLOR_BUFFER_BIT=0x00004000,GL_DEPTH_BUFFER_BIT=0x00000100;
    const uint GL_DEPTH_TEST=0x0B71,GL_CULL_FACE=0x0B44,GL_BLEND=0x0BE2;
    const uint GL_TRIANGLES=0x0004,GL_LINES=0x0001;
    const uint GL_FLOAT=0x1406,GL_UNSIGNED_INT=0x1405;
    const uint GL_ARRAY_BUFFER=0x8892,GL_ELEMENT_ARRAY_BUFFER=0x8893,GL_STATIC_DRAW=0x88E4;
    const uint GL_GREATER=0x0204,GL_BACK=0x0405,GL_BGRA=0x80E1,GL_UNSIGNED_BYTE=0x1401;
    const uint GL_VERTEX_SHADER=0x8B31,GL_FRAGMENT_SHADER=0x8B30,GL_COMPILE_STATUS=0x8B81,GL_LINK_STATUS=0x8B82;

    [StructLayout(LayoutKind.Sequential)]
    struct PFD {
        public ushort nSize,nVersion;public uint dwFlags;public byte iPixelType,iColorBits,iRedBits,iRedShift,iGreenBits,iGreenShift,iBlueBits,iBlueShift,iAlphaBits,iAlphaShift,iAccumBits,iAccumRedBits,iAccumGreenBits,iAccumBlueBits,iAccumAlphaBits,iDepthBits,iStencilBits,iAuxBuffers,iLayerType,bReserved;public uint dwLayerMask,dwVisibleMask,dwDamageMask;
    }
    [DllImport("gdi32.dll")]static extern int ChoosePixelFormat(IntPtr hdc,ref PFD pfd);
    [DllImport("gdi32.dll")]static extern bool SetPixelFormat(IntPtr hdc,int fmt,ref PFD pfd);
    [DllImport("gdi32.dll")]static extern bool SwapBuffers(IntPtr hdc);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr hwnd,IntPtr hdc);
    [DllImport("opengl32.dll")]static extern IntPtr wglCreateContext(IntPtr hdc);
    [DllImport("opengl32.dll")]static extern bool wglMakeCurrent(IntPtr hdc,IntPtr hglrc);
    [DllImport("opengl32.dll")]static extern bool wglDeleteContext(IntPtr hglrc);
    [DllImport("opengl32.dll",CharSet=CharSet.Ansi,SetLastError=true)]static extern IntPtr wglGetProcAddress(string name);
    [DllImport("opengl32.dll")]static extern void glClear(uint mask);
    [DllImport("opengl32.dll")]static extern void glClearColor(float r,float g,float b,float a);
    [DllImport("opengl32.dll")]static extern void glClearDepth(double d);
    [DllImport("opengl32.dll")]static extern void glEnable(uint cap);
    [DllImport("opengl32.dll")]static extern void glDisable(uint cap);
    [DllImport("opengl32.dll")]static extern void glDepthFunc(uint func);
    [DllImport("opengl32.dll")]static extern void glViewport(int x,int y,int w,int h);
    [DllImport("opengl32.dll")]static extern void glDrawArrays(uint mode,int first,int count);
    [DllImport("opengl32.dll")]static extern void glDrawElements(uint mode,int count,uint type,IntPtr indices);
    [DllImport("opengl32.dll")]static extern void glReadPixels(int x,int y,int w,int h,uint fmt,uint type,IntPtr data);
    [DllImport("opengl32.dll")]static extern void glReadBuffer(uint mode);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate uint PFN_CreateShader(uint type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_ShaderSource(uint shader,int count,ref IntPtr src,IntPtr length);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_CompileShader(uint shader);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_GetShaderiv(uint shader,uint pname,out int val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_GetShaderInfoLog(uint shader,int max,out int len,IntPtr buf);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate uint PFN_CreateProgram();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_AttachShader(uint prog,uint shader);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_BindAttrib(uint prog,uint index,[MarshalAs(UnmanagedType.LPStr)]string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_LinkProgram(uint prog);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_GetProgramiv(uint prog,uint pname,out int val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_GetProgramInfoLog(uint prog,int max,out int len,IntPtr buf);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_UseProgram(uint prog);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int PFN_GetUniformLocation(uint prog,[MarshalAs(UnmanagedType.LPStr)]string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_UniformMatrix4fv(int loc,int count,byte transpose,float[] value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_Uniform1f(int loc,float x);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_Uniform2f(int loc,float x,float y);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_Uniform3f(int loc,float x,float y,float z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_Uniform4f(int loc,float x,float y,float z,float w);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_GenBuffers(int n,out uint id);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_BindBuffer(uint target,uint buf);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_BufferData(uint target,IntPtr size,IntPtr data,uint usage);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_DeleteBuffers(int n,ref uint id);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_VertexAttribPointer(uint index,int size,uint type,byte normalized,int stride,IntPtr ptr);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_EnableVertexAttribArray(uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_DisableVertexAttribArray(uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_DeleteProgram(uint prog);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void PFN_DeleteShader(uint shader);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate bool PFN_SwapInterval(int interval);

    PFN_CreateShader fCreateShader;PFN_ShaderSource fShaderSource;PFN_CompileShader fCompileShader;PFN_GetShaderiv fGetShaderiv;PFN_GetShaderInfoLog fGetShaderInfoLog;
    PFN_CreateProgram fCreateProgram;PFN_AttachShader fAttachShader;PFN_BindAttrib fBindAttrib;PFN_LinkProgram fLinkProgram;PFN_GetProgramiv fGetProgramiv;PFN_GetProgramInfoLog fGetProgramInfoLog;
    PFN_UseProgram fUseProgram;PFN_GetUniformLocation fGetUniformLocation;PFN_UniformMatrix4fv fUniformMatrix4fv;PFN_Uniform1f fUniform1f;PFN_Uniform2f fUniform2f;PFN_Uniform3f fUniform3f;PFN_Uniform4f fUniform4f;
    PFN_GenBuffers fGenBuffers;PFN_BindBuffer fBindBuffer;PFN_BufferData fBufferData;PFN_DeleteBuffers fDeleteBuffers;PFN_VertexAttribPointer fVertexAttribPointer;PFN_EnableVertexAttribArray fEnableVertexAttribArray;PFN_DisableVertexAttribArray fDisableVertexAttribArray;PFN_DeleteProgram fDeleteProgram;PFN_DeleteShader fDeleteShader;

    IntPtr hdc,hglrc;
    bool ready;
    public string Failure{get;private set;}

    uint progMesh,progBg,progLine;
    int uClipMesh,uViewMesh,uLight,uSpec,uClipLine,uColor,uRes;
    uint vboPos,vboNrm,vboLod,vboLines,vboQuad;
    int vertCount,lodCount,lineVertCount;
    float radius=1f;
    bool hasScene;

    // last camera, so WM_PAINT / resize can redraw the same frame
    double ca,cb,cscale,cpanX,cpanY;
    bool hasCamera;

    public GlCanvas(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque,true);
        UpdateStyles();
        BackColor=UI.Stage;
        Cursor=Cursors.Hand;
        TabStop=true;
        DoubleBuffered=false;
        ResizeRedraw=true;
    }
    protected override CreateParams CreateParams{
        get{
            var cp=base.CreateParams;
            cp.ClassStyle|=CS_OWNDC;
            cp.Style|=WS_CLIPSIBLINGS|WS_CLIPCHILDREN;
            return cp;
        }
    }
    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){RenderCore(true,false);}

    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        try{
            InitGl();
        }catch(Exception ex){
            Failure="OpenGL 视口初始化失败："+ex.Message;
            ready=false;
        }
    }
    protected override void OnHandleDestroyed(EventArgs e){
        DestroyGl();
        base.OnHandleDestroyed(e);
    }
    protected override void Dispose(bool disposing){
        if(disposing)DestroyGl();
        base.Dispose(disposing);
    }

    T Fn<T>(string name) where T:class {
        IntPtr p=wglGetProcAddress(name);
        if(p==IntPtr.Zero)throw new EntryPointNotFoundException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(p,typeof(T));
    }
    void InitGl(){
        hdc=GetDC(Handle);
        var pfd=new PFD();
        pfd.nSize=(ushort)Marshal.SizeOf(typeof(PFD));
        pfd.nVersion=1;
        pfd.dwFlags=PFD_DRAW_TO_WINDOW|PFD_SUPPORT_OPENGL|PFD_DOUBLEBUFFER;
        pfd.iPixelType=0; // RGBA
        pfd.iColorBits=32;
        pfd.iDepthBits=24;
        pfd.iStencilBits=8;
        int fmt=ChoosePixelFormat(hdc,ref pfd);
        if(fmt==0)throw new Exception("ChoosePixelFormat 失败");
        if(!SetPixelFormat(hdc,fmt,ref pfd))throw new Exception("SetPixelFormat 失败");
        hglrc=wglCreateContext(hdc);
        if(hglrc==IntPtr.Zero)throw new Exception("wglCreateContext 失败");
        if(!wglMakeCurrent(hdc,hglrc))throw new Exception("wglMakeCurrent 失败");

        fCreateShader=Fn<PFN_CreateShader>("glCreateShader");
        fShaderSource=Fn<PFN_ShaderSource>("glShaderSource");
        fCompileShader=Fn<PFN_CompileShader>("glCompileShader");
        fGetShaderiv=Fn<PFN_GetShaderiv>("glGetShaderiv");
        fGetShaderInfoLog=Fn<PFN_GetShaderInfoLog>("glGetShaderInfoLog");
        fCreateProgram=Fn<PFN_CreateProgram>("glCreateProgram");
        fAttachShader=Fn<PFN_AttachShader>("glAttachShader");
        fBindAttrib=Fn<PFN_BindAttrib>("glBindAttribLocation");
        fLinkProgram=Fn<PFN_LinkProgram>("glLinkProgram");
        fGetProgramiv=Fn<PFN_GetProgramiv>("glGetProgramiv");
        fGetProgramInfoLog=Fn<PFN_GetProgramInfoLog>("glGetProgramInfoLog");
        fUseProgram=Fn<PFN_UseProgram>("glUseProgram");
        fGetUniformLocation=Fn<PFN_GetUniformLocation>("glGetUniformLocation");
        fUniformMatrix4fv=Fn<PFN_UniformMatrix4fv>("glUniformMatrix4fv");
        fUniform1f=Fn<PFN_Uniform1f>("glUniform1f");
        fUniform2f=Fn<PFN_Uniform2f>("glUniform2f");
        fUniform3f=Fn<PFN_Uniform3f>("glUniform3f");
        fUniform4f=Fn<PFN_Uniform4f>("glUniform4f");
        fGenBuffers=Fn<PFN_GenBuffers>("glGenBuffers");
        fBindBuffer=Fn<PFN_BindBuffer>("glBindBuffer");
        fBufferData=Fn<PFN_BufferData>("glBufferData");
        fDeleteBuffers=Fn<PFN_DeleteBuffers>("glDeleteBuffers");
        fVertexAttribPointer=Fn<PFN_VertexAttribPointer>("glVertexAttribPointer");
        fEnableVertexAttribArray=Fn<PFN_EnableVertexAttribArray>("glEnableVertexAttribArray");
        fDisableVertexAttribArray=Fn<PFN_DisableVertexAttribArray>("glDisableVertexAttribArray");
        fDeleteProgram=Fn<PFN_DeleteProgram>("glDeleteProgram");
        fDeleteShader=Fn<PFN_DeleteShader>("glDeleteShader");
        try{var swap=Fn<PFN_SwapInterval>("wglSwapIntervalEXT");swap(0);}catch{}

        progMesh=BuildProgram(MeshVS,MeshFS);
        uClipMesh=fGetUniformLocation(progMesh,"uClip");
        uViewMesh=fGetUniformLocation(progMesh,"uView");
        uLight=fGetUniformLocation(progMesh,"uLight");
        uSpec=fGetUniformLocation(progMesh,"uSpec");
        progBg=BuildProgram(BgVS,BgFS);
        uRes=fGetUniformLocation(progBg,"uRes");
        progLine=BuildProgram(LineVS,LineFS);
        uClipLine=fGetUniformLocation(progLine,"uClip");
        uColor=fGetUniformLocation(progLine,"uColor");

        // fullscreen quad in clip space for the vignette background
        float[] quad={-1,-1,0, 1,-1,0, -1,1,0, -1,1,0, 1,-1,0, 1,1,0};
        vboQuad=UploadArray(quad,6*3,GL_ARRAY_BUFFER);
        glClearColor(0.89f,0.914f,0.941f,1f);
        glDisable(GL_CULL_FACE);
        glDisable(GL_BLEND);
        ready=true;
    }
    void DestroyGl(){
        if(hglrc==IntPtr.Zero)return;
        try{
            if(hdc!=IntPtr.Zero)wglMakeCurrent(hdc,hglrc);
            DeleteScene();
            DeleteBuffer(ref vboQuad);
            wglMakeCurrent(IntPtr.Zero,IntPtr.Zero);
            wglDeleteContext(hglrc);
        }catch{}
        if(hdc!=IntPtr.Zero && IsHandleCreated)ReleaseDC(Handle,hdc);
        hglrc=IntPtr.Zero;hdc=IntPtr.Zero;ready=false;
    }
    uint BuildProgram(string vs,string fs){
        uint v=CreateShader(GL_VERTEX_SHADER,vs);
        uint f=CreateShader(GL_FRAGMENT_SHADER,fs);
        uint p=fCreateProgram();
        fAttachShader(p,v);
        fAttachShader(p,f);
        fBindAttrib(p,0,"aPos");
        fBindAttrib(p,1,"aNormal");
        fLinkProgram(p);
        int ok;fGetProgramiv(p,GL_LINK_STATUS,out ok);
        string msg="";
        int len;fGetProgramiv(p,0x8B84,out len); // GL_INFO_LOG_LENGTH
        if(len>1){
            IntPtr log=Marshal.AllocHGlobal(len);
            try{int got;fGetProgramInfoLog(p,len,out got,log);msg=Marshal.PtrToStringAnsi(log);}finally{Marshal.FreeHGlobal(log);}
        }
        if(ok==0)throw new Exception("着色器链接失败: "+msg);
        return p;
    }
    uint CreateShader(uint type,string src){
        uint sh=fCreateShader(type);
        if(sh==0)throw new Exception("glCreateShader 失败");
        IntPtr p=Marshal.StringToHGlobalAnsi(src);
        try{
            fShaderSource(sh,1,ref p,IntPtr.Zero);
            fCompileShader(sh);
        }finally{Marshal.FreeHGlobal(p);}
        int ok;fGetShaderiv(sh,GL_COMPILE_STATUS,out ok);
        if(ok==0){
            int len;fGetShaderiv(sh,0x8B84,out len);
            if(len<1)len=1;
            IntPtr log=Marshal.AllocHGlobal(len);
            string msg="";
            try{int got;fGetShaderInfoLog(sh,len,out got,log);msg=Marshal.PtrToStringAnsi(log);}finally{Marshal.FreeHGlobal(log);}
            fDeleteShader(sh);
            throw new Exception("着色器编译失败: "+msg);
        }
        return sh;
    }
    uint UploadArray(float[] data,int count,uint target){
        uint id;fGenBuffers(1,out id);
        fBindBuffer(target,id);
        var h=GCHandle.Alloc(data,GCHandleType.Pinned);
        try{fBufferData(target,new IntPtr((long)data.Length*4),h.AddrOfPinnedObject(),GL_STATIC_DRAW);}
        finally{h.Free();}
        return id;
    }
    uint UploadIndices(uint[] data,uint target){
        uint id;fGenBuffers(1,out id);
        fBindBuffer(target,id);
        var h=GCHandle.Alloc(data,GCHandleType.Pinned);
        try{fBufferData(target,new IntPtr((long)data.Length*4),h.AddrOfPinnedObject(),GL_STATIC_DRAW);}
        finally{h.Free();}
        return id;
    }
    void DeleteBuffer(ref uint id){
        if(id==0)return;
        fDeleteBuffers(1,ref id);id=0;
    }
    void DeleteScene(){
        if(!ready&&hglrc==IntPtr.Zero)return;
        try{DeleteBuffer(ref vboPos);DeleteBuffer(ref vboNrm);DeleteBuffer(ref vboLod);DeleteBuffer(ref vboLines);}catch{}
        hasScene=false;vertCount=0;lodCount=0;lineVertCount=0;
    }
    void MakeCurrent(){if(hglrc!=IntPtr.Zero)wglMakeCurrent(hdc,hglrc);}

    // Send geometry to the GPU. lod = triangle indices for the light drag LOD (may be null).
    public void SetScene(float[] positions,float[] normals,int vertexCount,uint[] lod,float sceneRadius){
        if(!ready)return;
        MakeCurrent();
        DeleteScene();
        vertCount=vertexCount;
        radius=Math.Max(1e-6f,sceneRadius);
        if(positions!=null&&positions.Length>0)vboPos=UploadArray(positions,vertexCount,GL_ARRAY_BUFFER);
        if(normals!=null&&normals.Length>=vertexCount*3)vboNrm=UploadArray(normals,vertexCount,GL_ARRAY_BUFFER);
        if(lod!=null&&lod.Length>0){vboLod=UploadIndices(lod,GL_ELEMENT_ARRAY_BUFFER);lodCount=lod.Length;}
        hasScene=true;
    }
    public void SetLines(float[] points,int count){
        if(!ready)return;
        MakeCurrent();
        DeleteBuffer(ref vboLines);
        lineVertCount=0;
        if(points!=null&&count>0){vboLines=UploadArray(points,count,GL_ARRAY_BUFFER);lineVertCount=count;}
    }
    public void ResetScene(){
        if(!ready)return;
        MakeCurrent();
        DeleteScene();
        DeleteBuffer(ref vboLines);
        hasCamera=false;
    }
    // Orbit / pan / zoom camera update. a=yaw, b=pitch, pixelsPerUnit, pan in pixels.
    public void Draw(double a,double b,double pixelsPerUnit,double panX,double panY,bool quick){
        ca=a;cb=b;cscale=pixelsPerUnit;cpanX=panX;cpanY=panY;
        hasCamera=true;
        RenderCore(true,quick);
    }
    void RenderCore(bool swap,bool quick){
        if(!ready||IsDisposed||!IsHandleCreated)return;
        MakeCurrent();
        int w=ClientSize.Width,h=ClientSize.Height;
        if(w<1||h<1)return;
        glViewport(0,0,w,h);
        glClearDepth(0.0);
        glClear(GL_COLOR_BUFFER_BIT|GL_DEPTH_BUFFER_BIT);

        // background gradient
        glDisable(GL_DEPTH_TEST);
        fUseProgram(progBg);
        fUniform2f(uRes,w,h);
        fBindBuffer(GL_ARRAY_BUFFER,vboQuad);
        fEnableVertexAttribArray(0);
        fVertexAttribPointer(0,3,GL_FLOAT,0,12,IntPtr.Zero);
        glDrawArrays(GL_TRIANGLES,0,6);

        if(hasScene&&hasCamera&&vboPos!=0){
            double co=Math.Cos(ca),si=Math.Sin(ca),ct=Math.Cos(cb),st=Math.Sin(cb);
            double kx=2.0*cscale/w,ky=2.0*cscale/h,kz=0.9/radius;
            // build matrices in column-major order
            float[] M=new float[16];
            // row0: kx*co, -kx*si, 0, 2*panX/w
            M[0]=(float)(kx*co);M[4]=(float)(-kx*si);M[8]=0;M[12]=(float)(2*cpanX/w);
            // row1: ky*st*si, ky*st*co, ky*ct, -2*panY/h
            M[1]=(float)(ky*st*si);M[5]=(float)(ky*st*co);M[9]=(float)(ky*ct);M[13]=(float)(-2*cpanY/h);
            // row2: kz*ct*si, kz*ct*co, -kz*st, 0
            M[2]=(float)(kz*ct*si);M[6]=(float)(kz*ct*co);M[10]=(float)(-kz*st);M[14]=0;
            // row3
            M[3]=0;M[7]=0;M[11]=0;M[15]=1;
            float[] V=new float[16];
            // rows: [co,-si,0,0], [st*si,st*co,ct,0], [ct*si,ct*co,-st,0], [0,0,0,1]
            V[0]=(float)co;V[4]=(float)(-si);V[8]=0;V[12]=0;
            V[1]=(float)(st*si);V[5]=(float)(st*co);V[9]=(float)ct;V[13]=0;
            V[2]=(float)(ct*si);V[6]=(float)(ct*co);V[10]=(float)(-st);V[14]=0;
            V[3]=0;V[7]=0;V[11]=0;V[15]=1;

            glEnable(GL_DEPTH_TEST);
            glDepthFunc(GL_GREATER);
            fUseProgram(progMesh);
            fUniformMatrix4fv(uClipMesh,1,0,M);
            fUniformMatrix4fv(uViewMesh,1,0,V);
            fUniform3f(uLight,-0.4208f,0.6412f,0.6412f);
            fUniform3f(uSpec,-0.2300f,0.3500f,0.9070f);
            fBindBuffer(GL_ARRAY_BUFFER,vboPos);
            fEnableVertexAttribArray(0);
            fVertexAttribPointer(0,3,GL_FLOAT,0,12,IntPtr.Zero);
            if(vboNrm!=0){
                fBindBuffer(GL_ARRAY_BUFFER,vboNrm);
                fEnableVertexAttribArray(1);
                fVertexAttribPointer(1,3,GL_FLOAT,0,12,IntPtr.Zero);
            }else fDisableVertexAttribArray(1);
            bool useLod=quick&&vboLod!=0&&lodCount>0;
            if(useLod){
                fBindBuffer(GL_ELEMENT_ARRAY_BUFFER,vboLod);
                glDrawElements(GL_TRIANGLES,lodCount,GL_UNSIGNED_INT,IntPtr.Zero);
                fBindBuffer(GL_ELEMENT_ARRAY_BUFFER,0);
            }else{
                glDrawArrays(GL_TRIANGLES,0,vertCount);
            }

            if(vboLines!=0&&lineVertCount>0){
                glDisable(GL_DEPTH_TEST);
                fUseProgram(progLine);
                fUniformMatrix4fv(uClipLine,1,0,M);
                fUniform4f(uColor,255f/255f,87f/255f,62f/255f,1f);
                fBindBuffer(GL_ARRAY_BUFFER,vboLines);
                fEnableVertexAttribArray(0);
                fVertexAttribPointer(0,3,GL_FLOAT,0,12,IntPtr.Zero);
                glDrawArrays(GL_LINES,0,lineVertCount);
            }
        }
        if(swap)SwapBuffers(hdc);
    }
    // Read back the current view as a bitmap (used for the history thumbnail).
    public Bitmap Snapshot(){
        if(!ready||IsDisposed||!IsHandleCreated)return null;
        MakeCurrent();
        int w=ClientSize.Width,h=ClientSize.Height;
        if(w<1||h<1)return null;
        RenderCore(false,false);
        byte[] buf=new byte[w*h*4];
        var hnd=GCHandle.Alloc(buf,GCHandleType.Pinned);
        try{
            glReadBuffer(GL_BACK);
            glReadPixels(0,0,w,h,GL_BGRA,GL_UNSIGNED_BYTE,hnd.AddrOfPinnedObject());
        }finally{hnd.Free();}
        SwapBuffers(hdc);
        var bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try{
            int stride=w*4;
            for(int y=0;y<h;y++)
                Marshal.Copy(buf,(h-1-y)*stride,new IntPtr(data.Scan0.ToInt64()+(long)y*data.Stride),stride);
        }finally{bmp.UnlockBits(data);}
        return bmp;
    }

    const string MeshVS=@"
attribute vec3 aPos;
attribute vec3 aNormal;
uniform mat4 uClip;
uniform mat4 uView;
varying vec3 vNormal;
void main(){
    vNormal = (uView * vec4(aNormal, 0.0)).xyz;
    gl_Position = uClip * vec4(aPos, 1.0);
}";
    const string MeshFS=@"
#version 120
varying vec3 vNormal;
uniform vec3 uLight;
uniform vec3 uSpec;
void main(){
    // Use the STL face normal instead of screen-space derivatives. Derivatives
    // break down when a triangle is sub-pixel (dense meshes), turning shading
    // into noise; interpolated normals are resolution independent.
    vec3 n = normalize(vNormal);
    if(n.z < 0.0) n = -n;
    float light = max(0.0, dot(n, uLight));
    float spec = pow(max(0.0, dot(n, uSpec)), 26.0);
    float value = 0.23 + 0.65 * light + 0.2 * (1.0 - abs(n.z));
    // 当前查看的物件按选中态绘制：蓝色 #0C88E0，高光偏白蓝，与切片软件一致。
    vec3 base = vec3(12.0, 136.0, 224.0);
    vec3 sheen = vec3(96.0, 116.0, 140.0);
    vec3 c = (base * value + sheen * spec) / 255.0;
    gl_FragColor = vec4(clamp(c, 0.0, 1.0), 1.0);
}";
    const string BgVS=@"
attribute vec3 aPos;
void main(){ gl_Position = vec4(aPos.xy, 0.0, 1.0); }";
    const string BgFS=@"
#version 120
uniform vec2 uRes;
void main(){
    vec2 q = gl_FragCoord.xy / uRes;
    float t = 1.0 - 2.0 * q.y;
    float x = 2.0 * q.x - 1.0;
    float r = 1.0 - x * x;
    float k = 1.0 - t * t;
    float inten = 8.0 * k * k * r * r;
    vec3 base = vec3(227.0, 233.0, 240.0) / 255.0;
    gl_FragColor = vec4(base + vec3(inten / 255.0), 1.0);
}";
    const string LineVS=@"
attribute vec3 aPos;
uniform mat4 uClip;
void main(){ gl_Position = uClip * vec4(aPos, 1.0); }";
    const string LineFS=@"
#version 120
uniform vec4 uColor;
void main(){ gl_FragColor = uColor; }";
}
