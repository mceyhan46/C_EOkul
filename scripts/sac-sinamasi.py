"""Saç teli sınaması: yapay (alfası bilinen) teller eklenmiş sahnelerde model ve bölge seçimlerini ölçer.

Kullanım: python sac.py --yunet Y.onnx --kaynak astronaut.png --cikti KLASOR --model ad=dosya.onnx [...]
          [--bolge simdiki,dar] [--gercek foto.jpg ...] [--maske-modeli ad]
"""
import argparse
import json
import time
from pathlib import Path

import cv2
import numpy as np
import onnxruntime as ort

MEAN = np.array([0.485, 0.456, 0.406], np.float32)
STD = np.array([0.229, 0.224, 0.225], np.float32)


class Model:
    def __init__(self, path):
        options = ort.SessionOptions()
        options.enable_cpu_mem_arena = False
        options.enable_mem_pattern = False
        self.session = ort.InferenceSession(str(path), options, providers=["CPUExecutionProvider"])
        self.cache = {}

    def __call__(self, bgr):
        h, w = bgr.shape[:2]
        x = cv2.resize(bgr, (1024, 1024), interpolation=cv2.INTER_AREA if min(h, w) > 1024 else cv2.INTER_LINEAR)
        key = hash(x.tobytes())
        if key not in self.cache:
            t = ((x[..., ::-1].astype(np.float32) / 255 - MEAN) / STD).transpose(2, 0, 1)[None]
            self.cache[key] = self.session.run(None, {self.session.get_inputs()[0].name: t.astype(np.float32)})[0][0, 0]
        return self.cache[key]


def face_of(image, yunet):
    h, w = image.shape[:2]
    scale = min(1.0, 640 / max(h, w))
    small = cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
    detector = cv2.FaceDetectorYN.create(yunet, "", (small.shape[1], small.shape[0]), 0.6)
    faces = detector.detect(small)[1]
    best = max(faces, key=lambda f: f[2] * f[3])
    return tuple(float(v) / scale for v in best[:4])  # x, y, genişlik, yükseklik


def unit_of(face):
    return 0.5 * (face[3] + 1.25 * face[2])


def crop_of(face, head_top):
    x, y, w, h = face
    u = unit_of(face)
    top = y - 0.35 * u if head_top is None else min(head_top, y - 0.01 * u)
    height = max((y + h - top) / 0.70, w / (133 / 171 * 0.76))
    width = height * 133 / 171
    return (x + w / 2 - width / 2, top - 0.03 * height, width, height)


def clip(l, t, r, b, shape):
    return (max(0, int(np.floor(l))), max(0, int(np.floor(t))),
            min(shape[1], int(np.ceil(r))), min(shape[0], int(np.ceil(b))))


def region_current(face, crop, shape):
    x, y, w, h = face
    u, cx = unit_of(face), x + w / 2
    cl, ct, cw, ch = crop
    return clip(min(cl - .1 * cw, cx - 2 * u), min(ct - .1 * ch, y - 1.2 * u),
                max(cl + 1.1 * cw, cx + 2 * u), max(ct + 1.1 * ch, y + h + 1.6 * u), shape)


def region_tight(face, crop, shape, headroom):
    """Kırpmayı küçük bir payla saran kare; ilk geçişte baş üstünde yer bırakılır."""
    x, y, w, h = face
    u = unit_of(face)
    cl, ct, cw, ch = crop
    top = min(ct - .06 * ch, y - headroom * u) if headroom else ct - .06 * ch
    bottom = ct + 1.06 * ch
    side = max(bottom - top, 1.12 * cw)
    cx = cl + cw / 2
    return clip(cx - side / 2, top, cx + side / 2, top + side, shape)


def clean(alpha, face, region, scale, low, width_, threshold):
    """Programdaki düzey ayarı ve yüzün sahibini bırakma."""
    a = np.clip((np.clip(alpha, 0, 1) - low) / width_, 0, 1).astype(np.float32)
    x, y, w, h = face
    cx, cy = int((x + w / 2 - region[0]) * scale), int((y + h / 2 - region[1]) * scale)
    mask = (a >= threshold).astype(np.uint8)
    count, labels = cv2.connectedComponents(mask, connectivity=8)
    label = labels[min(max(cy, 0), a.shape[0] - 1), min(max(cx, 0), a.shape[1] - 1)]
    if label == 0:
        return a, None
    person = (labels == label).astype(np.uint8)
    reach = max(3, int(0.08 * w * scale))
    element = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * reach + 1, 2 * reach + 1))
    grown = cv2.dilate(person, element)
    columns = np.abs(np.arange(a.shape[1]) - cx) < 0.6 * w * scale
    rows = np.where(person[:cy][:, columns].any(1))[0]
    head_top = None if rows.size == 0 else rows[0] / scale + region[1]
    return a * grown, head_top


