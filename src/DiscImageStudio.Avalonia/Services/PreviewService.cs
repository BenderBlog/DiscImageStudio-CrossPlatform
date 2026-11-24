using DiscImageStudio.BluRay;
using DiscImageStudio.Cd;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;
using DiscImageStudio.Services;
using DvdImageSolver.Solver;

namespace DiscImageStudio.Avalonia.Services;

internal static class PreviewService
{
    public static void RenderDesign(ProjectDocument project, ProjectGeometry measured, string composite,
        string output, int size, int samples, CancellationToken token)
    {
        ProjectGeometry g = project.Geometry;
        long usable = ImageGenerationService.ResolveUsableSectors(project);
        ToneProfile tone = project.Tone ?? ToneProfile.LegacyBinary;
        string directory = project.Outputs.DataDirectory.Trim();
        bool outer = directory.Length > 0 && project.Outputs.FilesAtOuterRing;
        switch (project.Family)
        {
            case OpticalDiscFamily.CompactDisc:
                CdDiscParameters generatedCd = Cd(g, usable);
                CdDiscParameters actualCd = Cd(measured, usable);
                if (directory.Length > 0)
                {
                    var plan = CdDataImageGenerator.PrepareLayout(directory, generatedCd, Label(project, "CD_IMAGE"), outer);
                    CdDataImageGenerator.PreviewWarp(composite, output, generatedCd, actualCd, size, samples, tone, plan, token);
                    FileRegionPreviewOverlay.ApplyCd(output, actualCd, plan.DrawingStartLba, plan.DrawingEndLbaExclusive, token);
                }
                else CdTrackGenerator.PreviewWarp(composite, output, generatedCd, actualCd, size, samples, tone, token);
                break;
            case OpticalDiscFamily.Dvd:
                DvdStreamingOptions generatedDvd = Dvd(g, usable, tone);
                DvdStreamingOptions actualDvd = Dvd(measured, usable, tone);
                uint start = 0, count = generatedDvd.OutputSectors;
                if (directory.Length > 0)
                {
                    var plan = DvdStreamingGenerator.PrepareHybrid(directory, generatedDvd, Label(project, "DISC_IMAGE"), outer);
                    start = plan.DrawingStartLba;
                    count = plan.DrawingSectors;
                }
                CalibrationPreviewOptions options = new(checked((uint)g.Sectors), start, count,
                    g.InnerRadiusMm, g.OuterRadiusMm, measured.InnerRadiusMm, measured.OuterRadiusMm,
                    DvdStreamingOptions.StandardChannelBitLengthNm, true, 128, 1, size, Math.Min(samples, 16),
                    g.PitchLinear, g.PitchQuadratic, g.PitchCubic,
                    measured.PitchLinear, measured.PitchQuadratic, measured.PitchCubic,
                    tone with { Levels = ToneProfile.TwoLevels }, generatedDvd.OutputOuterRadiusMm, actualDvd.OutputOuterRadiusMm);
                CalibrationPreviewRenderer.Render(composite, output, options, token);
                if (directory.Length > 0) FileRegionPreviewOverlay.ApplyDvd(output, actualDvd, start, start + count, token);
                break;
            case OpticalDiscFamily.BluRay:
                BluRayDiscParameters generatedBd = Bd(g, usable);
                BluRayDiscParameters actualBd = Bd(measured, usable);
                var bdPlan = BluRayIsoGenerator.PrepareDrawing(generatedBd, directory.Length > 0 ? directory : null,
                    Label(project, "BD_IMAGE"), filesAtOuterRing: outer);
                BluRayPreviewRenderer.RenderCalibration(composite, output, generatedBd, actualBd,
                    bdPlan.DrawingStartSector, bdPlan.DrawingEndSectorExclusive, size,
                    project.BluRay?.InvertMapping ?? false, token, tone with { Levels = ToneProfile.TwoLevels });
                if (bdPlan.HasFileSystem) FileRegionPreviewOverlay.ApplyBluRay(output, actualBd,
                    bdPlan.DrawingStartSector, bdPlan.DrawingEndSectorExclusive, token);
                break;
        }
    }

