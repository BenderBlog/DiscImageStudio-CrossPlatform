using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.Core;
using DiscImageStudio.Localization;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private sealed record LanguageChoice(string Code, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly UserPreferences _initialPreferences = UserPreferencesStore.Load();
    private UserPreferences _preferences = new("system", []);
    private readonly ListBox _recentProjects = new() { MinHeight = 80, MaxHeight = 180 };
    private readonly TextBlock _preferencesStatus = new();
    private readonly List<Action> _translationUpdates = [];
    private static readonly LanguageChoice[] Languages =
    [
        new("system", "System / 系统"), new("zh-CN", "简体中文"), new("zh-TW", "繁體中文"),
        new("en", "English"), new("ja", "日本語"), new("tr", "Türkçe"),
        new("es", "Español"), new("cs", "Čeština")
    ];

    private Control BuildPreferencesView()
    {
        var language = new ComboBox { ItemsSource = Languages, Width = 180 };
        language.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, item => item.Code == _preferences.Language));
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedItem is not LanguageChoice selected) return;
            TextBlock[] statusFields = [_projectStatus, _jobStatus, _previewStatus, _settingsStatus, _ditherStatus];
            string[] statusSources = statusFields.Select(field => UiText.SourceFor(field.Text ?? "")).ToArray();
            _preferences = _preferences with { Language = selected.Code };
            L.SetLanguage(selected.Code);
            SavePreferences();
            UpdateTranslations();
            for (int index = 0; index < statusFields.Length; index++) statusFields[index].Text = UiText.Translate(statusSources[index]);
            if (_project is not null && (_projectStatus.Text ?? "").StartsWith($"{_project.Name} · {_project.FamilyLabel} · ", StringComparison.Ordinal))
                _projectStatus.Text = $"{_project.Name} · {_project.FamilyLabel} · {_project.Layers.Count} {UiText.Translate("图层")}";
        };
        var open = new Button { Content = "打开选中工程" };
        var remove = new Button { Content = "移除记录" };
        var clear = new Button { Content = "清空最近工程" };
        open.Click += async (_, _) =>
        {
            if (_recentProjects.SelectedItem is RecentProject item) await OpenProjectPathAsync(item.Path);
        };
        _recentProjects.DoubleTapped += async (_, _) =>
        {
            if (_recentProjects.SelectedItem is RecentProject item) await OpenProjectPathAsync(item.Path);
        };
        remove.Click += (_, _) =>
        {
            if (_recentProjects.SelectedItem is not RecentProject item) return;
            _preferences.RecentProjects.Remove(item);
            SavePreferences();
            RefreshRecentProjects();
        };
        clear.Click += async (_, _) =>
        {
            if (_preferences.RecentProjects.Count == 0 || !await ConfirmClearRecentAsync()) return;
            _preferences.RecentProjects.Clear();
            SavePreferences();
            RefreshRecentProjects();
        };
        var buttons = new WrapPanel();
        buttons.Children.Add(open);
        buttons.Children.Add(remove);
        buttons.Children.Add(clear);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "语言" });
        panel.Children.Add(language);
        panel.Children.Add(new TextBlock { Text = "最近工程", FontSize = 18 });
        panel.Children.Add(_recentProjects);
        panel.Children.Add(buttons);
        panel.Children.Add(_preferencesStatus);
        RefreshRecentProjects();
        return panel;
    }

    private void RefreshRecentProjects()
    {
        _recentProjects.ItemsSource = _preferences.RecentProjects.ToArray();
    }

    private void RememberProject(ProjectDocument project, string path)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _preferences.RecentProjects.RemoveAll(item => string.Equals(item.Path, path, comparison));
        _preferences.RecentProjects.Insert(0, new RecentProject(project.Name, path));
        if (_preferences.RecentProjects.Count > 12) _preferences.RecentProjects.RemoveRange(12, _preferences.RecentProjects.Count - 12);
        SavePreferences();
        RefreshRecentProjects();
    }

    private void SavePreferences()
    {
        try { UserPreferencesStore.Save(_preferences); _preferencesStatus.Text = ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _preferencesStatus.Text = $"{UiText.Translate("保存设置失败：")}{error.Message}"; }
    }

    private async Task<bool> ConfirmClearRecentAsync()
    {
        var dialog = new Window { Title = UiText.Translate("清空最近工程"), Width = 440, Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var confirm = new Button { Content = UiText.Translate("清空") };
        var cancel = new Button { Content = UiText.Translate("取消") };
        confirm.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = UiText.Translate("将移除全部最近工程记录，工程文件不受影响。是否继续？"), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        panel.Children.Add(buttons);
        dialog.Content = panel;
        return await dialog.ShowDialog<bool>(this);
    }

    private void CaptureTranslations(ILogical root)
    {
        if (root is TextBlock text && text != _projectStatus && text != _jobStatus && text != _previewStatus
            && text != _settingsStatus && text != _ditherStatus && text != _preferencesStatus && text.Text is { Length: > 0 } value)
            _translationUpdates.Add(() => text.Text = UiText.Translate(value));
        if (root is ContentControl content && content.Content is string label)
            _translationUpdates.Add(() => content.Content = UiText.Translate(label));
        if (root is TabItem tab && tab.Header is string header)
            _translationUpdates.Add(() => tab.Header = UiText.Translate(header));
        foreach (ILogical child in root.GetLogicalChildren()) CaptureTranslations(child);
    }

    private void UpdateTranslations()
    {
        foreach (Action update in _translationUpdates) update();
        int selected = _newFamily.SelectedIndex;
        _newFamily.ItemsSource = new[] { "CD", "DVD", UiText.Translate("蓝光") };
        _newFamily.SelectedIndex = selected;
        if (_presets.ItemsSource is IEnumerable<PresetChoice> presets)
        {
            int presetIndex = _presets.SelectedIndex;
            _presets.ItemsSource = presets.ToArray();
            _presets.SelectedIndex = presetIndex;
        }
    }
}
