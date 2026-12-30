using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

internal static class L10n {
    static readonly string Setting=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"JCDtoSTL","language.txt");
    public static bool English=Load();
    public static event Action Changed;
    static bool Load(){try{return File.Exists(Setting)&&File.ReadAllText(Setting).Trim()=="en";}catch{return false;}}
    static readonly Dictionary<string,string> En=new Dictionary<string,string>{
        {"检查更新","Check updates"},{"有新版本","Update ready"},
        {"提交 Bug","Report bug"},
        {"转换程序 · 已选择","Converter selected"},{"转换程序 · 未选择","No converter selected"},
        {"转换程序 · 路径失效","Invalid converter path"},{"更改路径","Change path"},
        {"选择程序","Select app"},{"请选择 JewelCAD 启动程序","Select the JewelCAD executable"},
        {"模型预览","Model preview"},{"模型文件","Models"},{"清空","Clear"},{"添加文件","Add"},{"文件夹","Folder"},
        {"尚未添加模型","No models yet"},{"尚未选择文件","No model selected"},{"Encrust 工作台","Encrust tools"},{"导出 STL","Export STL"},
        {"布尔处理","JCD conversion"},{"重新计算","Recalculate"},{"停止计算","Stop"},{"停止导出","Stop export"},
        {"自动识别 JCD 布尔与戒圈圆棒","Detect JCD booleans and ring bands"},{"二次原生复核","Verify native export"},
        {"转换程序","Converter"},{"选择 JewelCAD","JewelCAD…"},{"网格减面","Simplify mesh"},{"还原","Restore"},
        {"保留面数","Keep faces"},{"预览减面","Simplify"},{"最近转换记录","Recent conversions"},{"清空缓存","Clear cache"},
        {"清空已导出 STL","Clear exported STL"},{"清空记录","Clear records"},{"输出目录","Output folder"},{"更改目录","Change"},{"打开目录","Open folder"},
        {"最近转换记录已经是空的。","No recent conversions to clear."},{"已清空 {0} 条最近转换记录。","Cleared {0} recent conversions."},
        {"正在处理中，请稍后再清空记录。","Busy — clear records later."},
        {"正视","Front"},{"俯视","Top"},{"侧视","Side"},{"重置","Reset"},{"标出异常边","Show mesh issues"},{"放大查看","Expand view"},
        {"拖入 JCD 或 STL","Drop JCD or STL"},{"从左侧添加模型，或将文件拖到这里","Add models on the left, or drop files here"},
        {"导入 JCD 后，将在这里显示最终 STL 网格。","Import a JCD to preview the final STL mesh."},
        {"正在准备预览…","Preparing preview…"},{"正在绘制完整网格…","Drawing mesh…"},{"正在绘制最终网格…","Drawing final mesh…"},
        {"选择模型后可查看文件大小和预计面数。","Select a model to see its size and face count."},
        {"预览模型后，点击右上角导出 STL。","Preview a model, then export STL or open Encrust."},
        {"STL 直接预览与减面","Preview and simplify STL"},{"待预览","Not previewed"},{"已预览","Previewed"},{"已导出","Exported"},
        {"布尔后 STL","Converted STL"},{"需要复核 STL","Review required"},{"部分布尔 STL","Partial conversion"},{"原样 STL","Original STL"},{" 原件"," Original"},{" · 未做布尔"," · No booleans"},{" · 已减面"," · Simplified"},
        {"左键旋转   ·   右键平移   ·   滚轮缩放   ·   双击重置","Left: orbit · Right: pan · Scroll: zoom · Double-click: reset"},
        {"左键旋转     ·     右键平移     ·     滚轮缩放     ·     双击重置","Left: orbit · Right: pan · Scroll: zoom · Double-click: reset"},
        {"共 {0} 件        已预览 {1}\r\n已导出 {2}","{0} models · {1} previewed\r\n{2} exported"},
        {"三角面  {0:N0}      尺寸 XYZ  {1}      缩放  {2:P0}","{0:N0} faces    XYZ {1}    Zoom {2:P0}"},
        {"开边 {0:N0}   ·   非流形边 {1:N0}   ·   方向冲突 {2:N0}","Open edges {0:N0} · Non-manifold {1:N0} · Winding {2:N0}"},
        {"超大网格，未统计边","Large mesh; edges not analysed"},
        {"打开 JCD 或 STL    Ctrl + O","Open JCD or STL    Ctrl + O"},{"导出当前预览    Ctrl + S","Export current preview    Ctrl + S"},
        {"添加文件夹，包含子目录中的 JCD 和 STL","Add JCD and STL files from a folder and its subfolders"},
        {"以减面前的网格为基准计算，每次都从原网格重算。","Always simplify from the original mesh."},
        {"恢复到减面前的网格，保留 JCD 布尔结果。","Restore the original mesh and preserve JCD conversion."},
        {"再导出一次 JewelCAD 原始网格并比较两次结果。","Export the JewelCAD mesh again and compare both results."},
        {"将当前 STL 打开到 Encrust 完整工作台：摆放、支撑、镂空、切片、局域网发送与打印。","Open the current STL in Encrust: arrange, support, hollow, slice and network print."},
        {"目标保留百分比","Target face percentage"},{"保留比例","Face percentage"},{"模型列表","Model list"},
        {"绘制中","Drawing"},{"已减面","Simplified"},{"已做布尔","Converted"},{"需要复核","Review required"},{"部分布尔","Partial conversion"},{"STL 原件","Original STL"},{"原样网格","Original mesh"},
        {"请先预览一个可导出的模型，再打开打印工作台。","Preview an exportable model before opening Encrust."},
        {"请选择输出目录。","Choose an output folder."},{"未找到 Encrust，请运行安装_Encrust.ps1。","Encrust not found. Run 安装_Encrust.ps1."},
        {"导出的 STL 不存在，请重新导出。","The exported STL is missing. Export it again."},
        {"已将 STL 交给 Encrust 完整工作台。在新窗口中选择 Saturn 3 Ultra，完成支撑、切片与网络打印。","STL opened in Encrust. Choose Saturn 3 Ultra to prepare, slice and network print."},
        {"Encrust 正在启动，准备嵌入到本窗口…","Starting Encrust, embedding it into this window…"},
        {"已将 Encrust 工作台固定在本窗口，选择打印机完成支撑、切片与网络打印。","Encrust workbench is docked in this window. Choose a printer to prepare, slice and print."},
        {"工作台已打开","Workbench open"},
        {"← 返回模型预览","← Back to model preview"},
        {"点击将该模型读入软件并预览","Click to load this model back into the app"},
        {"布尔未完成，当前仅供检查。请查看右侧处理详情。","Conversion is incomplete. Inspect the model before exporting."},
        {"已停止，当前预览保持不变。","Stopped. The current preview is preserved."},
        {"正在计算…","Calculating…"},{"转换失败","Conversion failed"},{"正在导出…","Exporting…"},{"准备就绪","Ready"},
        {"Encrust 启动失败：","Encrust launch failed: "},{"无法绘制网格。","Cannot draw mesh. "},
        {"JCD 和 STL 模型|*.jcd;*.stl|JewelCAD|*.jcd|STL|*.stl","JCD and STL models|*.jcd;*.stl|JewelCAD|*.jcd|STL|*.stl"}
    };
    public static string T(string text){string value;return English&&text!=null&&En.TryGetValue(text,out value)?value:text;}
    public static string Status(string text){
        if(!English)return text;
        string value;if(En.TryGetValue(text,out value))return value;
        foreach(var pair in En)if(pair.Key.EndsWith("：")&&text.StartsWith(pair.Key))return pair.Value+text.Substring(pair.Key.Length);
        return text;
    }
    public static string Detail(string text){
        if(!English)return text;
        return text.Replace("当前 ","Current ").Replace("实留 ","Kept ").Replace("尺寸最大变化 ","Max size change ")
            .Replace("目标约 ","Target ").Replace(" 面 / "," faces / ").Replace("零面积面 ","Zero-area faces ");
    }
    public static void Set(bool english){
        English=english;
        try{Directory.CreateDirectory(Path.GetDirectoryName(Setting));File.WriteAllText(Setting,english?"en":"zh-CN");}catch{}
        if(Changed!=null)Changed();
    }
    static string Source(string value){foreach(var pair in En)if(pair.Value==value)return pair.Key;return value;}
    public static void Watch(Form root){
        var originals=new Dictionary<Control,string>();bool applying=false;
        Action<Control> track=null;
        track=c=>{
            if(!(c is TextBoxBase)&&!(c is ComboBox)&&!(c is NumericUpDown)&&!(c is DataGridView)){
                originals[c]=Source(c.Text);
                c.TextChanged+=delegate{if(applying||c.IsDisposed)return;originals[c]=Source(c.Text);applying=true;c.Text=T(originals[c]);applying=false;};
            }
            foreach(Control child in c.Controls)track(child);
            c.ControlAdded+=(s,e)=>track(e.Control);
        };
        track(root);
        Action apply=()=>{
            applying=true;
            foreach(var pair in originals)if(!pair.Key.IsDisposed){pair.Key.Text=T(pair.Value);pair.Key.Invalidate();}
            applying=false;
        };
        Changed+=apply;root.FormClosed+=delegate{Changed-=apply;};apply();
    }
    public static void Tips(Control root,ToolTip tips){
        string text=tips.GetToolTip(root);if(text.Length>0)tips.SetToolTip(root,T(Source(text)));
        foreach(Control c in root.Controls)Tips(c,tips);
    }
}