def run(model, image, face, how):
    """Döner: bölge, çalışma ölçeği, çalışma görüntüsü, maske, kırpma."""
    crop = crop_of(face, None)
    passes = {"simdiki": ["current"], "dar": ["first"], "dar2": ["first", "second"]}[how.split("+")[0]]
    soft = how.endswith("+yumusak")
    for step in passes:
        region = (region_current(face, crop, image.shape) if step == "current"
                  else region_tight(face, crop, image.shape, 1.0 if step == "first" else None))
        l, t, r, b = region
        view = image[t:b, l:r]
        scale = min(1.0, 684 / crop[3]) if step == "current" else min(1.0, 1024 / max(view.shape[:2]))
        work = cv2.resize(view, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA) if scale < 1 else view.copy()
        source = work if step == "current" else view
        alpha = cv2.resize(model(source), (work.shape[1], work.shape[0]), interpolation=cv2.INTER_CUBIC)
        low, width_, threshold = (0.02, 0.96, 0.15) if soft else (0.04, 0.92, 0.5)
        alpha, head_top = clean(alpha, face, region, scale, low, width_, threshold)
        crop = crop_of(face, head_top)
    return region, scale, work, alpha, crop


def composite(work, alpha, unit):
    image = work.astype(np.float32) / 255
    a = alpha[..., None]
    f, b = image.copy(), image.copy()
    for radius in (max(3, int(unit * .5) | 1), 7):
        k = (radius, radius)
        blur = lambda v: cv2.blur(v, k)
        ma = blur(alpha)[..., None]
        mf = blur(f * a) / (ma + 1e-5)
        b = blur(b * (1 - a)) / (1 - ma + 1e-5)
        f = np.clip(mf + a * (image - a * mf - (1 - a) * b), 0, 1)
    return ((f * a + (1 - a)) * 255).clip(0, 255).astype(np.uint8)


def to_crop(picture, region, scale, crop, size=(133, 171), fill=255):
    """Çalışma görüntüsünden kırpmayı hedef boyuta alan ortalamasıyla indirir."""
    cl, ct, cw, ch = crop
    big = (size[0] * 4, size[1] * 4)
    matrix = np.float32([[cw / big[0] * scale, 0, (cl - region[0]) * scale],
                         [0, ch / big[1] * scale, (ct - region[1]) * scale]])
    large = cv2.warpAffine(picture, matrix, big, flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP,
                           borderMode=cv2.BORDER_CONSTANT, borderValue=(fill,) * 3)
    return cv2.resize(large, size, interpolation=cv2.INTER_AREA)


