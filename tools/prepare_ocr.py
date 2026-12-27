"""Build the optional PP-OCRv5 packs. This is a developer tool, never run by the viewer."""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
import shutil
import urllib.request

import onnx
from onnx import TensorProto as T, helper
import yaml

ROOT = Path(__file__).resolve().parents[1]
PINS = {
    "mobile_det": ("e6f4fa85f00e168c862bc462aebca69eef9b3d3d",
                   "a431985659dc921974177a95adcfbb90fd9e51989a5e04d70d0b75f597b6e61d",
                   "98069072e1b6b37d727fd9d9f11725faa46d6ea0de012f2ed26caea011c37699"),
    "mobile_rec": ("ed152b8b495f84de93cda5709d768548a9127622",
                   "da72dc72ca4dc220df0dfde68c1dedc31c58d3e76a25871122e5056227d50092",
                   "5dfeb2777f6d0db8177d8128a8acfcf6e6276dc4ac73ea3bf0dc06d6a5e85d8e"),
    "server_det": ("dcf248c4dcc064c6d030db241255f9e8fbc6733a",
                   "10803475a591f7dc623e24670fb5752ec94d39a1f8cf069aac1b6f0ce19cfc85",
                   "28fb721efc3634fc8aa677e474b9602cb815a91cf569ef357a7a553d7b3ce685"),
    "server_rec": ("b70df217f4fd99d14f970bad092cebe7d74cc4d1",
                   "d9dc333c9c7b042c6dffb8e33d72b6f65c9c1d463d0a3c2f78174fea55e94752",
                   "2c719dba044c4e2228aef8ff92f5f575394d75d24c16de096a33b7cfd902f66d"),
}
APACHE_SHA = "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"


def repo(name):
    return f"https://huggingface.co/PaddlePaddle/PP-OCRv5_{name}_onnx"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def prepare_file(path, expected, url, download):
    if not path.exists() and download:
        path.parent.mkdir(parents=True, exist_ok=True)
        temp = path.with_suffix(path.suffix + ".part")
        with urllib.request.urlopen(url, timeout=180) as response, temp.open("wb") as out:
            shutil.copyfileobj(response, out, 1024 * 1024)
        if digest(temp) != expected:
            raise ValueError(f"Unexpected download: {url}")
        temp.replace(path)
    if digest(path) != expected:
        raise ValueError(f"Input changed: {path}")


def prepare_model(source, pack, kind, task, download):
    name = kind + "_" + task
    revision, weights, config = PINS[name]
    link = repo(name) + "/resolve/" + revision + "/inference."
    model_path = source / (name + ".onnx")
    config_path = source / (name + ".yml")
    prepare_file(model_path, weights, link + "onnx?download=true", download)
    prepare_file(config_path, config, link + "yml?download=true", download)
    metadata = yaml.safe_load(config_path.read_text(encoding="utf-8"))
    if metadata["Global"]["model_name"] != "PP-OCRv5_" + name:
        raise ValueError("Unexpected recognition configuration")
    graph = onnx.load(model_path, load_external_data=False)
    if any(t.data_location == T.EXTERNAL for t in graph.graph.initializer):
        raise ValueError("Model must be self-contained")
    if task == "det":
        onnx.checker.check_model(graph)
        shutil.copyfile(model_path, pack / "detect.onnx")
        return
    labels = metadata["PostProcess"]["character_dict"]
    if len(labels) != 18383 or any(not isinstance(c, str) or not c or "\n" in c or "\r" in c for c in labels):
        raise ValueError("Unexpected CTC dictionary")
    # CTC: blank=0; preserve the order, full-width space and astral characters.
    (pack / "keys.txt").write_bytes(("\n".join(labels) + "\n").encode("utf-8"))
    # Keep the detector and all trained parameters unchanged. Return the best
    # class and probability on the CPU instead of transferring 18,385 floats
    # per timestep across the Windows Runtime boundary.
    pred = graph.graph.output[0].name
    graph.graph.node.extend([
        helper.make_node("ArgMax", [pred], ["best"], axis=2, keepdims=0),
        helper.make_node("ReduceMax", [pred], ["prob"], axes=[2], keepdims=0),
    ])
    del graph.graph.output[:]
    for label, ty in [("best", T.INT64), ("prob", T.FLOAT)]:
        graph.graph.output.append(helper.make_tensor_value_info(label, ty, ["N", "steps"]))
    onnx.checker.check_model(graph)
    (pack / "read.onnx").write_bytes(graph.SerializeToString(deterministic=True))


def build(args, kind):
    pack = args.output / kind
    pack.mkdir(parents=True, exist_ok=True)
    for task in ["det", "rec"]:
        prepare_model(args.source, pack, kind, task, args.download)
    license_path = ROOT / "发布" / "Shijing.Model" / "LICENSE-2.0.txt"
    if not license_path.exists():
        license_path = args.source / "LICENSE-2.0.txt"
    prepare_file(license_path, APACHE_SHA, "https://www.apache.org/licenses/LICENSE-2.0.txt", args.download)
    shutil.copyfile(license_path, pack / "LICENSE-2.0.txt")
    fixture = ROOT / "assets/OCR/sample.png"
    if digest(fixture) != "90e091a0828fc84236d114b177f0f7e81e2dd78e3d75908bd66353ef0fbe9c67":
        raise ValueError("Unexpected OCR test image")
    shutil.copyfile(fixture, pack / "识别样图.png")
    det, rec = kind + "_det", kind + "_rec"
    notice = f"""PaddlePaddle PP-OCRv5 ({kind}) / 拾景可选离线文字识别模型

Source and license: PaddlePaddle, PaddleOCR authors. Apache License 2.0.
See the accompanying LICENSE-2.0.txt.
https://github.com/PaddlePaddle/PaddleOCR
Detector: {repo(det)}/tree/{PINS[det][0]}
Recognizer and vocabulary: {repo(rec)}/tree/{PINS[rec][0]}

Shijing modifications (2026-12-26):
detect.onnx is the unmodified detection model.
read.onnx adds ArgMax and ReduceMax to the recognition graph to return
per-step class IDs and scores. No model parameters have been changed.
keys.txt is the ordered character list extracted from inference.yml.
The CTC blank and final ASCII space are supplied at runtime.
The sample PNG is an original Shijing test fixture and contains fictional details.

原始模型由 PaddlePaddle 提供。识别模型追加最大概率及对应类别的输出，
保留原有权重，文字检测模型未经修改。字符表来自配套识别配置文件。
"""
    (pack / "NOTICE.txt").write_bytes(notice.encode("utf-8"))
    for p in sorted(pack.iterdir()):
        print(f"{kind}/{p.name} {p.stat().st_size} {digest(p).upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=ROOT / "obj/ocr12/upstream")
    parser.add_argument("--output", type=Path, default=ROOT / "obj/stage12/Shijing.OCR")
    parser.add_argument("--download", action="store_true", help="Fetch missing files from pinned public sources")
    parser.add_argument("--kind", choices=["mobile", "server", "both"], default="both")
    opt = parser.parse_args()
    for variant in (["mobile", "server"] if opt.kind == "both" else [opt.kind]):
        build(opt, variant)
