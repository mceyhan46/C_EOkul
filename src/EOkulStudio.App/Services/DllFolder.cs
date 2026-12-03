using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using EOkulStudio.Imaging;

namespace EOkulStudio.Desktop.Services;

/// <summary>
/// Yayımda exe'nin yanında yalnız uygulama derlemesi durur; diğer yönetilen ve yerel DLL'ler
/// <see cref="NativeRuntime.LibraryFolder"/> klasöründedir. Bu sınıf onları ilk kullanımdan önce bulunur kılar.
/// Klasör yoksa (geliştirme ve testler) hiçbir şey yapmaz.
/// </summary>
internal static class DllFolder
{
    /// <summary>Modül yüklenir yüklenmez, uygulamanın hiçbir türü kullanılmadan önce çalışır.</summary>
    [ModuleInitializer]
    internal static void Register() => Register(AppContext.BaseDirectory);

    internal static void Register(string baseDirectory)
    {
        var folder = Path.Combine(baseDirectory, NativeRuntime.LibraryFolder);
        if (!Directory.Exists(folder)) return;

        // Yerel DLL'ler ve onların bağımlılıkları (onnxruntime, OpenCV) bu klasörde aranır.
        SetDllDirectory(folder);

        // Yönetilen derlemeler: dil kaynak derlemeleri alt klasörlerindedir (ör. tr).
        AssemblyLoadContext.Default.Resolving += (context, name) => Find(context, folder, name);
    }

    internal static Assembly? Find(AssemblyLoadContext context, string folder, AssemblyName name)
    {
        if (name.Name is null) return null;
        var directory = string.IsNullOrEmpty(name.CultureName) ? folder : Path.Combine(folder, name.CultureName);
        var path = Path.Combine(directory, name.Name + ".dll");
        return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
    }

    // LibraryImport unsafe kod üretir; tek çağrı için DllImport yeterli.
#pragma warning disable SYSLIB1054
    [DllImport("kernel32.dll", EntryPoint = "SetDllDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string path);
#pragma warning restore SYSLIB1054
}
