# Markdown Reader

![Markdown Reader icon](assets/icons/markdown-reader-512.png)

一个轻量的 Windows Markdown 阅读器和编辑器，支持 GFM 预览、文件树、多标签、
本地图片、内嵌浏览器和 PDF/HTML 导出。

## 下载

普通用户可以直接从 GitHub Releases 下载可运行版本，无需安装开发环境：

- [Markdown Reader Releases](https://github.com/YuyuhongJackie/MarkdownReader/releases/latest)
- `MarkdownReader-lite-win-x64.zip`：体积小，需要 .NET 10 Desktop Runtime
- `MarkdownReader-self-contained-win-x64.zip`：包含 .NET 运行时，适合直接分发

两个版本都需要 Microsoft Edge WebView2 Runtime。Windows 10/11 通常已经自带。

## 功能

- Windows 10/11 x64，绿色便携运行
- CodeMirror 6 源码编辑与 GitHub 风格实时预览
- 文件夹目录树、多标签、最近文件和全文搜索
- 每个标签保留独立的编辑器和预览实例，切换时不重排、不串页、不硬跳滚动位置
- 多标签溢出时使用连续像素滚动，滑块不遮挡标签，并自动平滑显示当前标签
- UTF-8、UTF-16、GB18030 读取，保存时保留编码、BOM 和换行符
- 图片按钮插入、粘贴、拖入，自动保存到文档旁的 `assets/`
- 图片点击放大和滚轮缩放
- 标签栏提供两个手动同步按钮，按需双向定位源码与渲染位置
- 选择源码文本时，在渲染区用荧光绿框标出对应内容
- 可调整文件树、编辑/预览分栏和浏览器侧栏
- WebView2 内嵌浏览器，支持地址栏、前进、后退、刷新和缩放
- 导出 GitHub 风格 PDF、自包含 HTML、HTML + 资源目录
- 深色、浅色和跟随系统主题
- 外部文件修改检测

## 直接运行

构建后的程序位于 `artifacts\publish-lite` 或
`artifacts\publish-self-contained`，双击 `MarkdownReader.exe` 即可运行。

本机开发运行时，可执行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\run.ps1
```

## 构建

所有第三方 SDK、包缓存和 WebView2 组件统一放在 `C:\depends`：

```text
C:\depends\DotNet
C:\depends\Node
C:\depends\NuGet
C:\depends\WebView2
```

第一次准备依赖：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-dependencies.ps1
```

完整构建、测试和打包：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
```

输出：

```text
dist\MarkdownReader-lite-win-x64.zip
dist\MarkdownReader-self-contained-win-x64.zip
```

轻量版需要预装 .NET 10 Desktop Runtime。自包含版已经包含 .NET 运行时。
两个版本都使用系统共享的 WebView2 Runtime，以控制包体大小。

## 快捷键

| 快捷键 | 操作 |
| --- | --- |
| `Ctrl+O` | 打开文件 |
| `Ctrl+Shift+O` | 打开文件夹 |
| `Ctrl+N` | 新建文件 |
| `Ctrl+S` | 保存 |
| `Ctrl+Shift+S` | 另存为 |
| `Ctrl+F` | 当前文档搜索 |
| `Ctrl+Shift+F` | 文件夹搜索 |
| `Ctrl+E` | 聚焦编辑器 |
| `Ctrl+1` / `Ctrl+2` / `Ctrl+3` / `Ctrl+4` | 编辑 / 分栏 / 预览 / 阅读模式 |
| `Ctrl+B` | 显示或隐藏浏览器 |
| `Ctrl++` / `Ctrl+-` / `Ctrl+0` | 缩放 / 重置缩放 |

## 安全边界

Markdown 中的原始 HTML 会经过白名单过滤，脚本不会执行。图片和资源只从当前
Markdown 文件所在目录通过专用虚拟主机读取，资源处理器会阻止目录穿越。

第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
