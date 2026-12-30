using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

internal static class UI {
    public static Color Ink=Color.FromArgb(37,44,49),Secondary=Color.FromArgb(101,111,120),Blue=Color.FromArgb(239,119,43),
        Mist=Color.FromArgb(237,241,245),Fill=Color.FromArgb(229,234,240),Track=Color.FromArgb(204,212,221),
        Line=Color.FromArgb(218,224,231),Tint=Color.FromArgb(255,237,223),Stage=Color.FromArgb(227,233,240),
        Slate=Color.FromArgb(248,250,252),Frost=Color.FromArgb(90,103,116);
    public static readonly Font Heading=new Font("Microsoft YaHei UI",11,FontStyle.Bold),Detail=new Font("Microsoft YaHei UI",9),
        Name=new Font("Microsoft YaHei UI",9.5f),Type=new Font("Segoe UI",8,FontStyle.Bold);
    public static void Round(Graphics g,Color color,float x,float y,float w,float h,float r){
        if(w<1||h<1)return;
        float d=Math.Min(Math.Min(w,h),2*r);
        using(var p=new GraphicsPath())using(var b=new SolidBrush(color)){
            p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();g.FillPath(b,p);
        }
    }
    public static void Glyph(Graphics g,string name,Color c,int x,int y){
        var state=g.Save();g.TranslateTransform(x,y);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var p=new Pen(c,1.6f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
            switch(name){
                case "add":g.DrawLine(p,8,2,8,14);g.DrawLine(p,2,8,14,8);break;
                case "folder":g.DrawPolygon(p,new[]{new Point(1,3),new Point(6,3),new Point(8,5),new Point(16,5),new Point(16,14),new Point(1,14)});g.DrawLine(p,1,7,16,7);break;
                case "share":g.DrawLines(p,new[]{new Point(1,7),new Point(1,15),new Point(15,15),new Point(15,7)});g.DrawLine(p,8,10,8,1);g.DrawLine(p,8,1,4,5);g.DrawLine(p,8,1,12,5);break;
                case "full":g.DrawLine(p,1,15,6,10);g.DrawLine(p,1,10,1,15);g.DrawLine(p,1,15,6,15);g.DrawLine(p,15,1,10,6);g.DrawLine(p,10,1,15,1);g.DrawLine(p,15,1,15,6);break;
                case "list":for(int j=3;j<16;j+=5){g.DrawLine(p,6,j,16,j);g.DrawLine(p,1,j,2,j);}break;
                case "csg":g.DrawEllipse(p,0,1,11,11);g.DrawEllipse(p,5,5,11,11);break;
                case "mesh":g.DrawPolygon(p,new[]{new Point(1,5),new Point(8,1),new Point(15,5),new Point(15,13),new Point(8,17),new Point(1,13)});g.DrawLine(p,1,5,8,9);g.DrawLine(p,8,9,15,5);g.DrawLine(p,8,9,8,17);g.DrawLine(p,1,5,8,17);g.DrawLine(p,15,5,8,17);break;
                case "check":g.DrawEllipse(p,0,0,16,16);g.DrawLine(p,4,8,7,11);g.DrawLine(p,7,11,12,5);break;
                case "info":g.DrawEllipse(p,0,0,16,16);g.DrawLine(p,8,7,8,12);g.DrawLine(p,8,4,8,4.4f);break;
            }
        }
        g.Restore(state);
    }
    public static Label Section(Control c,string symbol,string text,int y){
        c.Paint+=(s,e)=>Glyph(e.Graphics,symbol,Blue,20,y+7);
        return MainForm.Caption(c,text,46,y,115,32,Ink,Heading);
    }
    public static void Rule(Control c,int x,int y,int width,AnchorStyles a=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right){
        MainForm.Put(c,new Panel{BackColor=Line},x,y,width,1,a);
    }
    public static void PaintRow(object sender,DataGridViewCellPaintingEventArgs e){
        if(e.RowIndex<0||e.ColumnIndex!=0)return;
        var grid=(DataGridView)sender;var row=grid.Rows[e.RowIndex];
        var g=e.Graphics;var state=g.Save();var b=e.CellBounds;
        g.SetClip(b,CombineMode.Intersect);g.SmoothingMode=SmoothingMode.AntiAlias;
        g.FillRectangle(SystemBrushes.Window,b);
        using(var fill=new SolidBrush(Mist))g.FillRectangle(fill,b);
        bool active=(e.State&DataGridViewElementStates.Selected)!=0;
        if(active)Round(g,Tint,b.X,b.Y+2,b.Width-1,b.Height-4,11);
        string name=Path.GetFileName(Convert.ToString(e.Value));
        bool stl=name.EndsWith(".stl",StringComparison.OrdinalIgnoreCase);
        int x=b.X+10,y=b.Y+12;
        var accent=Blue;
        Round(g,active?Color.White:Tint,x,y,36,36,9);
        TextRenderer.DrawText(g,stl?"STL":"JCD",Type,new Rectangle(x,y,36,36),accent,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g,name,Name,new Rectangle(x+46,y-2,b.Width-65,21),Ink,flags);
        var cell=row.Cells[1];
        TextRenderer.DrawText(g,L10n.T(Convert.ToString(cell.Value)),Detail,new Rectangle(x+46,y+19,b.Width-65,19),cell.Style.ForeColor.IsEmpty?Secondary:cell.Style.ForeColor,flags);
        g.Restore(state);e.Handled=true;
    }
}
internal enum Kind {Soft,Primary,Link,Tint,Dark,Segment}
internal sealed class ActionButton:Button {
    public Kind Style;
    public bool Active;
    public string Symbol;
    bool hover,pressed;
    public ActionButton(){
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;DoubleBuffered=true;UseVisualStyleBackColor=false;
        MouseEnter+=delegate{hover=true;Invalidate();};MouseLeave+=delegate{hover=pressed=false;Invalidate();};
        MouseDown+=delegate{pressed=true;Invalidate();};MouseUp+=delegate{pressed=false;Invalidate();};
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var baseColor=Style==Kind.Segment?UI.Slate:Parent.BackColor;g.Clear(baseColor);
        bool dark=false;
        var bg=Style==Kind.Primary?UI.Blue:Style==Kind.Link?baseColor:Style==Kind.Tint?UI.Tint:Style==Kind.Dark?UI.Slate:Style==Kind.Segment?(Active?UI.Tint:baseColor):UI.Fill;
        var fg=Style==Kind.Primary?Color.White:Style==Kind.Tint||Style==Kind.Link||Style==Kind.Segment&&Active?UI.Blue:UI.Ink;
        if(!Enabled){
            fg=dark?Color.FromArgb(164,167,178):Color.FromArgb(122,126,137);
            if(Style==Kind.Primary){bg=Color.FromArgb(247,215,192);fg=Color.FromArgb(148,113,89);}
            if(Style==Kind.Tint||Style==Kind.Soft)bg=Color.FromArgb(240,241,245);
        }
        else if(hover||pressed)bg=dark&&!Active?ControlPaint.Light(bg,.12f):ControlPaint.Dark(bg,pressed?.15f:.04f);
        UI.Round(g,bg,0,0,Width-1,Height-1,Style==Kind.Segment?7:9);
        int extra=Symbol==null?0:23;
        if(extra!=0)UI.Glyph(g,Symbol,fg,Math.Max(5,(Width-TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width-extra)/2),Height/2-9);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(extra,0,Width-extra,Height-1),fg,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-9,Height-9),fg,bg);
    }
}
internal sealed class Rail:Panel{
    public Color Fill=UI.Fill;
    public Rail(){DoubleBuffered=true;ResizeRedraw=true;}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        UI.Round(e.Graphics,Fill,0,0,Width-1,Height-1,10);base.OnPaint(e);
    }
}
internal sealed class Toggle:CheckBox{
    public Toggle(){Cursor=Cursors.Hand;DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        bool dark=false;
        var c=Enabled?ForeColor:(dark?Color.FromArgb(168,171,181):Color.FromArgb(126,130,141));
        int y=(Height-20)/2;
        int x=dark?0:Width-36;
        UI.Round(g,Checked&&Enabled?UI.Blue:dark?Color.FromArgb(84,87,96):UI.Track,x,y,35,20,10);
        g.FillEllipse(Brushes.White,x+(Checked?17:2),y+2,16,16);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(dark?44:0,0,Width-42,Height),c,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        if(ShowFocusCues&&Focused)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}
internal sealed class Ratio:Control {
    public NumericUpDown Field;
    public Ratio(){DoubleBuffered=true;Cursor=Cursors.Hand;TabStop=false;AccessibleName="保留比例";}
    protected override void OnPaint(PaintEventArgs e){
        if(Field==null)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int x=10+(Width-20)*((int)Field.Value-1)/98,y=Height/2;
        UI.Round(g,UI.Track,8,y-2,Width-16,5,3);
        UI.Round(g,Enabled?UI.Blue:UI.Track,8,y-2,x-8,5,3);
        g.FillEllipse(Brushes.White,x-9,y-9,18,18);
        using(var pen=new Pen(UI.Track,1.3f))g.DrawEllipse(pen,x-9,y-9,18,18);
    }
    void MoveThumb(MouseEventArgs e){
        if(e.Button==MouseButtons.Left&&Field!=null)Field.Value=Math.Max(1,Math.Min(99,1+(int)Math.Round((e.X-10)*98.0/(Width-20))));
    }
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);MoveThumb(e);}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);MoveThumb(e);}
}


