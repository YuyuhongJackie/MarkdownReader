# Markdown Reader

这是一个用于验证编辑、预览、图片和导出流程的样例文档。

## 功能检查

- [x] GitHub Flavored Markdown
- [x] 表格与任务列表
- [x] 本地图片
- [x] 代码高亮
- [ ] PDF 与 HTML 导出

| 项目 | 状态 | 说明 |
| --- | --- | --- |
| 编辑 | 完成 | CodeMirror 6 |
| 预览 | 完成 | GitHub Markdown CSS |
| 浏览器 | 完成 | WebView2 侧边栏 |

> 文档修改后使用 `Ctrl+S` 保存。

```csharp
var reader = new MarkdownReader();
reader.Open("README.md");
Console.WriteLine("Hello, Markdown!");
```

## 本地图片

![应用界面](assets/app-preview.png)

## 中文排版

轻量、清晰、可修改，并且尽量不打扰阅读。
