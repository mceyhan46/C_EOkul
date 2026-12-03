# OpenCvSharpExtern.dll dosyasini yalniz programin kullandigi OpenCV modulleriyle (core, imgproc, imgcodecs) derler.
# Gerekenler: Git, CMake, Visual Studio (C++ araclari), NASM (JPEG hizlandirmasi icin). Sure: bircok dakika, bir kez.
param(
    [string]$Cikti = (Join-Path $PSScriptRoot '..\native\win-x64'),
    [string]$Calisma = (Join-Path ([IO.Path]::GetTempPath()) 'eokul-opencv')
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Surum degisirse Directory.Packages.props icindeki OpenCvSharp4 surumu de ayni olmalidir.
$etiket = '4.14.0.20261127'
$ozet = 'd8daff7a1f66c08a28f2eaf7971c35fe45843d37'

$kaynak = Join-Path $Calisma 'opencvsharp'
if (-not (Test-Path (Join-Path $kaynak '.git'))) {
    git clone --quiet --depth 1 --branch $etiket https://github.com/shimat/opencvsharp.git $kaynak
}
$gelen = git -C $kaynak rev-parse HEAD
if ($gelen -ne $ozet) { throw "Beklenmeyen kaynak: $gelen" }
# OpenCV'nin kendi surumu OpenCvSharp deposunda sabitlenmistir. Ek (contrib) moduller indirilmez.
git -C $kaynak submodule update --quiet --init --depth 1 opencv

$derleme = Join-Path $Calisma 'opencv-derleme'
$kurulum = Join-Path $Calisma 'opencv-kurulum'
$ayarlar = (Resolve-Path (Join-Path $PSScriptRoot '..\build\opencv-secenekler.cmake')).Path
cmake -C $ayarlar -S (Join-Path $kaynak 'opencv') -B $derleme -A x64 "-DCMAKE_INSTALL_PREFIX=$kurulum"
cmake --build $derleme --config Release --target install --parallel -- /verbosity:quiet

$sarmalayici = Join-Path $Calisma 'sarmalayici-derleme'
$kapali = 'CONTRIB', 'STITCHING', 'CALIB3D', 'VIDEO', 'FEATURES2D', 'FLANN', 'DNN', 'ML', 'OBJDETECT', 'PHOTO',
    'BARCODE', 'HIGHGUI', 'VIDEOIO'
$secenekler = $kapali | ForEach-Object { "-DNO_$_=ON" }
cmake -S (Join-Path $kaynak 'src') -B $sarmalayici -A x64 "-DOpenCV_DIR=$kurulum" -DNO_INSTALL_TO_TEST=ON @secenekler
cmake --build $sarmalayici --config Release --parallel -- /verbosity:quiet

New-Item -ItemType Directory -Force $Cikti | Out-Null
$dll = Join-Path $sarmalayici 'OpenCvSharpExtern\Release\OpenCvSharpExtern.dll'
Copy-Item $dll $Cikti -Force
'{0}: {1:N1} MB' -f (Join-Path $Cikti 'OpenCvSharpExtern.dll'), ((Get-Item $dll).Length / 1MB)
