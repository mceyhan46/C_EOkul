# Arka plan temizlemeyi iyileştirme planı

Tarih: 29.11.2026 · Durum: **onaylandı ve model değiştirildi** (30.11.2026). Sonuç: [arka-plan-rapor.md](arka-plan-rapor.md)

> **Düzeltme (30.11.2026):** Kare parçalar için aşağıdaki neden tahmini yanlış çıktı. Parçaları eski kenar süzgecinin (guided filter) sayısal hatası üretiyor; bu Windows'ta doğrulandı. Aşağısı planın yazıldığı günkü hâlidir.

## 1. Sorun
Gönderilen 10 çıktıda iki ayrı kusur var:

1. **Siyah giysi ve başörtüsü kenarında küçük gri/beyaz kare parçalar.** Arka plan parçaları "kişi" sanılmış.
2. **Saç kenarında yumuşaklık ve hale.**

### Olası nedenler (özgün fotoğraflar olmadan kanıtlanamadı)
| Neden | Etki |
|---|---|
| MODNet (şimdiki model) koyu giyside hata yapıyor. Parçaların kare ve sert kenarlı olması modelin kaba çözünürlüklü katmanına uyuyor. | Kare parçalar |
| Ayıklama adımı yalnız kişiden **kopuk** parçaları siliyor; bitişik olanlar kalıyor. | Kare parçalar |
| Kenar süzgeci (guided filter) ve yarı saydam maske | Yumuşak, haleli kenar |

**Sınır:** Çıktı 133×171 piksel. Tek tek saç telleri bir pikselden incedir; keskin görünmeleri mümkün değil. Hedef: halesiz, temiz ve doğal kenar.

## 2. Adaylar

| Aday | Lisans | Dosya | Bu denemede ölçülen (Linux, 2 çekirdek, 7 GB) | Değerlendirme |
|---|---|---|---|---|
| MODNet (şimdiki) | Apache-2.0 | küçük | 0,5–0,7 sn, 0,4 GB | Hızlı; koyu giyside yetersiz |
| **BiRefNet lite** | MIT | 224 MB | Hazır 1024'lük dosya **bellek yetmediği için sonlandı** (bellek kısma ayarlarıyla da) | **Birinci aday**; daha küçük girişle yeniden dışa aktarılmalı |
| BiRefNet portrait | MIT | 973 MB | Çalıştırılmadı; lite'tan çok daha büyük | Saç için umut verici, işlemcide büyük olasılıkla ağır |
| ViTMatte small (kenar inceltici) | Apache-2.0 (composition-1k sürümünün model kartı) | 114 MB | ~7 sn, 2,5 GB | Yalnız iyi bir kaba maskeden sonra anlamlı |
| ISNet general | Doğrulanmadı | 179 MB | 2,3–2,7 sn, 1,7 GB | Saç için saydamlık maskesi modeli değil; öncelikli değil |
| BEN2 | MIT | – | Denenmedi | Eğitim verisinin bir kısmı özel; saç ölçümü yayımlanmamış |
| RMBG-2.0 | CC BY-NC 4.0, formla erişim | – | Denenmedi | **Önerilmiyor** (aşağıda) |

### Başkalarının yayımladığı BiRefNet ölçümleri (bu denemede doğrulanmadı)
- Hazır lite 1024: 6,5 sn, en yüksek bellek 10,5 GB (Intel Core Ultra 9).
- Boyutu esnek dışa aktarım, aynı makine: 1024 → 2,4 sn; 768 → 1,4 sn; 512 → 0,6 sn ve ~1,3 GB. Hazır 1024'e maske uyumu 768'de 0,993, 512'de 0,987.
- Başka bir uygulama (sürüm belirtilmemiş, Ryzen 3600X): 3,3 GB / 10 sn; özel düzenlemeyle 2,5 GB / 12 sn.

Bellek, dosyanın nasıl dışa aktarıldığına çok bağlı. Çıktımız küçük olduğundan 768 veya 512 giriş yeterli olabilir; bu **ölçülmeden varsayılmayacak**.

### Elimizdeki 10 görselde yapılan deneme
Bunlar özgün fotoğraf değil, yüzü kapatılmış çıktılar; sonuç yalnız bir işarettir. ViTMatte, kaba maske MODNet'ten gelince kare parçaları **korudu**: kenar inceltme tek başına çözüm değil, önce kaba maske iyileşmeli. BiRefNet bu görsellerde denenemedi.

