using DiscImageStudio.BluRay;
using DiscImageStudio.Cd;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;
using DiscImageStudio.Services;

namespace DiscImageStudio.Avalonia.Services;

internal static class ImageGenerationService
{
    public static DiscImageResult Generate(ProjectDocument project, string sourcePath,
        IProgress<DiscJobProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ProjectGeometry geometry = project.Geometry;
        ProjectOutputs outputs = project.Outputs;
        long usableSectors = ResolveUsableSectors(project);
        ToneProfile tone = project.Tone ?? ToneProfile.LegacyBinary;
        bool filesAtOuterRing = !string.IsNullOrWhiteSpace(outputs.DataDirectory) && outputs.FilesAtOuterRing;
        string volumeLabel = outputs.VolumeLabel.Trim();
        if (volumeLabel.Length == 0)
            volumeLabel = project.Family switch
            {
                OpticalDiscFamily.Dvd => "DISC_IMAGE",
                OpticalDiscFamily.BluRay => "BD_IMAGE",
                _ => "CD_IMAGE"
            };
        switch (project.Family)
        {
            case OpticalDiscFamily.CompactDisc:
                var cd = new CdDiscParameters(geometry.InnerRadiusMm, geometry.OuterRadiusMm, geometry.Sectors,
                    PitchLinear: geometry.PitchLinear, PitchQuadratic: geometry.PitchQuadratic,
                    PitchCubic: geometry.PitchCubic, UsableSectors: usableSectors);
                return CdImageGenerator.Generate(new CdImageRequest(sourcePath, outputs.OutputPath, cd, tone,
                    outputs.Interleave, outputs.WriteCue, outputs.DataDirectory, volumeLabel,
                    filesAtOuterRing), progress, cancellationToken);
            case OpticalDiscFamily.Dvd:
                var dvd = new DvdStreamingOptions(checked((uint)geometry.Sectors), geometry.InnerRadiusMm,
                    geometry.OuterRadiusMm, PitchLinear: geometry.PitchLinear, PitchQuadratic: geometry.PitchQuadratic,
                    PitchCubic: geometry.PitchCubic, Tone: tone with { Levels = ToneProfile.TwoLevels },
                    ReadCompatibility: outputs.DvdReadCompatibility,
                    UsableSectors: checked((uint)usableSectors),
                    ReadCompatibilityMode: outputs.DvdReadCompatibilityMode ?? DvdReadCompatibilityModes.Current);
                return DvdImageGenerator.Generate(new DvdImageRequest(sourcePath, outputs.OutputPath, dvd,
                    outputs.DataDirectory, volumeLabel, filesAtOuterRing), progress, cancellationToken);
            case OpticalDiscFamily.BluRay:
                var bd = new BluRayDiscParameters(checked((uint)geometry.Sectors), 1, geometry.InnerRadiusMm,
                    geometry.OuterRadiusMm, PitchLinear: geometry.PitchLinear, PitchQuadratic: geometry.PitchQuadratic,
                    PitchCubic: geometry.PitchCubic,
                    UsableSectors: checked((uint)usableSectors));
                var generator = new BluRayImageGenerator(BluRayImageLoader.Load);
                return generator.Generate(new BluRayImageRequest(sourcePath, outputs.OutputPath, bd,
                    tone with { Levels = ToneProfile.TwoLevels }, project.BluRay?.InvertMapping ?? false,
                    outputs.DataDirectory, volumeLabel, filesAtOuterRing), progress, cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(project));
        }
    }

    public static long ResolveUsableSectors(ProjectDocument project)
    {
        ProjectGeometry geometry = project.Geometry;
        long usable = project.Family switch
        {
            OpticalDiscFamily.CompactDisc => CdDiscPreset.ResolveUsableSectors(geometry.Sectors, geometry.UsableSectors),
            OpticalDiscFamily.Dvd => DvdDiscPreset.ResolveUsableSectors(checked((uint)geometry.Sectors),
                geometry.UsableSectors is { } dvd ? checked((uint)dvd) : null),
            OpticalDiscFamily.BluRay => BluRayDiscPreset.ResolveUsableSectors(checked((uint)geometry.Sectors),
                geometry.UsableSectors is { } bd ? checked((uint)bd) : null),
            _ => throw new ArgumentOutOfRangeException(nameof(project))
        };
        if (project.Outputs.OuterRingBleed && project.Outputs.FilesAtOuterRing
            && !string.IsNullOrWhiteSpace(project.Outputs.DataDirectory))
        {
            int alignment = project.Family == OpticalDiscFamily.Dvd ? 16
                : project.Family == OpticalDiscFamily.BluRay ? 32 : 1;
            usable = Math.Min(usable, geometry.Sectors * 95 / 100 / alignment * alignment);
        }
        return usable;
    }
}
