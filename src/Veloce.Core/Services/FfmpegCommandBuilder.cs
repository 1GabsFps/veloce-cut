using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Veloce.Core.Models;

namespace Veloce.Core.Services;

public class FfmpegCommandBuilder
{
    public string BuildTrimAndConcatArgs(
        string inputVideoPath,
        IReadOnlyList<TimeRange> segments,
        int audioStreamCount,
        bool mixAudioTracks,
        GpuVendor gpu,
        string outputTempFile,
        double? targetCfrFps = null,
        CompressionPreset? inlineCompression = null)
    {
        if (segments.Count == 0)
        {
            throw new ArgumentException("Segments list cannot be empty.", nameof(segments));
        }

        var sb = new StringBuilder();
        sb.Append("-y ");

        bool hasAudio = audioStreamCount > 0;
        int activeAudioTracks = (hasAudio && mixAudioTracks && audioStreamCount >= 2) ? audioStreamCount : (hasAudio ? 1 : 0);
        bool useInlineComp = inlineCompression != null;

        int effectiveTargetFps = (useInlineComp && inlineCompression!.TargetFps > 0)
            ? inlineCompression.TargetFps
            : 0;
        string? cfrArgs = null;
        if (effectiveTargetFps > 0)
        {
            cfrArgs = $"-fps_mode cfr -r {effectiveTargetFps.ToString(CultureInfo.InvariantCulture)} ";
        }
        else if (targetCfrFps is > 0)
        {
            cfrArgs = $"-fps_mode cfr -r {targetCfrFps.Value.ToString("0.###", CultureInfo.InvariantCulture)} ";
        }

        string encoderArgs = useInlineComp
            ? GetCompressionEncoderArgs(gpu, inlineCompression!.Cq > 0 ? inlineCompression.Cq : 22)
            : GetFastEncoderArgs(gpu);

        if (segments.Count == 1)
        {
            var seg = segments[0];
            var start = seg.Start.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            var to = seg.End.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);

            sb.Append($"-ss {start} -to {to} -i \"{inputVideoPath}\" ");

            bool hasVideoFilter = useInlineComp && inlineCompression!.TargetHeight > 0;
            bool hasAudioMix = activeAudioTracks > 1;

            if (hasAudioMix)
            {
                var mixInputs = new StringBuilder();
                for (int a = 0; a < activeAudioTracks; a++)
                {
                    mixInputs.Append($"[0:a:{a}]");
                }
                if (hasVideoFilter)
                {
                    sb.Append($"-filter_complex \"[0:v:0]scale=-2:{inlineCompression!.TargetHeight}[outv];{mixInputs}amix=inputs={activeAudioTracks}:duration=first:normalize=0,alimiter=limit=0.95:attack=5:release=50[outa]\" ");
                    sb.Append("-map \"[outv]\" -map \"[outa]\" ");
                }
                else
                {
                    sb.Append($"-filter_complex \"{mixInputs}amix=inputs={activeAudioTracks}:duration=first:normalize=0,alimiter=limit=0.95:attack=5:release=50[outa]\" ");
                    sb.Append("-map 0:v:0 -map \"[outa]\" ");
                }
            }
            else
            {
                if (hasVideoFilter)
                {
                    sb.Append($"-vf \"scale=-2:{inlineCompression!.TargetHeight}\" ");
                }
                sb.Append("-map 0:v:0 ");
                if (hasAudio)
                {
                    sb.Append("-map 0:a:0? ");
                }
            }

            if (!string.IsNullOrEmpty(cfrArgs))
            {
                sb.Append(cfrArgs);
            }
            sb.Append(encoderArgs);
            if (useInlineComp)
            {
                sb.Append("-pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 ");
            }
            if (hasAudio)
            {
                sb.Append("-c:a aac -b:a 192k ");
            }
            if (useInlineComp)
            {
                sb.Append("-movflags +faststart ");
            }

            sb.Append($"\"{outputTempFile}\"");
            return sb.ToString().Trim();
        }

