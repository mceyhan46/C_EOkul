namespace EOkulStudio.Desktop.Services;

/// <summary>Görünüm modellerinin ihtiyaç duyduğu pencere işlemleri.</summary>
public interface IDialogs
{
    /// <returns>Kullanıcı <paramref name="yes"/> düğmesini seçtiyse true.</returns>
    Task<bool> AskAsync(string title, string message, string yes, string no);

    Task ShowAsync(string title, string message);

    /// <returns>Seçilen klasör; vazgeçildiyse null.</returns>
    string? PickFolder();

    /// <returns>Seçilen dosyalar; vazgeçildiyse boş.</returns>
    IReadOnlyList<string> PickPhotos();

    /// <summary>Klasörü Dosya Gezgini'nde açar.</summary>
    void OpenFolder(string path);
}

public interface IUiDispatcher
{
    /// <summary>İşi arayüz iş parçacığında sırayla çalıştırır.</summary>
    void Post(Action action);
}
