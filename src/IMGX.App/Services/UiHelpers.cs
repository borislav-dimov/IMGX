using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace IMGX.App.Services;

public static class UiHelpers
{
    public static void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes:N0} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F2} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    public static async Task<string?> PickSingleFileAsync(params string[] extensions)
    {
        if (App.CurrentWindow is null) return null;
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        if (extensions.Length == 0)
            picker.FileTypeFilter.Add("*");
        else
            foreach (var ext in extensions)
                picker.FileTypeFilter.Add(ext);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickFolderAsync()
    {
        if (App.CurrentWindow is null) return null;
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public static async Task<string?> PickSaveFileAsync(string suggestedName, string extensionLabel, string extension)
    {
        if (App.CurrentWindow is null) return null;
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
        picker.SuggestedFileName = suggestedName;
        picker.FileTypeChoices.Add(extensionLabel, [extension]);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public static async Task<BitmapImage?> LoadImageFromBytesAsync(byte[] bytes)
    {
        if (bytes.Length == 0) return null;
        var bmp = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
        }
        stream.Seek(0);
        await bmp.SetSourceAsync(stream);
        return bmp;
    }

    public static async Task<BitmapImage?> LoadImageFromFileAsync(string path)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            return await LoadImageFromBytesAsync(bytes);
        }
        catch
        {
            return null;
        }
    }
}
