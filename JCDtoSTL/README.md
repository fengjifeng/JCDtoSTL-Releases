# 构建 JCDtoSTL 4.2.5.2

使用 Windows x64、PowerShell 7 和 .NET Framework 4.x 的 64 位 C# 编译器。此目录对应 4.2.5.2 客户端。构建时需要配套的 Python 3.12 运行库，使用工作台还需要 Encrust。

1. 下载并安装 [4.2.5.2 完整包](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/tag/v4.2.5.2)，将安装目录中的 runtime 和 tools 复制到仓库根目录，与 JCDtoSTL 文件夹并列。
2. 在仓库根目录打开 PowerShell，运行下面的命令。输出文件与 runtime、tools 位于同一目录。请在独立工作副本中构建，避免覆盖日常使用的程序。

~~~powershell
$root = (Get-Location).Path
& .\JCDtoSTL\build.ps1 -OutputPath "$root\JCDtoSTL.exe"
Set-Location $root
.\JCDtoSTL.exe
~~~

- src 下的 C# 文件包含界面、转换流程、网格检查、反馈和更新。ring.py、reduce.py、csg.py 在构建时编译进主程序。
- Setup.cs 是完整安装程序。runtime.py 和 pack.py 用于整理开发运行库和打包，重新打包需要完整的开发依赖。仅重编客户端无需运行这两个脚本。
- 修改版 Encrust 单独提供，详见[首页](../README.md)。转换 JCD 所需的 JewelCAD 另行安装。
- 更新客户端包含用于验签的公钥。发布私钥、后台服务和用户数据不在仓库内。自行修改时请留意默认更新源及GitHub Issues 地址。

