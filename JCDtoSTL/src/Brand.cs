using System.Reflection;
using System.Drawing;
[assembly: AssemblyTitle("JCD 转 STL")]
[assembly: AssemblyCompany("泽弘珠宝")]
[assembly: AssemblyProduct("泽弘珠宝 JCD 转 STL")]
[assembly: AssemblyCopyright("© 泽弘珠宝　微信：13480743344")]
[assembly: AssemblyVersion("4.2.5.2")]
[assembly: AssemblyFileVersion("4.2.5.2")]
internal static class Brand {
    internal const string Credit="© 泽弘珠宝　微信：13480743344";
    internal static Bitmap Logo(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Zehong.jpg"))
        using(var image=Image.FromStream(stream))return new Bitmap(image);
    }
    internal static Bitmap WechatQr(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("WechatQR.png"))
        using(var image=Image.FromStream(stream))return new Bitmap(image);
    }
}




