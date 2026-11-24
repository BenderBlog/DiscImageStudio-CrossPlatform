using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.Core;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private readonly TextBox _nameField = new();
    private readonly TextBox _innerField = new();
    private readonly TextBox _outerField = new();
    private readonly TextBox _sectorsField = new();
    private readonly TextBox _usableField = new();
    private readonly TextBox _linearField = new();
    private readonly TextBox _quadraticField = new();
    private readonly TextBox _cubicField = new();
    private readonly TextBox _dataDirectoryField = new();
    private readonly TextBox _labelField = new();
    private readonly NumericUpDown _toneStrength = new() { Minimum = 0, Maximum = 100, Value = 75, Increment = 5 };
    private readonly NumericUpDown _brightness = new() { Minimum = -64, Maximum = 64, Value = 0 };
    private readonly ComboBox _toneLevels = new() { ItemsSource = new[] { "2", "4" }, SelectedIndex = 0 };
    private readonly CheckBox _toneGamma = new() { Content = "sRGB 线性化" };
    private readonly CheckBox _interleave = new() { Content = "CD 音轨交织" };
    private readonly CheckBox _writeCue = new() { Content = "生成 CUE" };
    private readonly CheckBox _outerFiles = new() { Content = "文件放在外圈" };
    private readonly CheckBox _outerBleed = new() { Content = "外圈留白" };
    private readonly CheckBox _dvdCompatibility = new() { Content = "DVD 读取兼容模式" };
    private readonly CheckBox _bdInvert = new() { Content = "蓝光反转 3T/6T" };
    private readonly TextBlock _settingsStatus = new();
    private readonly ComboBox _presets = new() { MinWidth = 280 };
    private sealed record PresetChoice(string Name, ProjectGeometry Geometry, bool Invert = false)
    {
        public override string ToString() => UiText.Translate(Name);
    }

    private Control BuildSettingsView()
    {
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 8, MaxWidth = 650, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(new TextBlock { Text = "工程参数", FontSize = 24 });
        AddField(panel, "盘片预设", _presets);
        var usePreset = new Button { Content = "载入预设参数" };
        usePreset.Click += (_, _) =>
        {
            if (_presets.SelectedItem is not PresetChoice preset) return;
            LoadGeometryFields(preset.Geometry);
            if (_project?.IsBluRay == true) _bdInvert.IsChecked = preset.Invert;
        };
        panel.Children.Add(usePreset);
        AddField(panel, "工程名称", _nameField);
        AddField(panel, "内半径 (mm)", _innerField);
        AddField(panel, "外半径 (mm)", _outerField);
        AddField(panel, "总扇区", _sectorsField);
        AddField(panel, "可用扇区", _usableField);
        AddField(panel, "轨距一次项", _linearField);
        AddField(panel, "轨距二次项", _quadraticField);
        AddField(panel, "轨距三次项", _cubicField);
        AddField(panel, "数据文件夹", _dataDirectoryField);
        var chooseDirectory = new Button { Content = "选择文件夹" };
        chooseDirectory.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.Translate("选择数据文件夹") });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) _dataDirectoryField.Text = path;
        };
        panel.Children.Add(chooseDirectory);
        AddField(panel, "卷标", _labelField);
        AddField(panel, "抖动强度 (%)", _toneStrength);
        AddField(panel, "亮度", _brightness);
        AddField(panel, "灰度级数（CD）", _toneLevels);
        panel.Children.Add(_toneGamma);
        panel.Children.Add(_interleave);
        panel.Children.Add(_writeCue);
        panel.Children.Add(_outerFiles);
        panel.Children.Add(_outerBleed);
        panel.Children.Add(_dvdCompatibility);
        panel.Children.Add(_bdInvert);
        var apply = new Button { Content = "应用参数" };
        apply.Click += (_, _) => ApplyProjectSettings();
        panel.Children.Add(apply);
        panel.Children.Add(_settingsStatus);
        return new ScrollViewer { Content = panel };
    }

    private void LoadProjectSettings(ProjectDocument project)
    {
        ProjectGeometry g = project.Geometry;
        ToneProfile tone = project.Tone ?? ToneProfile.LegacyBinary;
        DiscPresetJsonDocument presets = DiscPresetJsonStore.LoadBuiltIn();
        _presets.ItemsSource = project.Family switch
        {
            OpticalDiscFamily.CompactDisc => presets.CdPresets.Select(p => new PresetChoice(p.DisplayName,
                new ProjectGeometry(p.InnerRadiusMm, p.OuterRadiusMm, p.Sectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors))).ToArray(),
            OpticalDiscFamily.Dvd => presets.DvdPresets.Select(p => new PresetChoice(p.DisplayName,
                new ProjectGeometry(p.InnerRadiusMm, p.OuterRadiusMm, p.TotalSectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors))).ToArray(),
            _ => (presets.BluRayPresets ?? []).Select(p => new PresetChoice(p.DisplayName,
                new ProjectGeometry(p.InnerRadiusMm, p.OuterRadiusMm, p.TotalSectors, p.PitchLinear, p.PitchQuadratic, p.PitchCubic, p.UsableSectors), p.InvertMapping)).ToArray()
        };
        _presets.SelectedIndex = 0;
        _nameField.Text = project.Name;
        LoadGeometryFields(g);
        _dataDirectoryField.Text = project.Outputs.DataDirectory;
        _labelField.Text = project.Outputs.VolumeLabel;
        _toneStrength.Value = (decimal)(tone.DitherStrength * 100);
        _brightness.Value = (decimal)tone.Brightness;
        _toneLevels.SelectedIndex = tone.Levels == 4 ? 1 : 0;
        _toneGamma.IsChecked = tone.SrgbLinearization;
        _interleave.IsChecked = project.Outputs.Interleave;
        _writeCue.IsChecked = project.Outputs.WriteCue;
        _outerFiles.IsChecked = project.Outputs.FilesAtOuterRing;
        _outerBleed.IsChecked = project.Outputs.OuterRingBleed;
        _dvdCompatibility.IsChecked = project.Outputs.DvdReadCompatibility;
        _bdInvert.IsChecked = project.BluRay?.InvertMapping ?? false;
        _toneLevels.IsEnabled = project.IsCd;
        _interleave.IsEnabled = _writeCue.IsEnabled = project.IsCd;
        _dvdCompatibility.IsEnabled = project.IsDvd;
        _bdInvert.IsEnabled = project.IsBluRay;
        _settingsStatus.Text = "";
    }

    private void LoadGeometryFields(ProjectGeometry g)
    {
        _innerField.Text = Format(g.InnerRadiusMm);
        _outerField.Text = Format(g.OuterRadiusMm);
        _sectorsField.Text = g.Sectors.ToString(CultureInfo.InvariantCulture);
        _usableField.Text = g.UsableSectors?.ToString(CultureInfo.InvariantCulture) ?? "";
        _linearField.Text = Format(g.PitchLinear);
        _quadraticField.Text = Format(g.PitchQuadratic);
        _cubicField.Text = Format(g.PitchCubic);
    }

    private void ApplyProjectSettings()
    {
        if (_project is null) { _settingsStatus.Text = UiText.Translate("请先打开或新建工程。"); return; }
        try
        {
            string name = (_nameField.Text ?? "").Trim();
            long sectors = long.Parse(_sectorsField.Text ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture);
            long? usable = string.IsNullOrWhiteSpace(_usableField.Text) ? null
                : long.Parse(_usableField.Text, NumberStyles.Integer, CultureInfo.InvariantCulture);
            var geometry = new ProjectGeometry(ParseNumber(_innerField), ParseNumber(_outerField), sectors,
                ParseNumber(_linearField), ParseNumber(_quadraticField), ParseNumber(_cubicField), usable);
            var tone = new ToneProfile((double)(_toneStrength.Value ?? 0) / 100,
                _project.IsCd && _toneLevels.SelectedIndex == 1 ? 4 : 2,
                (double)(_brightness.Value ?? 0), _toneGamma.IsChecked == true);
            ProjectOutputs outputs = _project.Outputs with
            {
                DataDirectory = (_dataDirectoryField.Text ?? "").Trim(), VolumeLabel = (_labelField.Text ?? "").Trim(),
                Interleave = _interleave.IsChecked == true, WriteCue = _writeCue.IsChecked == true,
                FilesAtOuterRing = _outerFiles.IsChecked == true, OuterRingBleed = _outerBleed.IsChecked == true,
                DvdReadCompatibility = _project.IsDvd && _dvdCompatibility.IsChecked == true
            };
            ProjectDocument next = _project with { Name = name, Geometry = geometry, Tone = tone, Outputs = outputs,
                BluRay = _project.IsBluRay ? new ProjectBluRaySettings(_bdInvert.IsChecked == true) : null };
            ProjectJsonStore.Validate(next);
            _ = OutputRadius(next);
            SetProject(next);
            _projectDirty = true;
            _settingsStatus.Text = UiText.Translate("参数已应用。");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or InvalidDataException)
        {
            _settingsStatus.Text = $"{UiText.Translate("参数无效：")}{error.Message}";
        }
    }

    private static double ParseNumber(TextBox field)
        => double.Parse(field.Text ?? "", NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
