using System.Diagnostics;
using Microsoft.Extensions.Options;
using VisualIvr.Core.Flows;

namespace VisualIvr.Server.Prompts;

public sealed class PromptOptions
{
    /// <summary>Generate missing or changed prompts at startup with macOS 'say'.</summary>
    public bool AutoGenerate { get; set; } = true;
    /// <summary>Folder mounted into Asterisk as /var/lib/asterisk/sounds/visualivr (relative to the repo root unless absolute).</summary>
    public string Directory { get; set; } = "docker/asterisk/sounds/visualivr";
    /// <summary>Optional 'say' voice, e.g. "Samantha". Run 'say -v ?' to list voices.</summary>
    public string? Voice { get; set; }
}

/// <summary>
/// Development text-to-speech: turns every prompt in the flow into an 8 kHz signed-linear (.sln) file,
/// which Asterisk plays without transcoding surprises. A .txt sidecar records the text, so only
/// changed prompts are regenerated. Replace with recorded audio or a TTS service later.
/// </summary>
public sealed class PromptGenerator(Flow flow, IOptions<PromptOptions> options, ILogger<PromptGenerator> log) : IHostedService
{
    private const string Say = "/usr/bin/say";

    public async Task StartAsync(CancellationToken ct)
    {
        var opts = options.Value;
        if (!opts.AutoGenerate)
            return;
        if (!File.Exists(Say))
        {
            log.LogWarning("Prompt generation skipped: {Say} not found (macOS only). Provide .sln files in {Dir} yourself.", Say, opts.Directory);
            return;
        }

        var root = RepoPaths.Resolve(opts.Directory);
        int generated = 0, upToDate = 0;
        foreach (var prompt in PromptCatalog.Enumerate(flow))
        {
            var sln = Path.Combine(root, prompt.RelativePath + ".sln");
            var txt = Path.Combine(root, prompt.RelativePath + ".txt");
            if (File.Exists(sln) && File.Exists(txt) && await File.ReadAllTextAsync(txt, ct) == prompt.Text)
            {
                upToDate++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(sln)!);
            await SynthesizeAsync(prompt.Text, sln, opts.Voice, ct);
            await File.WriteAllTextAsync(txt, prompt.Text, ct);
            generated++;
        }
        log.LogInformation("Prompts in {Dir}: {Generated} generated, {UpToDate} up to date", root, generated, upToDate);
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static async Task SynthesizeAsync(string text, string slnPath, string? voice, CancellationToken ct)
    {
        var wav = Path.Combine(Path.GetTempPath(), $"visualivr-{Guid.NewGuid():N}.wav");
        try
        {
            var psi = new ProcessStartInfo(Say) { RedirectStandardError = true };
            if (!string.IsNullOrWhiteSpace(voice))
            {
                psi.ArgumentList.Add("-v");
                psi.ArgumentList.Add(voice);
            }
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(wav);
            psi.ArgumentList.Add("--file-format=WAVE");
            psi.ArgumentList.Add("--data-format=LEI16@8000");
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(text);

            using var process = Process.Start(psi)!;
            var stderr = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"'say' failed ({process.ExitCode}): {stderr}");

            await File.WriteAllBytesAsync(slnPath, Wav.ExtractPcm16Mono8k(await File.ReadAllBytesAsync(wav, ct)), ct);
        }
        finally
        {
            File.Delete(wav);
        }
    }
}

/// <summary>Minimal RIFF/WAVE reader: returns the raw samples of a 16-bit mono 8 kHz PCM file.</summary>
public static class Wav
{
    public static byte[] ExtractPcm16Mono8k(byte[] file)
    {
        if (file.Length < 12 || !Tag(file, 0, "RIFF") || !Tag(file, 8, "WAVE"))
            throw new InvalidDataException("Not a WAVE file.");

        bool formatOk = false;
        for (var pos = 12; pos + 8 <= file.Length;)
        {
            var size = BitConverter.ToInt32(file, pos + 4);
            var body = pos + 8;
            if (Tag(file, pos, "fmt "))
            {
                var format = BitConverter.ToUInt16(file, body);
                var channels = BitConverter.ToUInt16(file, body + 2);
                var rate = BitConverter.ToInt32(file, body + 4);
                var bits = BitConverter.ToUInt16(file, body + 14);
                formatOk = format == 1 && channels == 1 && rate == 8000 && bits == 16;
                if (!formatOk)
                    throw new InvalidDataException($"Expected PCM 16-bit mono 8 kHz, got format {format}, {channels} ch, {rate} Hz, {bits} bit.");
            }
            else if (Tag(file, pos, "data"))
            {
                if (!formatOk)
                    throw new InvalidDataException("WAVE data chunk before a valid fmt chunk.");
                return file.AsSpan(body, Math.Min(size, file.Length - body)).ToArray();
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException("WAVE file has no data chunk.");
    }

    private static bool Tag(byte[] b, int at, string tag) =>
        b[at] == tag[0] && b[at + 1] == tag[1] && b[at + 2] == tag[2] && b[at + 3] == tag[3];
}
