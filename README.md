# JCDtoSTL · 珠宝模型转换与树脂切片

**简体中文** · **[English guide](#english-guide)** · [Download for Windows x64](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/download/v4.2.5.1/JCDtoSTL-4.2.5.1-Setup-x64.exe)

将 JewelCAD 的 JCD 款式转成 STL，检查布尔结果，再把一件或多件模型送入 Encrust 排版、加支撑和切片。已有 STL 也可以直接导入。Windows x64 免费使用，无需内测码。

**[下载 4.2.5.1 安装包](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/download/v4.2.5.1/JCDtoSTL-4.2.5.1-Setup-x64.exe)** · [最新版本](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/latest) · [提交 Bug](https://github.com/fengjifeng/JCDtoSTL-Releases/issues/new?template=bug.yml) · [Encrust 原作者 Vladimir](https://github.com/vvvlladimir) · [切片软件原项目](https://github.com/vvvlladimir/Encrust)

## 第一次使用

1. 下载文件名以 Setup-x64.exe 结尾的安装包。选择非 C 盘的本地空目录，建议用较短的英文路径，例如 D:\JCD4251。安装完成后运行 JCDtoSTL.exe。
2. **转换 JCD** 时，在右侧「布尔处理」中点「选择程序」或「更改路径」，选中本机已安装的 JewelCAD 可执行文件。只有 STL 的用户可直接添加文件。
3. 点「添加文件」或「文件夹」，在左侧选择款式，等待预览完成。左键旋转、右键平移、滚轮缩放，双击重置视角。
4. **导出前先核对**底部 XYZ 尺寸和网格提示，放大查看戒围、镶口、刻字和细小孔位。若显示「需要复核」或「部分布尔」，请先与原款对照。开边和非流形边均为零也不能保证造型完全正确。
5. 只需要 STL 时，在底部选择输出目录，点「导出 STL」，再点「打开目录」查看文件。

## 一次切片多件首饰

在左侧按住 Ctrl 逐件选择，或按 Shift 连选。只选已完成布尔的款式或直接导入的 STL，点「Encrust 工作台」，即可把它们放进同一工作台。

在工作台里选择打印机和树脂配置，排好模型，核对抬离平台高度并生成支撑。切片后逐层检查悬空区域和细小结构。若出现模型损坏提示，请先检查并修复，再核对修复后的尺寸和细节。可保存切片文件，或在支持的打印机上通过局域网发送。

## 遇到问题怎么反馈

| 入口 | 适合提交的内容 | 如何跟进 |
| --- | --- | --- |
| [GitHub 公开问题](https://github.com/fengjifeng/JCDtoSTL-Releases/issues/new?template=bug.yml) | 可复现的故障、脱敏截图、预期效果 | 在 [Issues](https://github.com/fengjifeng/JCDtoSTL-Releases/issues) 查看回复 |
| 软件顶部「提交日志」 | 本机诊断信息和问题描述 | 确认上传后，在软件目录的「反馈回执.txt」查看编号 |

软件内的日志只会在你确认后发给 d2o.cn，内容包括预览文本和问题描述，不上传模型，也不会自动创建 GitHub Issue。请先删掉日志中的客户名、文件路径等敏感信息。回执代表服务器已收到，处理进度请另行跟进。

**GitHub 内容对所有人可见。** 请勿上传客户款式、原始 JCD/STL、未经处理的日志或联系方式。报告造型问题时，可附同一角度的脱敏对照图，并标出缺失或多出的部位。

## 升级

4.2.5 及更早版本请先手动安装 4.2.5.1 到新目录，并从新目录启动。自 4.2.5.1 起，启动后空闲时会通过 GitHub Releases 检查兼容的主程序更新，校验签名和文件后自动安装并重启。也可点「检查更新」。更换运行库或工作台时请下载完整安装包。无需手动运行 .bin 或 latest.txt。

## 源码与致谢

- [JCDtoSTL 4.2.5.1 客户端源码与构建说明](JCDtoSTL/) 由泽弘珠宝提供，包括模型处理、预览、工作台接入、更新客户端和安装程序。
- 感谢 [Vladimir](https://github.com/vvvlladimir) 开发的 [Encrust](https://github.com/vvvlladimir/Encrust)。JCDtoSTL 将 STL 交给独立的 Encrust 程序处理，并把工作台窗口嵌入主界面。随附的 0.12.0 中文修改版调整了简体中文与字体、数值输入、支撑高度和打印连接等功能。
- [下载 Encrust 0.12.0 中文修改版对应源码和构建说明](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/download/v4.2.5.1/Encrust-0.12.0-zh-source.zip)。该组件沿用 AGPL-3.0-only，原作者版权和许可说明保留在压缩包内。

---

## English guide

JCDtoSTL converts JewelCAD designs into STL files for resin printing. Preview the results of Boolean operations, export the mesh, or send several pieces to Encrust for layout, support generation and slicing. You can also open existing STL files directly.

**[Download 4.2.5.1 for Windows x64](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/download/v4.2.5.1/JCDtoSTL-4.2.5.1-Setup-x64.exe)** · [Latest release](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/latest) · [Report a bug](https://github.com/fengjifeng/JCDtoSTL-Releases/issues/new?template=bug.yml) · [中文版](#第一次使用)

Free to use. No beta code required.

### Install and convert your first model

1. Run the installer ending in `Setup-x64.exe`. Choose an empty folder on a local fixed drive other than C. Use a short path with English letters and numbers, such as `D:\JCD4251`. Launch `JCDtoSTL.exe` from that folder.
2. **For JCD files**, use the Boolean panel on the right to select your installed JewelCAD executable (选择程序 or 更改路径). **For STL files**, skip this step.
3. Click **Add files** (添加文件) or **Folder** (文件夹). Select a model on the left and wait for the preview. Drag with the left mouse button to rotate or the right button to pan. Scroll to zoom and double-click to reset the view.
4. Check the XYZ dimensions and mesh warnings below the preview. Zoom in on the ring’s inner diameter, stone seats, engraving and small holes. If you see 需要复核 (review required) or 部分布尔 (partial Boolean result), compare the preview with the original design. A mesh can have zero open or non-manifold edges and still be missing a design detail.
5. To save an STL, choose the output folder at the bottom, click **Export STL** (导出 STL), then **Open folder** (打开目录).

### Slice several pieces together

In the model list, hold **Ctrl** to select individual pieces or **Shift** to select a range. Choose imported STL files or JCD designs that have finished Boolean processing. Click **Encrust workbench** (Encrust 工作台) to open them together.

Select your printer and resin profile, arrange the pieces, check the lift height above the build plate and generate supports. If Encrust flags a damaged mesh, inspect and repair it, then check the dimensions and fine details again. After slicing, review the layers for unsupported islands and delicate features. Save the sliced file or send it over the local network to a supported printer.

### Report a bug

- **[Open a public GitHub issue](https://github.com/fengjifeng/JCDtoSTL-Releases/issues/new?template=bug.yml)** to track replies. Include your app and Windows versions, steps to reproduce, the actual result and what you expected. For geometry problems, compare screenshots taken from the same angle and mark the affected area. Remove customer details and keep original models, raw logs and contact information private.
- **Send a diagnostic log** using 提交日志 at the top of the app. Review the text, remove sensitive names and paths, and describe the problem. Once you confirm, the app sends the displayed text and description to d2o.cn. Model files stay on your computer. The receipt ID in `反馈回执.txt` in the installation folder confirms delivery. This process does not create a GitHub issue.

### Updates

If you use 4.2.5 or earlier, install 4.2.5.1 manually in a new folder and launch it from there. Starting with 4.2.5.1, the app checks GitHub Releases when idle after startup. It verifies the signature and file integrity before installing a compatible main executable and restarting. You can also click **Check for updates** (检查更新).

Use the full installer for runtime or workbench changes. The updater handles `.bin` and `latest.txt` automatically.

### Source code and credits

- [JCDtoSTL client source and build instructions](JCDtoSTL/) from Zehong Jewelry cover model processing, preview, workbench integration, updates and installation.
- Thanks to [Vladimir](https://github.com/vvvlladimir), creator of [Encrust](https://github.com/vvvlladimir/Encrust). JCDtoSTL passes STL files to a separate Encrust process and embeds its workbench window.
- [Download the modified Encrust 0.12.0 source and build instructions](https://github.com/fengjifeng/JCDtoSTL-Releases/releases/download/v4.2.5.1/Encrust-0.12.0-zh-source.zip). The bundled build includes Simplified Chinese translations, font fallback, numeric entry and changes to support height and printer connectivity. Encrust remains licensed under AGPL-3.0-only. The archive retains the original copyright and license notices.
