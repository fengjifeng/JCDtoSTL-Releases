using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Viewer : Form {
    public Viewer(string title,Item model,byte[] mesh,Inspection check){
        Text="STL 预览    /    "+title+"    |    "+Brand.Credit;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(1020,720);MinimumSize=new Size(730,490);
        BackColor=MainForm.Pale;
        var pane=new MeshPane(false){Dock=DockStyle.Fill};
        Controls.Add(pane);
        Shown+=delegate{pane.ShowMesh(model,mesh,check);};
        L10n.Watch(this);
    }
}

internal sealed class MeshPane : UserControl {
    const AnchorStyles TopWide=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right,BottomWide=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
    const int LodFaces=700000;
    GlCanvas view;
    Label empty,info;
    Button[] angles;
    Button expand;
    CheckBox edges;
    ToolTip edgeHint;
    Item model;
    byte[] mesh;
    Inspection check;
    double yaw,pitch,zoom,dx,dy;
    sealed class Frame {public double A,B,Width,Height;}
    Frame framing;
    int epoch;
    Point start;
    bool uploaded,first,interacting;
    readonly System.Windows.Forms.Timer idle=new System.Windows.Forms.Timer{Interval=200};
    public event Action<Item> Rendered;
    public event Action<string> Error;
    // Current rendered frame; used to snapshot a thumbnail after a completed preview.
    public Image CurrentFrame{get{return view==null?null:view.Snapshot();}}
    static Color Dark=UI.Stage;
    public MeshPane(bool embedded){
        Size=new Size(820,600);BackColor=UI.Stage;
        string[] labels={"正视","俯视","侧视","重置"};
        angles=new Button[4];
        var group=MainForm.Put(this,new Panel{BackColor=UI.Stage},18,16,242,36);
        group.Paint+=(s,e)=>{e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;UI.Round(e.Graphics,UI.Slate,0,0,241,35,10);};
        for(int i=0;i<4;i++){
            int k=i;
            var b=MainForm.Put(group,new ActionButton{Text=labels[i],Style=Kind.Segment,Font=UI.Detail},4+i*59,4,56,28);
            b.Click+=delegate{Angle(k);};angles[i]=b;
        }
        edges=MainForm.Put(this,new Toggle{Text="标出异常边",ForeColor=UI.Frost,Font=UI.Detail},281,17,124,34);
        edgeHint=new ToolTip{AutoPopDelay=12000,InitialDelay=300};
        edgeHint.SetToolTip(edges,"把网格中的异常边（共享边错误、零面积面）用红线穿透显示，方便检查布尔结果质量。只有检测到异常边的模型才可勾选；当前原件没有异常边，所以是灰的。");
        edges.CheckedChanged+=delegate{
            if(uploaded&&mesh!=null&&check!=null){
                double[] c={ (model.Min[0]+model.Max[0])*.5,(model.Min[1]+model.Max[1])*.5,(model.Min[2]+model.Max[2])*.5 };
                var pts=edges.Checked?BuildLines(mesh,check.Marks,c):null;
                view.SetLines(pts,pts==null?0:pts.Length/3);
            }
            Draw();
        };
        expand=MainForm.Btn(this,"放大查看",695,16,107,delegate{
            if(model!=null)using(var win=new Viewer(model.Relative,model,mesh,check)){win.WindowState=FormWindowState.Maximized;win.ShowDialog(FindForm());}
        },false,AnchorStyles.Top|AnchorStyles.Right);expand.Height=36;expand.Font=UI.Detail;expand.Visible=embedded;
        ((ActionButton)expand).Style=Kind.Dark;((ActionButton)expand).Symbol="full";
        view=MainForm.Put(this,new GlCanvas(),0,55,820,499,TopWide|AnchorStyles.Bottom);
        empty=MainForm.Put(this,new Welcome{ForeColor=UI.Frost,Font=new Font("Microsoft YaHei UI",11),TextAlign=ContentAlignment.MiddleCenter,BackColor=Dark,Cursor=Cursors.Default},0,55,820,499,TopWide|AnchorStyles.Bottom);
        empty.BringToFront();
        info=MainForm.Caption(this,"",5,554,810,44,UI.Frost,MainForm.Small,BottomWide);
        info.TextAlign=ContentAlignment.MiddleCenter;
        idle.Tick+=delegate{
            idle.Stop();if(!interacting)return;interacting=false;Draw();
        };
        view.MouseDown+=(s,e)=>{view.Focus();start=e.Location;BeginInteraction();};
        view.MouseMove+=(s,e)=>{
            if(mesh==null)return;
            if(e.Button==MouseButtons.Left){yaw+=(e.X-start.X)*.012;pitch+=(e.Y-start.Y)*.012;MarkAngle(-1);}
            else if(e.Button==MouseButtons.Right){dx+=e.X-start.X;dy+=e.Y-start.Y;}
            else return;
            start=e.Location;BeginInteraction();Draw();
        };
        view.MouseWheel+=(s,e)=>ScaleAt(e.X,e.Y,e.Delta);
        view.MouseDoubleClick+=delegate{Angle(3);};
        view.Resize+=delegate{Draw();};
        Clear("导入 JCD 后，将在这里显示最终 STL 网格。");
    }
    void BeginInteraction(){idle.Stop();interacting=true;idle.Start();}
    public void RefreshLanguage(){if(mesh!=null)Draw();Invalidate(true);}
    void ScaleAt(int x,int y,int delta){
        if(mesh==null)return;
        double next=Math.Max(.1,Math.Min(50,zoom*Math.Pow(1.18,delta/120.0)));
        dx+=(x-view.Width*.5-dx)*(1-next/zoom);
        dy+=(y-view.Height*.5-dy)*(1-next/zoom);
        zoom=next;BeginInteraction();Draw();
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            idle.Stop();idle.Dispose();
            Interlocked.Increment(ref epoch);mesh=null;model=null;
            if(view!=null){view.ResetScene();}
        }
        base.Dispose(disposing);
    }
    public void Clear(string message){
        idle.Stop();interacting=false;
        Interlocked.Increment(ref epoch);
        model=null;mesh=null;check=null;first=false;uploaded=false;
        if(view!=null)view.ResetScene();
        empty.Text=message;empty.Visible=true;empty.BringToFront();
        edges.Checked=false;edges.Enabled=false;expand.Enabled=false;
        foreach(var b in angles)b.Enabled=false;
        MarkAngle(-1);info.Text="左键旋转     ·     右键平移     ·     滚轮缩放     ·     双击重置";
    }
    public void ShowMesh(Item item,byte[] data,Inspection audit,bool sameView=false){
        bool highlight=sameView&&edges.Checked;
        Clear("正在绘制完整网格…");
        edges.Enabled=audit.Marks.Length>0;
        edges.Checked=highlight && edges.Enabled;
        model=item;mesh=data;check=audit;first=true;
        foreach(var b in angles)b.Enabled=true;
        if(!view.IsHandleCreated){var h=view.Handle;}
        int id=epoch;
        double[] center={ (item.Min[0]+item.Max[0])*.5,(item.Min[1]+item.Max[1])*.5,(item.Min[2]+item.Max[2])*.5 };
        Task.Run(delegate{
            float[] pos,nrm;uint[] lod;float radius;
            BuildGeometry(data,center,out pos,out nrm,out lod,out radius);
            if(id!=epoch)return;
            try{
                BeginInvoke((Action)delegate{
                    if(id!=epoch||IsDisposed||!IsHandleCreated)return;
                    uploaded=true;
                    view.SetScene(pos,nrm,pos.Length/3,lod,radius);
                    view.SetLines(highlight?BuildLines(data,audit.Marks,center):null,highlight?audit.Marks.Length*2:0);
                    empty.Visible=false;
                    if(sameView&&framing!=null)Draw();else Angle(3);
                });
            }catch{}
        });
    }
    void MarkAngle(int selected){
        for(int i=0;i<angles.Length;i++){
            ((ActionButton)angles[i]).Active=i==selected;angles[i].Invalidate();
        }
    }
    void Angle(int choice){
        if(mesh==null)return;
        idle.Stop();interacting=false;
        yaw=choice==2?Math.PI/2:choice==3?-.45:0;
        pitch=choice==1?Math.PI/2:choice==3?.43:0;
        framing=new Frame{A=yaw,B=pitch};
        zoom=1;dx=dy=0;MarkAngle(choice<3?choice:-1);view.Focus();Draw();
    }
    void EnsureFit(){
        if(framing==null)framing=new Frame{A=yaw,B=pitch};
        if(framing.Width!=0)return;
        int faces=(mesh.Length-84)/50;
        double ca=Math.Cos(framing.A),sa=Math.Sin(framing.A),cb=Math.Cos(framing.B),sb=Math.Sin(framing.B);
        double hw=1e-10,hh=1e-10;
        double cx=(model.Min[0]+model.Max[0])*.5,cy=(model.Min[1]+model.Max[1])*.5,cz=(model.Min[2]+model.Max[2])*.5;
        int scan=Math.Max(1,faces/60000);
        for(int fi=0;fi<faces;fi+=scan){
            int off=84+fi*50;
            for(int pos=off+12;pos<off+48;pos+=12){
                double x=BitConverter.ToSingle(mesh,pos)-cx,y=BitConverter.ToSingle(mesh,pos+4)-cy,t=BitConverter.ToSingle(mesh,pos+8)-cz;
                hw=Math.Max(hw,Math.Abs(ca*x-sa*y));
                hh=Math.Max(hh,Math.Abs(cb*t+sb*(sa*x+ca*y)));
            }
        }
        framing.Width=2*hw;framing.Height=2*hh;
    }
    void Draw(){
        if(mesh==null||IsDisposed)return;
        if(view.Failure!=null){empty.Text=view.Failure;empty.Visible=true;empty.BringToFront();return;}
        if(!uploaded)return;
        try{
            EnsureFit();
            int w=view.Width,h=view.Height;
            if(w<1||h<1)return;
            double scale=.86*Math.Min(w/framing.Width,h/framing.Height)*zoom;
            view.Draw(yaw,pitch,scale,dx,dy,interacting);
            empty.Visible=false;expand.Enabled=true;
            info.Text=string.Format(L10n.T("三角面  {0:N0}      尺寸 XYZ  {1}      缩放  {2:P0}"),model.Faces,model.Size,zoom);
            if(first){first=false;if(Rendered!=null)Rendered(model);}
        }catch(Exception ex){if(!IsDisposed){Clear("无法绘制网格。"+ex.Message);if(Error!=null)Error(ex.Message);}}
    }
    // Convert the binary STL into GPU-ready positions (centred) plus a decimated
    // drag-level index set, so orbiting never touches managed memory again.
    static void BuildGeometry(byte[] mesh,double[] center,out float[] positions,out float[] normals,out uint[] lod,out float radius){
        int faces=(mesh.Length-84)/50;
        positions=new float[faces*9];
        normals=new float[faces*9];
        double rr=0;
        for(int fi=0;fi<faces;fi++){
            int off=96+fi*50,o=fi*9;
            int rec=84+fi*50;
            // binary STL record: 12-byte face normal, then 3 vertices (12 bytes each).
            float nx=BitConverter.ToSingle(mesh,rec);
            float ny=BitConverter.ToSingle(mesh,rec+4);
            float nz=BitConverter.ToSingle(mesh,rec+8);
            // Reuse the face normal for all 3 vertices (flat shading, stable at any zoom).
            int baseOff=rec+12;
            for(int j=0;j<3;j++){
                double x=BitConverter.ToSingle(mesh,baseOff+j*12)-center[0];
                double y=BitConverter.ToSingle(mesh,baseOff+j*12+4)-center[1];
                double z=BitConverter.ToSingle(mesh,baseOff+j*12+8)-center[2];
                positions[o+j*3]=(float)x;positions[o+j*3+1]=(float)y;positions[o+j*3+2]=(float)z;
                normals[o+j*3]=nx;normals[o+j*3+1]=ny;normals[o+j*3+2]=nz;
                double d=x*x+y*y+z*z;if(d>rr)rr=d;
            }
        }
        radius=(float)Math.Sqrt(rr);
        if(faces>LodFaces){
            int stride=(int)Math.Ceiling(faces/(double)LodFaces);
            int n=(faces+stride-1)/stride;
            lod=new uint[n*3];
            for(int k=0,fi=0;k<n;k++,fi+=stride){
                lod[k*3]=(uint)(fi*3);lod[k*3+1]=(uint)(fi*3+1);lod[k*3+2]=(uint)(fi*3+2);
            }
        }else lod=null;
    }
    static float[] BuildLines(byte[] mesh,int[] marks,double[] center){
        if(marks==null||marks.Length==0)return null;
        var pts=new float[marks.Length*3];
        for(int i=0;i<marks.Length;i++){
            int pos=marks[i];
            pts[i*3]=(float)(BitConverter.ToSingle(mesh,pos)-center[0]);
            pts[i*3+1]=(float)(BitConverter.ToSingle(mesh,pos+4)-center[1]);
            pts[i*3+2]=(float)(BitConverter.ToSingle(mesh,pos+8)-center[2]);
        }
        return pts;
    }
}
