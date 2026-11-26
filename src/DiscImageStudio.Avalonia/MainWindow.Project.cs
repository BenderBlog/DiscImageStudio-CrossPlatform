using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.BluRay;
using DiscImageStudio.Cd;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private ProjectDocument? _project;
    private string? _projectPath;
    private string? _lastGeneratedPath;
    private readonly TextBlock _projectStatus = new() { Text = "请选择 Disc Image Studio 工程。", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _jobStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Image _projectPreview = new() { Stretch = Stretch.Uniform, MaxHeight = 520 };
    private readonly Button _generate = new() { Content = "生成镜像", IsEnabled = false };
    private readonly Button _cancel = new() { Content = "取消", IsEnabled = false };
    private CancellationTokenSource? _jobCancellation;

    private Control BuildProjectView()
    {
        var open = new Button { Content = "打开工程" };
        open.Click += async (_, _) => await OpenProjectAsync();
        var create = new Button { Content = "新建工程" };
        create.Click += async (_, _) => { if (await ConfirmDiscardChangesAsync()) CreateProject(); };
        var save = new Button { Content = "保存工程" };
        save.Click += async (_, _) => await SaveProjectAsync();
        _generate.Click += async (_, _) => await GenerateProjectAsync();
        _cancel.Click += (_, _) => _jobCancellation?.Cancel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        actions.Children.Add(_newFamily);
        actions.Children.Add(create);
        actions.Children.Add(open);
        actions.Children.Add(save);
        actions.Children.Add(_generate);
        actions.Children.Add(_cancel);
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = "工程", FontSize = 24 });
        panel.Children.Add(actions);
        panel.Children.Add(_projectStatus);
        panel.Children.Add(_jobStatus);
        if (OperatingSystem.IsMacOS()) panel.Children.Add(BuildBurnView());
        panel.Children.Add(BuildPreferencesView());
        panel.Children.Add(_projectPreview);
        return new ScrollViewer { Content = panel };
    }

    private async Task OpenProjectAsync()
    {
        if (_jobCancellation is not null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.Translate("打开工程"),
            FileTypeFilter = [new FilePickerFileType("Disc Image Studio") { Patterns = ["*.discproj"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null) return;
        await OpenProjectPathAsync(path);
    }

    private async Task OpenProjectPathAsync(string path)
    {
        if (_jobCancellation is not null) return;
        if (!File.Exists(path))
        {
            _projectStatus.Text = UiText.Translate("工程文件已移动或删除。");
            return;
        }
        if (!await ConfirmDiscardChangesAsync()) return;
        try
        {
            ProjectDocument project = ProjectJsonStore.Load(path);
            _projectPath = path;
            ResetProjectDisplays();
            SetProject(project);
            LoadMeasuredGeometry(project.Geometry);
            _lastGeneratedPath = File.Exists(project.Outputs.OutputPath) ? project.Outputs.OutputPath : null;
            _projectDirty = false;
            RememberProject(project, path);
            try { await RefreshProjectPreviewAsync(); }
            catch (Exception error) { _projectStatus.Text = $"{UiText.Translate("工程已打开，图层预览失败：")}{error.Message}. {UiText.Translate("请在设计页重新定位图片。")} "; }
        }
        catch (Exception error) { _projectStatus.Text = $"{UiText.Translate("打开失败：")}{error.Message}"; }
    }

    private async Task GenerateProjectAsync()
    {
        if (_project is null || _jobCancellation is not null) return;
        ProjectDocument project = _project;
        string extension = project.IsCd && string.IsNullOrWhiteSpace(project.Outputs.DataDirectory) ? "wav" : "iso";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiText.Translate("保存生成文件"),
            DefaultExtension = extension,
            SuggestedFileName = project.Name,
            FileTypeChoices = [new FilePickerFileType(extension == "wav" ? "WAV" : "ISO") { Patterns = [$"*.{extension}"] }]
        });
        string? outputPath = file?.TryGetLocalPath();
        if (outputPath is null) return;
        StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string fullOutput = Path.GetFullPath(outputPath);
        if ((_projectPath is not null && fullOutput.Equals(Path.GetFullPath(_projectPath), pathComparison))
            || project.Layers.Any(layer => fullOutput.Equals(Path.GetFullPath(layer.ImagePath), pathComparison)))
        {
            _jobStatus.Text = UiText.Translate("输出路径不能与工程文件或图层图片相同。");
            return;
        }
        project = project with { Outputs = project.Outputs with { OutputPath = outputPath } };
        _jobCancellation = new CancellationTokenSource();
        _generate.IsEnabled = false;
        _cancel.IsEnabled = true;
        string composite = Path.Combine(Path.GetTempPath(), $"disc-image-composite-{Guid.NewGuid():N}.png");
        try
        {
            var progress = new Progress<DiscJobProgress>(value => _jobStatus.Text = value.Message);
            CancellationToken token = _jobCancellation.Token;
            _jobStatus.Text = UiText.Translate("正在合成图片…");
            DiscImageResult result = await Task.Run(() =>
            {
                DesignComposer.Render(project.Layers, OutputRadius(project), DesignComposer.GenerationSize, composite, token);
                return ImageGenerationService.Generate(project, composite, progress, token);
            });
            _lastGeneratedPath = result.OutputPath;
            if (_project is not null)
            {
                _project = _project with { Outputs = _project.Outputs with { OutputPath = result.OutputPath } };
                _projectDirty = true;
            }
            _jobStatus.Text = result.Summary ?? $"{UiText.Translate("已保存：")}{result.OutputPath}";
        }
        catch (OperationCanceledException) { _jobStatus.Text = UiText.Translate("任务已取消。"); }
        catch (Exception error) { _jobStatus.Text = $"{UiText.Translate("生成失败：")}{error.Message}"; }
        finally
        {
            if (File.Exists(composite)) File.Delete(composite);
            _jobCancellation.Dispose();
            _jobCancellation = null;
            _generate.IsEnabled = true;
            _cancel.IsEnabled = false;
        }
    }

    private static double OutputRadius(ProjectDocument project)
    {
        ProjectGeometry g = project.Geometry;
        long usable = ImageGenerationService.ResolveUsableSectors(project);
        return project.Family switch
        {
            OpticalDiscFamily.CompactDisc => new CdDiscParameters(g.InnerRadiusMm, g.OuterRadiusMm, g.Sectors,
                PitchLinear: g.PitchLinear, PitchQuadratic: g.PitchQuadratic, PitchCubic: g.PitchCubic,
                UsableSectors: usable).OutputOuterRadiusMm,
            OpticalDiscFamily.Dvd => new DvdStreamingOptions(checked((uint)g.Sectors), g.InnerRadiusMm, g.OuterRadiusMm,
                PitchLinear: g.PitchLinear, PitchQuadratic: g.PitchQuadratic, PitchCubic: g.PitchCubic,
                UsableSectors: checked((uint)usable)).OutputOuterRadiusMm,
            OpticalDiscFamily.BluRay => new BluRayDiscParameters(checked((uint)g.Sectors), 1, g.InnerRadiusMm, g.OuterRadiusMm,
                PitchLinear: g.PitchLinear, PitchQuadratic: g.PitchQuadratic, PitchCubic: g.PitchCubic,
                UsableSectors: checked((uint)usable)).OutputOuterRadiusMm,
            _ => throw new ArgumentOutOfRangeException(nameof(project))
        };
    }
}
