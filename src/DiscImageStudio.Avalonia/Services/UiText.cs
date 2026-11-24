using DiscImageStudio.Localization;

namespace DiscImageStudio.Avalonia.Services;

internal static class UiText
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["工程名称"] = "Xaml.ProjectName", ["总扇区"] = "Xaml.GeometryTotalSectors",
        ["可用扇区"] = "Xaml.UsableSectors", ["一次项"] = "Xaml.LinearTerm",
        ["旋转 (°)"] = "Xaml.Rotation", ["数据文件夹"] = "Xaml.Folder",
        ["生成镜像"] = "Xaml.GenerateImageTrack", ["工程参数"] = "Xaml.ProjectParameters",
        ["保存预览"] = "Xaml.ExportPreview", ["生成 CUE"] = "Xaml.AlsoExportACUEFile",
        ["sRGB 线性化"] = "Xaml.SRGBLinearization", ["灰度级数（CD）"] = "Xaml.GrayLevels",
        ["抖动强度 (%)"] = "Xaml.Dithering",
        ["尺寸"] = "Xaml.OutputSizePx", ["盘面预览"] = "Xaml.Preview",
        ["保存工程"] = "Xaml.Save",
        ["清空最近工程"] = "清空最近工程", ["最近工程"] = "Xaml.RecentProjects",
        ["删除图层"] = "Xaml.DeleteLayer", ["导入图片"] = "Xaml.ImportImages"
    };
    private static readonly Dictionary<string, string> English = new()
    {
        ["参数"] = "Parameters", ["灰度抖动"] = "Grayscale dithering",
        ["黑白灰度抖动"] = "Black and white dithering", ["语言"] = "Language",
        ["最近工程"] = "Recent projects", ["打开选中工程"] = "Open selected project",
        ["移除记录"] = "Remove from list", ["清空最近工程"] = "Clear recent projects",
        ["水平位置 (mm)"] = "Horizontal position (mm)", ["垂直位置 (mm)"] = "Vertical position (mm)",
        ["上移"] = "Move up", ["下移"] = "Move down", ["显示图层"] = "Show layer",
        ["重新定位"] = "Relink", ["轨距一次项"] = "Linear pitch", ["轨距二次项"] = "Quadratic pitch",
        ["轨距三次项"] = "Cubic pitch", ["二次项"] = "Quadratic term", ["三次项"] = "Cubic term",
        ["选择文件夹"] = "Choose folder", ["载入预设参数"] = "Load preset", ["应用参数"] = "Apply parameters",
        ["缩放倍率"] = "Scale factor", ["文件放在外圈"] = "Place files at outer edge",
        ["外圈留白"] = "Leave outer margin", ["CD 音轨交织"] = "Interleave CD audio",
        ["DVD 读取兼容模式"] = "DVD read compatibility", ["蓝光反转 3T/6T"] = "Invert Blu-ray 3T/6T",
        ["成品读回"] = "Output readback", ["读取最近成品"] = "Read latest output",
        ["取消预览"] = "Cancel preview", ["使用生成参数"] = "Use generation parameters",
        ["实测内半径"] = "Measured inner radius", ["实测外半径"] = "Measured outer radius",
        ["蓝色表示文件占用区域；蓝光黑白表示 3T/6T 类别。"] = "Blue indicates file regions; black and white indicate Blu-ray 3T/6T.",
        ["打开图片"] = "Open image", ["保存 PNG"] = "Save PNG", ["亮度"] = "Brightness",
        ["逆交织"] = "Deinterleave", ["盘片预设"] = "Disc preset", ["新工程"] = "New project",
        ["工程有未保存的修改。"] = "The project has unsaved changes.", ["未保存的工程"] = "Unsaved project",
        ["工程文件已移动或删除。"] = "The project file has moved or was deleted.",
        ["请选择 Disc Image Studio 工程。"] = "Select a Disc Image Studio project.",
        ["请选择工程并添加图片。"] = "Select a project and add an image.", ["请选择图片。"] = "Select an image.",
        ["参数已应用。"] = "Parameters applied.", ["设计投影已更新。"] = "Design projection updated.",
        ["成品读回已更新。"] = "Output readback updated.", ["正在生成预览…"] = "Generating preview…",
        ["正在合成图片…"] = "Compositing image…", ["正在处理图片…"] = "Processing image…",
        ["任务已取消。"] = "Operation cancelled.", ["预览已取消。"] = "Preview cancelled.",
        ["请先导入图片。"] = "Import an image first.", ["请先打开或新建工程。"] = "Open or create a project first.",
        ["没有可读取的成品，请选择音轨或镜像。"] = "No output available. Select a track or image.",
        ["请等待生成完成或取消生成。"] = "Wait for generation to finish or cancel it.",
        ["输出路径不能与工程文件或图层图片相同。"] = "The output cannot overwrite the project or a layer image.",
        ["保存生成文件"] = "Save generated file", ["图片"] = "Images",
        ["选择数据文件夹"] = "Choose data folder", ["选择生成的音轨或镜像"] = "Select an audio track or image",
        ["音轨与镜像"] = "Audio tracks and images", ["重新定位图层图片"] = "Relink layer image",
        ["保存黑白图片"] = "Save black and white image", ["保存设置失败："] = "Could not save settings: ",
        ["参数无效："] = "Invalid parameters: ", ["处理完成："] = "Completed: ",
        ["图片处理失败："] = "Image processing failed: ", ["已保存："] = "Saved: ",
        ["保存失败："] = "Save failed: ", ["打开失败："] = "Open failed: ",
        ["生成失败："] = "Generation failed: ", ["预览参数无效："] = "Invalid preview parameters: ",
        ["预览失败："] = "Preview failed: ", ["图片读取失败："] = "Could not read image: ",
        ["部分图片导入失败："] = "Some images could not be imported: ", ["图层"] = "layers",
        ["工程已打开，图层预览失败："] = "Project opened, but layer preview failed: ",
        ["请在设计页重新定位图片。"] = "Relink the image on the design page."
    };
    private static readonly Dictionary<string, string> Keys = BuildKeys();

    private static Dictionary<string, string> BuildKeys()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, values) in L.Entries)
            if (values.TryGetValue("zh-CN", out string? text)) result.TryAdd(text, key);
        var englishKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, values) in L.Entries)
            if (values.TryGetValue("en", out string? text)) englishKeys.TryAdd(text, key);
        foreach (var (source, english) in English)
            if (englishKeys.TryGetValue(english, out string? key)) result.TryAdd(source, key);
        foreach (var pair in Aliases) result[pair.Key] = pair.Value;
        return result;
    }

    public static string Translate(string text)
    {
        if (L.CurrentLanguage == L.Chinese) return text;
        if (Keys.TryGetValue(text, out string? key)) return L.T(key);
        return English.TryGetValue(text, out string? value) ? value : text;
    }

    public static string SourceFor(string text)
    {
        foreach (string source in English.Keys.Concat(Keys.Keys).Distinct())
            if (string.Equals(Translate(source), text, StringComparison.Ordinal)) return source;
        return text;
    }
}