## 3. Kullanım amacı ve lisans
- Not edildi: program ticari değil, kişisel ve araştırma amaçlı kullanılacak.
- Buna rağmen önce MIT/Apache modeller deneniyor. RMBG-2.0 için lisans kuralını gevşetmeye şimdilik gerek yok: BiRefNet yazarı, bu ağırlıkların ikili maske için eğitildiğini ve saydamlığı tanımadığını belirtiyor; bu, saç kenarı için zayıflık demek.
- Eğitim verisi koşulları (P3M-10k, Composition-1k vb.) ayrıca doğrulanmadı. Programı başkalarına dağıtacaksanız yeniden bakılmalı.
- Şartnamedeki "ticari kullanıma kapalı model yok" kuralı, siz değiştirmedikçe geçerli.
- Model dosyaları depoya konmaz; derlemede indirilir ve SHA-256 ile doğrulanır.

## 4. Aşamalar

| # | İş | Çıktı | Kim |
|---|---|---|---|
| A | BiRefNet lite'ı resmî ağırlıklardan 768 ve 512 girişle ONNX'e çevirmek (derleme sunucusunda), resmî sonuçla karşılaştırmak | Doğrulanmış model dosyaları | Claude |
| B | **Karşılaştırma aracı** (komut satırına `karsilastir`): bir klasördeki fotoğrafları her yöntemle işler, yan yana tek sayfa + süre + bellek verir. İnternet gerekmez; fotoğraflar bilgisayardan çıkmaz | `.exe` + kullanım notu | Claude |
| C | 20–30 zor fotoğrafla çalıştırmak (siyah giysi, başörtüsü, dağınık/kıvırcık saç, açık renk giysi) ve sayfaları değerlendirmek | Seçim | Siz |
| D | Seçilen modeli eklemek (kodda model arayüzü hazır). Kenar iyileştirmeleri: arka plan rengine göre kenar temizliği, **"Kenar: Doğal / Keskin"** ayarı | Yeni sürüm + testler | Claude |
| E | İsteğe bağlı: elle düzeltme ekranına **silgi / geri getir fırçası** (kalan zor durumlar için) | Onayınıza bağlı | Claude |

### Kabul ölçütleri (C'de)
- Zor fotoğraflarda 4 kat büyütmede arka plan parçası görünmemesi.
- Saç ve başörtüsü kenarında hale olmaması; açık renk giysinin ve tellerin silinmemesi.
- Süre ve bellek bilgisayarınıza uyması.

Hiçbir aday ölçütü geçmezse sonuç açıkça yazılır; yedek yol: portrait sürümü, ViTMatte birleşimi veya fırça.

## 5. Sizden gerekenler
1. Bu planın onayı (özellikle A–B ve model ekleme).
2. Bilgisayarınız: ~~bellek ve işlemci~~ (yanıtlandı: i3-10100F, 8 GB); ekran kartı modeli.
3. Fotoğraf başına kabul edilebilir süre (100 fotoğrafta 3 sn ≈ 5 dk, 10 sn ≈ 17 dk).
4. Fotoğraflar çoğunlukla düz, açık renk bir duvar önünde mi çekiliyor?

Ekran kartı hızlandırması (DirectML) mimari değişikliğidir; bilgilerinize göre ayrıca önerilir, onaysız eklenmez.

## 6. Model değerlendirmesi: BiRefNet_HR-matting ve InSPyReNet (01.12.2026)

**Karar: HR-matting ve InSPyReNet'e geçilmiyor.** Aynı gün isteğiniz üzerine **BiRefNet lite 1024**'e geçildi ([rapor](arka-plan-rapor.md)). Aşağıdaki tablo kararın verildiği andaki 512 sürümüyle karşılaştırmadır.

### Ölçüm (Linux, 2 çekirdek, 7 GB; 3 sahne)
| | lite 512 (o günkü) | InSPyReNet SwinB 1024 | BiRefNet_HR-matting 1024 |
|---|---|---|---|
| Parametre | küçük omurga (Swin-T) | 91 milyon | 220 milyon |
| Maske süresi | 1,2–1,3 sn | 13–16 sn | 25–26 sn |
| En yüksek bellek | 1,1 GB | 3,9 GB | 4,4 GB |
| Ağırlık dosyası | 88 MB (pakette) | 368 MB | 445 MB (16 bit) |
| Lisans | MIT | Kod MIT; ağırlıklar ve eğitim verisi için yazılı açıklama bulunamadı | Model kartında MIT |

