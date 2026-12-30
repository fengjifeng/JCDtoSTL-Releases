using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// One tile in the "recent conversions" wall.
internal sealed class ThumbTile : Control {
    Image img;
    string label="";
    History.Shot shot;
    public History.Shot Shot{get{return shot;}}
    public ThumbTile(){
        DoubleBuffered=true;Cursor=Cursors.Hand;BackColor=UI.Stage;
        SetStyle(ControlStyles.Selectable,false);
    }
    public void Set(History.Shot s){
        if(img!=null){img.Dispose();img=null;}
        shot=s;label=s==null?"":s.Name;
        img=s==null?null:History.LoadImage(s);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(UI.Stage);g.SmoothingMode=SmoothingMode.AntiAlias;
        UI.Round(g,UI.Fill,0,0,Width-1,Height-1,8);
        var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter;
        int imageH=Height-20;
        if(img!=null){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            double r=Math.Min((double)(Width-8)/img.Width,(double)(imageH-6)/img.Height);
            int w=Math.Max(1,(int)(img.Width*r)),h=Math.Max(1,(int)(img.Height*r));
            g.DrawImage(img,new Rectangle((Width-w)/2,3+(imageH-6-h)/2,w,h));
        }else{
            TextRenderer.DrawText(g,"—",UI.Detail,new Rectangle(0,0,Width,imageH),Color.FromArgb(96,99,110),flags);
        }
        TextRenderer.DrawText(g,label,UI.Detail,new Rectangle(3,Height-19,Width-6,17),UI.Frost,flags);
    }
    protected override void Dispose(bool disposing){
        if(disposing&&img!=null){img.Dispose();img=null;}
        base.Dispose(disposing);
    }
}

// Click a tile to inspect the full thumbnail plus its source path.
internal sealed class ShotViewer : Form {
    public ShotViewer(History.Shot s){
        Text="最近转换    /    "+s.Name+"    |    "+Brand.Credit;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(760,600);MinimumSize=new Size(420,360);
        BackColor=MainForm.Pale;
        var pic=MainForm.Put(this,new PictureBox{BackColor=UI.Stage,SizeMode=PictureBoxSizeMode.Zoom,
            Image=History.LoadImage(s)},16,14,728,500,AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom);
        var info=MainForm.Caption(this,
            s.Time+"      "+(s.Faces.Length==0?"":s.Faces+" 面      ")+s.Source,
            16,522,728,60,UI.Ink,UI.Detail,AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right);
        info.TextAlign=ContentAlignment.TopLeft;
        FormClosed+=delegate{if(pic.Image!=null){pic.Image.Dispose();pic.Image=null;}};
    }
}
