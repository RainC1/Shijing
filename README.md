# 拾景 · Shijing

在 Windows 上浏览本地图片、整理素材、对比照片和阅读漫画。支持用中文描述画面找图，也能框选并复制图片里的文字。打开和分析图片都在本机完成。

**项目所有者提供的开发署名**

> 软件完全由gpt6.3astra独立开发。

程序使用的第三方字体、预训练模型和词表见下方的[组件说明](#第三方组件)。

![拾景图库，紧凑拼图模式下的六个示例相册](docs/images/albums.png)

## 开始使用

1. 在仓库的 **Releases → v1.2** 下载「全模型便携版」的 Windows x64 压缩包，约 325 MB。GitHub 自动提供的 Source code 压缩包只含源代码。
2. 将压缩包完整解压到一个可写目录，保留 `Shijing.Model` 和 `Shijing.OCR` 两个子目录，双击 `拾景.exe`。
3. 可直接拖入一张图片、一个文件夹或一部 ZIP / CBZ 漫画。按 `Ctrl + L` 可以粘贴文件夹路径。

适用于 Windows 10 / 11 64 位（x64），需要 .NET Framework 4.8 或更新的 4.x 版本。完整功能已在 Windows 11 x64 上验证。运行便携版无需安装 Python，也无需联网下载模型。

## 可以先试试

| 场景 | 操作 |
| --- | --- |
| 快速选图 | 在图库中按住空格预览，松开回到原位置。轻按空格勾选图片。 |
| 对比细节 | 勾选 2 至 9 张图，进入多图对比。可以同步缩放，也可以单独移动某一张。 |
| 整理相册 | 按 `Ctrl + G` 查看相册，切换大图或拼图。可按文件夹、自定义相册、标签或收藏夹整理。 |
| 找一张水景 | 在首页试用系统示例图，按 `Ctrl + K` 搜索「水」。也能指定参考图查找相似图片，或查找重复图片。 |
| 从截图提取文字 | 右键选择「增强文字识别」或按 `Ctrl + Shift + R`。可框选局部、切换识别模式、校对后再复制。 |
| 阅读漫画 | 打开目录或漫画包，切换连续、单页、双页和翻页方向。书架独立保存进度和书签。 |

### 本地文字识别

在「手感设置 → 图库与书架 → 试用样图」中可直接对照系统快速、轻量增强和高精度三种结果。系统快速使用 Windows 已安装的识别语言。复杂版面建议框选单栏，数字和地址请核对原图。更改右键复制的默认识别模式不会重建图库文字索引。

![对照一张虚构的取件提醒，校对轻量增强的识别结果](docs/images/ocr.png)

### 阅读书架

图库和书架可以分别管理。移除书架链接不会删除原来的漫画。下面的示例来自随测试代码生成的《月光邮局》。

![原创示例漫画《月光邮局》双页阅读](docs/images/reader.png)

更多快捷键、支持格式、数据管理和默认应用设置见 [使用说明](docs/使用说明.txt)。

## 本地数据和迁移

- 便携版首次打开时使用默认设置。使用过程中，偏好、相册链接、阅读记录、缩略图和可选的搜索索引会保存在程序目录。
- 需要控制自动收录时，在「手感设置 → 图库与书架」切换为「只手动添加」。可单独关闭缩略图缓存。
- 分享程序时请使用 Releases 中的原始压缩包。自己的安装目录可能已包含本地文件路径、缓存图片或识别文字，适合留作个人备份。

## 从源代码构建

在具有 .NET Framework 4.8 桌面组件和 Windows 系统元数据的 Windows x64 上，使用 PowerShell 在仓库根目录运行以下命令。

```powershell
.\build.ps1
.\tests\run.ps1 -SkipWindow
```

程序使用 C# 和 WPF。构建脚本调用系统编译器，输出到 `发布` 目录，并复制手册和字体许可。基础看图和系统文字识别可独立使用。要启用画面搜索和两种增强识别，可从全模型便携版中复制 `Shijing.Model` 和 `Shijing.OCR` 到程序旁边，也可以按 [画面搜索模型构建](tools/模型构建.md) 和 [OCR 模型构建](tools/OCR模型.md) 自行准备。

```powershell
# 包含 WPF 窗口的回归测试
.\tests\run.ps1

# 验证两套 OCR 模型，需两套模型均已就位
.\tests\OcrRelease.ps1

# 生成包含所有模型的单个 ZIP
.\tools\package.ps1 -AllInOne
```

窗口测试会使用系统壁纸和模拟数据。完整覆盖需要 Windows 示例壁纸、中文识别语言及模型文件。测试输出位于 `obj\qa`。单独的历史版本对比和迁移脚本还需要对应旧版便携包。打包脚本只收录指定程序、说明、许可、模型和样图，逐文件校验后输出压缩包。

## 参考过的 GitHub 项目

设计拾景时参考了下列项目的说明、更新记录、公开问题和部分源码。表中记录的是调研时关注的操作，实际随拾景分发的字体和模型列在下一节。

| 使用场景 | 参考项目 | 关注的细节 |
| --- | --- | --- |
| 打开与翻图 | [JarkViewer](https://github.com/jark006/JarkViewer) · [FlyPhotos](https://github.com/riyasy/FlyPhotos) · [PicView](https://github.com/Ruben2776/PicView) | 先显示当前图片，预读相邻图片，快速反向翻页时保持文件名与画面一致。 |
| 缩放与预览 | [Tiefsee](https://github.com/hbl917070/Tiefsee4) · [ImageGlass](https://github.com/d2phap/ImageGlass) · [qView](https://github.com/jurplel/qView) · [QuickLook](https://github.com/QL-Win/QuickLook) | 光标附近缩放、简洁工具栏、快捷预览和返回原位置。 |
| 对比与筛片 | [Lap](https://github.com/julyx10/lap) · [nomacs](https://github.com/nomacs/nomacs) | 固定参考照片、同步缩放平移、独立查看局部和标星。 |
| 图库与标签 | [LibrePhotos](https://github.com/LibrePhotos/librephotos) · [TagStudio](https://github.com/TagStudioDev/TagStudio) | 选择要收录的目录，用相册和标签组织原地保存的素材。 |
| 按内容找图 | [Local Photo Search](https://github.com/zkwi/local-photo-search) · [Umi-OCR](https://github.com/hiroi-sora/Umi-OCR) | 用一句话描述画面，用一张图寻找相似照片，或通过截图中的文字查找。 |
| 素材检索调研 | [Diffusion Toolkit](https://github.com/RupertAvery/DiffusionToolkit) · [Infinite Image Browsing](https://github.com/zanllp/infinite-image-browsing) | 调研生成图元数据、提示词和分组比较。拾景 v1.2 尚未提供生成参数检索。 |
| 漫画与长图 | [NeeView](https://github.com/neelabo/NeeView) · [OpenComic](https://github.com/ollm/OpenComic) · [SumatraPDF](https://github.com/sumatrapdfreader/sumatrapdf) | 把目录或压缩包当作书，支持双页、左右翻页、连续滚动、书签与续读。 |

后续界面设计还参考了 [Files](https://github.com/files-community/Files) 的[布局切换方式](https://www.files.community/docs/features/layout-picker)，并用 [Noto CJK](https://github.com/notofonts/noto-cjk) 比较中文黑体和宋体的显示效果。感谢这些项目的维护者和贡献者。

## 第三方组件

| 组件 | 用途与说明 |
| --- | --- |
| [霞鹜 975 圆体](https://github.com/lxgw/975Yuan) | 内嵌可选界面字体，保留 [SIL Open Font License](assets/LXGW975Yuan/OFL.txt)。 |
| [Chinese-CLIP RN50](https://huggingface.co/OFA-Sys/chinese-clip-rn50) | 中文画面搜索和以图搜图。参见 [来源与转换记录](tools/MODEL-NOTICE.txt)。 |
| [PaddleOCR · PP-OCRv5](https://github.com/PaddlePaddle/PaddleOCR) | 文字定位和识别，提供轻量与高精度两套模型。参见 [来源与处理方式](tools/OCR模型.md)。 |

模型和词表的许可及修改说明随对应模型目录分发。
