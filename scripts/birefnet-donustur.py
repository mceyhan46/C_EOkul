"""Resmî BiRefNet lite matting ağırlıklarını (MIT) sabit giriş boyutlu ONNX'e çevirir.

Kullanım:
  python scripts/birefnet-donustur.py <çıktı.onnx>
  python scripts/birefnet-donustur.py <çıktı.onnx> --agirlik <dosya.pth> --kod <klasör>   (indirilmiş dosyalarla; .pth veya .safetensors)

Hazır yayımlanan ONNX dosyaları kullanılmaz: biçim değiştiren evrişim (deformable convolution) orada onlarca küçük
işleme açıldığı için bellek tüketimi çok yüksektir. Burada ONNX'in kendi DeformConv işlemi yazılır.

Ağırlıklar dosya küçülsün diye 16 bit saklanır; ONNX Runtime yüklerken 32 bite çevirir. Çevrilen model aynı girdide
PyTorch ile karşılaştırılır. Paketler: scripts/birefnet-gereksinimler.txt.
"""
import argparse
import hashlib
import shutil
import subprocess
import sys
import tempfile
import urllib.request
from pathlib import Path

import numpy as np

REPOSITORY = "https://github.com/ZhengPeng7/BiRefNet"
COMMIT = "f7079632d681ecf12161fcea8905682934e59e51"
# Saç teli (matting) için eğitilmiş lite ağırlıkları; sabit sürüm. Mimari genel lite ile aynıdır (swin_v1_t).
WEIGHTS_URL = ("https://huggingface.co/ZhengPeng7/BiRefNet_lite-matting/resolve/"
               "99c33412e3f58e1f33187abdc8c435c645243690/model.safetensors")
WEIGHTS_SHA256 = "ce8bcfc045e336322c0424a5863dcfb7e9ce8fed0a5fd4d1b2b20adf12d97243"
# config.py'deki omurga seçim listesinin sonu; "lite" sürüm için 3 yerine 6 (swin_v1_t) seçilir.
BACKBONE_CHOICE = "'dino_v3_b', 'dino_v3_s_plus', 'dino_v3_s',\n        ][3]"
SIZE = 1024
OPSET = 19
# Maske 0..1 aralığındadır. 16 bit ağırlığın ve çevirmenin yol açabileceği fark sınırlıdır.
MEAN_TOLERANCE = 0.002
CHANGED_TOLERANCE = 0.002


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def prepare_code(source: Path | None, folder: Path) -> Path:
    code = folder / "birefnet"
    if source:
        shutil.copytree(source, code, ignore=shutil.ignore_patterns(".git"))
    else:
        subprocess.run(["git", "init", "-q", str(code)], check=True)
        subprocess.run(["git", "-C", str(code), "fetch", "-q", "--depth", "1", REPOSITORY, COMMIT], check=True)
        subprocess.run(["git", "-C", str(code), "checkout", "-q", "FETCH_HEAD"], check=True)
    config = code / "config.py"
    text = config.read_text(encoding="utf-8")
    if text.count(BACKBONE_CHOICE) != 1:
        sys.exit("HATA: config.py beklenen biçimde değil")
    config.write_text(text.replace(BACKBONE_CHOICE, BACKBONE_CHOICE[:-3] + "[6]"), encoding="utf-8")
    return code


def register_deform_conv() -> None:
    """torchvision'ın deform_conv2d işlemini ONNX DeformConv olarak yazar."""
    from torch.onnx import register_custom_op_symbolic, symbolic_helper

    @symbolic_helper.parse_args("v", "v", "v", "v", "v", "i", "i", "i", "i", "i", "i", "i", "i", "b")
    def deform_conv(g, x, weight, offset, mask, bias, stride_h, stride_w, pad_h, pad_w, dilation_h, dilation_w,
                    groups, offset_groups, use_mask):
        if not use_mask:
            raise ValueError("maskesiz deform_conv2d beklenmiyordu")
        return g.op("DeformConv", x, weight, offset, bias, mask,
                    strides_i=[stride_h, stride_w], pads_i=[pad_h, pad_w, pad_h, pad_w],
                    dilations_i=[dilation_h, dilation_w], group_i=groups, offset_group_i=offset_groups)

    register_custom_op_symbolic("torchvision::deform_conv2d", deform_conv, OPSET)


def halve_weights(path: Path) -> None:
    """Büyük ondalıklı sabitleri 16 bite indirir ve kullanıldıkları yerden önce 32 bite çevirir."""
    import onnx
    from onnx import TensorProto, helper, numpy_helper

    model = onnx.load(str(path))
    graph = model.graph
    casts = []
    for tensor in graph.initializer:
        if tensor.data_type != TensorProto.FLOAT or int(np.prod(tensor.dims)) < 1024:
            continue
        values = numpy_helper.to_array(tensor)
        if np.abs(values).max() > 60000:
            continue
        name = tensor.name
        half = numpy_helper.from_array(values.astype(np.float16), name + "_16")
        tensor.CopyFrom(half)
        casts.append(helper.make_node("Cast", [name + "_16"], [name], name=name + "_32", to=TensorProto.FLOAT))
    nodes = [*casts, *graph.node]
    del graph.node[:]
    graph.node.extend(nodes)
    del graph.value_info[:]
    onnx.checker.check_model(model)
    path.write_bytes(model.SerializeToString(deterministic=True))
    print(f"16 bite indirilen sabit: {len(casts)}")


