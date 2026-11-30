# Aşama 3 raporu: arayüz (30.11.2026)

Dal: `asama-3` · Son geçen derleme: [CI](https://github.com/mceyhan46/C_EOkul/actions/runs/46302620150) (`dfc3f47`)

Pencereli uygulama hazır. Sınamalar GitHub sunucusunda (Windows Server 2025) tek bir kamu malı portreden üretilen görsellerle yapıldı. **Windows 11'de ve gerçek fotoğrafla tarafımdan denenmedi.** Aşama 2 sürümüyle aldığınız çıktılardaki arka plan sorunu (saç kenarı, siyah giysi, başörtüsü) **bu sürümde de çözülmedi**; ayrı plan: [arka-plan-plani.md](arka-plan-plani.md).

## Yapılanlar
| Bölüm | İçerik |
|---|---|
| Başlangıç | Klasör / fotoğraf seçme, sürükle-bırak, alt klasörler, son klasörler, yarım işi sürdürme |
| İşleniyor | İlerleme, kalan süre, canlı küçük resimler, iptal. Otomatik başlatma ayardan kapatılabilir |
| Sonuçlar | Sayılı filtreler, küçük resim listesi, öncesi-sonrası, Onayla, Kırpmayı Düzelt, Tekrar Dene, `E_Okul` klasörünü aç, Yeni İşlem |
| Elle düzeltme | Sürükleme, yakınlaştırma, döndürme, kılavuz çizgileri, canlı önizleme, yüz seçme, Otomatiğe Dön |
| Ayarlar | Başlatma, var olan çıktı, JPEG kalitesi, dosya boyutu, kırpma kuralları, Varsayılanlara Dön |
| Eğim düzeltme | Onayladığınız yüz noktası modeli (MediaPipe Face Mesh V2, Apache-2.0) eklendi |

## Doğrulananlar
- Derleme 0 uyarı; testler **374 / 374**.
- Satır kapsamı: Core %99,9 · Imaging %95,9 · Infrastructure %92,5 · Uygulama %73,7.
- Gerçek pencere ve gerçek modellerle gezinti testi: 11 ekran görüntüsü; bağlama hatası yok; 1366×720 alanda dikey kaydırma yok; klavye denetimleri; koyu tema. Görüntülerde görülen kusurlar düzeltildi.
- Paket Türkçe karakterli klasörden açıldı (duman testi): 9 dosya, 258,6 MB.
- **Eğim:** aynı portrenin 30 yapay döndürmesinde ortalama hata 3,11° → **0,11°**, en büyük 6,45° → **0,30°**. Model yüzü göremezse eski yöntem kullanılır.
- Yüz noktası modeli resmî paketten derleme sırasında çevrilir; kaynak ve sonuç SHA-256 ile sabit, TensorFlow Lite ile karşılaştırılır (en büyük fark 0,00055).

## Hız ve bellek (yeni modelin bedeli)
Aynı işlemci türünde (AMD EPYC 7763, 2 çekirdek), 10 dosyalık örnek, Aşama 2 derlemesine göre:

| | Önce | Şimdi |
|---|---|---|
| İşlenen fotoğraf başına süre | 0,53–1,69 sn | 0,78–2,00 sn (yaklaşık +0,2–0,3 sn) |
| En yüksek bellek | 755 MB | 879 MB |

**≤1,5 sn hedefi bu sunucuda her fotoğrafta sağlanmıyor** (3 fotoğraf 1,6–2,0 sn). Tek ölçümdür; sunucular değişken. Okul bilgisayarında ölçülmedi.

## Doğrulanamayanlar
- Windows 11'de çalışma; %100–200 ekran ölçekleme; yüksek karşıtlık teması.
- Fareyle sürükleme ve tekerlek (elle düzeltme), sürükle-bırak, onay pencerelerinin görünümü.
- Arayüzde 1000 fotoğraflık toplu işlem (yük denemesi yalnız komut satırında yapıldı, Aşama 2).
- Eğim ölçümü gerçek eğik çekimlerde, gözlüklü ve çocuk yüzlerinde.
- Ayrı bir inceleyiciyle kod kontrolü yapılmadı.

## Eksik ve bilinen sorunlar
- Arka plan temizleme kalitesi (yukarıda).
- Ayarlardaki model listesinde yalnız MODNet var.
- Bulanıklaştırılmış deneme görseli "arka plan hatası" ile başarısız oluyor.

## Uyguladığım küçük kararlar (itiraz ederseniz değiştiririm)
1. Otomatik başlatma kapalıysa: "N fotoğraf bulundu · İşlemi Başlat / Vazgeç".
2. İptal edilen işin sonuçlarında uyarı şeridi ve Devam Et.
3. Elle düzeltmede Vazgeç onay sormaz; sonuç ekranında Esc = Yeni İşlem.
4. Onaylanan fotoğraf filtre değişene kadar listede kalır, seçim sonrakine geçer.
5. "Üzerine yaz" seçiliyken elle düzeltilmiş çıktıların üzerine yazmadan önce sorulur (devam ettirmede sorulmaz).
6. En küçük pencere 900×500; yalnız bir yarım iş hatırlanır.
7. Ayar sürerken önizleme yaklaşıktır; kaydedilen çıktı kesindir.

## Deneme
1. [CI sayfasından](https://github.com/mceyhan46/C_EOkul/actions/runs/46302620150) `eokul-foto-studio` paketini indirin (GitHub girişi gerekir; 13.12.2026'ya kadar saklanır) ve bir klasöre açın.
2. `EOkulFotoStudio.exe` dosyasını çalıştırın. İmzasız olduğundan Windows uyarabilir.
3. Fotoğrafların **kopyasıyla** deneyin. Eski çıktılar varsa varsayılan "atla"dır; yeniden üretmek için kopyadaki `E_Okul` klasörünü silin.
4. Sorunları tarif etmeniz yeterli; öğrenci fotoğrafı depoya konmamalı.

## Onayınızı bekleyenler
1. Aşama 3 deneme sonucu.
2. [Arka plan planı](arka-plan-plani.md) ve sorduğu dört bilgi (bellek/işlemci, süre, çekim zemini, plan onayı).
3. Sıra önerim: önce arka plan, sonra Aşama 4 (paketleme); model değişimi kurulum boyutunu etkiler. Aşama 4 için: kurulum internetsiz mi olacak, HEIC gerekli mi?
