"""Resmî MediaPipe Face Landmarker paketindeki yüz noktası modelini (Face Mesh V2, Apache-2.0) ONNX'e çevirir.

Kullanım:
  python scripts/yuz-noktasi-donustur.py <çıktı.onnx>
  python scripts/yuz-noktasi-donustur.py <çıktı.onnx> --tflite <dosya>   (indirmeden, deneme için)

Paketler: scripts/yuz-noktasi-gereksinimler.txt. Kaynak dosya SHA-256 ile doğrulanır; çevrilen model aynı
girdilerde TensorFlow Lite ile karşılaştırılır.
"""
import argparse
import hashlib
import io
import subprocess
import sys
import tempfile
import urllib.request
import zipfile
from pathlib import Path

import numpy as np

URL = ("https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/"
       "float16/1/face_landmarker.task")
TASK_SHA256 = "64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff"
MEMBER = "face_landmarks_detector.tflite"
OPSET = 17
# Nokta çıktıları örnek karenin pikselidir (0..256).
TOLERANCE = 0.05


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def download() -> bytes:
    with urllib.request.urlopen(URL, timeout=120) as response:
        task = response.read()
    actual = sha256(task)
    print(f"kaynak: {URL}\nkaynak sha256: {actual} ({len(task)} bayt)")
    if actual != TASK_SHA256:
        sys.exit(f"HATA: kaynak dosyanın özeti beklenen değil: {TASK_SHA256}")
    with zipfile.ZipFile(io.BytesIO(task)) as archive:
        print("paket içeriği:", ", ".join(archive.namelist()))
        return archive.read(MEMBER)


def canonicalize(path: Path) -> None:
    """tf2onnx bazı adlara her çalıştırmada farklı sıra numarası verir; özet sabit kalsın diye adlar
    grafikteki sıraya göre yeniden verilir."""
    import onnx

    model = onnx.load(str(path))
    graph = model.graph
    if any(node.attribute and any(a.HasField("g") or a.graphs for a in node.attribute) for node in graph.node):
        sys.exit("HATA: alt grafik içeren model beklenmiyordu")
    names = {value.name: value.name for value in [*graph.input, *graph.output]}

    def renamed(name: str) -> str:
        if not name:
            return name
        if name not in names:
            names[name] = f"t{len(names)}"
        return names[name]

    for index, node in enumerate(graph.node):
        node.name = f"n{index}"
        node.doc_string = ""
        node.input[:] = [renamed(name) for name in node.input]
        node.output[:] = [renamed(name) for name in node.output]
    # Kullanılmayan sabitler atılır; kalanlar yeni numaralarına göre sıralanır.
    constants = {}
    for tensor in graph.initializer:
        if tensor.name in names:
            tensor.name = names[tensor.name]
            constants[tensor.name] = tensor
    order = {name: index for index, name in enumerate(names.values())}
    constants = [constants[name] for name in sorted(constants, key=order.__getitem__)]
    del graph.initializer[:]
    graph.initializer.extend(constants)
    del graph.value_info[:]
    graph.name = "face_landmarks"
    graph.doc_string = model.doc_string = ""
    onnx.checker.check_model(model)
    path.write_bytes(model.SerializeToString(deterministic=True))


def compare(tflite: Path, onnx_path: Path) -> None:
    import onnxruntime
    import tensorflow as tf

    interpreter = tf.lite.Interpreter(model_path=str(tflite), num_threads=1)
    interpreter.allocate_tensors()
    inp = interpreter.get_input_details()[0]
    outputs = interpreter.get_output_details()
    session = onnxruntime.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])

    print("tflite giriş:", list(inp["shape"]), inp["dtype"].__name__)
    for o in outputs:
        print("tflite çıkış:", o["name"], list(o["shape"]))
    for i in session.get_inputs():
        print("onnx giriş:", i.name, i.shape, i.type)
    for o in session.get_outputs():
        print("onnx çıkış:", o.name, o.shape)

    names = [o.name for o in session.get_outputs()]
    if sorted(names) != sorted(o["name"] for o in outputs):
        sys.exit("HATA: çıkış adları uyuşmuyor")

    random = np.random.default_rng(7)
    worst = 0.0
    for _ in range(5):
        data = random.random(tuple(inp["shape"]), dtype=np.float32)
        interpreter.set_tensor(inp["index"], data)
        interpreter.invoke()
        converted = dict(zip(names, session.run(names, {session.get_inputs()[0].name: data})))
        for o in outputs:
            expected = interpreter.get_tensor(o["index"])
            worst = max(worst, float(np.max(np.abs(expected - converted[o["name"]]))))
    print(f"TensorFlow Lite ile en büyük fark: {worst:.6f}")
    if not worst <= TOLERANCE:
        sys.exit("HATA: çevrilen model aynı sonucu vermiyor")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--tflite", type=Path)
    arguments = parser.parse_args()

    content = arguments.tflite.read_bytes() if arguments.tflite else download()
    print(f"{MEMBER} sha256: {sha256(content)} ({len(content)} bayt)")
    arguments.output.parent.mkdir(parents=True, exist_ok=True)
    output = arguments.output.resolve()
    with tempfile.TemporaryDirectory() as folder:
        # Dosya adı modelin içine yazılabildiği için sabit tutulur.
        source = Path(folder) / MEMBER
        source.write_bytes(content)
        subprocess.run(
            [sys.executable, "-m", "tf2onnx.convert", "--tflite", MEMBER, "--output", str(output),
             "--opset", str(OPSET)],
            cwd=folder, check=True)
        canonicalize(output)
        compare(source, output)
    data = output.read_bytes()
    print(f"onnx sha256: {sha256(data)} ({len(data)} bayt)")


if __name__ == "__main__":
    main()
