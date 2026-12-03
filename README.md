# E-Okul Foto Studio (Windows 11)

Var olan öğrenci fotoğraflarını toplu olarak 133x171 vesikalığa dönüştürecek çevrimdışı Windows uygulaması.

**Durum:** Aşama 3 (arayüz) tamamlandı. Arka plan modeli BiRefNet lite oldu, paket küçültüldü ve arka plan temizleme isteğe bağlı oldu; Windows 11'de gerçek fotoğrafla deneme bekliyor. Kurulum paketi henüz yok.

- Raporlar: [Aşama 0](docs/asama0-rapor.md) · [Aşama 1](docs/asama1-rapor.md) · [Aşama 2](docs/asama2-rapor.md) · [Aşama 3](docs/asama3-rapor.md) · [Arka plan ve paket](docs/arka-plan-rapor.md)
- Windows 11 uyumluluk testi: [docs/asama0-windows11-testi.md](docs/asama0-windows11-testi.md)
- Gereksinimler: [docs/PROMPT.md](docs/PROMPT.md)

## Yapı
| Klasör | İçerik |
|---|---|
| `src/EOkulStudio.Core` | Kurallar: dosya, ad, kırpma, ayar (dış bağımlılık yok) |
| `src/EOkulStudio.Imaging` | Görüntü işleme |
| `src/EOkulStudio.Infrastructure` | Dosya tarama, yazma, kayıt ve ayar dosyaları |
| `src/EOkulStudio.App` | WPF arayüzü |
| `src/EOkulStudio.Cli` | Arayüzsüz toplu işlem aracı (`eokul-cli`) |
| `tests` | xUnit testleri |

## Çalıştırmak için
Windows 11 (64 bit) ve **.NET 10 Desktop Runtime (x64)** gerekir; bir kez kurulur ([indirme sayfası](https://dotnet.microsoft.com/download/dotnet/10.0)). Programın çalışması için internet gerekmez. **Kurulum:** [Releases](https://github.com/mceyhan46/C_EOkul/releases) sayfasındaki `EOkulFotoStudio-Kurulum-<sürüm>.exe` yönetici yetkisi istemeden kendi kullanıcınıza kurar (imzasızdır; SmartScreen uyarabilir, `SHA256.txt` ile doğrulayın); kaldırma Windows'un Uygulamalar listesindendir. Kurulum dosyası `installer/EOkulFotoStudio.iss` ile üretilir. Paket üç parçadır ve birlikte kalmalıdır: `EOkulFotoStudio.exe` (+ uygulama dosyası), bütün DLL'lerin toplandığı `dll` klasörü ve `models` klasörü.

Arka plan modeli (1024 giriş) çalışırken yaklaşık 2 GB bellek kullanılır; fotoğraflar bu adımda sıraya girer. Model, baş tepesini ölçmek için ilk işlemede de çalışır; arka plan temizlenecekse kırpılacak alanın dar bölgesinde bir kez daha çalışır.

## Uygulama
`EOkulFotoStudio.exe`: klasör veya fotoğraf seçin (sürükle-bırak da olur). İlk işlemede fotoğraflar yalnız kırpılır; **arka plana dokunulmaz**. Sonuç ekranında:
- **Arka Planı Temizle / Geri Al:** seçili fotoğraf için.
- **Tümünün Arka Planını Temizle:** çıktısı olan bütün fotoğraflar için; "Durdur" ile bırakılabilir.
- Kırpmayı elle düzeltirken **Arka planı temizle** kutusu işaretlenebilir.

e-Okul beyaz fon istiyorsa yüklemeden önce temizleyin.

## Komut satırı aracı
Fotoğraf klasörünü `Fotograflari-isle.bat` üzerine sürükleyip bırakın ya da:
```powershell
eokul-cli.exe "D:\Fotograflar"
# Arka planı da temizlemek ve öncesi/sonrası görselleri almak için:
eokul-cli.exe "D:\Fotograflar" --arka-plan-temizle --karsilastirma "D:\Denetim"
```
Çıktılar her klasörün içindeki `E_Okul` klasörüne yazılır; asıl dosyalar değiştirilmez. Karşılaştırma görsellerinde öğrenci yüzleri bulunur; işiniz bitince silin.

## Derleme (Windows, .NET 10 SDK)
Üç dosya depoda tutulmaz; bir kez hazırlanır. En kolayı CI çalışmasının paketlerini (`yuz-noktasi-modeli`, `arka-plan-modeli` → `models`; `opencv-yerel` → `native\win-x64`) indirip açmaktır. Kendiniz üretmek isterseniz:

```powershell
$env:PYTHONUTF8 = '1'
# Yüz noktası modeli (Python 3.12)
python -m pip install -r scripts/yuz-noktasi-gereksinimler.txt
python scripts/yuz-noktasi-donustur.py models/face_landmarks_v2.onnx
# Arka plan modeli (Python 3.13)
python -m pip install -r scripts/birefnet-gereksinimler.txt
python scripts/birefnet-donustur.py models/birefnet_lite_matting_1024.onnx
# Küçük OpenCV (Visual Studio C++ araçları, CMake, NASM)
./scripts/opencv-derle.ps1
```
Model çevirme komutları GitHub sunucularında Windows'ta ve Linux'ta aynı dosyaları verdi; Windows 11'de denenmedi.

```powershell
./scripts/indir-modeller.ps1   # diğer modelleri indirir; hepsini SHA-256 ile doğrular
./scripts/vc-dosyalari.ps1     # Visual C++ DLL'lerini hazırlar (Visual Studio gerekir)
dotnet build EOkulStudio.sln -c Release -p:Platform=x64
dotnet test --solution EOkulStudio.sln -c Release -p:Platform=x64
```

## Modeller
| Model | İş | Lisans |
|---|---|---|
| BiRefNet lite matting (1024 giriş) | Arka plan maskesi (saç telleri) | MIT |
| YuNet | Yüz bulma | MIT |
| MediaPipe Face Mesh V2 | Baş eğimi | Apache-2.0 |

> Bu depoya gerçek öğrenci fotoğrafı eklemeyin (KVKK).
