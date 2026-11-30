# OpenCV'nin yalnız programın kullandığı bölümleriyle durağan derlenmesi (scripts/opencv-derle.ps1).
set(BUILD_LIST "core,imgproc,imgcodecs" CACHE STRING "")
set(CMAKE_BUILD_TYPE "Release" CACHE STRING "")
set(BUILD_SHARED_LIBS OFF CACHE BOOL "")
set(BUILD_WITH_STATIC_CRT ON CACHE BOOL "")
set(ENABLE_CXX11 ON CACHE BOOL "")
set(ENABLE_BUILD_HARDENING ON CACHE BOOL "")

foreach(secenek
    BUILD_EXAMPLES BUILD_DOCS BUILD_PERF_TESTS BUILD_TESTS BUILD_JAVA BUILD_opencv_apps BUILD_opencv_python2
    BUILD_opencv_python3 BUILD_ITT BUILD_IPP_IW
    # Büyüklüğü artıran veya kullanılmayan hızlandırıcılar
    WITH_IPP WITH_ITT WITH_OPENCL WITH_OPENCLAMDFFT WITH_OPENCLAMDBLAS WITH_DIRECTX WITH_DIRECTML WITH_OPENVX
    WITH_LAPACK WITH_EIGEN WITH_CUDA WITH_VULKAN WITH_KLEIDICV
    # Video, pencere ve dnn bağımlılıkları
    WITH_FFMPEG WITH_GSTREAMER WITH_MSMF WITH_DSHOW WITH_WIN32UI WITH_QT WITH_VTK WITH_OPENGL
    WITH_PROTOBUF WITH_FLATBUFFERS WITH_ADE WITH_QUIRC WITH_OBSENSOR
    # Programın okumadığı resim biçimleri
    WITH_OPENEXR WITH_JASPER WITH_OPENJPEG WITH_AVIF WITH_JPEGXL WITH_GDAL WITH_GDCM
    WITH_IMGCODEC_HDR WITH_IMGCODEC_SUNRASTER WITH_IMGCODEC_PXM WITH_IMGCODEC_PFM WITH_IMGCODEC_GIF)
  set(${secenek} OFF CACHE BOOL "")
endforeach()

# Programın okuduğu biçimler: JPEG, PNG, BMP (yerleşik), TIFF, WebP. Hepsi OpenCV ile gelen kaynaklardan derlenir.
foreach(secenek WITH_JPEG WITH_PNG WITH_TIFF WITH_WEBP BUILD_JPEG BUILD_PNG BUILD_TIFF BUILD_WEBP BUILD_ZLIB)
  set(${secenek} ON CACHE BOOL "")
endforeach()

# İşlemciye göre seçilen hızlandırılmış yollar iki düzeyle sınırlıdır.
set(CPU_BASELINE "SSE3" CACHE STRING "")
set(CPU_DISPATCH "SSE4_1;AVX2" CACHE STRING "")
