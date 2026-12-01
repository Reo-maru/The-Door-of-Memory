#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace MemoryDoor.Demo2
{
    // The exhibit mic is monitored only while the talk button is held.
    internal sealed class Demo2MicCapture
    {
        private const int Rate = 16000;
        private const int FramesPerBlock = 256;
        private const int RingSeconds = 3;
        private const int MaxFallbackSeconds = 120;
        private AudioClip ring;
        private string microphone;
        private int position, frequency, channels, audibleFrames;
        private double previousPoll;
        private float[] block;
        private bool continuous;
        private readonly List<short> mono = new List<short>(Rate * 3);
        private CancellationTokenSource cancellation;
        private Task<string> transcription;

        public float PeakDb { get; private set; } = -96f;
        public bool HeardInput { get; private set; }
        public string Device { get; private set; }
        public string Error { get; private set; }
        private static string ToolsFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/Demo2Audio"));
        private const string WhisperModel = "ggml-small-q5_1.bin";
        private const string CudaModel = "ggml-large-v3-turbo-q5_0.bin";
        private static bool HasWhisper(string folder, string model) =>
            File.Exists(Path.Combine(folder, "whisper-cli.exe")) && File.Exists(Path.Combine(folder, model));
        public bool LocalRecognitionAvailable => HasWhisper(Path.Combine(ToolsFolder, "Whisper"), WhisperModel) ||
            File.Exists(Path.Combine(ToolsFolder, "RecognizeJapanese.exe"));

        public bool Begin()
        {
            Clear();
            try
            {
                var devices = Microphone.devices;
                if (devices.Length == 0) { Error = "Windowsに録音端子がありません"; return false; }
                microphone = Array.Find(devices, item => item.IndexOf("UR242", StringComparison.OrdinalIgnoreCase) >= 0);
                Device = microphone ?? "Windows既定のマイク";
                Microphone.GetDeviceCaps(microphone, out int min, out int max);
                int requested = max > 0 ? Mathf.Clamp(Rate, Math.Max(1, min), max) : Rate;
                ring = Microphone.Start(microphone, true, RingSeconds, requested);
                if (!ring) { Error = Device + " を開けません"; return false; }
                frequency = ring.frequency;
                channels = ring.channels;
                block = new float[FramesPerBlock * channels];
                position = 0;
                continuous = true;
                previousPoll = Time.realtimeSinceStartupAsDouble;
                return true;
            }
            catch (Exception e) { Error = e.Message; CloseDevice(); return false; }
        }

        public void Tick() => Collect(false);

        private void Collect(bool flush)
        {
            if (!ring) return;
            try
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - previousPoll >= RingSeconds) continuous = false;
                previousPoll = now;
                int current = Microphone.GetPosition(microphone);
                if (current < 0) { Error = Device + " の入力が中断されました"; continuous = false; return; }
                int available = (current - position + ring.samples) % ring.samples;
                if (available == 0) return;
                float peak = 0;
                int read = 0;
                while (available >= FramesPerBlock || (flush && available > 0))
                {
                    int count = Math.Min(FramesPerBlock, available);
                    var data = count == FramesPerBlock ? block : new float[count * channels];
                    if (!ring.GetData(data, position)) { continuous = false; break; }
                    // A shotgun mic is often wired to just one side of the stereo line input.
                    int liveChannel = 0;
                    double bestEnergy = -1;
                    for (int c = 0; c < channels; c++)
                    {
                        double energy = 0;
                        for (int i = c; i < data.Length; i += channels) energy += data[i] * data[i];
                        if (energy > bestEnergy) { bestEnergy = energy; liveChannel = c; }
                    }
                    if (bestEnergy / count > 0.000004) audibleFrames += count;
                    HeardInput |= audibleFrames >= frequency / 25;
                    if (mono.Count + count > frequency * MaxFallbackSeconds) continuous = false;
                    for (int i = liveChannel; i < data.Length; i += channels)
                    {
                        float sample = data[i];
                        peak = Mathf.Max(peak, Mathf.Abs(sample));
                        if (continuous) mono.Add((short)Mathf.RoundToInt(Mathf.Clamp(sample, -1f, 1f) * 32767f));
                    }
                    position = (position + count) % ring.samples;
                    available -= count;
                    read += count;
                }
                if (read != 0) PeakDb = Mathf.Clamp(20f * Mathf.Log10(Mathf.Max(peak, 0.000016f)), -96f, 0f);
            }
            catch (Exception e) { Error = e.Message; continuous = false; CloseDevice(); }
        }

        public void End()
        {
            Collect(true);
            CloseDevice();
        }

        private void CloseDevice()
        {
            if (!ring) return;
            try { Microphone.End(microphone); }
            finally { UnityEngine.Object.Destroy(ring); ring = null; }
        }

        public bool TryBeginTranscription()
        {
            if (transcription != null) return true;
            if (!HeardInput || mono.Count == 0 || !continuous) return false;
            string tools = ToolsFolder;
            if (!LocalRecognitionAvailable) { Error = "PCの日本語音声認識ツールが見つかりません"; return false; }
            var samples = mono.ToArray();
            int sourceRate = frequency;
            bool useCuda = SystemInfo.graphicsDeviceVendorID == 0x10de && SystemInfo.graphicsMemorySize >= 8192;
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            transcription = Task.Run(() => Recognize(tools, samples, sourceRate, useCuda, token), token);
            return true;
        }

        public bool TryGetTranscription(out string text, out string error)
        {
            text = error = null;
            if (transcription == null || !transcription.IsCompleted) return false;
            try { text = transcription.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { error = "音声認識を中止しました"; }
            catch (Exception e) { error = e.Message; }
            return true;
        }

        private static string Recognize(string tools, short[] samples, int sourceRate, bool useCuda, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            byte[] pcm = MakePcm16(samples, sourceRate);
            string folder = Path.Combine(tools, "Whisper");
            string cuda = Path.Combine(folder, "Cuda");
            if (useCuda && HasWhisper(cuda, CudaModel))
            {
                try { return RunWhisper(cuda, CudaModel, "../silero-vad.bin", pcm, token); }
                catch (IOException) { token.ThrowIfCancellationRequested(); }
                catch (System.ComponentModel.Win32Exception) { token.ThrowIfCancellationRequested(); }
            }
            if (HasWhisper(folder, WhisperModel))
                return RunWhisper(folder, WhisperModel, "silero-vad.bin", pcm, token);
            string encoded = RunRecognizer(tools, "RecognizeJapanese.exe", "", pcm, false, token).Trim();
            return Encoding.UTF8.GetString(Convert.FromBase64String(encoded)).Trim();
        }

        private static string RunWhisper(string folder, string model, string vad, byte[] pcm, CancellationToken token)
        {
            string args = "-l ja -m " + model + " -t 6 -bs 1 -bo 1 -tpi 0 -nt -np -otxt -of - -f -";
            if (model == WhisperModel)
            {
                // Each encoder position covers 20 ms. Keep enough room for the full utterance.
                if (pcm.Length <= Rate * 2 * 7) args += " -ac 384";
                else if (pcm.Length <= Rate * 2 * 13) args += " -ac 704";
            }
            if (File.Exists(Path.Combine(folder, vad))) args += " --vad -vm " + vad;
            var output = RunRecognizer(folder, "whisper-cli.exe", args, pcm, true, token);
            return string.Concat(Array.ConvertAll(output.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries), segment => segment.Trim()));
        }

        private static string RunRecognizer(string folder, string name, string args, byte[] pcm, bool wave, CancellationToken token)
        {
            var info = new ProcessStartInfo(Path.Combine(folder, name), args) {
                WorkingDirectory = folder, StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            using (token.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }))
            {
                var result = process.StandardOutput.ReadToEndAsync();
                var detail = process.StandardError.ReadToEndAsync();
                try
                {
                    using (var input = process.StandardInput.BaseStream)
                    {
                        if (wave) WriteWaveHeader(input, pcm.Length);
                        input.Write(pcm, 0, pcm.Length);
                    }
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0)
                        throw new IOException("PCの日本語音声認識を使えません。 " + detail.GetAwaiter().GetResult().Trim());
                    return result.GetAwaiter().GetResult();
                }
                finally { if (!process.HasExited) process.Kill(); }
            }
        }

        private static void WriteWaveHeader(Stream stream, int byteCount)
        {
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + byteCount);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write((short)1); // PCM
                writer.Write((short)1); // mono
                writer.Write(Rate);
                writer.Write(Rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(byteCount);
            }
        }

        private static byte[] MakePcm16(short[] samples, int sourceRate)
        {
            int count = (int)((long)samples.Length * Rate / sourceRate);
            var bytes = new byte[count * 2];
            if (sourceRate == Rate) { Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length); return bytes; }
            // Average each source interval when the interface only supports 44.1/48 kHz.
            for (int i = 0; i < count; ++i)
            {
                int start = (int)((long)i * sourceRate / Rate);
                int end = Math.Min(samples.Length, Math.Max(start + 1, (int)((long)(i + 1) * sourceRate / Rate)));
                int sum = 0;
                for (int j = start; j < end; ++j) sum += samples[j];
                int sample = sum / (end - start);
                bytes[2 * i] = (byte)sample;
                bytes[2 * i + 1] = (byte)(sample >> 8);
            }
            return bytes;
        }

        public void Clear()
        {
            CloseDevice();
            if (cancellation != null) { cancellation.Cancel(); cancellation.Dispose(); cancellation = null; }
            transcription = null;
            mono.Clear();
            audibleFrames = 0;
            HeardInput = false;
            PeakDb = -96f;
            Error = Device = null;
        }
    }
}
#endif
