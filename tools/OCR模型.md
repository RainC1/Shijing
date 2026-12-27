# 拾景的本地文字识别包

## 使用现成模型

在本仓库的 **Releases** 中下载全模型便携版，解压后即可使用两种增强模式。如果自行编译了拾景，关闭程序后将便携版内的 `Shijing.OCR` 文件夹复制到 `拾景.exe` 旁边。可以只保留一种模式对应的子目录。请保留目录中的字典、样图和许可文件。

```text
拾景.exe
Shijing.OCR/
  mobile/
    detect.onnx   read.onnx   keys.txt   识别样图.png   LICENSE-2.0.txt   NOTICE.txt
  server/
    detect.onnx   read.onnx   keys.txt   识别样图.png   LICENSE-2.0.txt   NOTICE.txt
```

打开「手感设置 → 图库与书架 → 试用样图」即可验证。缺少某个包时，对应按钮不可选。模型有损坏时，可切到系统快速，或重新解压原包再试。移除模型前先关闭拾景，只需移除对应的 `mobile` 或 `server` 子目录，不要动其他文件。

照片查看、图库索引和安装这些模型相互独立。安装不会扫描已有图片，也不会更新原来的图中文字索引。日常使用只需要 Windows 自带的 Windows ML 和 CPU，默认使用的系统快速模式还需要相应的 Windows 识别语言。

## 来源与处理

识别包使用 [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR) 的 PP-OCRv5，取自 PaddlePaddle 发布的 [轻量文字检测](https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx)、[轻量文字识别](https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_rec_onnx)、[高精度文字检测](https://huggingface.co/PaddlePaddle/PP-OCRv5_server_det_onnx)、[高精度文字识别](https://huggingface.co/PaddlePaddle/PP-OCRv5_server_rec_onnx)。两个包各自附有 Apache 2.0 许可和修改说明。

- [准备脚本](prepare_ocr.py) 固定了每个仓库的提交和文件 SHA-256。检测模型原样保存，识别模型保留训练参数，在输出端增加 `ArgMax` 和 `ReduceMax`，只传回最佳类别和概率，减少跨运行时传递的数据量。
- 从对应识别模型的配置文件按原顺序提取 18,383 项字符，保留全角空格和扩展字符。解码时另处理空白类别和普通空格，按 CTC 合并重复项。
- [加载逻辑](../src/OcrPack.cs) 在调用时核对检测模型、识别模型和字典的 SHA-256。版本不匹配时会提示重新安装。仅替换模型文件无法升级到其他版本。

## 从官方权重构建

本次在 Windows x64、Python 3.13.5 上验证。仅构建模型时需要这些开发依赖。在项目根目录用 PowerShell 执行下面的命令，首次获取依赖和缺失的官方模型需要联网。已有完整的 `obj\ocr12\upstream` 缓存时可以省略 `--download`。

```powershell
python.exe -m pip install --only-binary=:all: --target .\obj\ocr12\lib onnx==1.18.0 numpy==2.1.3 protobuf==5.29.3 PyYAML==6.0.2
$env:PYTHONPATH=(Resolve-Path -LiteralPath .\obj\ocr12\lib).Path
python.exe .\tools\prepare_ocr.py --download
.\build.ps1 -OutputDirectory obj\stage12
.\tests\OcrRelease.ps1 -Exe .\obj\stage12\拾景.exe -ModelRoot .\obj\stage12\Shijing.OCR
```

输出目录为 `obj\stage12\Shijing.OCR`。可用 `--kind mobile` 或 `--kind server` 单独生成一包。上面的正式版验证脚本需要两包都在，自动建立隔离副本，不使用真实图库。在准备好两套模型和程序之后，用 `.\tools\package.ps1 -SourceDirectory .\obj\stage12 -WithOcr` 生成轻量程序和两个模型压缩包。若要额外生成带画面搜索的完整版，先把 `Shijing.Model` 也放入同一输出目录并加 `-WithModel`。同名包默认不覆盖。