        // Multi-segment concat using fast input seeking per segment + PTS normalization
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var start = seg.Start.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            var to = seg.End.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture);
            sb.Append($"-ss {start} -to {to} -i \"{inputVideoPath}\" ");
        }

        var filterComplex = new StringBuilder();
        var concatInputs = new StringBuilder();

        for (int i = 0; i < segments.Count; i++)
        {
            filterComplex.Append($"[{i}:v:0]setpts=PTS-STARTPTS[v{i}];");
            concatInputs.Append($"[v{i}]");
            if (activeAudioTracks > 1)
            {
                var mixInputs = new StringBuilder();
                for (int a = 0; a < activeAudioTracks; a++)
                {
                    mixInputs.Append($"[{i}:a:{a}]");
                }
                filterComplex.Append($"{mixInputs}amix=inputs={activeAudioTracks}:duration=first:normalize=0,alimiter=limit=0.95:attack=5:release=50,asetpts=PTS-STARTPTS,aresample=async=1:first_pts=0[a{i}];");
                concatInputs.Append($"[a{i}]");
            }
            else if (activeAudioTracks == 1)
            {
                filterComplex.Append($"[{i}:a:0]asetpts=PTS-STARTPTS,aresample=async=1:first_pts=0[a{i}];");
                concatInputs.Append($"[a{i}]");
            }
        }

        int audioOut = hasAudio ? 1 : 0;
        bool scaleOut = useInlineComp && inlineCompression!.TargetHeight > 0;
        string concatVideoOut = scaleOut ? "[outv_raw]" : "[outv]";
        filterComplex.Append($"{concatInputs}concat=n={segments.Count}:v=1:a={audioOut}{concatVideoOut}");
        if (hasAudio)
        {
            filterComplex.Append("[outa]");
        }
        if (scaleOut)
        {
            filterComplex.Append($";[outv_raw]scale=-2:{inlineCompression!.TargetHeight}[outv]");
        }

        sb.Append($"-filter_complex \"{filterComplex}\" ");
        sb.Append("-map \"[outv]\" ");
        if (hasAudio)
        {
            sb.Append("-map \"[outa]\" ");
        }

        if (!string.IsNullOrEmpty(cfrArgs))
        {
            sb.Append(cfrArgs);
        }
        sb.Append(encoderArgs);
        if (useInlineComp)
        {
            sb.Append("-pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 ");
        }
        if (hasAudio)
        {
            sb.Append("-c:a aac -b:a 192k ");
        }
        if (useInlineComp)
        {
            sb.Append("-movflags +faststart ");
        }

        sb.Append($"\"{outputTempFile}\"");
        return sb.ToString().Trim();
    }

    public string BuildCompressionArgs(
        string inputBlurredPath,
        CompressionPreset preset,
        GpuVendor gpu,
        string outputFinalFile)
    {
        var sb = new StringBuilder();
        sb.Append("-y ");
        sb.Append($"-i \"{inputBlurredPath}\" ");

        var vfList = new List<string>();
        if (preset.TargetHeight > 0)
        {
            vfList.Add($"scale=-2:{preset.TargetHeight}");
        }

        if (vfList.Count > 0)
        {
            sb.Append($"-vf \"{string.Join(",", vfList)}\" ");
        }

        if (preset.TargetFps > 0)
        {
            sb.Append($"-r {preset.TargetFps} ");
        }

        sb.Append(GetCompressionEncoderArgs(gpu, preset.Cq > 0 ? preset.Cq : 22));
        sb.Append("-pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 ");
        sb.Append("-map 0:v:0 -map 0:a:0? -c:a copy -movflags +faststart ");
        sb.Append($"\"{outputFinalFile}\"");

        return sb.ToString().Trim();
    }

    public string ResolveNonCollidingOutputPath(string inputVideoPath, string suffix = "_blur")
    {
        var dir = Path.GetDirectoryName(inputVideoPath) ?? string.Empty;
        var nameWithoutExt = Path.GetFileNameWithoutExtension(inputVideoPath);
        var ext = ".mp4";

        var baseCandidate = Path.Combine(dir, $"{nameWithoutExt}{suffix}{ext}");
        if (!File.Exists(baseCandidate))
        {
            return baseCandidate;
        }

        int counter = 1;
        while (true)
        {
            var candidate = Path.Combine(dir, $"{nameWithoutExt}{suffix}_{counter}{ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
            counter++;
        }
    }

    private static string GetFastEncoderArgs(GpuVendor gpu) => gpu switch
    {
        GpuVendor.Nvidia => "-c:v h264_nvenc -preset p4 -rc vbr -cq 14 -b:v 0 -pix_fmt yuv420p ",
        GpuVendor.Amd => "-c:v h264_amf -rc cqp -qp_i 14 -qp_p 14 -qp_b 14 -pix_fmt yuv420p ",
        GpuVendor.Intel => "-c:v h264_qsv -global_quality 14 -preset veryfast -pix_fmt yuv420p ",
        _ => "-c:v libx264 -preset veryfast -crf 14 -pix_fmt yuv420p "
    };

    private static string GetCompressionEncoderArgs(GpuVendor gpu, int cq) => gpu switch
    {
        GpuVendor.Nvidia => $"-c:v h264_nvenc -preset p5 -rc vbr -cq {cq} -b:v 0 ",
        GpuVendor.Amd => $"-c:v h264_amf -rc cqp -qp_i {cq} -qp_p {cq} -qp_b {cq} ",
        GpuVendor.Intel => $"-c:v h264_qsv -global_quality {cq} -preset veryfast ",
        _ => $"-c:v libx264 -preset veryfast -crf {cq} "
    };
}