    public static void RenderReadback(ProjectDocument project, ProjectGeometry measured, string artifact,
        string output, int size, int samples, bool deinterleave, CancellationToken token)
    {
        long usable = ImageGenerationService.ResolveUsableSectors(project);
        switch (project.Family)
        {
            case OpticalDiscFamily.CompactDisc:
                CdDiscParameters cd = Cd(measured, usable);
                if (Path.GetExtension(artifact).Equals(".iso", StringComparison.OrdinalIgnoreCase))
                {
                    CdDataImageMetadata? metadata = CdDataImageMetadata.TryLoad(artifact);
                    if (metadata is not null) cd = metadata.Parameters with { InnerRadiusMm = measured.InnerRadiusMm,
                        OuterRadiusMm = measured.OuterRadiusMm, PitchLinear = measured.PitchLinear,
                        PitchQuadratic = measured.PitchQuadratic, PitchCubic = measured.PitchCubic };
                    CdDataImageGenerator.PreviewTrack(artifact, output, cd, size, Math.Max(1, 2048 / samples), token);
                    if (metadata is not null) FileRegionPreviewOverlay.ApplyCd(output, cd,
                        metadata.DrawingStartLba, metadata.DrawingEndLbaExclusive, token);
                }
                else
                {
                    CdTrackMetadata? metadata = CdTrackMetadata.TryLoad(artifact);
                    if (metadata is not null) cd = metadata.CreateParameters() with { InnerRadiusMm = measured.InnerRadiusMm,
                        OuterRadiusMm = measured.OuterRadiusMm, PitchLinear = measured.PitchLinear,
                        PitchQuadratic = measured.PitchQuadratic, PitchCubic = measured.PitchCubic };
                    CdTrackGenerator.PreviewTrack(artifact, output, cd, size,
                        Math.Max(1, CdDiscParameters.BytesPerSector / samples), deinterleave, token);
                }
                break;
            case OpticalDiscFamily.Dvd:
                DvdImageMetadata? dvdMetadata = DvdImageMetadata.TryLoad(artifact);
                uint total = dvdMetadata?.TotalSectors ?? checked((uint)measured.Sectors);
                uint count = dvdMetadata?.OutputSectors ?? checked((uint)usable);
                var range = IsoReadbackRenderer.ReadDrawingRange(artifact, total);
                var options = new IsoReadbackOptions(total, range.StartLba, range.FillSectors, 0x30000,
                    measured.InnerRadiusMm, measured.OuterRadiusMm, DvdStreamingOptions.StandardChannelBitLengthNm,
                    true, size, Math.Min(samples, 16), measured.PitchLinear, measured.PitchQuadratic, measured.PitchCubic,
                    Dvd(measured with { Sectors = total }, count, null).OutputOuterRadiusMm);
                IsoReadbackRenderer.Render(artifact, output, options, token);
                if (dvdMetadata is { HasFileSystem: true }) FileRegionPreviewOverlay.ApplyDvd(output,
                    Dvd(measured with { Sectors = total }, count, null), dvdMetadata.DrawingStartLba,
                    dvdMetadata.DrawingEndLbaExclusive, token);
                break;
            case OpticalDiscFamily.BluRay:
                BluRayIsoMetadata? bdMetadata = BluRayIsoMetadata.TryLoad(artifact);
                BluRayDiscParameters bd = Bd(measured with { Sectors = bdMetadata?.TotalSectors ?? measured.Sectors },
                    bdMetadata?.OutputSectors ?? usable);
                BluRayPreviewRenderer.RenderReadback(artifact, output, bd, size, token,
                    bdMetadata?.DrawingStartSector ?? 0, bdMetadata?.DrawingEndSectorExclusive);
                if (bdMetadata?.UdfTimestamp is not null) FileRegionPreviewOverlay.ApplyBluRay(output, bd,
                    bdMetadata.DrawingStartSector, bdMetadata.DrawingEndSectorExclusive, token);
                break;
        }
    }

    private static string Label(ProjectDocument project, string fallback)
        => string.IsNullOrWhiteSpace(project.Outputs.VolumeLabel) ? fallback : project.Outputs.VolumeLabel.Trim();

    private static CdDiscParameters Cd(ProjectGeometry g, long usable) => new(g.InnerRadiusMm, g.OuterRadiusMm,
        g.Sectors, PitchLinear: g.PitchLinear, PitchQuadratic: g.PitchQuadratic, PitchCubic: g.PitchCubic, UsableSectors: usable);

    private static DvdStreamingOptions Dvd(ProjectGeometry g, long usable, ToneProfile? tone) => new(
        checked((uint)g.Sectors), g.InnerRadiusMm, g.OuterRadiusMm, PitchLinear: g.PitchLinear,
        PitchQuadratic: g.PitchQuadratic, PitchCubic: g.PitchCubic, UsableSectors: checked((uint)usable),
        Tone: tone is { } value ? value with { Levels = ToneProfile.TwoLevels } : null);

    private static BluRayDiscParameters Bd(ProjectGeometry g, long usable) => new(checked((uint)g.Sectors), 1,
        g.InnerRadiusMm, g.OuterRadiusMm, PitchLinear: g.PitchLinear, PitchQuadratic: g.PitchQuadratic,
        PitchCubic: g.PitchCubic, UsableSectors: checked((uint)usable));
}
