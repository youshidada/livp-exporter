# LIVP 照片 / 视频导出

Windows 桌面小工具，支持拖入 LIVP、普通照片或整个文件夹，批量提取动态照片中的视频和照片。

## 下载与使用

在仓库的 [Releases](https://github.com/youshidada/livp-exporter/releases/latest) 页面下载 `LIVP-Exporter.exe`，双击运行。无需安装 Python 或 FFmpeg。运行环境为 Windows 和 .NET Framework 4.5 或以上版本。

1. 拖入文件或文件夹，也可以点击“添加文件”。
2. 选择 LIVP 导出为“视频”或“照片”。
3. 选择保存文件夹，点击“开始导出”。

| 输入 | 视频模式 | 照片模式 |
| --- | --- | --- |
| LIVP | 提取原视频 | 提取原照片 |
| 普通照片 | 原样移动到保存文件夹 | 原样移动到保存文件夹 |

**普通照片会从原位置移走。LIVP 源文件会保留。** 同名文件自动编号，已经位于保存文件夹内的照片保持原位。

## 功能

- 拖入多个文件或文件夹，自动扫描子文件夹。
- 保留原始格式、画质和声音；视频支持 MOV、MP4、M4V。
- 照片支持 JPG、JPEG、JFIF、HEIC、HEIF、PNG、WebP、AVIF、BMP、GIF、TIF、TIFF、DNG。
- 同一批 LIVP 可以先导出视频，再切换模式导出照片。
- 重复添加去重、同名输出自动编号、进度显示、失败提示和停止任务。
- 记住上次的保存位置，全部处理在本机完成。

本工具提取原文件，不转换编码：HEIC 不会自动变成 JPG，MOV 不会自动变成 MP4。查看或播放需要软件支持相应格式。

完整说明见 [使用说明.md](使用说明.md)。

## 从源码编译

在项目文件夹运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

输出为项目文件夹内的 `LIVP视频导出.exe`。构建脚本使用本机 .NET Framework C# 编译器。

## 验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tests\run.ps1
```

自动检查使用合成文件，覆盖原始内容提取、照片移动、中文路径、文件重名、取消处理、异常输入和源文件保护等行为。测试文件保存在 `Tests/artifacts/`，不会上传到仓库。
