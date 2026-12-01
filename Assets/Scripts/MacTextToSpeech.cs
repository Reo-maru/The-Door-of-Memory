using UnityEngine;
#if UNITY_EDITOR_OSX
using System;
using System.Diagnostics;
#endif

/// <summary>Mac Editor専用。文章はシェル引数にせず標準入力へ渡します。</summary>
public class MacTextToSpeech : MonoBehaviour
{
    public bool speechEnabled = true;
#if UNITY_EDITOR_OSX
    private Process process;
    private float startedAt;
#endif

    public bool IsSpeaking
    {
        get
        {
#if UNITY_EDITOR_OSX
            try { return process != null && !process.HasExited; }
            catch { return false; }
#else
            return false;
#endif
        }
    }

    public void Speak(string text)
    {
        StopSpeech();
#if UNITY_EDITOR_OSX
        if (!speechEnabled || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = "/usr/bin/say",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("-v");
            info.ArgumentList.Add("Kyoko");
            info.ArgumentList.Add("-r");
            info.ArgumentList.Add("190");
            process = new Process { StartInfo = info };
            process.Start();
            // 非同期でエラーパイプを排出し、バッファ満杯による停止を防止。
            process.BeginErrorReadLine();
            string safeText = text.Replace("[[", "").Replace("]]", "").Replace("\0", "");
            if (safeText.Length > 600) safeText = safeText.Substring(0, 600);
            process.StandardInput.WriteLine(safeText);
            process.StandardInput.Close();
            startedAt = Time.realtimeSinceStartup;
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning("音声を再生できませんでした。字幕で案内を続けます: " + exception.GetType().Name, this);
            StopSpeech();
        }
#endif
    }

    private void Update()
    {
#if UNITY_EDITOR_OSX
        if (process == null) return;
        try
        {
            if (process.HasExited)
            {
                if (process.ExitCode != 0)
                    UnityEngine.Debug.LogWarning("macOSの読み上げが終了できませんでした。字幕で続行します。", this);
                else
                    UnityEngine.Debug.Log("[MemoryGuide] macOS say finished successfully.", this);
                process.Dispose();
                process = null;
            }
            else if (Time.realtimeSinceStartup - startedAt > 35f) StopSpeech();
        }
        catch { StopSpeech(); }
#endif
    }

    public void StopSpeech()
    {
#if UNITY_EDITOR_OSX
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(); }
        catch { /* プロセスが先に終了していてもデモを継続 */ }
        finally { process.Dispose(); process = null; }
#endif
    }

    private void OnDisable() => StopSpeech();
    private void OnDestroy() => StopSpeech();
    private void OnApplicationQuit() => StopSpeech();
}
