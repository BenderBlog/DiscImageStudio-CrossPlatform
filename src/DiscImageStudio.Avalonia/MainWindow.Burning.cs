using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DiscImageStudio.Avalonia.Services;
using DiscImageStudio.Core;

namespace DiscImageStudio.Avalonia;

public sealed partial class MainWindow
{
    private readonly ComboBox _burnDrive = new() { MinWidth = 260 };
    private readonly TextBlock _burnStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _burnProgress = new() { Minimum = 0, Maximum = 100, IsVisible = false };
    private readonly TextBlock _burnPercent = new() { IsVisible = false };
    private readonly Button _refreshBurnDrives = new() { Content = "刷新光驱" };
    private readonly Button _burn = new() { Content = "刻录生成的镜像" };

    private Control BuildBurnView()
    {
        _refreshBurnDrives.Click += async (_, _) => await RefreshBurnDrivesAsync();
        _burn.Click += async (_, _) => await BurnGeneratedImageAsync();
        var actions = new WrapPanel();
        actions.Children.Add(_burnDrive);
        actions.Children.Add(_refreshBurnDrives);
        actions.Children.Add(_burn);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "macOS 刻录", FontSize = 18 });
        panel.Children.Add(actions);
        panel.Children.Add(_burnProgress);
        panel.Children.Add(_burnPercent);
        panel.Children.Add(_burnStatus);
        return panel;
    }

    private async Task RefreshBurnDrivesAsync()
    {
        if (_jobCancellation is not null) return;
        _jobCancellation = new CancellationTokenSource();
        _refreshBurnDrives.IsEnabled = false;
        _burn.IsEnabled = false;
        _cancel.IsEnabled = true;
        _burnStatus.Text = "正在查找光驱…";
        try
        {
            IReadOnlyList<MacOpticalDrive> drives = await MacDiscRecorder.GetDrivesAsync(_jobCancellation.Token);
            _burnDrive.ItemsSource = drives;
            _burnDrive.SelectedIndex = drives.Count > 0 ? 0 : -1;
            _burnStatus.Text = drives.Count > 0 ? $"找到 {drives.Count} 个光驱。" : "没有找到可访问的光驱。";
        }
        catch (OperationCanceledException) { _burnStatus.Text = "已取消查找光驱。"; }
        catch (Exception error) { _burnStatus.Text = $"查找光驱失败：{error.Message}"; }
        finally
        {
            _jobCancellation.Dispose();
            _jobCancellation = null;
            _refreshBurnDrives.IsEnabled = true;
            _burn.IsEnabled = true;
            _cancel.IsEnabled = false;
        }
    }

    private async Task BurnGeneratedImageAsync()
    {
        if (_jobCancellation is not null) return;
        ProjectDocument? project = _project;
        string? image = _lastGeneratedPath;
        if (project is null || image is null || !File.Exists(image))
        {
            _burnStatus.Text = "请先打开工程并生成镜像。";
            return;
        }
        if (project.Family == OpticalDiscFamily.BluRay)
        {
            _burnStatus.Text = "当前支持 CD 和 DVD 刻录。";
            return;
        }
        if (_burnDrive.SelectedItem is not MacOpticalDrive drive)
        {
            _burnStatus.Text = "请刷新并选择光驱。";
            return;
        }
        bool cd = project.Family == OpticalDiscFamily.CompactDisc;
        bool audio = cd && string.IsNullOrWhiteSpace(project.Outputs.DataDirectory);
        string extension = Path.GetExtension(image);
        if (!extension.Equals(audio ? ".wav" : ".iso", StringComparison.OrdinalIgnoreCase))
        {
            _burnStatus.Text = "镜像格式与当前工程不匹配，请重新生成。";
            return;
        }
        _jobCancellation = new CancellationTokenSource();
        _burn.IsEnabled = false;
        _refreshBurnDrives.IsEnabled = false;
        _generate.IsEnabled = false;
        _cancel.IsEnabled = true;
        _burnProgress.IsVisible = true;
        _burnProgress.IsIndeterminate = true;
        _burnProgress.Value = 0;
        _burnPercent.IsVisible = true;
        _burnPercent.Text = "检查盘片…";
        bool acceptingProgress = true;
        bool completed = false;
        try
        {
            CancellationToken token = _jobCancellation.Token;
            _burnStatus.Text = "正在检查盘片…";
            MacDiscInfo disc = await MacDiscRecorder.ReadDiscAsync(drive.Address, cd, token);
            long bytes = new FileInfo(image).Length - (audio ? 44 : 0);
            int sectorSize = audio ? 2352 : 2048;
            if (bytes <= 0 || bytes % sectorSize != 0)
                throw new InvalidDataException("镜像长度无效，请重新生成镜像。");
            long sectors = bytes / sectorSize;
            if (disc.RemainingSectors is long remaining && sectors > remaining)
                throw new InvalidOperationException($"镜像需要 {sectors} 个扇区，盘片剩余 {remaining} 个扇区。");
            if (!await ConfirmBurnAsync(drive, disc, image, sectors)) return;
            token.ThrowIfCancellationRequested();
            MacDiscInfo current = await MacDiscRecorder.ReadDiscAsync(drive.Address, cd, token);
            if (current.RemainingSectors is long capacity && sectors > capacity)
                throw new InvalidOperationException("当前盘片的剩余容量不足。");
            _burnStatus.Text = "正在刻录…";
            _burnProgress.IsIndeterminate = false;
            _burnPercent.Text = "0%";
            var progress = new Progress<MacBurnProgress>(value =>
            {
                if (!acceptingProgress) return;
                _burnStatus.Text = value.Message;
                if (value.Fraction is double fraction)
                {
                    _burnProgress.Value = fraction * 100;
                    _burnPercent.Text = value.Finalizing ? "正在封盘…" : $"{fraction:P0}";
                }
            });
            await MacDiscRecorder.BurnAsync(drive.Address, image, audio, cd, bytes, progress, token);
            acceptingProgress = false;
            _burnProgress.Value = 100;
            _burnPercent.Text = "100%";
            _burnStatus.Text = "刻录完成。";
            completed = true;
        }
        catch (OperationCanceledException) { _burnStatus.Text = "刻录已取消。"; }
        catch (Exception error) { _burnStatus.Text = $"刻录失败：{error.Message}"; }
        finally
        {
            acceptingProgress = false;
            _burnProgress.IsIndeterminate = false;
            if (!completed)
            {
                _burnProgress.IsVisible = false;
                _burnPercent.IsVisible = false;
            }
            _jobCancellation.Dispose();
            _jobCancellation = null;
            _burn.IsEnabled = true;
            _refreshBurnDrives.IsEnabled = true;
            _generate.IsEnabled = _project?.Layers.Any(layer => layer.Visible) == true;
            _cancel.IsEnabled = false;
        }
    }

    private async Task<bool> ConfirmBurnAsync(MacOpticalDrive drive, MacDiscInfo disc, string image, long sectors)
    {
        var dialog = new Window { Title = "确认刻录", Width = 520, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var confirm = new Button { Content = "开始刻录" };
        var cancel = new Button { Content = "取消" };
        confirm.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = $"光驱：{drive}\n盘片：{disc.Description}\n镜像：{image}\n镜像扇区数：{sectors}"
            + (disc.RemainingSectors is long remaining ? $"\n可写扇区数：{remaining}" : ""), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(buttons);
        dialog.Content = panel;
        return await dialog.ShowDialog<bool>(this);
    }
}