def scenes(source, mask_model):
    """Kamu malı portreden yüksek çözünürlüklü öğrenci fotoğrafı benzeri sahneler; tellerin alfası kesindir."""
    portrait = cv2.imread(source)[0:420, 80:380]
    base = cv2.resize(portrait, (1500, 2100), interpolation=cv2.INTER_CUBIC)
    alpha = np.clip((mask_model(base) - 0.04) / 0.92, 0, 1)
    alpha = cv2.resize(alpha, (1500, 2100), interpolation=cv2.INTER_CUBIC).clip(0, 1)
    solid = (alpha > 0.5).astype(np.uint8)
    contours = cv2.findContours(solid, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0]
    outline = max(contours, key=cv2.contourArea)[:, 0, :]
    hair = outline[(outline[:, 1] < 750) & (outline[:, 0] > 150) & (outline[:, 0] < 1350)]
    centre = np.array([750.0, 600.0])
    result = {}
    walls = {"acik-duvar": (200, 205, 205), "mavi-duvar": (190, 150, 105), "koyu-duvar": (70, 75, 80)}
    for index, (name, colour) in enumerate(walls.items()):
        rng = np.random.default_rng(11 + index)
        s = 4
        strand_alpha = np.zeros((2100 * s, 1500 * s), np.uint8)
        strand_colour = np.zeros((2100, 1500, 3), np.float32)
        weight = np.zeros((2100, 1500), np.float32)
        for point in hair[rng.choice(len(hair), 260, replace=False)]:
            outward = point - centre
            outward /= np.linalg.norm(outward)
            inward = point - outward * 14
            length = rng.uniform(25, 130)
            turn = rng.normal(0, 0.7)
            rotation = np.array([[np.cos(turn), -np.sin(turn)], [np.sin(turn), np.cos(turn)]])
            middle = point + rotation @ outward * length * 0.55
            end = middle + rotation @ rotation @ outward * length * 0.45 + [0, rng.uniform(0, 30)]
            ts = np.linspace(0, 1, 40)[:, None]
            curve = (1 - ts) ** 2 * inward + 2 * (1 - ts) * ts * middle + ts ** 2 * end
            thickness = rng.uniform(1.2, 5.0)
            ix, iy = np.clip(inward.astype(int), 0, [1499, 2099])
            shade = base[max(iy - 4, 0):iy + 5, max(ix - 4, 0):ix + 5].reshape(-1, 3).mean(0) * rng.uniform(0.75, 1.0)
            one = np.zeros((2100, 1500), np.uint8)
            for k in range(len(curve) - 1):
                part = max(1, int(round(thickness * s * (1 - 0.6 * k / len(curve)))))
                p0, p1 = (curve[k] * s).astype(int), (curve[k + 1] * s).astype(int)
                cv2.line(strand_alpha, tuple(map(int, p0)), tuple(map(int, p1)), 255, part, cv2.LINE_8)
                cv2.line(one, tuple(map(int, curve[k])), tuple(map(int, curve[k + 1])), 255,
                         int(thickness) + 3, cv2.LINE_8)
            strand_colour[one > 0] = shade
            weight[one > 0] = 1
        strands = cv2.resize(strand_alpha, (1500, 2100), interpolation=cv2.INTER_AREA).astype(np.float32) / 255
        strand_colour[weight == 0] = (40, 60, 80)
        wall = np.empty((2100, 1500, 3), np.float32)
        wall[:] = colour
        wall *= (1.06 - 0.12 * np.linspace(0, 1, 1500))[None, :, None]
        wall += cv2.GaussianBlur(rng.normal(0, 9, (2100, 1500)).astype(np.float32), (0, 0), 3)[..., None]
        picture = wall * (1 - strands[..., None]) + strand_colour * strands[..., None]
        picture = picture * (1 - alpha[..., None]) + base * alpha[..., None]
        picture += rng.normal(0, 1.5, (2100, 1500, 1))
        picture = picture.clip(0, 255).astype(np.uint8)
        picture = cv2.imdecode(cv2.imencode(".jpg", picture, [cv2.IMWRITE_JPEG_QUALITY, 93])[1], 1)
        truth = 1 - (1 - alpha) * (1 - strands)
        near = cv2.dilate(solid, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (9, 9)))
        far = cv2.dilate(solid, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (301, 301)))
        head = np.zeros_like(solid)
        head[:800] = 1
        tel = (strands > 0.6) & (near == 0) & (head == 1)
        zemin = (strands < 0.02) & (near == 0) & (far == 1) & (head == 1)
        ideal = base.astype(np.float32) * alpha[..., None]
        ideal = ideal + strand_colour * (strands * (1 - alpha))[..., None] + 255 * (1 - truth)[..., None]
        result[name] = (picture, tel, zemin, ideal.clip(0, 255).astype(np.uint8), (near == 0) & (far == 1) & (head == 1))
    return result


