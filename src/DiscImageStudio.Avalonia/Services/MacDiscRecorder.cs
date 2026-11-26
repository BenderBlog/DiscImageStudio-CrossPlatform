using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscImageStudio.Avalonia.Services;

internal sealed record MacOpticalDrive(string Address, string Name)
{
    public override string ToString() => $"{Name} ({Address})";
}

internal sealed record MacDiscInfo(string Description, long? RemainingSectors);
internal sealed record MacBurnProgress(string Message, double? Fraction, bool Finalizing = false);

internal static partial class MacDiscRecorder
{
    private const int InterruptSignal = 2;
    private const int OutputLimit = 65536;

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int pid, int signal);

    public static async Task<IReadOnlyList<MacOpticalDrive>> GetDrivesAsync(CancellationToken token)
    {
        string recorder = FindRecorder();
        List<MacOpticalDrive> drives = [];
        foreach (string kind in new[] { "IOCompactDiscServices", "IODVDServices", "IOBDServices" })
        {
            var tree = await RunAsync("/usr/sbin/ioreg", ["-r", "-c", kind, "-d", "1"], token);
            int count = tree.Output.Split('\n').Count(line => line.Contains($"class {kind},", StringComparison.Ordinal));
            for (int index = 0; index < count; index++)
            {
                string address = $"{kind}/{index}";
                var result = await RunAsync(recorder, [$"dev={address}", "-inq"], token);
                Match vendor = VendorRegex().Match(result.Output);
                Match product = ProductRegex().Match(result.Output);
                if (!vendor.Success || !product.Success) continue;
                drives.Add(new(address, $"{vendor.Groups[1].Value.Trim()} {product.Groups[1].Value.Trim()}".Trim()));
            }
        }
        return drives;
    }

    public static async Task<MacDiscInfo> ReadDiscAsync(string address, bool cd, CancellationToken token)
    {
        var result = await RunAsync(FindRecorder(), [$"dev={address}", "-v", "-minfo"], token);
        if (result.ExitCode != 0) throw new IOException(DescribeFailure(result.Output));
        Match status = StatusRegex().Match(result.Output);
        if (!status.Success || !status.Groups[1].Value.Trim().Equals("empty", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("刻录需要空白盘，请检查盘片状态。\n" + result.Output);
        Match media = MediaRegex().Match(result.Output);
        if (!media.Success) throw new InvalidOperationException("无法识别盘片类型。\n" + result.Output);
        string mediaType = media.Groups[1].Value.Trim();
        if (cd ? !mediaType.StartsWith("CD", StringComparison.OrdinalIgnoreCase)
               : !mediaType.StartsWith("DVD", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"当前盘片类型与工程不匹配：{mediaType}");
        long? sectors = ReadCapacity(result.Output, cd);
        if (sectors is null)
        {
            var atip = await RunAsync(FindRecorder(), [$"dev={address}", "-v", "-atip"], token);
            if (atip.ExitCode == 0) sectors = ReadCapacity(atip.Output, cd);
        }
        if (sectors is null) throw new InvalidOperationException("无法读取盘片的可写容量，请检查盘片和光驱。");
        return new(mediaType, sectors);
    }

    public static async Task BurnAsync(string address, string path, bool audio, bool cd,
        long totalBytes, IProgress<MacBurnProgress> progress, CancellationToken token)
    {
        List<string> args = ["-v", $"dev={address}"];
        if (cd) args.Add("-sao");
        args.Add(audio ? "-audio" : "-data");
        args.Add(path);
        var result = await RunAsync(FindRecorder(), args, token, progress, totalBytes);
        if (result.ExitCode != 0) throw new IOException(DescribeFailure(result.Output));
    }

    private static string FindRecorder()
    {
        string bundled = Path.Combine(AppContext.BaseDirectory, "tools", "cdrecord");
        if (File.Exists(bundled)) return bundled;
        foreach (string path in new[] { "/opt/homebrew/bin/cdrecord", "/usr/local/bin/cdrecord", "/opt/schily/bin/cdrecord" })
            if (File.Exists(path)) return path;
        throw new FileNotFoundException("找不到 cdrecord，请先安装 cdrtools。\n运行：brew install cdrtools");
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken token, IProgress<MacBurnProgress>? progress = null, long totalBytes = 0)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.Environment["LC_ALL"] = "C";
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException($"无法启动 {executable}");
        using CancellationTokenRegistration registration = token.Register(() =>
        {
            try { if (!process.HasExited) SendSignal(process.Id, InterruptSignal); }
            catch (InvalidOperationException) { }
        });
        var output = new StringBuilder();
        Task stdout = ReadAsync(process.StandardOutput, output, progress, totalBytes);
        Task stderr = ReadAsync(process.StandardError, output, progress, totalBytes);
        await process.WaitForExitAsync();
        await Task.WhenAll(stdout, stderr);
        token.ThrowIfCancellationRequested();
        return (process.ExitCode, output.ToString());
    }

    private static async Task ReadAsync(StreamReader reader, StringBuilder output, IProgress<MacBurnProgress>? progress, long totalBytes)
    {
        char[] buffer = new char[1024];
        var line = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                char value = buffer[i];
                if (value is '\r' or '\n')
                {
                    if (line.Length == 0) continue;
                    string text = line.ToString();
                    lock (output)
                    {
                        output.AppendLine(text);
                        if (output.Length > OutputLimit) output.Remove(0, output.Length - OutputLimit);
                    }
                    if (text.Contains("Fixating...", StringComparison.OrdinalIgnoreCase))
                        progress?.Report(new("正在封盘…", 1, true));
                    else if (ProgressRegex().Match(text) is { Success: true } match
                        && long.TryParse(match.Groups[1].Value, out long written) && totalBytes > 0)
                        progress?.Report(new(text, Math.Clamp(written * 1048576.0 / totalBytes, 0, 1)));
                    line.Clear();
                }
                else if (line.Length < 8192) line.Append(value);
            }
        }
        if (line.Length > 0) lock (output) output.AppendLine(line.ToString());
    }

    private static string DescribeFailure(string output) => string.IsNullOrWhiteSpace(output) ? "cdrecord 执行失败。" : output.Trim();

    private static long? ReadCapacity(string output, bool cd)
    {
        foreach (Regex regex in cd
            ? new[] { RemainingRegex(), FreeBlocksRegex(), LeadOutRegex() }
            : new[] { RemainingRegex(), FreeBlocksRegex(), BlankCapacityRegex() })
        {
            Match match = regex.Match(output);
            if (match.Success && long.TryParse(match.Groups[1].Value, out long value) && value > 0 && value <= 100_000_000)
                return value;
        }
        return null;
    }

    [GeneratedRegex(@"Vendor_info\s*:\s*'([^']*)'", RegexOptions.IgnoreCase)]
    private static partial Regex VendorRegex();
    [GeneratedRegex(@"Identifikation\s*:\s*'([^']*)'", RegexOptions.IgnoreCase)]
    private static partial Regex ProductRegex();
    [GeneratedRegex(@"^\s*disk status:\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex StatusRegex();
    [GeneratedRegex(@"^\s*Mounted media (?:type|class):\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MediaRegex();
    [GeneratedRegex(@"^\s*Remaining writable size:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex RemainingRegex();
    [GeneratedRegex(@"^\s*free blocks:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex FreeBlocksRegex();
    [GeneratedRegex(@"^\s*ATIP start of lead out:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LeadOutRegex();
    [GeneratedRegex(@"^\s*(\d+)\s+2048\s+0x00\s+Unformatt?ed or Blank Media", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex BlankCapacityRegex();
    [GeneratedRegex(@"Track\s+\d+:\s*(\d+)\s+(?:of\s+\d+\s+)?MB written", RegexOptions.IgnoreCase)]
    private static partial Regex ProgressRegex();
}
