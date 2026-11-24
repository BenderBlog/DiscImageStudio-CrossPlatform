using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using DiscImageStudio.Avalonia.Controls;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.Core;
using SkiaSharp;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private readonly ComboBox _newFamily = new() { ItemsSource = new[] { "CD", "DVD", "蓝光" }, SelectedIndex = 0, Width = 100 };
    private readonly DesignCanvas _designCanvas = new() { Height = 600, MinWidth = 350 };
    private readonly ListBox _layerList = new() { MinHeight = 140 };
    private readonly NumericUpDown _layerX = LayerNumber(-120, 120, 0);
    private readonly NumericUpDown _layerY = LayerNumber(-120, 120, 0);
    private readonly NumericUpDown _layerRotation = LayerNumber(-360, 360, 0);
    private readonly NumericUpDown _layerScale = LayerNumber(0.05m, 20, 1);
    private readonly CheckBox _layerVisible = new() { Content = "显示图层" };
    private bool _updatingLayer;
    private bool _projectDirty;
    private bool _closingConfirmed;

    private static NumericUpDown LayerNumber(decimal min, decimal max, decimal value) => new()
    {
        Minimum = min, Maximum = max, Value = value, Increment = 0.1m, Width = 130
    };

    private Control BuildDesignView()
    {
        var import = new Button { Content = "导入图片" };
        var remove = new Button { Content = "删除图层" };
        var relink = new Button { Content = "重新定位" };
        var up = new Button { Content = "上移" };
        var down = new Button { Content = "下移" };
        import.Click += async (_, _) => await ImportLayersAsync();
        remove.Click += (_, _) => RemoveSelectedLayer();
        relink.Click += async (_, _) => await RelinkSelectedLayerAsync();
        up.Click += (_, _) => MoveSelectedLayer(-1);
        down.Click += (_, _) => MoveSelectedLayer(1);
        _layerList.SelectionChanged += (_, _) => SelectLayer(_layerList.SelectedIndex);
        _designCanvas.SelectionChanged = id =>
        {
            if (_project is null) return;
            _layerList.SelectedIndex = _project.Layers.ToList().FindIndex(layer => layer.Id == id);
        };
        _designCanvas.LayerChanged = UpdateLayer;
        _layerX.ValueChanged += (_, _) => UpdateSelectedLayer();
        _layerY.ValueChanged += (_, _) => UpdateSelectedLayer();
        _layerRotation.ValueChanged += (_, _) => UpdateSelectedLayer();
        _layerScale.ValueChanged += (_, _) => UpdateSelectedLayer();
        _layerVisible.IsCheckedChanged += (_, _) => UpdateSelectedLayer();
        var buttons = new WrapPanel();
        buttons.Children.Add(import);
        buttons.Children.Add(remove);
        buttons.Children.Add(relink);
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        var sidebar = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        sidebar.Children.Add(buttons);
        sidebar.Children.Add(_layerList);
        AddField(sidebar, "水平位置 (mm)", _layerX);
        AddField(sidebar, "垂直位置 (mm)", _layerY);
        AddField(sidebar, "旋转 (°)", _layerRotation);
        AddField(sidebar, "缩放倍率", _layerScale);
        sidebar.Children.Add(_layerVisible);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*"), Margin = new Thickness(16) };
        grid.Children.Add(new ScrollViewer { Content = sidebar });
        Grid.SetColumn(_designCanvas, 1);
        grid.Children.Add(_designCanvas);
        return grid;
    }

    private static void AddField(Panel panel, string label, Control control)
    {
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(control);
    }

    private void CreateProject()
    {
        if (_jobCancellation is not null) return;
        DiscPresetJsonDocument presets = DiscPresetJsonStore.LoadBuiltIn();
        string family;
        ProjectGeometry geometry;
        ProjectBluRaySettings? bluRay = null;
        if (_newFamily.SelectedIndex == 1)
        {
            DvdDiscPresetDefinition p = presets.DvdPresets[0];
            family = ProjectDocument.DvdFamily;
            geometry = new(p.InnerRadiusMm, p.OuterRadiusMm, p.TotalSectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors);
        }
        else if (_newFamily.SelectedIndex == 2)
        {
            BluRayDiscPresetDefinition p = presets.BluRayPresets![0];
            family = ProjectDocument.BluRayFamily;
            geometry = new(p.InnerRadiusMm, p.OuterRadiusMm, p.TotalSectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors);
            bluRay = new(p.InvertMapping);
        }
        else
        {
            CdDiscPresetDefinition p = presets.CdPresets[0];
            family = ProjectDocument.CdFamily;
            geometry = new(p.InnerRadiusMm, p.OuterRadiusMm, p.Sectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors);
        }
        string output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            family == ProjectDocument.CdFamily ? "disc-image.wav" : "disc-image.iso");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var project = new ProjectDocument(ProjectJsonStore.CurrentSchemaVersion, "新工程", family, geometry, [],
            new ProjectOutputs(output, true, "", "", true), null, null, now, now, ToneProfile.Photo, bluRay);
        _projectPath = null;
        _lastGeneratedPath = null;
        ResetProjectDisplays();
        SetProject(project);
        LoadMeasuredGeometry(project.Geometry);
        _projectDirty = true;
    }

    private void ResetProjectDisplays()
    {
        _previewCancellation?.Cancel();
        _previewCancellation = null;
        _cancelPreview.IsEnabled = false;
        _savePreview.IsEnabled = false;
        _previewBytes = null;
        (_discPreview.Source as IDisposable)?.Dispose();
        _discPreview.Source = null;
        (_projectPreview.Source as IDisposable)?.Dispose();
        _projectPreview.Source = null;
        _previewStatus.Text = UiText.Translate("请选择工程并添加图片。");
        _jobStatus.Text = "";
    }

    private void SetProject(ProjectDocument project)
    {
        bool changedGeometry = _project is null || _project.Geometry != project.Geometry || _project.DiscFamily != project.DiscFamily;
        _project = project;
        _projectStatus.Text = $"{project.Name} · {project.FamilyLabel} · {project.Layers.Count} {UiText.Translate("图层")}";
        _generate.IsEnabled = project.Layers.Any(layer => layer.Visible);
        _designCanvas.OuterRadiusMm = OutputRadius(project);
        _designCanvas.InnerRadiusMm = project.Geometry.InnerRadiusMm;
        RefreshLayerList();
        LoadProjectSettings(project);
        if (changedGeometry) LoadMeasuredGeometry(project.Geometry);
    }

    private async Task<bool> SaveProjectAsync()
    {
        if (_project is null || _jobCancellation is not null) return false;
        if (_projectPath is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = UiText.Translate("保存工程"), DefaultExtension = "discproj", SuggestedFileName = _project.Name,
                FileTypeChoices = [new FilePickerFileType("Disc Image Studio") { Patterns = ["*.discproj"] }]
            });
            _projectPath = file?.TryGetLocalPath();
            if (_projectPath is null) return false;
        }
        try
        {
            _project = _project with { ModifiedUtc = DateTimeOffset.UtcNow };
            ProjectJsonStore.Save(_projectPath, _project);
            _projectDirty = false;
            RememberProject(_project, _projectPath);
            _projectStatus.Text = $"{UiText.Translate("已保存：")}{_projectPath}";
            return true;
        }
        catch (Exception error) { _projectStatus.Text = $"{UiText.Translate("保存失败：")}{error.Message}"; return false; }
    }

    private async Task ImportLayersAsync()
    {
        if (_project is null || _jobCancellation is not null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.Translate("导入图片"), AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(UiText.Translate("图片")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.svg"] }]
        });
        List<ProjectLayer> layers = _project.Layers.ToList();
        List<string> failures = [];
        foreach (IStorageFile file in files)
        {
            string? path = file.TryGetLocalPath();
            if (path is null) continue;
            try
            {
                ValidateLayerImage(path);
                layers.Insert(0, new ProjectLayer(Guid.NewGuid().ToString("N"), Path.GetFileName(path), path, true, 0, 0, 0, 1));
            }
            catch (Exception error) { failures.Add($"{Path.GetFileName(path)}：{error.Message}"); }
        }
        SetProject(_project with { Layers = layers });
        if (files.Count > failures.Count) _projectDirty = true;
        if (failures.Count > 0) _projectStatus.Text = UiText.Translate("部分图片导入失败：") + string.Join("；", failures);
        if (layers.Count > 0) _layerList.SelectedIndex = 0;
    }

    private void RefreshLayerList(string? selectedId = null)
    {
        if (_project is null) return;
        _updatingLayer = true;
        _layerList.ItemsSource = _project.Layers.Select(layer => layer.Name).ToArray();
        int index = selectedId is null ? -1 : _project.Layers.ToList().FindIndex(layer => layer.Id == selectedId);
        _layerList.SelectedIndex = index;
        _designCanvas.SetLayers(_project.Layers);
        _updatingLayer = false;
        SelectLayer(index);
    }

    private void SelectLayer(int index)
    {
        if (_updatingLayer || _project is null) return;
        ProjectLayer? layer = index >= 0 && index < _project.Layers.Count ? _project.Layers[index] : null;
        _designCanvas.SelectedId = layer?.Id;
        _designCanvas.InvalidateVisual();
        if (layer is null) return;
        _updatingLayer = true;
        _layerX.Value = (decimal)Math.Clamp(layer.TranslateXMm, -120, 120);
        _layerY.Value = (decimal)Math.Clamp(layer.TranslateYMm, -120, 120);
        _layerRotation.Value = (decimal)Math.Clamp(layer.RotationDeg, -360, 360);
        _layerScale.Value = (decimal)Math.Clamp(layer.Scale, 0.05, 20);
        _layerVisible.IsChecked = layer.Visible;
        _updatingLayer = false;
    }

    private void UpdateSelectedLayer()
    {
        if (_updatingLayer || _project is null || _layerList.SelectedIndex < 0) return;
        ProjectLayer layer = _project.Layers[_layerList.SelectedIndex];
        UpdateLayer(layer with { TranslateXMm = (double)(_layerX.Value ?? 0), TranslateYMm = (double)(_layerY.Value ?? 0),
            RotationDeg = (double)(_layerRotation.Value ?? 0), Scale = (double)(_layerScale.Value ?? 1), Visible = _layerVisible.IsChecked == true });
    }

    private void UpdateLayer(ProjectLayer layer)
    {
        if (_project is null) return;
        ProjectLayer[] layers = _project.Layers.Select(item => item.Id == layer.Id ? layer : item).ToArray();
        _project = _project with { Layers = layers };
        _projectDirty = true;
        _generate.IsEnabled = layers.Any(item => item.Visible);
        _designCanvas.SetLayers(layers);
        if (!_updatingLayer && _designCanvas.SelectedId == layer.Id)
        {
            _updatingLayer = true;
            _layerX.Value = (decimal)Math.Clamp(layer.TranslateXMm, -120, 120);
            _layerY.Value = (decimal)Math.Clamp(layer.TranslateYMm, -120, 120);
            _layerRotation.Value = (decimal)Math.Clamp(layer.RotationDeg, -360, 360);
            _layerScale.Value = (decimal)Math.Clamp(layer.Scale, 0.05, 20);
            _updatingLayer = false;
        }
    }

    private void RemoveSelectedLayer()
    {
        if (_project is null || _layerList.SelectedIndex < 0) return;
        var layers = _project.Layers.ToList();
        layers.RemoveAt(_layerList.SelectedIndex);
        SetProject(_project with { Layers = layers });
        _projectDirty = true;
    }

    private async Task RelinkSelectedLayerAsync()
    {
        if (_project is null || _layerList.SelectedIndex < 0 || _jobCancellation is not null) return;
        ProjectLayer layer = _project.Layers[_layerList.SelectedIndex];
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.Translate("重新定位图层图片"),
            FileTypeFilter = [new FilePickerFileType(UiText.Translate("图片")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.svg"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null || _project is null || !_project.Layers.Any(item => item.Id == layer.Id)) return;
        try
        {
            ValidateLayerImage(path);
            UpdateLayer(layer with { ImagePath = path });
            RefreshLayerList(layer.Id);
        }
        catch (Exception error) { _projectStatus.Text = $"{UiText.Translate("图片读取失败：")}{error.Message}"; }
    }

    private static void ValidateLayerImage(string path)
    {
        if (SvgLayer.IsSvg(path)) { using var svg = SvgLayer.Load(path); return; }
        using SKBitmap image = SKBitmap.Decode(path) ?? throw new InvalidDataException("图片格式不支持或文件已损坏。");
        if (image.Width <= 0 || image.Height <= 0) throw new InvalidDataException("图片尺寸无效。");
    }

    private void MoveSelectedLayer(int direction)
    {
        if (_project is null) return;
        int oldIndex = _layerList.SelectedIndex;
        int next = oldIndex + direction;
        if (oldIndex < 0 || next < 0 || next >= _project.Layers.Count) return;
        var layers = _project.Layers.ToList();
        ProjectLayer layer = layers[oldIndex];
        layers.RemoveAt(oldIndex);
        layers.Insert(next, layer);
        _project = _project with { Layers = layers };
        _projectDirty = true;
        RefreshLayerList(layer.Id);
    }

    private async Task RefreshProjectPreviewAsync()
    {
        if (_project is null || !_project.Layers.Any(layer => layer.Visible)) { _projectPreview.Source = null; return; }
        string path = Path.Combine(Path.GetTempPath(), $"disc-image-preview-{Guid.NewGuid():N}.png");
        try
        {
            ProjectDocument project = _project;
            await Task.Run(() => DesignComposer.Render(project.Layers, OutputRadius(project), 1024, path, CancellationToken.None));
            using var stream = File.OpenRead(path);
            _projectPreview.Source = new global::Avalonia.Media.Imaging.Bitmap(stream);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!_projectDirty) return true;
        var dialog = new Window { Title = UiText.Translate("未保存的工程"), Width = 400, Height = 170,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = UiText.Translate("保存") };
        var discard = new Button { Content = UiText.Translate("不保存") };
        var cancel = new Button { Content = UiText.Translate("取消") };
        save.Click += (_, _) => dialog.Close("save");
        discard.Click += (_, _) => dialog.Close("discard");
        cancel.Click += (_, _) => dialog.Close("cancel");
        actions.Children.Add(save);
        actions.Children.Add(discard);
        actions.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 18 };
        panel.Children.Add(new TextBlock { Text = UiText.Translate("工程有未保存的修改。") });
        panel.Children.Add(actions);
        dialog.Content = panel;
        string? result = await dialog.ShowDialog<string?>(this);
        return result == "discard" || (result == "save" && await SaveProjectAsync());
    }

    private async void ConfirmClose(object? sender, WindowClosingEventArgs e)
    {
        if (_closingConfirmed) return;
        if (_jobCancellation is not null) { e.Cancel = true; _jobStatus.Text = UiText.Translate("请等待生成完成或取消生成。"); return; }
        if (!_projectDirty) return;
        e.Cancel = true;
        if (await ConfirmDiscardChangesAsync()) { _closingConfirmed = true; Close(); }
    }
}
