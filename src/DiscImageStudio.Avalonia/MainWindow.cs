using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.ImageIO;
using DiscImageStudio.Localization;
using Avalonia.LogicalTree;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow : Window
{
    private readonly TextBlock _ditherStatus = new() { Text = "请选择图片。", TextWrapping = TextWrapping.Wrap };
    private readonly Image _ditherInput = new() { Stretch = Stretch.Uniform, MaxHeight = 420 };
    private readonly Image _ditherOutput = new() { Stretch = Stretch.Uniform, MaxHeight = 420 };
    private readonly CheckBox _linearize = new() { Content = "sRGB 线性化" };
    private readonly Button _ditherSave = new() { Content = "保存 PNG", IsEnabled = false };
    private byte[]? _ditherPixels;
    private int _ditherWidth;
    private int _ditherHeight;
    private string? _ditherInputPath;
    private CancellationTokenSource? _ditherCancellation;

    public MainWindow()
    {
        _preferences = _initialPreferences;
        L.Initialize(_preferences.Language);
        Title = "Disc Image Studio";
        Width = 1200;
        Height = 820;
        MinWidth = 800;
        MinHeight = 580;
        Content = BuildWorkspace();
        if (Content is ILogical root) CaptureTranslations(root);
        UpdateTranslations();
        _projectStatus.Text = UiText.Translate("请选择 Disc Image Studio 工程。");
        _previewStatus.Text = UiText.Translate("请选择工程并添加图片。");
        _ditherStatus.Text = UiText.Translate("请选择图片。");
        Closing += ConfirmClose;
    }

    private Control BuildWorkspace()
    {
        var tabs = new TabControl { TabStripPlacement = Dock.Left };
        tabs.Items.Add(new TabItem { Header = "工程", Content = BuildProjectView() });
        tabs.Items.Add(new TabItem { Header = "参数", Content = BuildSettingsView() });
        tabs.Items.Add(new TabItem { Header = "设计", Content = BuildDesignView() });
        tabs.Items.Add(new TabItem { Header = "预览", Content = BuildPreviewView() });
        tabs.Items.Add(new TabItem { Header = "灰度抖动", Content = BuildDitherView() });
        return tabs;
    }

    private Control BuildDitherView()
    {
        var open = new Button { Content = "打开图片" };
        open.Click += async (_, _) => await OpenDitherImageAsync();
        _linearize.IsCheckedChanged += async (_, _) => await ProcessDitherImageAsync();
        _ditherSave.Click += async (_, _) => await SaveDitherImageAsync();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        toolbar.Children.Add(open);
        toolbar.Children.Add(_linearize);
        toolbar.Children.Add(_ditherSave);
        var images = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        images.Children.Add(_ditherInput);
        Grid.SetColumn(_ditherOutput, 1);
        images.Children.Add(_ditherOutput);
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = "黑白灰度抖动", FontSize = 24 });
        panel.Children.Add(toolbar);
        panel.Children.Add(_ditherStatus);
        panel.Children.Add(images);
        return new ScrollViewer { Content = panel };
    }

    private async Task OpenDitherImageAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.Translate("打开图片"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(UiText.Translate("图片")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null) return;
        _ditherInputPath = path;
        await ProcessDitherImageAsync();
    }

    private async Task ProcessDitherImageAsync()
    {
        string? path = _ditherInputPath;
        if (path is null) return;
        _ditherCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _ditherCancellation = cancellation;
        try
        {
            _ditherSave.IsEnabled = false;
            _ditherStatus.Text = UiText.Translate("正在处理图片…");
            bool linearize = _linearize.IsChecked == true;
            var result = await Task.Run(() =>
            {
                BgraRaster image = RasterCodec.LoadBgra32(path);
                byte[] pixels = GrayscaleDither.Process(image.Pixels, image.Width, image.Height, linearize, cancellation.Token);
                return (image.Width, image.Height, Pixels: pixels);
            });
            cancellation.Token.ThrowIfCancellationRequested();
            _ditherWidth = result.Width;
            _ditherHeight = result.Height;
            _ditherPixels = result.Pixels;
            _ditherInput.Source = new Bitmap(path);
            string temp = Path.Combine(Path.GetTempPath(), $"disc-image-studio-dither-{Guid.NewGuid():N}.png");
            try
            {
                RasterCodec.SavePng(temp, result.Width, result.Height, result.Pixels, grayscale: true);
                using var stream = File.OpenRead(temp);
                _ditherOutput.Source = new Bitmap(stream);
            }
            finally { File.Delete(temp); }
            _ditherSave.IsEnabled = true;
            _ditherStatus.Text = $"{UiText.Translate("处理完成：")}{result.Width} × {result.Height}";
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (cancellation.IsCancellationRequested) return;
            _ditherPixels = null;
            _ditherStatus.Text = $"{UiText.Translate("图片处理失败：")}{error.Message}";
        }
        finally
        {
            if (_ditherCancellation == cancellation) _ditherCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task SaveDitherImageAsync()
    {
        if (_ditherPixels is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiText.Translate("保存黑白图片"),
            DefaultExtension = "png",
            SuggestedFileName = "dither",
            FileTypeChoices = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
        });
        string? path = file?.TryGetLocalPath();
        if (path is null) return;
        try
        {
            RasterCodec.SavePng(path, _ditherWidth, _ditherHeight, _ditherPixels, grayscale: true);
            _ditherStatus.Text = $"{UiText.Translate("已保存：")}{path}";
        }
        catch (Exception error) { _ditherStatus.Text = $"{UiText.Translate("保存失败：")}{error.Message}"; }
    }
}