- lite ONNX Runtime ile, diğer ikisi PyTorch ile (32 bit) çalıştırıldı: süreler yaklaşık karşılaştırmadır. İki yeni model ONNX'e çevrilmedi.
- 133×171 çıktıda sonuçlar gözle neredeyse ayırt edilemedi; model çiftleri arasında piksellerin en çok %0,7'si belirgin farklı (0–255 ölçeğinde 32'den fazla).
- Büyük boyutta: HR-matting elde tutulan koyu nesneyi (kask) daha çok korudu; InSPyReNet arka plandan soluk kalıntı bıraktı; lite kaskı sildi. Saç kenarı üçünde benzerdi.
- HR-matting 2048×2048 ile eğitilmiş; 1024 eğitim boyutunun altındadır. 2048 bu makinede denenmedi.
- 16 bit ağırlık işlemcide genellikle hız kazandırmaz; yalnız dosyayı küçültür. Güçlü bir ekran kartı varsa hesap değişir (ekran kartı desteği mimari değişikliğidir, onaysız eklenmez).
- (Eski sürümde) İlk işlemede de baş tepesini ölçmek için model çalıştığından ağır model her fotoğrafı yavaşlatıyordu; 02.12.2026'da kaldırıldı.

**Sınır:** Tek kamu malı portre ve ondan üretilen iki yapay sahne (koyu giysi; düz duvar). Duvar sahnesi lite modelinin 1024 maskesiyle üretildiği için BiRefNet ailesi lehine olabilir. Başörtüsü, gerçek öğrenci fotoğrafı ve Windows denenmedi.

### Sıra
1. Kullanıcı zor fotoğraflarla (siyah giysi, başörtüsü, dağınık saç) şimdiki sürümde "Arka Planı Temizle"yi dener; 133×171 çıktıda görünen kusurları not eder.
2. ~~Kusur varsa önce lite 768 / 1024.~~ **Yapıldı: 1024. 512 ve daha küçük girişe dönülmeyecek (kullanıcı kararı).** Windows sunucusunda dosya başına 5,2 sn, en yüksek bellek ~2 GB (eski dışa aktarımdaki 2,7–4,4 GB değil).
3. 1024 de yetmezse **BiRefNet_HR-matting**: yalnız "Temizle" işleminde, ana pakete girmeyen, ayrı indirilen isteğe bağlı "Yüksek Kalite" modeli. Önce aynı fotoğraflarda karşılaştırma aracıyla (4. bölüm, B) doğrulanır; ONNX'e çevirme ve bellek ayrıca ölçülür. 8 GB'lik bilgisayarda bu denemedeki 4,4 GB'lik bellek sınırda kalır.
4. InSPyReNet plana alınmadı: bu denemede üstünlük göstermedi ve ağırlık lisansı belirsiz.

Kaynaklar: [BiRefNet_HR-matting model kartı](https://huggingface.co/ZhengPeng7/BiRefNet_HR-matting) · [BiRefNet deposu](https://github.com/ZhengPeng7/BiRefNet) · [transparent-background (InSPyReNet)](https://github.com/plemeri/transparent-background) · [Ağırlık lisansı sorusu](https://github.com/plemeri/InSPyReNet/issues/59)

## Kaynaklar
- [BiRefNet deposu (MIT lisansı, model listesi)](https://github.com/ZhengPeng7/BiRefNet)
- [BiRefNet-portrait model kartı](https://huggingface.co/ZhengPeng7/BiRefNet-portrait)
- [rembg model listesi](https://raw.githubusercontent.com/danielgatis/rembg/v2.0.85/README.md)
- [Boyutu esnek BiRefNet lite dışa aktarımı ve ölçümleri](https://huggingface.co/senty-au/BiRefNet_lite-ONNX-dynamic)
- [Düşük bellekli BiRefNet çalışması](https://github.com/rawtonic-app/rawtonic/pull/1189)
- [ViTMatte small model kartı](https://huggingface.co/hustvl/vitmatte-small-composition-1k)
- [RMBG-2.0 model kartı](https://huggingface.co/briaai/rmbg-2.0)
- [BEN2 model kartı](https://huggingface.co/PramaLLC/BEN2/raw/main/README.md)
- [P3M-10k](https://www.github.com/JizhiziLi/P3M)
