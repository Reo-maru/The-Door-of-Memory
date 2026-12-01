using System;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
#endif

/// <summary>Hands the AF-3 command to an independent Windows process with a DMX watchdog.</summary>
public sealed class MemoryWindDmxBridge : IDisposable
{
    public string Status { get; private set; } = "DMX待機中";
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    private Process process;
    private volatile string lastResponse;
    private double nextRetry;
    private bool disposed;
#endif

    public void Send(float strength)
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        if (disposed || !Application.isPlaying || Application.isBatchMode) return;
        try
        {
            if (process != null && process.HasExited)
            {
                // Drain the (small) status stream before retiring this process.
                process.WaitForExit();
                string error = lastResponse;
                Disconnect("DMX再接続待ち " + (error ?? ""));
            }
            if (process == null)
            {
                if (Time.realtimeSinceStartupAsDouble < nextRetry) return;
                string exe = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/MemoryWind/AF3Bridge.exe"));
                if (!File.Exists(exe)) { Disconnect("AF3Bridge.exe が見つかりません"); return; }
                process = new Process {
                    StartInfo = new ProcessStartInfo(exe, "--unity-stdin") {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true
                    }
                };
                process.OutputDataReceived += ReadStatus;
                process.Start();
                process.BeginOutputReadLine();
                Status = "ENTTECのDMX出力を確認中";
            }
            string response = lastResponse;
            if (response == null) return;
            if (!response.StartsWith("READY ", StringComparison.Ordinal)) { Status = response; return; }
            Status = "AF-3 接続 " + response.Substring(6);
            // AF-3 in one-channel mode: values 0–5 stop, 6–255 control speed.
            int level = !float.IsInfinity(strength) && strength > 0f
                ? Mathf.RoundToInt(Mathf.Lerp(6f, 255f, Mathf.Clamp01(strength))) : 0;
            process.StandardInput.WriteLine(level.ToString(CultureInfo.InvariantCulture));
            process.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException || e is InvalidOperationException || e is Win32Exception)
        {
            Disconnect("DMX再接続待ち " + e.Message);
        }
#else
        Status = "DMX出力はWindowsで使用できます";
#endif
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    private void ReadStatus(object sender, DataReceivedEventArgs e)
    {
        if (ReferenceEquals(process, sender) && e.Data != null) lastResponse = e.Data;
    }

    private void ClosePipe()
    {
        Process old = process;
        process = null;
        lastResponse = null;
        if (old == null) return;
        old.OutputDataReceived -= ReadStatus;
        // EOF makes the helper repeat the zero frame before releasing the serial port.
        try { old.StandardInput.Close(); }
        catch (IOException) { }
        catch (InvalidOperationException) { }
        old.Dispose();
    }

    private void Disconnect(string message)
    {
        ClosePipe();
        nextRetry = Time.realtimeSinceStartupAsDouble + 4;
        Status = message;
    }
#endif

    public void Dispose()
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        disposed = true;
        ClosePipe();
#endif
        Status = "DMX停止";
    }
}
