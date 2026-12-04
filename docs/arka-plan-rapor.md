# Arka plan modeli ve paket raporu (30.11.2026, güncelleme 01.12.2026)

Dal: `asama-3-paket` · Son geçen derleme: [CI](https://github.com/mceyhan46/C_EOkul/actions/runs/46735741974) (dll klasörü)

Arka plan modeli BiRefNet lite oldu, paket küçüldü. Sınamalar GitHub sunucularında (Windows Server) yapay ve kamu malı görsellerle yapıldı. **Windows 11'de ve gerçek öğrenci fotoğrafıyla tarafımdan denenmedi.**

## Güncelleme 5 (04.12.2026): ilk işleme hızlandı — model yalnız temizlemede
**Sorun (kullanıcı geri bildirimi, kurulu sürümde):** İlk işleme çok yavaştı. Neden: 1024'lük arka plan modeli, temizleme istenmese de her fotoğrafta çalışıyordu (yalnız saç tepesini ölçmek için; CI'da ~5 sn/fotoğraf, i3'te daha fazla) ve açılışta 90 MB'lık model okunup doğrulanıyordu.

**Değişiklik:**
- Kırpma yalnız yüzden planlanır (`CropPlanner`, saç payı kurallardan); model ilk işlemede **hiç çalışmaz**. Ölçülen saç tepesi kaldırıldı (`Matte.HeadTop`, `RoiPlanner.Tight` üst sınırı, `PlanFace`, `Refine` silindi).
- Temizleme istenince model **tek geçişte**, kırpılacak alanın dar tam çözünürlüklü bölgesinde çalışır (eskiden 2–3 geçiş).
- Arka plan modeli ilk kullanımda yüklenir (`LazyMattingModel`); açılışta yalnız modelin varlığı ve kimliği denetlenir, özet doğrulaması ilk kullanımda yapılır.
- **Bedeli:** Çok yüksek saç/başörtüsü olan fotoğraflarda kırpma artık saçın gerçek tepesine göre değil yüz oranlarına göre yapılır; üst kenarda kesilme olabilir. Elle düzeltme ekranında çerçeve ayarlanabilir.

## Güncelleme 4 (01.12.2026): DLL'ler `dll` klasöründe
Paket artık düzenli: exe'nin yanında yalnız `EOkulFotoStudio.dll` (uygulama), `dll\` klasöründe bütün yönetilen ve yerel DLL'ler (dil dosyaları `dll\tr`), `models\` klasöründe modeller. Program, DLL'leri ilk kullanımdan önce (`DllFolder`, modül başlatıcısı) bu klasörden bulur; klasör yoksa (geliştirme, testler) davranış değişmez. `deps.json` yayımda kaldırılır. CI (run 46735741974): 404/404 test, Türkçe karakterli klasörden duman testi geçti (yerel kütüphaneler, modeller, pencere), paket 54 dosya, 132,8 MB. Komut satırı aracı bu düzene geçirilmedi (düz kaldı). **Windows 11'de elle denenmedi.**

## Güncelleme 3 (01.12.2026): saç teli için dar bölge ve matting modeli

**Sorun.** Model, kırpılacak alanın yaklaşık 2,6 katı genişlikte bölgeyi görüyordu (modelin piksellerinin yaklaşık %19'u kırpılacak yere düşüyordu) ve bölge ayrıca küçültülüyordu. İnce saç telleri bu yüzden kayboluyordu.

**Yapılan.**
- Model artık kırpılacak alanın **dar kare bölgesini** (çevresinde %6 pay) tam çözünürlükte görür (`RoiPlanner.Tight`); bölge ancak 1024 pikseli aşarsa küçültülür. Baş tepesi henüz ölçülmediği ilk geçişte yüzün 1 birim üstü de bölgeye katılır. Yüz bu bölgede görünmezse eski geniş bölgeye dönülür.
- Arka plan temizlenecekse maske, kesinleşen kırpmanın dar bölgesinde **bir kez daha** çıkarılır (`PhotoPipeline.Refine`). Kırpma iki seçenekte aynı kalır. Temizleme kapalıyken model yine bir kez çalışır (baş tepesini ölçmek için).
- Model: BiRefNet_lite-matting (MIT; saç teli/matting verisiyle eğitilmiş; sabit sürüm 99c33412…, ağırlık sha256 ce8bcfc0…). Mimari genel lite ile aynı, `birefnet_lite_matting_1024.onnx` sha256 b1e551d7…
- Düzeyler 0,02/0,96; kişiye bağlı bölge, teller için 0,15 eşiğiyle bulunur (baş tepesi yine 0,5'ten ölçülür).

**Ölçüm (yapay sahne, Linux; bilinen tel saydamlığı).** Dar bölge arka plan artığını yaklaşık yarıya indirdi (0,0216 → 0,0123 genel modelde); ikinci geçiş tel değerini yükseltti. Yapay ölçüt matting modelini üstün göstermedi (ground truth genel modelden türetildiği için taraflıdır). Gerçek saçta büyütülmüş görüntüde matting modeli ince, yumuşak telleri korudu; genel model sert kenar verdi.

**Doğrulama (CI, Windows Server, 2 çekirdek; run 46729247354).** 403/403 test geçti. Temizlemesiz işlemede fotoğraf başına ortalama 5,1 sn, temizlemeli işlemede 10,0 sn (iki model geçişi); en yüksek bellek yaklaşık 2,0 GB. Bu sırada, düzenleyicide önizleme sürerken model kapanırsa sürecin çöktüğü bir hata bulundu ve düzeltildi (`BiRefNetModel.Dispose` çalışan işi durdurup bekler). Önizleme, sürüklerken yakın çerçevenin maskesini yeniden kullandığı için kayıtlı çıktıdan biraz farklı olabilir (test payı 4 → 8); kayıt her zaman çerçevenin kendi bölgesinde çıkar.

**Doğrulanamayanlar.** Başörtülü/koyu giysili gerçek öğrenci fotoğrafları; i3-10100F'de süre. 133×171 çıktıda ince teller ancak yumuşak bir kenar olarak görünebilir.

## Güncelleme 2 (01.12.2026): model 1024 girişe geçti
İsteğiniz üzerine BiRefNet lite 512 yerine **1024** kullanılıyor (aynı ağırlıklar, aynı MIT lisansı). Hedef bilgisayar: Core i3-10100F, 8 GB.

| GitHub Windows sunucusu (EPYC 7763, 2 çekirdek / 4 iş parçacığı), 10 örnek dosya | 512 | 1024 |
|---|---|---|
| Toplam süre / dosya sayısı (temizlemeden) | 1,59 sn | **5,20 sn** |
| Toplam süre / dosya sayısı (temizleyerek) | 1,62 sn | 5,24 sn |
| En yüksek bellek (komut satırı aracı) | ~1,0 GB | **~2,0 GB** |
| Paket | 55 dosya, 132,8 MB | aynı |

Son derlemede başka bir işlemcide (EPYC 9V74): dosya başına 4,8 sn (temizleyerek 4,5 sn), en yüksek bellek 2,0–2,1 GB.

- **İlk işlem de yavaşladı:** model, baş tepesini ölçmek için temizlemeden de çalışır.
- **i3-10100F'de süre ve bellek ölçülmedi.** 4 çekirdeği olduğu için sunucudan kısa sürmesini beklerim; bu bir tahmindir. Arayüzlü programın belleği ayrıca ölçülmedi.
- 8 GB için kendiliğinden aynı anda işlenen fotoğraf sayısı en çok 4'ten **2**'ye indirildi.
- Bellek ayarları denendi (Linux): belleği çalıştırmalar arasında tutmak süreyi ~%15 kısaltıyor ama en yüksek kullanımı 2,3 GB'den 4,5 GB'ye çıkarıyor; kapalı bırakıldı. Diğer ayarlar belirgin kazanç vermedi.
- Çevrilen model PyTorch ile aynı sonucu veriyor (ortalama fark 0,000000; en büyük 0,0006) ve Linux'ta yerelde ve CI'da aynı dosya çıktı.

**Kalite (yalnız tek kamu malı portre ve türevleri):**
- Saç kenarı büyütülünce 1024'te biraz daha keskin. 133×171 boyutunda fark az: 7 temizlenmiş örneğin 6'sında piksellerin en çok %1,3'ü belirgin farklı (32/255'ten fazla), birinde %4,4.
- O örnekte (kişi küçük) **1024, elde tutulan koyu kaskı tamamen sildi, 512 korumuştu.** Kaskın örttüğü yerde giysi kenarında girinti kaldı. Bu her zaman "daha iyi" değildir; elinde veya önünde koyu eşya olan fotoğraflara bakın.
- Başörtüsü ve gerçek öğrenci fotoğrafında iyileşme **doğrulanmadı**.

Daha önce temizlenmiş çıktılar kendiliğinden yenilenmez: "Geri Al", sonra "Arka Planı Temizle".

**Karar (01.12.2026, sizin):** 512 sonucu yeterli bulunmadı. Programda 512 girişli model kullanılmayacak; ilk işlem dahil her adım 1024 ile çalışır. Aşağıdaki 512 ölçümleri yalnız geçmiş kaydıdır.

## Güncelleme 1 (01.12.2026): arka plan temizleme isteğe bağlı
- İlk işlemede fotoğraf yalnız kırpılır; arka plan olduğu gibi kalır. **e-Okul beyaz fon istiyorsa yüklemeden önce temizleyin.** (Şartname her çıktıda beyaz fon istiyordu; isteğiniz üzerine değişti.)
- Sonuç ekranı: seçili fotoğraf için "Arka Planı Temizle / Geri Al"; liste altında "Tümünün Arka Planını Temizle" ve "Durdur".
- Düzeltme ekranı: alt çubukta "Arka planı temizle" kutusu. Komut satırı: `--arka-plan-temizle`.
- Temizleme ve geri alma elle düzeltilen çerçeveyi korur. Yeni çıktı üretilemezse eskisi kalır.
- Model ilk işlemede de çalışır: baş tepesi (saç, başörtüsü) ondan ölçülür, iki seçenekte kırpma aynıdır. **Bu yüzden ilk işlem hızlanmadı.**
- Temizlenmeyen çıktıda kırpma fotoğrafın dışına taşarsa kenar pikselleri uzatılır (beyaz şerit olmaz).
- Eski sürümün çıktıları "temizlenmiş" sayılır.
- **Dikkat:** "Çıktı zaten varsa: Üzerine yaz" ayarıyla klasör yeniden işlenirse temizlenen çıktılar temizlenmemiş olarak yeniden yazılır.

Model değerlendirmesi (BiRefNet_HR-matting, InSPyReNet): [plan, 6. bölüm](arka-plan-plani.md).

## İlk model değişikliği (30.11.2026)
Aşağıdaki üç bölümün ölçümleri 512 girişli ilk sürüme aittir.

### Yapılanlar
| Konu | Önce | Şimdi |
|---|---|---|
| Arka plan modeli | MODNet | BiRefNet lite, 512 giriş (MIT) |
| Kenar süzgeci | OpenCV `ximgproc` guided filter | Kaldırıldı; yalnız düzey ayarı |
| Yüz bulucu | YuNet, OpenCV DNN ile | Aynı ağırlıklar, ONNX Runtime ile |
| OpenCV yerel dosyası | 65,4 MB, hazır tam paket | 9,85 MB, yalnız `core`, `imgproc`, `imgcodecs` derlenir |
| Yayım biçimi | Tek exe, .NET içinde | Küçük exe + DLL'ler; **.NET 10 Desktop Runtime gerekir** |
| Paket | 9 dosya, 258,6 MB | 55 dosya, 132,8 MB (87,7 MB'si arka plan modeli) |

İki paket boyutu tam eşdeğer değil: eskisi .NET'i içinde taşıyordu.

Aşama 0'ın deneme programı ve iş akışı silindi.

## Kare parçaların nedeni
Plandaki "MODNet'in kaba katmanı" tahmini bu hata için **yanlış çıktı**. Eski kenar süzgeci, açık fon önündeki gri/siyah keskin kenarlarda sayısal olarak yanlış sonuç veriyor.

Windows'ta, eski programın kütüphanesiyle (OpenCvSharp 4.13) ve aynı ayarla, süzgeç çıktısı doğrudan tanımdan hesaplanan değerle karşılaştırıldı (maske 0–1 aralığındadır):

| Girdi | En büyük fark | Sayı olmayan (NaN) piksel | 0,2'den çok sapan piksel |
|---|---|---|---|
| Kamu malı portreden yapay duvar önü görüntüsü | 12,6 | 0 | 386 / 941.184 |
| Tam yapay siyah gövde | 17,1 | 23.479 | 10.813 / 990.000 |

Sapan pikseller çıktıda kare gri/beyaz parça olarak görünüyor.

**Sınır:** Sizin görsellerinizdeki parçaların görünümü bununla uyuşuyor, ama özgün fotoğraflar olmadan tek nedenin bu olduğu kanıtlanamaz. Ayrıca koyulaştırılmış altı yapay örnekte eski programın son çıktısında (133×171) kare parça görülmedi; parça her görüntüde oluşmuyor veya kırpım dışında kalabiliyor.

## Model karşılaştırması (Linux, 2 çekirdek)
| | MODNet | BiRefNet lite 512 | 768 | 1024 |
|---|---|---|---|---|
| Maske süresi | ~0,25 sn | ~1,5 sn | ~3 sn | ~6 sn |
| En yüksek bellek | ~0,3 GB | ~1 GB | ~2 GB | 2,7–4,4 GB |

- Yapay koyu giysi örneklerinde ve portrede MODNet'te saç halesi ve arka plan kalıntısı vardı; BiRefNet temizdi.
- 133×171 çıktıda 512 ile 768 ayırt edilemedi; 512 seçildi.
- Windows'ta altı yapay örnekte yeni programın saç kenarı eskisinden belirgin biçimde daha az puslu.

**Kanıt zayıf:** denemeler esas olarak tek bir gerçek fotoğrafa ve ondan üretilen türevlere dayanıyor.

## Doğrulananlar
- Testler **400 / 400** (1024 ile). Satır kapsamı: Core %99,9 · Imaging %95,9 · Infrastructure %91,8 · Uygulama %75,0.
- Örnek klasörde temizlenmemiş ve temizlenmiş çıktılar ile ekran görüntüleri gözle denetlendi.
- Duman testi geçti (OpenCV 4.14.0, ONNX Runtime 1.32.0); eksik Visual C++ DLL yok.
- Model çevirme (512 sürümünde): 8 ayrı Windows/Linux işinde (AMD EPYC 7763 ve 9V74, Intel Xeon) ve yerelde birebir aynı dosya. 1024 için: yerel Linux ve bir Linux CI işi.

### Derlemede bulunup düzeltilen hata
Çevrilen modelin özeti ilk iki makinede tutmuş, üçüncü derlemede tutmamıştı ("her yerde aynı" sonucuna erken varmıştım). Dışa aktarma sırasındaki katman birleştirmesi işlemciye göre farklı son basamak üretiyordu. Birleştirme kapatıldı; ONNX Runtime bunu yüklerken yapıyor. Çıktı farkı en çok 0,0000005; yükleme yerelde yaklaşık 0,3 sn uzadı.

## Hız ve bellek (512 girişli sürüm, 30.11.2026)
10 dosyalık yapay örnek, 2 fotoğraf aynı anda, GitHub sunucusu (2 çekirdek):

| | Aşama 3 (EPYC 7763) | Şimdi (EPYC 7763) | Şimdi (EPYC 9V74) |
|---|---|---|---|
| İşlenen fotoğraf başına geçen süre | 0,78–2,00 sn | 3,09–5,86 sn | 2,22–4,35 sn |
| Toplam süre / dosya sayısı | – | 1,54 sn | 1,28 sn |
| En yüksek bellek | 879 MB | 1043 MB | 1052 MB |

Geçen süreye maske sırası beklemesi dahildir. **Fotoğraf başına ≤1,5 sn hedefi artık sağlanmıyor**; bu, daha iyi maskenin bedeli. İşlemci türleri farklı olduğundan son sütun ilk sütunla doğrudan karşılaştırılmaz.

## Bilinen sınırlar
- Koyu giysiyle birleşen veya elde tutulan koyu nesneler maskeden düşebiliyor (1024'te de).
- Kenar daha keskin; ince saç telleri kaybolabiliyor.
- `onnxruntime.dll` (19,65 MB) resmî tam dosya. Yalnız kullanılan işlemlerle küçültmek için kaynaktan derlemek gerekir; yapılmadı.
- `Wpf.Ui.dll` (6,26 MB) küçültülmedi.

## Doğrulanamayanlar
- Windows 11; gerçek öğrenci fotoğrafları; i3-10100F / 8 GB bilgisayarda süre ve bellek.
- .NET kurulu olmayan temiz bir bilgisayarda uyarı ve kurulum akışı; internetsiz kurulum.
- Model değişiklikleri için ayrı bir inceleyiciyle kod kontrolü yapılmadı.

## Planda olup yapılmayanlar
Karşılaştırma aracı, "Kenar: Doğal / Keskin" ayarı, silgi fırçası, kurulum paketi (Aşama 4).

## Deneme
1. [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) kurun.
2. [CI sayfasından](https://github.com/mceyhan46/C_EOkul/actions/runs/46735741974) `eokul-foto-studio` paketini indirin (GitHub girişi gerekir; 15.12.2026'ya kadar saklanır) ve **boş** bir klasöre açın.
3. `EOkulFotoStudio.exe` dosyasını çalıştırın. İmzasız olduğundan Windows uyarabilir.
4. Sorunlu fotoğrafların **kopyasıyla** deneyin (siyah giysi, başörtüsü, dağınık saç). Kopyada `E_Okul` klasörü varsa silin, yoksa "atla" nedeniyle yeniden üretilmez.
5. Sonuç ekranında "Tümünün Arka Planını Temizle"ye basıp saç, başörtüsü ve omuz kenarlarına bakın; bir fotoğrafta "Geri Al"ı da deneyin.
6. İşlem sırasında Görev Yöneticisi'nden belleğe bakın; ağır programları kapatın.
7. Sonucu ve fotoğraf başına süreyi tarif etmeniz yeterli; öğrenci fotoğrafı depoya konmamalı.

## Kaynaklar
- [BiRefNet lite model sayfası](https://huggingface.co/ZhengPeng7/BiRefNet_lite) · [BiRefNet deposu](https://github.com/ZhengPeng7/BiRefNet)
- [OpenCvSharp](https://github.com/shimat/opencvsharp) · [OpenCV Zoo (YuNet)](https://github.com/opencv/opencv_zoo)
