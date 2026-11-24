using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.Core;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private readonly Image _discPreview = new() { Stretch = Stretch.Uniform, MaxHeight = 650 };
    private readonly TextBlock _previewStatus = new() { Text = "请选择工程并添加图片。", TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown _previewSize = new() { Minimum = 256, Maximum = 8192, Value = 1200, Increment = 64, Width = 110 };
    private readonly NumericUpDown _previewSamples = new() { Minimum = 1, Maximum = 32, Value = 8, Width = 80 };
    private readonly CheckBox _previewDeinterleave = new() { Content = "逆交织", IsChecked = true };
    private readonly TextBox _measuredInner = new() { Width = 100 };
    private readonly TextBox _measuredOuter = new() { Width = 100 };
    private readonly TextBox _measuredLinear = new() { Width = 100 };
    private readonly TextBox _measuredQuadratic = new() { Width = 100 };
    private readonly TextBox _measuredCubic = new() { Width = 100 };
    private readonly Button _cancelPreview = new() { Content = "取消预览", IsEnabled = false };
    private readonly Button _savePreview = new() { Content = "保存预览", IsEnabled = false };
    private CancellationTokenSource? _previewCancellation;
    private byte[]? _previewBytes;

    private Control BuildPreviewView()
    {
        var design = new Button { Content = "设计投影" };
        var readback = new Button { Content = "成品读回" };
        var latest = new Button { Content = "读取最近成品" };
        design.Click += async (_, _) => await RenderPreviewAsync(null);
        readback.Click += async (_, _) => await SelectReadbackAsync();
        latest.Click += async (_, _) =>
        {
            if (_lastGeneratedPath is not null && File.Exists(_lastGeneratedPath)) await RenderPreviewAsync(_lastGeneratedPath);
            else _previewStatus.Text = UiText.Translate("没有可读取的成品，请选择音轨或镜像。");
        };
        _cancelPreview.Click += (_, _) => _previewCancellation?.Cancel();
        _savePreview.Click += async (_, _) => await SavePreviewAsync();
        var actions = new WrapPanel();
        actions.Children.Add(design);
        actions.Children.Add(readback);
        actions.Children.Add(latest);
        actions.Children.Add(_cancelPreview);
        actions.Children.Add(_savePreview);
        actions.Children.Add(new TextBlock { Text = "尺寸", Margin = new Thickness(10, 4) });
        actions.Children.Add(_previewSize);
        actions.Children.Add(new TextBlock { Text = "每扇区采样", Margin = new Thickness(10, 4) });
        actions.Children.Add(_previewSamples);
        actions.Children.Add(_previewDeinterleave);
        var geometry = new WrapPanel();
        AddPreviewField(geometry, "实测内半径", _measuredInner);
        AddPreviewField(geometry, "实测外半径", _measuredOuter);
        AddPreviewField(geometry, "一次项", _measuredLinear);
        AddPreviewField(geometry, "二次项", _measuredQuadratic);
        AddPreviewField(geometry, "三次项", _measuredCubic);
        var reset = new Button { Content = "使用生成参数" };
        reset.Click += (_, _) => { if (_project is not null) LoadMeasuredGeometry(_project.Geometry); };
        geometry.Children.Add(reset);
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "盘面预览", FontSize = 24 });
        panel.Children.Add(actions);
        panel.Children.Add(geometry);
        panel.Children.Add(_previewStatus);
        panel.Children.Add(new TextBlock { Text = "蓝色表示文件占用区域；蓝光黑白表示 3T/6T 类别。", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_discPreview);
        return new ScrollViewer { Content = panel };
    }

    private async Task SelectReadbackAsync()
    {
        if (_project is null) { _previewStatus.Text = UiText.Translate("请先打开或新建工程。"); return; }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.Translate("选择生成的音轨或镜像"),
            FileTypeFilter = [new FilePickerFileType(UiText.Translate("音轨与镜像")) { Patterns = ["*.wav", "*.raw", "*.iso"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is not null) await RenderPreviewAsync(path);
    }

    private async Task RenderPreviewAsync(string? artifact)
    {
        if (_project is null) { _previewStatus.Text = UiText.Translate("请先打开或新建工程。"); return; }
        if (artifact is null && !_project.Layers.Any(layer => layer.Visible))
        {
            _previewStatus.Text = UiText.Translate("请先导入图片。");
            return;
        }
        _previewCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;
        _cancelPreview.IsEnabled = true;
        _savePreview.IsEnabled = false;
        _previewStatus.Text = UiText.Translate("正在生成预览…");
        ProjectDocument project = _project;
        ProjectGeometry measured;
        try
        {
            measured = project.Geometry with { InnerRadiusMm = ParseNumber(_measuredInner), OuterRadiusMm = ParseNumber(_measuredOuter),
                PitchLinear = ParseNumber(_measuredLinear), PitchQuadratic = ParseNumber(_measuredQuadratic), PitchCubic = ParseNumber(_measuredCubic) };
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            _previewStatus.Text = $"{UiText.Translate("预览参数无效：")}{error.Message}";
            _previewCancellation = null;
            _cancelPreview.IsEnabled = false;
            cancellation.Dispose();
            return;
        }
        int size = (int)(_previewSize.Value ?? 1200);
        int samples = (int)(_previewSamples.Value ?? 8);
        bool deinterleave = _previewDeinterleave.IsChecked == true;
        string preview = Path.Combine(Path.GetTempPath(), $"disc-preview-{Guid.NewGuid():N}.png");
        string composite = Path.Combine(Path.GetTempPath(), $"disc-preview-source-{Guid.NewGuid():N}.png");
        try
        {
            await Task.Run(() =>
            {
                if (artifact is null)
                {
                    DesignComposer.Render(project.Layers, OutputRadius(project), 2048, composite, cancellation.Token);
                    PreviewService.RenderDesign(project, measured, composite, preview, size, samples, cancellation.Token);
                }
                else PreviewService.RenderReadback(project, measured, artifact, preview, size, samples, deinterleave, cancellation.Token);
            });
            cancellation.Token.ThrowIfCancellationRequested();
            byte[] bytes = await File.ReadAllBytesAsync(preview, cancellation.Token);
            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            (_discPreview.Source as IDisposable)?.Dispose();
            _discPreview.Source = bitmap;
            _previewBytes = bytes;
            _savePreview.IsEnabled = true;
            _previewStatus.Text = UiText.Translate(artifact is null ? "设计投影已更新。" : "成品读回已更新。");
        }
        catch (OperationCanceledException) { if (_previewCancellation == cancellation) _previewStatus.Text = UiText.Translate("预览已取消。"); }
        catch (Exception error) { if (_previewCancellation == cancellation) _previewStatus.Text = $"{UiText.Translate("预览失败：")}{error.Message}"; }
        finally
        {
            if (File.Exists(preview)) File.Delete(preview);
            if (File.Exists(composite)) File.Delete(composite);
            if (_previewCancellation == cancellation)
            {
                _previewCancellation = null;
                _cancelPreview.IsEnabled = false;
            }
            cancellation.Dispose();
        }
    }

    private static void AddPreviewField(Panel panel, string label, TextBox field)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(8, 4) });
        panel.Children.Add(field);
    }

    private void LoadMeasuredGeometry(ProjectGeometry geometry)
    {
        _measuredInner.Text = Format(geometry.InnerRadiusMm);
        _measuredOuter.Text = Format(geometry.OuterRadiusMm);
        _measuredLinear.Text = Format(geometry.PitchLinear);
        _measuredQuadratic.Text = Format(geometry.PitchQuadratic);
        _measuredCubic.Text = Format(geometry.PitchCubic);
    }

    private async Task SavePreviewAsync()
    {
        if (_previewBytes is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiText.Translate("保存预览"), DefaultExtension = "png", SuggestedFileName = "disc-preview",
            FileTypeChoices = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
        });
        string? path = file?.TryGetLocalPath();
        if (path is null) return;
        try { await File.WriteAllBytesAsync(path, _previewBytes); _previewStatus.Text = $"{UiText.Translate("已保存：")}{path}"; }
        catch (Exception error) { _previewStatus.Text = $"{UiText.Translate("保存失败：")}{error.Message}"; }
    }
}