def compare(model, onnx_path: Path, size: int) -> None:
    import onnxruntime
    import torch

    options = onnxruntime.SessionOptions()
    session = onnxruntime.InferenceSession(str(onnx_path), options, providers=["CPUExecutionProvider"])
    print("onnx giriş:", [(i.name, i.shape) for i in session.get_inputs()],
          "çıkış:", [(o.name, o.shape) for o in session.get_outputs()])
    random = np.random.default_rng(7)
    # Düz gürültüde maske anlamsızdır; yapılı bir girdi (yumuşak lekeler ve keskin bir gövde) kullanılır.
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / size
    body = (((xx - 0.5) / 0.22) ** 2 + ((yy - 0.35) / 0.28) ** 2 < 1) | (((xx - 0.5) / 0.42) ** 2 + (yy - 1) ** 2 / 0.16 < 1)
    image = np.stack([0.8 - 0.1 * xx, 0.8 - 0.1 * yy, 0.75 + 0.1 * xx])
    image = np.where(body, np.array([0.25, 0.18, 0.15], np.float32)[:, None, None], image)
    image = image + random.normal(0, 0.02, image.shape)
    mean = np.array([0.485, 0.456, 0.406], np.float32)[:, None, None]
    std = np.array([0.229, 0.224, 0.225], np.float32)[:, None, None]
    data = ((image - mean) / std).astype(np.float32)[None]
    with torch.inference_mode():
        expected = model(torch.from_numpy(data)).numpy()
    actual = session.run(None, {session.get_inputs()[0].name: data})[0]
    difference = np.abs(expected - actual)
    changed = float(np.mean(difference > 0.1))
    print(f"PyTorch ile fark: ortalama {difference.mean():.6f}, en büyük {difference.max():.4f}, "
          f"0,1'den büyük piksel oranı {changed:.6f}; maske ortalaması {expected.mean():.3f}")
    if not (difference.mean() <= MEAN_TOLERANCE and changed <= CHANGED_TOLERANCE):
        sys.exit("HATA: çevrilen model aynı sonucu vermiyor")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--agirlik", type=Path)
    parser.add_argument("--kod", type=Path)
    arguments = parser.parse_args()

    arguments.output.parent.mkdir(parents=True, exist_ok=True)
    output = arguments.output.resolve()
    with tempfile.TemporaryDirectory() as folder:
        weights = arguments.agirlik
        if not weights:
            weights = Path(folder) / "birefnet-lite-matting.safetensors"
            print(f"indiriliyor: {WEIGHTS_URL}")
            urllib.request.urlretrieve(WEIGHTS_URL, weights)
        actual = sha256(weights)
        print(f"ağırlık sha256: {actual} ({weights.stat().st_size} bayt)")
        if actual != WEIGHTS_SHA256:
            sys.exit(f"HATA: ağırlık dosyasının özeti beklenen değil: {WEIGHTS_SHA256}")

        sys.path.insert(0, str(prepare_code(arguments.kod, Path(folder))))
        import torch
        from models.birefnet import BiRefNet
        from utils import check_state_dict

        torch.manual_seed(0)
        network = BiRefNet(bb_pretrained=False)
        if network.config.bb != "swin_v1_t":
            sys.exit(f"HATA: omurga swin_v1_t değil: {network.config.bb}")
        if weights.suffix == ".safetensors":
            from safetensors.torch import load_file
            state = load_file(str(weights))
        else:
            state = torch.load(weights, map_location="cpu", weights_only=True)
        network.load_state_dict(check_state_dict(state))

        class Mask(torch.nn.Module):
            def __init__(self):
                super().__init__()
                self.network = network

            def forward(self, image):
                return self.network(image)[-1].sigmoid()

        model = Mask().eval()
        register_deform_conv()
        with torch.inference_mode():
            torch.onnx.export(
                model, torch.zeros(1, 3, SIZE, SIZE), str(output), opset_version=OPSET, dynamo=False,
                input_names=["input_image"], output_names=["mask"],
                # Dışa aktarırken hesap yapılmaz: katman birleştirmesi işlemciye göre son basamakta farklı sayı
                # üretir ve dosya özeti tutmaz. Aynı birleştirmeyi ONNX Runtime modeli yüklerken yapar.
                do_constant_folding=False, training=torch.onnx.TrainingMode.PRESERVE)
        halve_weights(output)
        compare(model, output, SIZE)
    print(f"onnx sha256: {sha256(output)} ({output.stat().st_size} bayt)")


if __name__ == "__main__":
    main()