internal sealed class Welcome:Label{
    static readonly Font Display=new Font("Microsoft YaHei UI",16,FontStyle.Bold);
    public Welcome(){DoubleBuffered=true;ResizeRedraw=true;}
    protected override void OnPaint(PaintEventArgs e){
        if(!Text.StartsWith("拖入")&&!Text.StartsWith("Drop")){base.OnPaint(e);return;}
        var g=e.Graphics;g.Clear(UI.Stage);
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int x=Width/2,y=Height/2-42;
        g.TranslateTransform(x,y);
        using(var path=new GraphicsPath()){
            using(var border=new Pen(UI.Track,1.2f){DashStyle=DashStyle.Dash})
                g.DrawRectangle(border,-Math.Min(260,Width/2-24),-105,Math.Min(520,Width-48),260);
        }
        Point[] hull={new Point(-62,-11),new Point(-36,-40),new Point(36,-40),new Point(62,-11),new Point(0,51)};
        using(var gold=new LinearGradientBrush(new Point(-55,-40),new Point(38,41),UI.Blue,Color.FromArgb(194,83,24)))
        using(var pen=new Pen(gold,1.9f){LineJoin=LineJoin.Round}){
            using(var light=new SolidBrush(Color.FromArgb(28,239,119,43))){
                g.FillPolygon(light,new[]{hull[0],hull[1],new Point(-26,-11)});
                g.FillPolygon(light,new[]{hull[3],hull[4],new Point(26,-11)});
                g.FillPolygon(light,new[]{new Point(-26,-11),new Point(0,-40),new Point(26,-11)});
            }
            g.DrawPolygon(pen,hull);g.DrawLine(pen,hull[0],hull[3]);
            g.DrawLines(pen,new[]{hull[1],new Point(-26,-11),hull[4],new Point(26,-11),hull[2]});
            g.DrawLines(pen,new[]{new Point(-26,-11),new Point(0,-40),new Point(26,-11)});
        }
        g.Restore(state);
        var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(g,Text,Display,new Rectangle(0,y+68,Width,40),UI.Ink,flags);
        TextRenderer.DrawText(g,L10n.T("从左侧添加模型，或将文件拖到这里"),MainForm.Small,new Rectangle(0,y+111,Width,26),UI.Secondary,flags);
    }
}


