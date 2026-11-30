# Yüz noktası modeli: lisans denetimi ve ön ölçüm (28.11.2026)

Amaç: otomatik eğim düzeltmeyi iyileştirmek. **Güncelleme (30.11.2026):** onayınızla Face Mesh V2 eklendi; ölçüm sonucu [Aşama 3 raporunda](asama3-rapor.md). Aşağısı ekleme öncesi durumdur.

## Lisanslar
| Model | Lisans (kaynaktaki ifade) | Sonuç |
|---|---|---|
| MediaPipe Face Mesh V2 | [Model kartı](https://storage.googleapis.com/mediapipe-assets/Model%20Card%20MediaPipe%20Face%20Mesh%20V2.pdf): Apache 2.0 | **Uygun** |
| MediaPipe Face Mesh V1 | `mediapipe` 0.10.14 PyPI paketi ve LICENSE: Apache 2.0. V1'in ayrı model kartı okunamadı | Uygun görünüyor |
| InsightFace landmark modelleri | [README](https://github.com/deepinsight/insightface/blob/master/python-package/README.md): yalnız ticari olmayan **araştırma** için | Kullanılmaz |
| dlib 5 nokta | [README](https://raw.githubusercontent.com/davisking/dlib-models/HEAD/README.md): kamu malı | Uygun; ama ONNX değil, ayrı çalışma zamanı gerekir |
| dlib 68 nokta | Aynı README: eğitim verisi ticari kullanıma kapalı | Kullanılmaz |
| OpenSeeFace | [README](https://www.github.com/emilianavt/OpenSeeFace): kod ve modeller BSD 2; eğitim verisi LS3D-W ve WFLW | Veri koşulları doğrulanmadı; önerilmez |

MediaPipe V2 kartındaki sınırlar: dikeyden 8°'den fazla eğik yüzler için uygun değil (bu yüzden kırpık, ölçülen eğime göre döndürülüp yeniden ölçülmeli); hayati kararlar için kullanılmaz; yüz tanıma yapmaz.

Apache 2.0 ticari kullanıma da açıktır; şartnamedeki "ticari kullanıma kapalı model yok" kuralı değişmeden kalır.

## Ön ölçüm
Kamu malı tek portre; 3 merkez × 10 açı (±8…30°) yapay döndürme; hata, döndürülmemiş görsele göre.

| Yöntem | Ortalama hata | En büyük |
|---|---|---|
| Şimdiki (YuNet, yinelemeli) | 3,05° | 6,45° |
| Face Mesh V1, tek geçiş | 4,21° | 13,8° |
| Face Mesh V1, en çok 3 yineleme | 0,29° | 0,99° |
| Face Mesh V1, en çok 4 yineleme, 3 ölçek | 0,11° | 0,41° |

- 1–6° arası küçük açılar (24 deneme): ortalama 0,22°, en çok 0,47°. 35–45° (12 deneme): ortalama 0,51°, en çok 1,80°.
- Döndürülmemiş görselde göz bebeklerinden elle ölçülen eğim yaklaşık 3°; Face Mesh 3,3°, şimdiki yöntem 0,2° diyor. Yani şimdiki yöntemde bu görselde yaklaşık 3°'lik sabit sapma da var.
- Süre: Python'da tek iş parçacığıyla fotoğraf başına yaklaşık 25–45 ms. Model 1,2 MB.

Sınırlar: tek yüz, yapay döndürme, V1 modeli, TensorFlow Lite ile (uygulamadaki ONNX Runtime ile değil). Gözlük, çocuk yüzü ve gerçek eğik çekim denenmedi.

## Öneri
Face Mesh **V2**'yi resmî `.task` dosyasından kendi betiğimizle ONNX'e çevirip (tf2onnx) SHA-256 ile sabitlemek, aynı denemeyi Windows'ta tekrarlamak. Dönüştürme veya doğruluk sorun çıkarırsa V1. Dönüştürme henüz denenmedi. Üçüncü tarafın hazır ONNX dosyası kullanılmaz.
