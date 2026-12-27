"""Build the optional CPU pack from the pinned OFA-Sys Chinese-CLIP RN50 checkpoint.

Python 3, NumPy, ONNX 1.18 are build tools only. The viewer uses Windows ML.
No PyTorch install, arbitrary checkpoint code, internet access, or user pictures.
"""
from collections import OrderedDict
import argparse
import hashlib
import io
from pathlib import Path
import pickle
import shutil
import sys
import zipfile

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "obj" / "onnx-lib"))
import numpy as np
import onnx
from onnx import helper, numpy_helper, TensorProto as T

INPUTS = {
    "clip_cn_rn50.pt": "b196ee3ee528b70be1158ab1aafb1d2f1c801ad2d9ffb3bae31b0d305f82fc88",
    "vocab.txt": "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c",
    "LICENSE-2.0.txt": "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",
    "MIT-LICENSE.txt": "aaaac89467b2ed90ff9dedb180c43a9007b96cab2396ae5991568fc1940a49b6",
}


def checksum(path):
    digest = hashlib.sha256()
    with path.open("rb") as src:
        for chunk in iter(lambda: src.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


class Weights(pickle.Unpickler):
    """Only read contiguous arrays from the verified archive."""

    def __init__(self, z):
        super().__init__(io.BytesIO(z.read("archive/data.pkl")))
        self.z = z

    def persistent_load(self, info):
        tag, dtype, key, _, length = info
        if tag != "storage" or not key.isdigit() or dtype not in ("<i8", "<f4"):
            raise ValueError("Unexpected storage")
        return np.frombuffer(self.z.read("archive/data/" + key), dtype=dtype, count=length)

    @staticmethod
    def tensor(storage, offset, size, strides, *_):
        values = storage[offset:offset + int(np.prod(size))].reshape(size)
        if any(s != v * storage.itemsize and dim != 1 for s, v, dim in zip(values.strides, strides, size)):
            raise ValueError("Checkpoint has non-contiguous tensors")
        return values

    def find_class(self, module, name):
        return {("collections", "OrderedDict"): OrderedDict,
                ("torch", "FloatStorage"): "<f4", ("torch", "LongStorage"): "<i8",
                ("torch._utils", "_rebuild_tensor_v2"): self.tensor}[module, name]


class Graph:
    def __init__(self, weights, compact):
        self.w = weights
        self.nodes = []
        self.init = []
        self.compact = compact

    def op(self, op, *inputs, **attrs):
        name = "y" + str(len(self.nodes))
        self.nodes.append(helper.make_node(op, inputs, [name], **attrs))
        return name

    def const(self, data, dtype=np.float32):
        value = np.array(data, dtype=dtype)
        half = self.compact and value.dtype == np.float32 and value.size >= 4096
        key = "k" + str(len(self.init))
        if half:
            value = value.astype(np.float16)
        self.init.append(numpy_helper.from_array(value, key))
        return self.op("Cast", key, to=T.FLOAT) if half else key

    def shape(self, x, *dims):
        return self.op("Reshape", x, self.const(dims, np.int64))

    def linear(self, x, key):
        product = self.op("MatMul", x, self.const(self.w[key + ".weight"].T))
        return self.op("Add", product, self.const(self.w[key + ".bias"]))

    def attention(self, q, k, v, heads, count, queries, mask=None):
        def split(tensor, length, order):
            return self.op("Transpose", self.shape(tensor, length, heads, 64), perm=order)
        q = split(q, queries, [1, 0, 2])
        k = split(k, count, [1, 2, 0])
        v = split(v, count, [1, 0, 2])
        scores = self.op("MatMul", self.op("Mul", q, self.const([0.125])), k)
        if mask is not None:
            scores = self.op("Add", scores, mask)
        mixed = self.op("MatMul", self.op("Softmax", scores, axis=2), v)
        return self.shape(self.op("Transpose", mixed, perm=[1, 0, 2]), queries, heads * 64)

    def vision(self):
        def conv(x, kernel, norm, stride=1):
            # Fold inference-time batch normalization into Conv.
            kernel = self.w[kernel + ".weight"]
            factor = self.w[norm + ".weight"] / np.sqrt(self.w[norm + ".running_var"] + np.float32(1e-5))
            bias = self.w[norm + ".bias"] - self.w[norm + ".running_mean"] * factor
            pad = int(kernel.shape[-1]) // 2
            return self.op("Conv", x, self.const(kernel * factor[:, None, None, None]),
                           self.const(bias), pads=[pad] * 4, strides=[stride] * 2)

        def pool(x):
            return self.op("AveragePool", x, kernel_shape=[2, 2], strides=[2, 2])

        x = "pixels"
        for i in ("1", "2", "3"):
            x = self.op("Relu", conv(x, "visual.conv" + i, "visual.bn" + i, 2 if i == "1" else 1))
        x = pool(x)
        for stage, count in enumerate((3, 4, 6, 3), start=1):
            for block in range(count):
                name = f"visual.layer{stage}.{block}."
                skip = x
                for i in ("1", "2"):
                    x = self.op("Relu", conv(x, name + "conv" + i, name + "bn" + i))
                if stage > 1 and block == 0:
                    x, skip = pool(x), pool(skip)
                x = conv(x, name + "conv3", name + "bn3")
                if block == 0:
                    skip = conv(skip, name + "downsample.0", name + "downsample.1")
                x = self.op("Relu", self.op("Add", x, skip))

        # Only the pooled token's output is used, so one query suffices.
        name = "visual.attnpool."
        spatial = self.op("Transpose", self.shape(x, 2048, 49), perm=[1, 0])
        summary = self.op("ReduceMean", spatial, axes=[0], keepdims=1)
        tokens = self.op("Concat", summary, spatial, axis=0)
        tokens = self.op("Add", tokens, self.const(self.w[name + "positional_embedding"]))
        first = self.op("Gather", tokens, self.const([0], np.int64), axis=0)
        x = self.attention(self.linear(first, name + "q_proj"), self.linear(tokens, name + "k_proj"),
                           self.linear(tokens, name + "v_proj"), 32, 50, 1)
        return self.linear(x, name + "c_proj")

    def norm(self, x, name):
        def mean(t):
            return self.op("ReduceMean", t, axes=[1], keepdims=1)
        centered = self.op("Sub", x, mean(x))
        variance = mean(self.op("Mul", centered, centered))
        scale = self.op("Sqrt", self.op("Add", variance, self.const([1e-12])))
        values = self.op("Div", centered, scale)
        scaled = self.op("Mul", values, self.const(self.w[name + ".weight"]))
        return self.op("Add", scaled, self.const(self.w[name + ".bias"]))

    def language(self):
        length = 52
        name = "bert.embeddings."
        word = self.op("Gather", self.const(self.w[name + "word_embeddings.weight"]), "tokens", axis=0)
        pos = self.w[name + "position_embeddings.weight"][:length] + self.w[name + "token_type_embeddings.weight"][0]
        x = self.norm(self.op("Add", word, self.const(pos)), name + "LayerNorm")
        pad = self.op("Equal", "tokens", self.const([0], np.int64))
        mask = self.op("Mul", self.op("Cast", pad, to=T.FLOAT), self.const([-10000]))
        for i in range(3):
            layer = f"bert.encoder.layer.{i}."
            q, k, v = [self.linear(x, layer + "attention.self." + key) for key in ("query", "key", "value")]
            merged = self.attention(q, k, v, 12, length, length, mask)
            projected = self.linear(merged, layer + "attention.output.dense")
            x = self.norm(self.op("Add", x, projected), layer + "attention.output.LayerNorm")
            z = self.linear(x, layer + "intermediate.dense")
            erf = self.op("Erf", self.op("Mul", z, self.const([2 ** -0.5])))
            gelu = self.op("Mul", self.op("Mul", z, self.const([0.5])), self.op("Add", erf, self.const([1])))
            x = self.norm(self.op("Add", x, self.linear(gelu, layer + "output.dense")), layer + "output.LayerNorm")
        cls = self.op("Gather", x, self.const([0], np.int64), axis=0)
        return self.op("MatMul", cls, self.const(self.w["text_projection"]))

    def write(self, path, vision):
        if vision:
            source = helper.make_tensor_value_info("pixels", T.FLOAT, [1, 3, 224, 224])
            vector = self.vision()
        else:
            source = helper.make_tensor_value_info("tokens", T.INT64, [52])
            vector = self.language()
        self.nodes.append(helper.make_node("Identity", [vector], ["vector"]))
        output = helper.make_tensor_value_info("vector", T.FLOAT, [1, 1024])
        graph = helper.make_graph(self.nodes, "Chinese-CLIP-RN50", [source], [output], self.init)
        model = helper.make_model(graph, producer_name="Shijing", opset_imports=[helper.make_opsetid("", 9)])
        model.ir_version = 4
        onnx.checker.check_model(model, full_check=True)
        onnx.save_model(model, str(path))
        print(path.name, path.stat().st_size, checksum(path))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", type=Path, default=ROOT / "obj" / "clip-source")
    parser.add_argument("--output", type=Path, default=ROOT / "obj" / "clip-pack" / "Shijing.Model")
    parser.add_argument("--float32", action="store_true")
    args = parser.parse_args()
    for file, expected in INPUTS.items():
        if checksum(args.input / file) != expected:
            raise ValueError("Unrecognized input " + file)
    with zipfile.ZipFile(args.input / "clip_cn_rn50.pt") as archive:
        weights = Weights(archive).load()["state_dict"]
    weights = {name.removeprefix("module."): array for name, array in weights.items()}
    args.output.mkdir(exist_ok=True, parents=True)
    for name, vision in (("image.onnx", True), ("text.onnx", False)):
        Graph(weights, not args.float32).write(args.output / name, vision)
    for name in ("vocab.txt", "LICENSE-2.0.txt", "MIT-LICENSE.txt"):
        shutil.copyfile(args.input / name, args.output / name)
    shutil.copyfile(ROOT / "tools" / "MODEL-NOTICE.txt", args.output / "NOTICE.txt")


if __name__ == "__main__":
    main()
