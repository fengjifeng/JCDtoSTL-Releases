using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class MainForm : Form {
    internal static Color Navy=UI.Ink,Teal=UI.Blue,Muted=UI.Secondary,Pale=UI.Mist;
    static readonly Font Body=new Font("Microsoft YaHei UI",10),Bold=new Font("Microsoft YaHei UI",10,FontStyle.Bold);
    const AnchorStyles Wide=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top,RightTop=AnchorStyles.Top|AnchorStyles.Right;
    internal static T Put<T>(Control parent,T c,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Top|AnchorStyles.Left) where T:Control{
        c.SetBounds(x,y,w,h);c.Anchor=anchor;parent.Controls.Add(c);return c;
    }
    internal static Label Caption(Control parent,string text,int x,int y,int w,int h,Color color,Font font=null,AnchorStyles anchor=AnchorStyles.Top|AnchorStyles.Left){
        return Put(parent,new Label{Text=text,Font=font??Body,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false},x,y,w,h,anchor);
    }
    internal static Button Btn(Control p,string label,int x,int y,int w,EventHandler onClick,bool accent=false,AnchorStyles anchor=AnchorStyles.Top|AnchorStyles.Left){
        var btn=Put(p,new ActionButton{Text=label,Style=accent?Kind.Primary:Kind.Soft,Font=accent?Bold:Body},x,y,w,36,anchor);
        btn.Click+=onClick;
        return btn;
    }
    internal static readonly Font Small=new Font("Microsoft YaHei UI",9.5f);
    static Color Amber=Color.FromArgb(157,79,13);
    const AnchorStyles AnchorBottom=AnchorStyles.Bottom|AnchorStyles.Left,BottomRight=AnchorStyles.Bottom|AnchorStyles.Right;
    Batch batch;
    readonly Dictionary<Item,Review> cache=new Dictionary<Item,Review>();
    readonly System.Windows.Forms.Timer debounce=new System.Windows.Forms.Timer{Interval=160};
    readonly ToolTip hints=new ToolTip{AutoPopDelay=20000,InitialDelay=350};
    string scratch;
    DataGridView grid;
    MeshPane pane;
    TextBox folder;
    CheckBox verify;
    Label autoDescription,engineStatus,enginePath;
    Label summary,title,badge,edgeInfo,status,empty,weights;
    Button changeFolder,save,send,refresh,clear,addFiles,addFolder,program,reduce,restore,clearCache,clearExported,clearWall;
    ComboBox language;
    Panel wall,mid,leftPanel,inspectorPanel,topPanel;
    EncrustEmbed embed;
    Rectangle midBounds;
    Size workbenchClient;
    bool workbenchLayoutEntered;
    readonly List<ThumbTile> tiles=new List<ThumbTile>();
    NumericUpDown retention;
    CancellationTokenSource active;
    bool writing,closing,changing,pending,started,bypassCache;
    Item showing;
    Review current;
    string engine;
    Item Selected {
        get{
            int i=grid.CurrentRow==null?-1:grid.CurrentRow.Index;
            return i<0||i>=batch.Items.Count?null:batch.Items[i];
        }
    }
    List<Item> PickedItems(){
        var rows=new SortedSet<int>();
        foreach(DataGridViewRow row in grid.SelectedRows)if(row.Index>=0)rows.Add(row.Index);
        foreach(DataGridViewCell cell in grid.SelectedCells)if(cell.RowIndex>=0)rows.Add(cell.RowIndex);
        var picked=new List<Item>();
        foreach(int row in rows)if(row<batch.Items.Count)picked.Add(batch.Items[row]);
        return picked;
    }
    public MainForm(Batch b){
        batch=b;engine=b.Exe;
        Text="JCD → STL  /  Encrust  |    "+Brand.Credit;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font=Body;BackColor=Pale;ForeColor=Navy;StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(1360,824);MinimumSize=new Size(1100,700);
        AutoScaleMode=AutoScaleMode.None;
        var top=topPanel=Put(this,new Panel{BackColor=UI.Mist},0,0,1360,76,Wide);
        var logo=Put(top,new PictureBox{Image=Brand.Logo(),SizeMode=PictureBoxSizeMode.Zoom},16,17,38,38);
        logo.Disposed+=delegate{if(logo.Image!=null)logo.Image.Dispose();};
        Caption(top,"JCD → STL",66,13,105,30,Navy,new Font("Segoe UI",14,FontStyle.Bold));
        Caption(top,"v"+OnlineUpdate.Current.ToString(),172,16,64,28,Muted,new Font("Segoe UI",9,FontStyle.Bold));
        Caption(top,"ENCRUST WORKFLOW",67,43,150,18,Muted,new Font("Segoe UI",8));
        title=Caption(top,"模型预览",235,9,400,34,Navy,new Font(Body.FontFamily,11,FontStyle.Bold),Wide);
        title.TextAlign=ContentAlignment.MiddleCenter;
        badge=Caption(top,"",235,41,400,23,Teal,Small,Wide);badge.TextAlign=ContentAlignment.MiddleCenter;
        var feedback=Btn(top,"提交 Bug",638,18,100,delegate{
            using(var dialog=new BugLogDialog(engine))dialog.ShowDialog(this);
        },false,RightTop);
        feedback.Height=40;feedback.Font=Small;((ActionButton)feedback).Style=Kind.Link;
        var update=Btn(top,"检查更新",706,18,126,delegate{
            using(var dialog=new UpdateDialog(()=>active==null&&!writing&&!closing&&!embed.Active)){
                if(dialog.ShowDialog(this)!=DialogResult.OK||dialog.Helper==null)return;
                if(active!=null||writing||closing||embed.Active){Say("正在处理中，请稍后再试。");return;}
                try{OnlineUpdate.Begin(dialog.Helper);Close();}
                catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
            }
        },false,RightTop);
        update.Height=40;update.Font=Small;((ActionButton)update).Style=Kind.Link;
        update.SetBounds(740,18,116,40);
        Shown+=async delegate{
            try{
                var info=await Task.Run(()=>OnlineUpdate.Check());
                if(closing||IsDisposed||info.Version<=OnlineUpdate.Current)return;
                update.Text="有新版本";((ActionButton)update).Style=Kind.Tint;update.Invalidate();
                if(!CanUpgradeNow()||OnlineUpdate.FailedBefore(info))return;
                update.Enabled=false;
                update.Text="下载更新";
                var helper=await Task.Run(()=>OnlineUpdate.Stage(info));
                if(!CanUpgradeNow())return;
                OnlineUpdate.Begin(helper);
                Close();
            }catch(Exception err){
                if(!closing&&!IsDisposed)Batch.Diag("启动更新检查："+err.Message);
            }finally{
                if(!closing&&!IsDisposed&&!update.IsDisposed){
                    if(update.Text=="下载更新")update.Text="有新版本";
                    update.Enabled=true;
                }
            }
        };
        language=Put(top,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,
            Font=UI.Detail,BackColor=Color.White,ForeColor=UI.Ink,AccessibleName="语言 / Language"},862,24,132,28,RightTop);
        language.Items.AddRange(new object[]{"简体中文","English"});language.SelectedIndex=L10n.English?1:0;
        language.SelectedIndexChanged+=delegate{L10n.Set(language.SelectedIndex==1);L10n.Tips(this,hints);pane.RefreshLanguage();UpdateActions();ShowWeight();RefreshModelLabels();grid.Invalidate();};
        send=Btn(top,"Encrust 工作台",1012,18,152,delegate{OpenWorkbench();},false,RightTop);send.Height=40;
        send.Font=Small;((ActionButton)send).Style=Kind.Tint;((ActionButton)send).Symbol="share";
        hints.SetToolTip(send,"将当前模型或左侧列表选中的多个模型一起打开到 Encrust 同一工作台：摆放、支撑、镂空、切片、局域网发送与打印。");
        save=Btn(top,"导出 STL",1176,18,164,delegate{Publish();},true,RightTop);save.Height=40;
        ((ActionButton)save).Symbol="share";
        UI.Rule(top,0,75,1360);

        var left=leftPanel=Put(this,new Panel{BackColor=Pale},0,76,184,690,AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Bottom);
        UI.Section(left,"list","模型文件",12);
        clear=Btn(left,"清空",126,12,50,delegate{ClearAll();});clear.Height=32;clear.Font=UI.Detail;((ActionButton)clear).Style=Kind.Link;
        addFiles=Btn(left,"添加文件",12,52,76,delegate{
            using(var d=new OpenFileDialog{Multiselect=true,Filter="JCD 和 STL 模型|*.jcd;*.stl|JewelCAD|*.jcd|STL|*.stl"})
                if(d.ShowDialog()==DialogResult.OK)Add(d.FileNames);
        });addFiles.Font=UI.Detail;((ActionButton)addFiles).Style=Kind.Tint;((ActionButton)addFiles).Symbol="add";
        addFolder=Btn(left,"文件夹",94,52,76,delegate{PickFolder(true);});addFolder.Font=UI.Detail;((ActionButton)addFolder).Symbol="folder";
        hints.SetToolTip(addFolder,"添加文件夹，包含子目录中的 JCD 和 STL");
        grid=Put(left,new DataGridView{BackgroundColor=Pale,BorderStyle=BorderStyle.None,RowHeadersVisible=false,
            MultiSelect=true,SelectionMode=DataGridViewSelectionMode.FullRowSelect,ReadOnly=true,AllowUserToAddRows=false,
            AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=false,EnableHeadersVisualStyles=false,
            CellBorderStyle=DataGridViewCellBorderStyle.None,ColumnHeadersVisible=false,AccessibleName="模型列表"},
            8,94,168,506,AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left);
        grid.RowTemplate.Height=56;
        grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="文件",AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="状态",Visible=false,SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.CellPainting+=UI.PaintRow;
        empty=Caption(grid,"尚未添加模型",0,12,168,40,Muted,Small);
        empty.TextAlign=ContentAlignment.MiddleCenter;empty.BackColor=Pale;
        grid.SelectionChanged+=delegate{if(started && !changing && !writing && !closing)UpdateActions();};
        grid.CurrentCellChanged+=delegate{if(!changing && started && !writing && (Control.ModifierKeys&(Keys.Control|Keys.Shift))==0)Schedule();};
        grid.KeyDown+=delegate(object s,KeyEventArgs e){
            if(e.Control&&e.KeyCode==Keys.A){
                grid.SelectAll();UpdateActions();
                Say(string.Format("已选中 "+batch.Items.Count+" 件，可一次送入同一个 Encrust 工作台。"));
                e.SuppressKeyPress=true;
            }
        };
        UI.Rule(left,12,605,160,AnchorBottom);
        summary=Caption(left,"",12,616,162,58,Muted,Small,AnchorBottom);
        mid=Put(this,new Panel{BackColor=UI.Stage},184,76,872,690,Wide|AnchorStyles.Bottom);
        midBounds=mid.Bounds;
        pane=Put(mid,new MeshPane(true),0,0,872,649,Wide|AnchorStyles.Bottom);
        edgeInfo=Caption(mid,"",10,644,852,31,Muted,Small,AnchorBottom|AnchorStyles.Right);
        edgeInfo.TextAlign=ContentAlignment.MiddleCenter;
        pane.Rendered+=Rendered;
        pane.Error+=msg=>{showing=null;SetNote(msg,Color.Firebrick);UpdateActions();};
        embed=new EncrustEmbed(mid,msg=>{if(!closing)Say(msg);});
        embed.Detached+=delegate{if(!closing&&!IsDisposed)LeaveWorkbench();};
        mid.Resize+=delegate{try{if(embed!=null)embed.Fit();}catch(Exception ex){Say("Encrust 窗口调整失败："+ex.Message);}};

        var inspector=inspectorPanel=Put(this,new Panel{BackColor=Color.White},1056,76,304,690,RightTop|AnchorStyles.Bottom);
        UI.Section(inspector,"csg","布尔处理",16);
        refresh=Btn(inspector,"重新计算",194,16,97,delegate{Recalculate();});refresh.Height=32;refresh.Font=Small;
        ((ActionButton)refresh).Style=Kind.Link;
        autoDescription=Caption(inspector,"自动识别 JCD 布尔与戒圈圆棒",21,48,262,34,Muted,Small);
        verify=Put(inspector,new Toggle{Text="二次原生复核",Checked=b.Repeat,Font=Small},21,84,262,32);
        hints.SetToolTip(verify,"再导出一次 JewelCAD 原始网格并比较两次结果。");
        engineStatus=Caption(inspector,"转换程序",21,116,157,30,Muted,Small);
        program=Btn(inspector,"选择程序",179,116,111,delegate{ChooseEngine();});program.Font=Small;program.Height=30;
        ((ActionButton)program).Style=Kind.Link;
        enginePath=Caption(inspector,"",21,146,264,36,Navy,UI.Detail);
        enginePath.TextAlign=ContentAlignment.TopLeft;
        RefreshEnginePath();
        Activated+=delegate{RefreshEnginePath();};
        verify.CheckedChanged+=delegate{InvalidateCache();};
        UI.Rule(inspector,20,185,264);
        UI.Section(inspector,"mesh","网格减面",199);
        restore=Btn(inspector,"还原",229,199,65,delegate{Simplify(100);});restore.Font=Small;restore.Height=32;((ActionButton)restore).Style=Kind.Link;
        Caption(inspector,"保留面数",19,242,80,32,Navy,Small);
        var box=Put(inspector,new Rail{Fill=Pale},98,240,68,34);
        retention=Put(box,new NumericUpDown{Minimum=1,Maximum=99,Value=50,BorderStyle=BorderStyle.None,BackColor=Pale,
            AccessibleName="目标保留百分比",TextAlign=HorizontalAlignment.Center},4,6,42,25);
        Caption(box,"%",48,3,18,26,Muted,Small).BackColor=Pale;
        reduce=Btn(inspector,"预览减面",172,240,112,delegate{Simplify((int)retention.Value);});
        reduce.Height=34;reduce.Font=Small;((ActionButton)reduce).Style=Kind.Tint;
        hints.SetToolTip(reduce,"以减面前的网格为基准计算，每次都从原网格重算。");
        var slider=Put(inspector,new Ratio{Field=retention},19,279,266,30);
        retention.EnabledChanged+=delegate{slider.Enabled=retention.Enabled;slider.Invalidate();};
        weights=Caption(inspector,"",18,315,268,54,Muted,UI.Detail);weights.TextAlign=ContentAlignment.TopLeft;
        hints.SetToolTip(retention,"以减面前的网格为基准计算，每次都从原网格重算。");
        hints.SetToolTip(restore,"恢复到减面前的网格，保留 JCD 布尔结果。");
        retention.ValueChanged+=delegate{slider.Invalidate();ShowWeight();};
        UI.Rule(inspector,20,370,264);
        var details=Put(inspector,new Panel{BackColor=Color.White},0,375,304,295,Wide|AnchorStyles.Bottom);
        var wallTitle=UI.Section(details,"info","最近转换记录",0);
        clearWall=Btn(details,"清空记录",196,0,96,delegate{ClearWall();});
        clearWall.Height=30;clearWall.Font=UI.Detail;((ActionButton)clearWall).Style=Kind.Link;
        hints.SetToolTip(clearWall,"清空「最近转换记录」里的全部缩略图；不影响模型文件、预览缓存和已导出的 STL。需二次确认。");
        // 2 列大图墙：图片放大到 130x92，超出可视高度时自动出现滚动条。
        wall=Put(details,new Panel{BackColor=Color.White,AutoScroll=true},0,34,304,215);
        clearCache=Btn(details,"清空缓存",12,255,136,delegate{ClearCache();});
        clearCache.Height=30;clearCache.Font=UI.Detail;((ActionButton)clearCache).Style=Kind.Link;
        hints.SetToolTip(clearCache,"清空预览缓存的网格与索引数据（缓存目录默认隐藏）；导出成功后对应缓存会自动清理，最近转换图片保留。");
        clearExported=Btn(details,"清空已导出 STL",156,255,136,delegate{ClearExported();});
        clearExported.Height=30;clearExported.Font=UI.Detail;((ActionButton)clearExported).Style=Kind.Link;
        hints.SetToolTip(clearExported,"删除输出目录下已导出的 STL，并移除引用这些 STL 的转换记录。需二次确认。");
        inspector.Resize+=delegate{
            bool compact=inspector.Height<560;
            details.Height=Math.Max(42,inspector.ClientSize.Height-details.Top-20);
            foreach(Control c in details.Controls)if(c!=wallTitle)c.Visible=!compact;
            wall.Height=Math.Max(40,details.Height-34-44);
            clearCache.Top=clearExported.Top=Math.Max(36,details.Height-38);
            LayoutTiles();
            details.Invalidate();
        };
        RefreshWall();
        var footer=Put(this,new Panel{BackColor=Color.White},0,766,1360,58,AnchorBottom|AnchorStyles.Right);
        UI.Rule(footer,0,0,1360);
        Caption(footer,"输出目录",17,10,76,38,Navy,Small);
        var pathBox=Put(footer,new Rail{Fill=Pale},90,11,402,36,Wide);
        folder=Put(pathBox,new TextBox{Text=b.Out,Font=Small,BorderStyle=BorderStyle.None,BackColor=Pale,ForeColor=Navy,AccessibleName="输出目录"},11,8,380,26,Wide);
        changeFolder=Btn(footer,"更改目录",502,11,91,delegate{PickFolder(false);},false,RightTop);changeFolder.Font=Small;
        var showFolder=Btn(footer,"打开目录",601,11,91,delegate{OpenDirectory();},false,RightTop);showFolder.Font=Small;
        status=Caption(footer,"",704,5,636,48,Muted,Small,RightTop);status.TextAlign=ContentAlignment.MiddleRight;
        footer.Resize+=delegate{
            pathBox.Width=Math.Max(314,Math.Min(footer.Width-958,690));
            changeFolder.Left=pathBox.Right+10;showFolder.Left=changeFolder.Right+8;
            status.SetBounds(showFolder.Right+12,5,footer.Width-showFolder.Right-32,48);
        };
        hints.SetToolTip(folder,folder.Text);
        folder.TextChanged+=delegate{hints.SetToolTip(folder,folder.Text);};
        hints.SetToolTip(addFiles,"打开 JCD 或 STL    Ctrl + O");
        hints.SetToolTip(save,"导出当前预览    Ctrl + S");
        KeyPreview=true;
        KeyDown+=(s,e)=>{
            if(e.Control&&e.KeyCode==Keys.O){addFiles.PerformClick();e.SuppressKeyPress=true;}
            if(e.Control&&e.KeyCode==Keys.S){save.PerformClick();e.SuppressKeyPress=true;}
        };

        debounce.Tick+=delegate{debounce.Stop();BeginPreview();};
        AllowDrop=true;
        DragEnter+=(s,e)=>{if(!writing&&e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
        DragDrop+=(s,e)=>{if(!writing)Add((string[])e.Data.GetData(DataFormats.FileDrop));};
        Shown+=delegate{
            if(String.IsNullOrEmpty(engine)){
                string selected=JewelCadSettings.Choose(this,"");
                if(selected==null){Close();return;}
                batch.Exe=engine=selected;
                RefreshEnginePath();
            }
            Batch.CleanupStaleScratch();
            try{scratch=Batch.Scratch();}
            catch(Exception ex){MessageBox.Show(this,ex.Message,Text);Close();return;}
            started=true;
            if(Height>Screen.FromControl(this).WorkingArea.Height || Width>Screen.FromControl(this).WorkingArea.Width)
                WindowState=FormWindowState.Maximized;
            ShowNew(0);
        };
        FormClosing+=(s,e)=>{
            try{if(embed!=null)embed.Detach(false);}
            catch(Exception ex){e.Cancel=true;Say(ex.Message);return;}
            closing=true;debounce.Stop();pending=false;
            if(active!=null){e.Cancel=true;active.Cancel();}
        };
        FormClosed+=delegate{
            debounce.Dispose();hints.Dispose();
            if(embed!=null)embed.Dispose();
            // 主窗口的临时目录连同里面的 .preview 一起送回收站（可恢复），
            // 不再逐个永久删除，也不再因残留文件删不掉而堆积。
            cache.Clear();
            if(scratch!=null)Recycle.Directory(scratch);
        };
        L10n.Watch(this);
        L10n.Tips(this,hints);
    }
    void SetNote(string msg,Color color){
        // 布尔统计等处理详情文字不再展示给普通用户；仅把错误/警告转到状态栏。
        if(color==Color.Firebrick||color==Amber)Say(msg);
    }
    void Say(string msg){status.Text=L10n.Status(msg);hints.SetToolTip(status,status.Text);}
    static string SizeText(long bytes){
        return bytes>=1073741824L?string.Format("{0:0.00} GB",bytes/1073741824.0):
               bytes>=1048576L?string.Format("{0:0.0} MB",bytes/1048576.0):
               string.Format("{0:0} KB",bytes/1024.0);
    }
    void RefreshWall(){
        if(wall==null)return;
        var shots=History.Recent();
        int slots=Math.Max(6,shots.Count);   // 固定 6 格（2x3），不足时空占位，超出才滚动
        while(tiles.Count<slots){
            var tile=new ThumbTile();
            tile.Click+=delegate{Reveal(tile.Shot);};
            hints.SetToolTip(tile,"点击将该模型读入软件并预览");
            wall.Controls.Add(tile);
            tiles.Add(tile);
        }
        for(int i=0;i<tiles.Count;i++){
            var tile=tiles[i];
            tile.Set(i<shots.Count?shots[i]:null);
            tile.Visible=i<slots;
        }
        LayoutTiles();
    }
    // 2 列 x 3 行 = 6 张大图刚好铺满可用高度；第 7 张起才需要滚动条。
    void LayoutTiles(){
        if(wall==null)return;
        int count=tiles.Count(t=>t.Visible);
        int h=wall.ClientSize.Height;
        int rowH=Math.Max(56,(h-6)/3),tileH=Math.Max(40,rowH-6);
        for(int i=0;i<tiles.Count;i++)tiles[i].SetBounds(12+(i%2)*138,6+(i/2)*rowH,130,tileH);
        int needed=6+((count+1)/2)*rowH;
        wall.AutoScrollMinSize=new Size(0,needed>h?needed:0);
    }
    // 点击缩略图把该记录对应的模型读回软件并预览（不再跳转资源管理器）。
    // 优先用原始 JCD/STL 源文件；源文件已不在则用导出过的成品 STL。
    void Reveal(History.Shot s){
        if(s==null)return;
        string source=null;
        if(!string.IsNullOrEmpty(s.Source)&&File.Exists(s.Source))source=s.Source;
        else if(!string.IsNullOrEmpty(s.Export)&&File.Exists(s.Export))source=s.Export;
        else{
            // 旧记录既无源文件也无成品时，按文件名在输出目录里找一次同名 STL。
            string dir=folder.Text.Trim();
            string stem=Path.GetFileNameWithoutExtension(s.Source??s.Name??"");
            if(!string.IsNullOrEmpty(dir)&&Directory.Exists(dir)&&stem.Length>0){
                string hit=Directory.GetFiles(dir,"*.stl",SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f=>Path.GetFileName(f).StartsWith(stem,StringComparison.OrdinalIgnoreCase));
                if(hit!=null)source=hit;
            }
        }
        if(source==null){Say("该记录的文件已不存在，无法读入。");return;}
        // 已在列表里：直接选中并强制重新预览；否则加入列表（Add 内部会 Schedule）。
        int row=batch.Items.FindIndex(x=>string.Equals(x.Source,source,StringComparison.OrdinalIgnoreCase));
        if(row>=0){
            changing=true;grid.CurrentCell=grid.Rows[row].Cells[0];changing=false;
            Schedule();
            Say("已读入："+Path.GetFileName(source));
        }else{
            Add(new[]{source});
            Say("已读入："+Path.GetFileName(source));
        }
    }
    void ClearWall(){
        if(writing){Say("正在处理中，请稍后再清空记录。");return;}
        int n=History.Recent().Count;
        if(n==0){Say("最近转换记录已经是空的。");return;}
        if(MessageBox.Show(this,
            "将清空全部 "+n+" 条「最近转换记录」。\r\n\r\n"+
            "只删除历史缩略图，不影响模型文件、预览缓存和已导出的 STL。此操作不可撤销。",
            "清空记录",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
        History.Clear();
        RefreshWall();
        Say("已清空 "+n+" 条最近转换记录。");
    }
    void ClearCache(){
        if(writing){Say("正在处理中，请稍后再清空缓存。");return;}
        string dir=Path.Combine(Batch.Home,".preview_cache");
        long bytes=0;int count=0;
        try{foreach(var f in new DirectoryInfo(dir).GetFiles()){bytes+=f.Length;count++;}}catch{}
        if(count==0){Say("预览缓存已经是空的。");return;}
        if(MessageBox.Show(this,
            "将清空预览缓存 "+count+" 个文件（"+SizeText(bytes)+"）。\r\n\r\n"+
            "不影响已导出的 STL 和「最近转换记录」的图片。\r\n下次预览同一模型会重新计算。",
            "清空缓存",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        Cache.Clear();
        Say("已清空预览缓存，释放 "+SizeText(bytes)+"。");
    }
    void ClearExported(){
        if(writing){Say("正在处理中，请稍后再清理输出目录。");return;}
        string dir;
        try{dir=Path.GetFullPath(folder.Text.Trim());}catch{Say("输出目录路径无效。");return;}
        if(!Directory.Exists(dir)){Say("输出目录还不存在，无需清理。");return;}
        string[] files;
        try{files=Directory.GetFiles(dir,"*.stl",SearchOption.TopDirectoryOnly);}catch(Exception e){Say(e.Message);return;}
        if(files.Length==0){Say("输出目录里没有已导出的 STL。");return;}
        long bytes=0;foreach(var f in files)try{bytes+=new FileInfo(f).Length;}catch{}
        string preview=string.Join("\r\n",files.Take(6).Select(f=>"  · "+Path.GetFileName(f)));
        if(files.Length>6)preview+="\r\n  · … 其余 "+(files.Length-6)+" 个";
        if(MessageBox.Show(this,
            "将删除输出目录下 "+files.Length+" 个 STL（"+SizeText(bytes)+"）：\r\n\r\n"+preview+
            "\r\n\r\n此操作不可撤销。预览缓存保留；引用这些 STL 的转换记录会一并移除。",
            "清空已导出 STL",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
        int done=0;
        var removed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in files){try{Batch.DeleteFile(f);removed.Add(f);done++;}catch{}}
        int dropped=History.RemoveExported(removed);
        RefreshWall();
        Say("已删除 "+done+" / "+files.Length+" 个 STL，释放 "+SizeText(bytes)+"；移除 "+dropped+" 条相关记录。");
    }
    void Add(string[] files){
        int n=batch.Items.Count;
        try{foreach(string f in files)if(Directory.Exists(f)||Path.GetExtension(f).Equals(".jcd",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(f).Equals(".stl",StringComparison.OrdinalIgnoreCase))batch.Add(f);}
        catch(Exception e){MessageBox.Show(e.Message,Text);}
        if(n==batch.Items.Count){
            int existing=batch.Items.FindIndex(x=>files.Any(p=>string.Equals(x.Source,p,StringComparison.OrdinalIgnoreCase)));
            if(existing>=0)grid.CurrentCell=grid.Rows[existing].Cells[0];else Say("没有新增 JCD 或 STL 文件。");
            return;
        }
        ShowNew(n);
    }
    void ShowNew(int start){
        changing=true;
        grid.SuspendLayout();
        if(start<batch.Items.Count){
            grid.Rows.Add(batch.Items.Count-start);
            for(int i=start;i<batch.Items.Count;i++){
                var it=batch.Items[i];var row=grid.Rows[i];
                row.SetValues(Path.Combine(Path.GetDirectoryName(it.Relative),Path.GetFileName(it.Source)),"待预览");
                row.Cells[0].ToolTipText=it.Source;
            }
            grid.CurrentCell=grid.Rows[start].Cells[0];
        }
        grid.ResumeLayout();changing=false;Schedule();
    }
    void ClearAll(){
        changing=true;grid.Rows.Clear();batch=new Batch{IncludeStl=true};changing=false;
        InvalidateCache();
    }
    void PickFolder(bool input){
        using(var d=new FolderBrowserDialog{Description=input?"选择含 JCD 或 STL 的文件夹（包含子目录）":"选择 STL 输出目录",ShowNewFolderButton=!input}){
            string source=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            d.SelectedPath=input&&Directory.Exists(source)?source:Directory.Exists(folder.Text)?folder.Text:Batch.Home;
            if(d.ShowDialog()==DialogResult.OK){if(input)Add(new[]{d.SelectedPath});else folder.Text=d.SelectedPath;}
        }
    }
    void OpenDirectory(){
        try{
            string dir=Path.GetFullPath(folder.Text.Trim());
            if(!Directory.Exists(dir)){Say("输出目录尚未创建，导出时会自动创建。");return;}
            string exported=current==null?null:current.LastExport;
            string prefix=dir.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(exported!=null && exported.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && File.Exists(exported))
                Process.Start("explorer.exe","/select,\""+exported+"\"");
            else Process.Start("explorer.exe","\""+dir+"\"");
        }catch(Exception e){MessageBox.Show(e.Message,Text);}
    }
    void RefreshEnginePath(){
        bool selected=!string.IsNullOrEmpty(engine);
        bool valid=selected&&JewelCadSettings.Valid(engine);
        engineStatus.Text=valid?"转换程序 · 已选择":selected?"转换程序 · 路径失效":"转换程序 · 未选择";
        engineStatus.ForeColor=valid?Muted:Amber;
        program.Text=valid?"更改路径":"选择程序";
        enginePath.Text=selected?engine:"请选择 JewelCAD 启动程序";
        enginePath.ForeColor=valid?Navy:Amber;
        if(selected&&TextRenderer.MeasureText(engine,enginePath.Font).Width>enginePath.Width){
            string folderPath=Path.GetDirectoryName(engine);
            string name=Path.GetFileName(engine);
            if(TextRenderer.MeasureText(folderPath,enginePath.Font).Width>enginePath.Width)
                folderPath=Path.GetPathRoot(engine)+"…";
            enginePath.Text=folderPath.TrimEnd('\\')+"\\\r\n"+name;
        }
        hints.SetToolTip(enginePath,engine??"");
        hints.SetToolTip(program,engine??"");
    }
    void ChooseEngine(){
        string selected=JewelCadSettings.Choose(this,engine);
        if(selected==null||selected==engine)return;
        batch.Exe=engine=selected;
        RefreshEnginePath();
        InvalidateCache();
    }
    void InvalidateCache(){
        foreach(var key in cache.Keys.Where(k=>!k.IsStl||batch.Items.Count==0).ToArray()){cache[key].Discard();cache.Remove(key);}
        foreach(DataGridViewRow row in grid.Rows){if(batch.Items[row.Index].IsStl)continue;row.Cells[1].Value="待预览";row.Cells[1].Style.ForeColor=Muted;row.Cells[1].ToolTipText="";grid.InvalidateRow(row.Index);}
        Schedule();
    }
    void Row(Item it,string text,Color color,string tip=""){
        int i=batch.Items.IndexOf(it);
        if(i<0)return;
        var cell=grid.Rows[i].Cells[1];cell.Value=text;cell.Style.ForeColor=color;cell.Style.SelectionForeColor=color;cell.ToolTipText=tip;grid.InvalidateRow(i);
    }
    void Row(Item it,Review r){
        Row(it,r.State,r.Published||r.Boolean||r.File.IsStl?Teal:Amber,r.File.Note);
    }
    bool CanUpgradeNow(){
        return started&&!closing&&!IsDisposed&&Enabled&&active==null&&!writing&&!pending&&
               !embed.Active&&batch.Items.Count==0&&Application.OpenForms.Count==1;
    }
    bool Ready {get{return current!=null && showing==current.File && current.Seen && !pending &&
                          Selected!=null && current.File.Source==Selected.Source;}}
    void UpdateActions(){
        int n=batch.Items.Count;
        summary.Text=string.Format(L10n.T("共 {0} 件        已预览 {1}\r\n已导出 {2}"),n,cache.Values.Count(x=>x.Seen),cache.Values.Count(x=>x.Published));
        grid.Enabled=addFiles.Enabled=addFolder.Enabled=!writing;
        changeFolder.Enabled=!writing;folder.ReadOnly=writing;verify.Enabled=program.Enabled=!writing&&(Selected==null||!Selected.IsStl);
        autoDescription.Text=Selected!=null&&Selected.IsStl
            ?"STL 直接预览与减面"
            :"自动识别 JCD 布尔与戒圈圆棒";
        clear.Enabled=!writing&&n>0;
        refresh.Enabled=n>0&&!writing;refresh.Text=active!=null&&!writing?"停止计算":"重新计算";
        bool canExport=Ready&&!current.Partial&&active==null&&!writing;
        save.Text=writing?"停止导出":"导出 STL";
        save.Enabled=writing||canExport;
        send.Enabled=!writing&&active==null&&!embed.Active&&(canExport||PickedItems().Count>1);
        retention.Enabled=reduce.Enabled=canExport;
        restore.Enabled=canExport&&current.Percent<100;
        empty.Visible=n==0;
    }
    void Schedule(){
        if(closing||writing)return;
        debounce.Stop();pending=false;
        if(active!=null)active.Cancel();
        if(current!=null && !current.Seen){
            var previous=cache.FirstOrDefault(p=>p.Value==current).Key;
            if(previous!=null)Row(previous,"待预览",Muted);
        }
        showing=null;current=null;edgeInfo.Text="";badge.Text="";weights.Text="";
        var it=Selected;
        title.Text=it==null?"模型预览":Path.GetFileName(it.Source);hints.SetToolTip(title,it==null?"":it.Source);
        if(it==null){
            weights.Text="选择模型后可查看文件大小和预计面数。";pane.Clear("拖入 JCD 或 STL");badge.Text="尚未选择文件";badge.ForeColor=Muted;
            SetNote("选中 JCD 可查看布尔结果。导入后自动识别布尔关系和戒圈圆棒。",Muted);
            Say("预览模型后，点击右上角导出 STL。");
        }else{
            pending=true;pane.Clear("正在准备预览…");
            SetNote("正在准备当前款式的网格。",Muted);
            Say("尚未导出。选择其他文件可切换预览。");
            debounce.Start();
        }
        UpdateActions();
    }
    void Recalculate(){
        if(active!=null){
            pending=false;debounce.Stop();active.Cancel();Say("正在停止…");return;
        }
        var it=Selected;if(it==null)return;
        Review old;
        if(cache.TryGetValue(it,out old)){old.Discard();cache.Remove(it);}
        bypassCache=true;
        Schedule();
    }
    void FinishWork(){
        active.Dispose();active=null;writing=false;
        if(closing){Close();return;}
        if(pending)debounce.Start();
        UpdateActions();
    }
    async void BeginPreview(){
        if(closing||!pending||active!=null||Selected==null)return;
        pending=false;
        var source=Selected;
        var worker=new Batch{Repeat=verify.Checked,Exe=engine};
        var token=(active=new CancellationTokenSource()).Token;
        UpdateActions();
        Review entry;
        bool fresh=!cache.TryGetValue(source,out entry);
        if(fresh)entry=new Review(new Item{Source=source.Source,Relative=source.Relative,Dest=Path.Combine(scratch,Guid.NewGuid().ToString("N")+".preview")});
        var progress=new Progress<string>(s=>{
            if(closing||active==null||token!=active.Token||token.IsCancellationRequested||Selected!=source)return;
            pane.Clear(s+"…");Row(source,"计算中",Muted);SetNote(s+"…",Muted);
        });
        try{
            bool fromCache=false;
            string sourceFingerprint=null;
            bool skip=bypassCache;bypassCache=false;
            int ringMode=worker.RingMode;
            bool repeat=worker.Repeat;
            string enginePath=worker.Exe;
            byte[] bytes=await Task.Run(()=>{
                if(fresh){
                    sourceFingerprint=Cache.Fingerprint(source.Source);
                    var hit=skip?null:Cache.Load(sourceFingerprint,ringMode,repeat,enginePath);
                    if(hit!=null){
                        token.ThrowIfCancellationRequested();
                        string snapshot=entry.File.Dest;
                        File.WriteAllBytes(snapshot,hit.Bytes);
                        hit.Item.Source=source.Source;
                        hit.Item.Relative=source.Relative;
                        hit.Item.Dest=snapshot;
                        entry=new Review(hit.Item){Check=hit.Check};
                        fromCache=true;
                        return hit.Bytes;
                    }
                    if(entry.File.IsStl){
                        ((IProgress<string>)progress).Report("读取 STL");
                        StlImport.Load(entry.File,token);
                    }else{
                        if(!File.Exists(worker.Exe))throw new FileNotFoundException("找不到 JewelCAD，请检查程序路径。");
                        worker.ConvertOne(entry.File,token,((IProgress<string>)progress).Report,true);
                    }
                }
                ((IProgress<string>)progress).Report("检查最终网格");
                return entry.Read(token);
            });
            token.ThrowIfCancellationRequested();
            if(source!=Selected)throw new OperationCanceledException();
            Display(source,entry,bytes,false);
            if(!fromCache && fresh && entry.File.Done){
                string fp=sourceFingerprint??Cache.Fingerprint(source.Source);
                Cache.Save(entry.File,entry.Check,fp,ringMode,repeat,enginePath);
            }
            if(fromCache)Say("已从缓存秒开，未重复计算。");
        }catch(OperationCanceledException){
            if(fresh)entry.Discard();
            if(cache.ContainsKey(source))Row(source,entry);else Row(source,"待预览",Muted);
            if(!pending&&!closing&&source==Selected){
                pane.Clear("已停止计算");SetNote("点击“重新计算”再次生成预览。",Muted);Say("没有写出文件。");
            }
        }catch(Exception ex){
            Batch.Diag("Preview failed: "+ex);
            entry.Discard();cache.Remove(source);Row(source,"失败",Color.Firebrick,ex.Message);
            if(!closing&&!pending&&source==Selected){
                current=null;pane.Clear("无法生成预览\r\n\r\n"+ex.Message);
                SetNote(ex.Message,Color.Firebrick);Say("未导出，请查看处理详情。");
            }
        }finally{FinishWork();}
    }
    void Rendered(Item it){
        if(closing||current==null||current.File!=it||Selected==null||it.Source!=Selected.Source)return;
        showing=it;current.Seen=true;Row(Selected,current);
        try{
            var frame=pane.CurrentFrame;
            if(frame!=null){History.Save(frame,it);RefreshWall();}
        }catch{}
        if(current.Partial)Say("布尔未完成，当前仅供检查。请查看右侧处理详情。");
        else Say("左键旋转   ·   右键平移   ·   滚轮缩放   ·   双击重置");
        UpdateActions();
    }
    async void Publish(){
        if(writing){if(active!=null)active.Cancel();return;}
        await ExportCurrent();
    }
    async Task<bool> ExportCurrent(){
        if(writing||active!=null||closing||!Ready||current==null||current.Partial)return false;
        string path=folder.Text.Trim();
        if(path.Length==0){Say("请选择输出目录。");return false;}
        var targets=new[]{current};
        var published=current;
        var token=(active=new CancellationTokenSource()).Token;writing=true;UpdateActions();
        var progress=new Progress<string>(s=>{if(writing&&!closing)Say(s);});
        try{
            var result=await Task.Run(()=>PublishResult.Publish(targets,path,token,((IProgress<string>)progress).Report));
            foreach(var pair in cache)Row(pair.Key,pair.Value);
            // 导出的 STL 就是预览网格的字节级副本，缓存里那份已经冗余：
            // 导出成功后清掉该模型的缓存条目（stl+txt），避免同一份网格占两次磁盘。
            // 参数与 BeginPreview 的 Cache.Load 保持一致；GUI 的 RingMode 固定为 1。
            if(result.Written>0||result.Skipped>0){
                try{
                    // 记下成品 STL 路径，缩略图点击时直达它。
                    History.SetExport(published.File.Source,published.LastExport);
                    RefreshWall();
                    string fp=published.File.SourceHash;
                    if(!string.IsNullOrEmpty(fp))Cache.Delete(fp,1,verify.Checked,engine);
                }catch{}
            }
            Say((token.IsCancellationRequested?"已停止    ":"")+string.Format("已导出 {0}    已存在 {1}    失败 {2}    ",result.Written,result.Skipped,result.Failed)+(result.Message.Length==0?"预览与导出校验一致。":result.Message));
            return result.Failed==0 && (result.Written>0||result.Skipped>0);
        }catch(Exception e){Batch.Diag("Export failed: "+e);Say(e.Message);if(!closing)MessageBox.Show(e.Message,Text);return false;}
        finally{FinishWork();}
    }
    async Task<string> EnsureExported(Item item,Action<string> fail){
        Review entry;
        bool cached=cache.TryGetValue(item,out entry)&&entry.File.Done&&entry.Check!=null;
        if(!cached){
            var fresh=new Review(new Item{Source=item.Source,Relative=item.Relative,Dest=Path.Combine(scratch,Guid.NewGuid().ToString("N")+".preview")});
            var progress=new Progress<string>(s=>{Say(s);Row(item,"计算中",Muted);});
            try{
                int ringMode=1;bool repeat=verify.Checked;
                await Task.Run(()=>{
                    if(fresh.File.IsStl){
                        ((IProgress<string>)progress).Report("读取 STL");
                        StlImport.Load(fresh.File,CancellationToken.None);
                    }else{
                        if(!File.Exists(engine))throw new FileNotFoundException("找不到 JewelCAD，请检查程序路径。");
                        var worker=new Batch{Repeat=repeat,Exe=engine};
                        ringMode=worker.RingMode;
                        worker.ConvertOne(fresh.File,CancellationToken.None,((IProgress<string>)progress).Report,true);
                    }
                    ((IProgress<string>)progress).Report("检查最终网格");
                    fresh.Read(CancellationToken.None);
                });
                fresh.Seen=true;
                cache[item]=fresh;
                Row(item,fresh);
                try{
                    string fp=Cache.Fingerprint(item.Source);
                    Cache.Save(fresh.File,fresh.Check,fp,ringMode,repeat,engine);
                }catch{}
                entry=fresh;
            }catch(Exception ex){
                Batch.Diag("Workbench prepare failed: "+ex);
                fresh.Discard();cache.Remove(item);Row(item,"失败",Color.Firebrick,ex.Message);
                fail(ex.Message);return null;
            }
        }
        if(entry.Partial){fail("布尔未完成，禁止导出诊断预览。");return null;}
        if(entry.Published&&entry.LastExport!=null&&File.Exists(entry.LastExport)){
            if(Batch.Digest(entry.File.Source)!=entry.File.SourceHash){fail("源文件已改变，请重新计算。");return null;}
        }
        string outdir=folder.Text.Trim();
        if(outdir.Length==0){fail("输出目录为空。");return null;}
        entry.Seen=true;
        try{
            var progressExport=new Progress<string>(msg=>Say(msg));
            var results=await Task.Run(()=>PublishResult.Publish(new[]{entry},outdir,CancellationToken.None,((IProgress<string>)progressExport).Report));
            if(results.Failed==0&&entry.Published&&entry.LastExport!=null&&File.Exists(entry.LastExport)){
                try{History.SetExport(entry.File.Source,entry.LastExport);RefreshWall();}catch{}
                Row(item,entry);
                return entry.LastExport;
            }
            string why=results.Message.Length>0?results.Message:"导出失败";
            Row(item,"失败",Color.Firebrick,why);fail(why);return null;
        }catch(Exception ex){
            Batch.Diag("Workbench export failed: "+ex);
            Row(item,"失败",Color.Firebrick,ex.Message);fail(ex.Message);return null;
        }
    }
    async void OpenWorkbench(){
        if(embed!=null&&embed.Active)return;
        if(closing||writing||active!=null){
            Say("请先等待当前处理完成，再打开打印工作台。");return;
        }
        var picked=PickedItems();
        if(picked.Count>1 && picked.Any(it=>!it.IsStl && (!cache.ContainsKey(it)||!cache[it].File.Done||cache[it].Partial||(!cache[it].Boolean&&!cache[it].Published)))){
            Say("请只多选已完成布尔的模型或 STL 文件。");return;
        }
        if(picked.Count==0){Say("请先在左侧列表选择模型，再打开打印工作台。");return;}
        if(picked.Count==1&&!(Ready&&current!=null&&ReferenceEquals(Selected,picked[0])&&cache.ContainsKey(picked[0])&&ReferenceEquals(cache[picked[0]],current)&&!current.Partial)){
            Say("请先预览一个可导出的模型，再打开打印工作台。");return;
        }
        if(!EncrustBridge.Ready){
            Say("未找到 Encrust，请运行安装_Encrust.ps1。");
            MessageBox.Show(this,"没有找到 Encrust。\n请先运行程序目录中的安装_Encrust.ps1。",
                "打印工作台",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return;
        }
        var stls=new List<string>();
        var failed=new List<string>();
        writing=true;UpdateActions();
        try{
            for(int i=0;i<picked.Count;i++){
                var item=picked[i];
                if(picked.Count>1)Say(string.Format("正在准备 {0} / {1}：{2}…",i+1,picked.Count,Path.GetFileName(item.Source)));
                string error=null;
                string stl=null; try{stl=await EnsureExported(item,msg=>error=msg);}catch(Exception ex){error=ex.Message;}
                if(stl!=null)stls.Add(stl);
                else failed.Add(Path.GetFileName(item.Source)+"："+(error??"无法导出"));
            }
        }finally{writing=false;UpdateActions();}
        if(stls.Count==0){
            string msg="没有可送入 Encrust 的模型。"+(failed.Count>0?" "+string.Join("；",failed):"");
            Say(msg);
            MessageBox.Show(this,msg,"Encrust 工作台",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return;
        }
        try{
            string[] paths=EncrustBridge.CheckAll(stls.ToArray());
            EnterWorkbenchLayout();
            pane.Visible=false;edgeInfo.Visible=false;
            send.Enabled=false;send.Text="工作台已打开";
            embed.Embed(EncrustBridge.Exe,paths,EncrustBridge.EngineDirectory,EncrustBridge.Language);
            string msg=stls.Count>1
                ?string.Format("已将 {0} 件送入同一个 Encrust 工作台。",stls.Count)
                :"Encrust 正在启动，准备嵌入到本窗口…";
            if(failed.Count>0)msg+="  未送入 "+failed.Count+" 件："+string.Join("；",failed);
            Say(msg);
        }catch(Exception ex){
            LeaveWorkbench();
            Say("Encrust 启动失败："+ex.Message);
            MessageBox.Show(this,ex.Message,"Encrust",MessageBoxButtons.OK,MessageBoxIcon.Error);
        }
    }
    void EnterWorkbenchLayout(){
        midBounds=mid.Bounds;workbenchClient=ClientSize;
        workbenchLayoutEntered=true;
        // 工作台是完整的桌面程序，占满整个窗口（含顶部工具栏）。进入时隐藏
        // 顶栏与左右面板，mid 从 (0,0) 铺满整个客户区；退出时还原。
        if(topPanel!=null)topPanel.Visible=false;
        if(leftPanel!=null)leftPanel.Visible=false;
        if(inspectorPanel!=null)inspectorPanel.Visible=false;
        if(mid!=null){
            mid.SuspendLayout();
            mid.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
            mid.SetBounds(0,0,Math.Max(400,ClientSize.Width),Math.Max(400,ClientSize.Height));
            mid.ResumeLayout();
        }
    }
    void RestoreWorkbenchLayout(){
        if(!workbenchLayoutEntered)return;
        workbenchLayoutEntered=false;
        if(mid!=null){
            mid.SuspendLayout();
            mid.Anchor=Wide|AnchorStyles.Bottom;
            mid.SetBounds(midBounds.X,midBounds.Y,Math.Max(1,midBounds.Width+ClientSize.Width-workbenchClient.Width),Math.Max(1,midBounds.Height+ClientSize.Height-workbenchClient.Height));
            mid.ResumeLayout();
        }
        if(topPanel!=null)topPanel.Visible=true;
        if(leftPanel!=null)leftPanel.Visible=true;
        if(inspectorPanel!=null)inspectorPanel.Visible=true;
    }
    void LeaveWorkbench(){
        if(embed!=null)embed.Detach(false);
        RestoreWorkbenchLayout();
        if(pane!=null)pane.Visible=true;
        if(edgeInfo!=null)edgeInfo.Visible=true;
        if(send!=null){send.Text=L10n.T("Encrust 工作台");UpdateActions();}
    }
    void ShowWeight(){
        if(current==null){weights.Text="";return;}
        var raw=current.Original.File;
        string label=current.Comparison.Replace("   ·   尺寸","\r\n尺寸");
        if(retention.Value!=current.Percent){
            uint count=(uint)Math.Max(1,raw.Faces*(double)retention.Value/100);
            label+="\r\n目标约 "+count.ToString("N0")+" 面 / "+Review.Weight(count);
        }
        weights.Text=L10n.Detail(label);hints.SetToolTip(weights,weights.Text);
    }
    void RefreshModelLabels(){
        if(current==null)return;
        string kind=current.Boolean?"布尔后 STL":current.Native?"需要复核 STL":current.Partial?"部分布尔 STL":current.File.IsStl?"STL":"原样 STL";
        badge.Text=L10n.T(kind)+(current.Percent<100?L10n.T(" · 已减面"):current.File.IsStl?L10n.T(" 原件"):current.Boolean||current.Native||current.Partial?"":L10n.T(" · 未做布尔"));
        edgeInfo.Text=current.Check.Description+"     ·     "+L10n.Detail("零面积面 ")+current.File.Flat.ToString("N0");
    }
    void Display(Item source,Review entry,byte[] bytes,bool sameView){
        cache[source]=entry;current=entry;showing=null;
        Row(source,entry);
        string kind=entry.Boolean?"布尔后 STL":entry.Native?"需要复核 STL":entry.Partial?"部分布尔 STL":source.IsStl?"STL":"原样 STL";
        badge.Text=entry.Percent<100?kind+" · 已减面":kind+(source.IsStl?" 原件":entry.Boolean||entry.Native||entry.Partial?"":" · 未做布尔");
        badge.ForeColor=entry.Boolean||source.IsStl?Teal:Amber;
        SetNote(entry.File.Note,entry.Boolean||source.IsStl?Muted:Amber);
        var check=entry.Check;
        edgeInfo.Text=check.Description+"     ·     零面积面 "+entry.File.Flat.ToString("N0");
        edgeInfo.ForeColor=check.Issue||entry.File.Flat>0?Amber:UI.Secondary;
        hints.SetToolTip(edgeInfo,"减面前  "+entry.Original.Check.Description+"\r\n当前  "+check.Description+
            "\r\n只检查共享边和零面积面。异常边用红线穿透显示，最多 12,000 条。");
        retention.Value=entry.Percent==100?50:entry.Percent;ShowWeight();RefreshModelLabels();
        pane.ShowMesh(entry.File,bytes,check,sameView);
    }
    async void Simplify(int percent){
        if(!Ready||active!=null||writing)return;
        if(current.Percent==percent){Say("当前预览已使用这个比例。");return;}
        var previous=current;
        var source=Selected;
        var token=(active=new CancellationTokenSource()).Token;
        UpdateActions();
        Say(percent==100?"恢复减面前的预览…":"按原始网格保留约 "+percent+"% 的面，正在计算并检查部件…");
        Row(source,percent==100?"还原中":"减面中",Muted);
        Review next=null;
        try{
            byte[] bytes=await Task.Run(()=>{
                next=previous.Reduce(percent,token);
                var data=next.Read(token);
                var before=previous.Original.Check;var after=next.Check;
                if(before.Checked && after.Checked &&
                    (after.Open>before.Open || after.Multiple>before.Multiple || after.Winding>before.Winding))
                    throw new IOException("减面增加了异常边，已退回上一次预览。请提高保留比例。");
                return data;
            });
            token.ThrowIfCancellationRequested();
            if(source!=Selected || previous!=current)throw new OperationCanceledException();
            next.Seen=false;
            Display(source,next,bytes,true);
            if(previous!=previous.Original)Batch.DeleteFile(previous.File.Dest);
            Say("正在绘制最终网格…");
        }catch(Exception ex){
            if(next!=null&&next!=previous.Original)Batch.DeleteFile(next.File.Dest);
            if(cache.ContainsKey(source))Row(source,previous);
            if(!closing&&!pending&&current==previous){
                Say(ex is OperationCanceledException?"已停止，当前预览保持不变。":ex.Message);
                if(!(ex is OperationCanceledException))SetNote(ex.Message,Amber);
            }
        }finally{FinishWork();}
    }
}







