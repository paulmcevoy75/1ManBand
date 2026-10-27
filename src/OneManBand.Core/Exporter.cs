
using System.Text;

namespace OneManBand.Core;

public static class Exporter
{
    public static (int Cols, int Rows) GridFor(int count) => count switch
    {
        <= 1 => (1, 1),
        2 => (2, 1),
        3 => (3, 1),
        4 => (2, 2),
        5 or 6 => (3, 2),
        _ => (3, 3)
    };

    public static string BuildArgumentList(Project p, string outputPath, out string filterGraph)
    {
        var videos = p.Takes.Where(t => t.HasVideo && t.VideoStartInTimelineSec.HasValue).ToList();
        var audios = p.Takes.Where(t => t.HasAudio && !t.Muted).ToList();
        if (videos.Count == 0) throw new InvalidOperationException("No synced video takes to export.");
        if (videos.Count > 9) throw new InvalidOperationException("Maximum of 9 video parts.");

        var e = p.Export;
        double dur = p.DurationSec;
        var (cols, rows) = GridFor(videos.Count);
        int cellW = (e.Width / cols) & ~1;
        int cellH = (e.Height / rows) & ~1;

        double sGlobal = p.Drift.Valid ? p.Drift.Speed : 1.0;
        double T_tone = -p.PreRollSec + p.Sync.ToneOffsetInPreRollSec;
        double latency = p.Sync.LatencyCompensationMs / 1000.0;

        var graph = new StringBuilder();

        for (int i = 0; i < videos.Count; i++)
        {
            var t = videos[i];
            double sTake, c;
            if (t.ToneInVideoSec.HasValue)
            {
                sTake = sGlobal;
                c = T_tone - sTake * t.ToneInVideoSec.Value + latency;
            }
            else
            {
                sTake = 1.0;
                c = t.VideoStartInTimelineSec!.Value;
            }

            // Apply drift scaling only; the offset is applied via tpad/trim below.
            var chain = new List<string> { $"setpts={Ffmpeg.F(sTake)}*(PTS-STARTPTS)" };
            if (c > 0.0005)
                chain.Add($"tpad=start_mode=add:color=black:start_duration={Ffmpeg.F(c)}");
            else if (c < -0.0005)
                chain.Add($"trim=start={Ffmpeg.F(-c)}");
            chain.Add("setpts=PTS-STARTPTS");
            chain.Add($"fps={e.Fps}");
            chain.Add($"scale={cellW}:{cellH}:force_original_aspect_ratio=decrease");
            chain.Add($"pad={cellW}:{cellH}:(ow-iw)/2:(oh-ih)/2:color=black");
            chain.Add("setsar=1");
            chain.Add($"tpad=stop_mode=clone:stop_duration={Ffmpeg.F(dur)}");
            chain.Add($"trim=0:{Ffmpeg.F(dur)}");
            chain.Add("setpts=PTS-STARTPTS");
            graph.Append($"[{i}:v]{string.Join(",", chain)}[v{i}];");
        }

        int totalCells = cols * rows;
        for (int i = videos.Count; i < totalCells; i++)
            graph.Append($"color=c=black:s={cellW}x{cellH}:r={e.Fps}:d={Ffmpeg.F(dur)}[f{i}];");

        int idx = 0;
        var rowLabels = new List<string>();
        for (int r = 0; r < rows; r++)
        {
            var inputs = new StringBuilder();
            for (int c2 = 0; c2 < cols; c2++, idx++)
                inputs.Append(idx < videos.Count ? $"[v{idx}]" : $"[f{idx}]");
            string rowLabel = $"row{r}";
            graph.Append(cols == 1
                ? $"{inputs}null[{rowLabel}];"
                : $"{inputs}hstack=inputs={cols}[{rowLabel}];");
            rowLabels.Add(rowLabel);
        }
        graph.Append(rows == 1
            ? $"[{rowLabels[0]}]null[vout]"
            : string.Concat(rowLabels.Select(r => $"[{r}]")) + $"vstack=inputs={rows}[vout]");

        int audioBase = videos.Count;
        if (audios.Count > 0)
        {
            graph.Append(';');
            for (int i = 0; i < audios.Count; i++)
            {
                var t = audios[i];
                string gain = Math.Abs(t.GainDb) < 0.01 ? "" : $"volume={Ffmpeg.F(t.GainDb)}dB,";
                graph.Append(
                    $"[{audioBase + i}:a]{gain}aresample={p.SampleRate}," +
                    $"aformat=channel_layouts=stereo," +
                    $"apad=whole_dur={Ffmpeg.F(dur)},atrim=0:{Ffmpeg.F(dur)}[a{i}];");
            }
            graph.Append(audios.Count == 1
                ? "[a0]anull[aout]"
                : string.Concat(Enumerable.Range(0, audios.Count).Select(i => $"[a{i}]")) +
                  $"amix=inputs={audios.Count}:normalize=0:dropout_transition=0[aout]");
        }
        else
        {
            graph.Append(';');
            graph.Append($"anullsrc=r={p.SampleRate}:cl=stereo,atrim=0:{Ffmpeg.F(dur)}[aout]");
        }

        filterGraph = graph.ToString();

        var args = new StringBuilder("-y -hide_banner -stats ");
        foreach (var v in videos) args.Append($"-i \"{v.VideoPath}\" ");
        foreach (var a in audios) args.Append($"-i \"{a.AudioPath}\" ");
        args.Append($"-filter_complex \"{filterGraph}\" ");
        args.Append("-map \"[vout]\" -map \"[aout]\" ");
        args.Append($"-c:v libx264 -preset medium -crf {e.Crf} -pix_fmt yuv420p -r {e.Fps} ");
        args.Append($"-c:a aac -b:a {e.AudioBitrateKbps}k -ar {p.SampleRate} ");
        args.Append("-movflags +faststart ");
        args.Append($"\"{outputPath}\"");
        return args.ToString();
    }

    public static int Export(Project p, string? outputPath, Action<string>? log, CancellationToken ct = default)
    {
        outputPath ??= Path.Combine(p.Folder, p.Export.OutputFileName);
        string args = BuildArgumentList(p, outputPath, out _);
        log?.Invoke("ffmpeg " + args);
        return Ffmpeg.Run(args, log, ct);
    }
}
