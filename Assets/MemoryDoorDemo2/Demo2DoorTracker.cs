using System;
using System.IO;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace MemoryDoor.Demo2
{
    [DisallowMultipleComponent]
    public sealed class Demo2DoorTracker : MonoBehaviour
    {
        public T265DoorTracker receiver;
        [SerializeField] private string status;
        private Process bridge;
        private float nextRetry;
        private string previousError;

        private void OnEnable()
        {
            if (receiver != null && receiver.UsesQuestController) { status = receiver.TrackingLabel; return; }
            StartCoroutine(ConnectAfterEnable());
        }
        private System.Collections.IEnumerator ConnectAfterEnable()
        {
            yield return null; // The UDP receiver and the selected experience mode are ready.
            Connect();
        }

        [ContextMenu("T265 に再接続")]
        public void Connect()
        {
#if UNITY_EDITOR_WIN && MEMORYDOOR_T265
            if (!Application.isPlaying || !receiver || !receiver.isActiveAndEnabled || receiver.UsesQuestController || !receiver.useNativePose || receiver.ReceivePort == 0) return;
            if (bridge != null && !bridge.HasExited) return;
            bridge?.Dispose();
            bridge = null;
            var plugins = Path.Combine(Application.dataPath, "RealSenseSDK2.0", "Plugins");
            var exe = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/T265Door/RealSensePoseBridge.exe"));
            var options = new ProcessStartInfo(exe, receiver.ReceivePort.ToString()) {
                WorkingDirectory = plugins, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true
            };
            options.EnvironmentVariables["PATH"] = plugins + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
            try { bridge = Process.Start(options); status = "T265 の姿勢を待っています"; }
            catch (Exception ex) { ReportBridgeError(ex.Message); }
#endif
        }

        private void Update()
        {
            if (bridge == null)
            {
                if (nextRetry > 0 && Time.realtimeSinceStartup >= nextRetry) Connect();
                return;
            }
            if (!bridge.HasExited)
            {
                status = receiver.Status;
                if (receiver.HasFreshPose) previousError = null;
                return;
            }
            var detail = bridge.StandardError.ReadToEnd().Trim();
            ReportBridgeError(detail.Length > 0 ? detail : "終了コード " + bridge.ExitCode);
            bridge.Dispose();
            bridge = null;
        }

        private void ReportBridgeError(string detail)
        {
            nextRetry = Time.realtimeSinceStartup + 5f;
            status = "T265 の USB 接続と使用中のアプリを確認してください。5 秒後に再接続します。 " + detail;
            if (detail != previousError) Debug.LogWarning(status, this);
            previousError = detail;
        }

        [ContextMenu("閉じた状態を 0 度にする")]
        public void Recenter() { if (receiver) receiver.CalibrateClosed(); }

        private void OnDisable()
        {
            nextRetry = 0;
            if (bridge == null) return;
            try { if (!bridge.HasExited) bridge.StandardInput.Close(); }
            catch (IOException) { }
            finally { bridge.Dispose(); bridge = null; }
        }
    }
}