def label(image, text):
    cv2.putText(image, text, (5, 18), 0, 0.55, (0, 0, 255), 2)
    return image


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--yunet", required=True)
    parser.add_argument("--kaynak", required=True)
    parser.add_argument("--cikti", type=Path, required=True)
    parser.add_argument("--model", action="append", required=True)
    parser.add_argument("--maske-modeli", required=True)
    parser.add_argument("--bolge", default="simdiki,dar,dar2,dar+yumusak")
    parser.add_argument("--gercek", nargs="*", default=[])
    arguments = parser.parse_args()
    arguments.cikti.mkdir(parents=True, exist_ok=True)
    models = {name: Model(path) for name, path in (m.split("=", 1) for m in arguments.model)}
    pictures = scenes(arguments.kaynak, models[arguments.maske_modeli])
    for path in arguments.gercek:
        photo = cv2.imread(path)
        x, y, w, h = face_of(photo, arguments.yunet)
        l, t, r, b = clip(x - 2.2 * w, y - 1.3 * h, x + 3.2 * w, y + 3.2 * h, photo.shape)
        photo = cv2.resize(photo[t:b, l:r], None, fx=1600 / (b - t), fy=1600 / (b - t), interpolation=cv2.INTER_CUBIC)
        pictures[Path(path).stem] = (photo, None, None, None, None)

    report = {}
    for scene, (picture, strand, background, ideal, band) in pictures.items():
        face = face_of(picture, arguments.yunet)
        large_row, small_row = [], []
        for model_name, model in models.items():
            for how in arguments.bolge.split(","):
                start = time.time()
                region, scale, work, alpha, crop = run(model, picture, face, how)
                result = composite(work, alpha, unit_of(face) * scale)
                key = f"{model_name} {how}"
                entry = {"sn": round(time.time() - start, 1)}
                if strand is not None:
                    full = np.zeros(picture.shape[:2], np.float32)
                    l, t, r, b = region
                    full[t:b, l:r] = cv2.resize(alpha, (r - l, b - t), interpolation=cv2.INTER_LINEAR)
                    inside = np.zeros(picture.shape[:2], bool)
                    inside[t:b, l:r] = True
                    entry["tel_alfa"] = round(float(full[strand & inside].mean()), 3)
                    entry["zemin_kalinti"] = round(float(full[background & inside].mean()), 4)
                    # Çıktı boyutunda, saç çevresindeki halkada, kusursuz maskeyle birleştirmeye göre fark.
                    target = to_crop(ideal, (0, 0), 1.0, crop).astype(np.float32)
                    got = to_crop(result, region, scale, crop).astype(np.float32)
                    where = to_crop(cv2.merge([band.astype(np.uint8) * 255] * 3), (0, 0), 1.0, crop, fill=0)[..., 0] > 127
                    difference = np.abs(target - got).max(-1)[where]
                    entry["cikti_halka_fark"] = round(float(difference.mean()), 2)
                report.setdefault(scene, {})[key] = entry
                cl, ct, cw, ch = crop
                head = (cl, ct, cw, ch * 0.62)
                large_row.append(label(to_crop(result, region, scale, head, (440, 351)), key))
                small = to_crop(result, region, scale, crop)
                small_row.append(label(cv2.resize(small, None, fx=3, fy=3, interpolation=cv2.INTER_NEAREST), key))
            print(scene, model_name, json.dumps({k: v for k, v in report[scene].items() if k.startswith(model_name)},
                                                ensure_ascii=False), flush=True)
        face_crop = crop_of(face, None)
        original = to_crop(picture, (0, 0), 1.0, (face_crop[0], face_crop[1], face_crop[2], face_crop[3] * 0.62), (440, 351))
        large_row.insert(0, label(original, "girdi"))
        columns = len(arguments.bolge.split(","))
        gap = lambda im: cv2.copyMakeBorder(im, 0, 6, 0, 6, cv2.BORDER_CONSTANT, value=(0, 0, 255))
        rows = [np.hstack([gap(i) for i in [large_row[0]] + large_row[1 + k * columns: 1 + (k + 1) * columns]])
                for k in range(len(models))]
        cv2.imwrite(str(arguments.cikti / f"{scene}-buyuk.jpg"), np.vstack(rows), [cv2.IMWRITE_JPEG_QUALITY, 92])
        small_rows = [np.hstack([gap(i) for i in small_row[k * columns:(k + 1) * columns]]) for k in range(len(models))]
        cv2.imwrite(str(arguments.cikti / f"{scene}-cikti.jpg"), np.vstack(small_rows), [cv2.IMWRITE_JPEG_QUALITY, 92])
    (arguments.cikti / "olcum.json").write_text(json.dumps(report, ensure_ascii=False, indent=1), encoding="utf-8")
    names = [f"{m} {h}" for m in models for h in arguments.bolge.split(",")]
    print("\nORTALAMA (yapay sahneler)")
    for name in names:
        values = [v[name] for v in report.values() if "tel_alfa" in v.get(name, {})]
        print(f"{name:28s} tel alfa {np.mean([v['tel_alfa'] for v in values]):.3f}  "
              f"zemin kalıntı {np.mean([v['zemin_kalinti'] for v in values]):.4f}  "
              f"çıktı halka farkı {np.mean([v['cikti_halka_fark'] for v in values]):.2f}")


if __name__ == "__main__":
    main()
