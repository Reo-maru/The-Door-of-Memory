using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>Remembers the fixed hinge post in Quest space; the moving leaf and the city have independent tracking.</summary>
public sealed class DoorSpatialAnchorTrial : IDisposable
{
    public const string SettingsKey = "MemoryDoor.Demo2.FixedHingeAnchor.v1";
    private enum Phase { Manual, NeedLoad, Loading, Locating, Monitoring, Saving, Failed }

    [Serializable]
    private sealed class DoorRecord
    {
        public int version = 1;
        public string uuid;
        public float width, height;
        public bool hingeOnRight, opensTowardCity, manual;
        public bool Valid => version == 1 && Guid.TryParse(uuid, out var id) && id != Guid.Empty &&
            float.IsFinite(width) && width >= .3f && float.IsFinite(height) && height >= 1f;
    }

    private readonly TrackedDoorPortal portal;
    private readonly IDoorSpatialAnchorBackend backend;
    private readonly string settingsKey;
    private DoorRecord saved;
    private Phase phase;
    private CancellationTokenSource operation;
    private double deadline, nextAttempt, stableSince = -1;
    private Pose stableFrame;
    private bool disposed;
    public string Status { get; private set; }
    public bool HasSavedAnchor => saved != null;
    public bool Busy => operation != null;
    public bool WantsRestore => phase == Phase.NeedLoad || phase == Phase.Loading || phase == Phase.Locating;

    private void Report(string message)
    {
        Status = message;
        Debug.Log("[DoorSpatialAnchor] " + message, portal);
    }

    public DoorSpatialAnchorTrial(TrackedDoorPortal portal, IDoorSpatialAnchorBackend backend, string settingsKey)
    {
        this.portal = portal;
        this.backend = backend;
        this.settingsKey = settingsKey;
        try
        {
            string json = PlayerPrefs.GetString(settingsKey, "");
            if (json.Length != 0)
            {
                var record = JsonUtility.FromJson<DoorRecord>(json);
                if (record == null || !record.Valid) throw new FormatException();
                saved = record;
            }
        }
        catch (Exception)
        {
            Status = "保存した枠の記録を読めません。閉じた実物ドアで位置合わせして保存してください。";
        }
        if (saved != null && !saved.manual) ScheduleRestore();
        else Status ??= saved == null ? "未登録です。閉じた実物ドアに枠を合わせ、確定してから保存してください。" :
            "手動校正を使用中です。保存済みの固定枠は再照合できます。";
    }

    public void Save()
    {
        if (disposed || Busy || !portal.CanSaveDoorSpatialAnchor) return;
        if (!backend.TryPrepare(out string reason)) { Report(reason); return; }
        var record = new DoorRecord {
            width = portal.doorWidth, height = portal.doorHeight,
            hingeOnRight = portal.hingeOnRight, opensTowardCity = portal.opensTowardCity
        };
        var frame = portal.doorFrame;
        float halfWidth = record.hingeOnRight ? record.width * .5f : -record.width * .5f;
        var hinge = new Pose(frame.localPosition + frame.localRotation * new Vector3(halfWidth, 0, 0), frame.localRotation);
        backend.Release();
        phase = Phase.Saving;
        Status = "蝶番側の固定枠をQuestに保存しています。";
        _ = SaveRecord(record, hinge, StartOperation());
    }

    private CancellationTokenSource StartOperation()
    {
        deadline = Time.realtimeSinceStartupAsDouble + 30;
        return operation = new CancellationTokenSource();
    }

    private async Task SaveRecord(DoorRecord next, Pose hinge, CancellationTokenSource request)
    {
        string candidate = null;
        try
        {
            candidate = await backend.SaveAsync(hinge, request.Token);
            if (request.IsCancellationRequested || disposed || request != operation) return;
            next.uuid = candidate;
            if (!next.Valid) throw new InvalidOperationException("Questから有効なアンカーIDを取得できませんでした。");
            Persist(next);
            var previous = saved;
            saved = next;
            candidate = null;
            phase = Phase.Monitoring;
            Report("固定枠を保存しました。体験者の交代時にQuestで照合します。");
            if (previous != null && previous.uuid != next.uuid) _ = EraseUnused(previous.uuid);
        }
        catch (Exception e)
        {
            if (request == operation && !request.IsCancellationRequested)
            {
                phase = Phase.Manual;
                Report("固定枠を保存できません。手動校正を使えます。" + e.Message);
                backend.Release();
            }
        }
        finally
        {
            if (request == operation) operation = null;
            request.Dispose();
            if (candidate != null && candidate != saved?.uuid) _ = EraseUnused(candidate);
        }
    }

    private void Persist(DoorRecord record)
    {
        // The UUID and dimensions form one record. Replace it only after the headset saved the new anchor.
        PlayerPrefs.SetString(settingsKey, JsonUtility.ToJson(record));
        PlayerPrefs.Save();
    }

    private async Task EraseUnused(string uuid)
    {
        try { await backend.EraseAsync(uuid); }
        catch (Exception e) { Debug.LogWarning("未使用のドアアンカーを消去できませんでした。 " + e.Message); }
    }

    private void Release()
    {
        var request = operation;
        operation = null;
        request?.Cancel();
        backend.Release();
        stableSince = -1;
    }

    public void OnTrackingInterrupted()
    {
        if (disposed || phase == Phase.Manual || phase == Phase.Failed || phase == Phase.NeedLoad) return;
        Release();
        if (saved != null && !saved.manual) ScheduleRestore();
        else { phase = Phase.Manual; Status = "追跡が変わりました。閉じたドアで枠を確認してください。"; }
    }

    public void ManualAdjustment()
    {
        if (disposed) return;
        Release();
        phase = Phase.Manual;
        if (saved == null) return;
        if (!saved.manual)
        {
            saved.manual = true;
            Persist(saved);
        }
        Status = "手動校正を優先します。新しい位置を保存するか、以前の固定枠を再照合できます。";
    }

    public void Retry()
    {
        if (disposed || saved == null) return;
        Release();
        ScheduleRestore();
    }

    private void ScheduleRestore()
    {
        phase = Phase.NeedLoad;
        nextAttempt = 0;
        Status = "Questが保存した固定枠を見つけるのを待っています。";
    }

    private async Task Load(CancellationTokenSource request)
    {
        try
        {
            await backend.LoadAsync(saved.uuid, request.Token);
            if (request != operation || request.IsCancellationRequested) return;
            phase = Phase.Locating;
            stableSince = -1;
            Status = "固定枠の位置と向きが安定するのを待っています。";
        }
        catch (Exception e)
        {
            if (request == operation && !request.IsCancellationRequested)
            {
                phase = Phase.Failed;
                Report("固定枠を読み込めません。再照合または手動校正を使えます。" + e.Message);
                backend.Release();
            }
        }
        finally
        {
            if (request == operation) operation = null;
            request.Dispose();
        }
    }

    public void Tick(double now)
    {
        if (disposed) return;
        if (operation != null && now >= deadline)
        {
            Release();
            phase = Phase.Failed;
            Report("Questが時間内に応答しませんでした。再照合または手動校正を使えます。");
        }
        if (phase == Phase.NeedLoad && now >= nextAttempt)
        {
            nextAttempt = now + 2;
            if (!backend.TryPrepare(out string reason)) { if (Status != reason) Report(reason); return; }
            phase = Phase.Loading;
            Status = "Questから保存済みの固定枠を読み込んでいます。";
            _ = Load(StartOperation());
        }
        if (phase != Phase.Locating && phase != Phase.Monitoring) return;
        if (!backend.TryGetTrackedPose(out Pose hinge) || !TryGetDoorFrame(hinge, out Pose frame))
        {
            stableSince = -1;
            if (phase == Phase.Monitoring) portal.InvalidateSpatialDoor();
            else Status = "固定枠の位置と水平を確認できません。実物ドアの周囲を見てください。";
            return;
        }
        if (phase == Phase.Monitoring)
        {
            var confirmed = new Pose(portal.doorFrame.localPosition, portal.doorFrame.localRotation);
            if (Vector3.Distance(frame.position, confirmed.position) > .05f || Quaternion.Angle(frame.rotation, confirmed.rotation) > 3f)
            {
                // An unexpected jump with continuously tracked eyes needs an explicit recheck.
                portal.InvalidateSpatialDoor();
                phase = Phase.Failed;
                Report("追跡中に枠の位置が変わりました。閉じたドアを確認し、再照合または手動校正してください。");
            }
            return;
        }
        if (stableSince < 0 || Vector3.Distance(frame.position, stableFrame.position) > .02f ||
            Quaternion.Angle(frame.rotation, stableFrame.rotation) > 2f)
        { stableFrame = frame; stableSince = now; return; }
        if (now - stableSince < .75) return;
        if (!portal.ApplySpatialDoor(frame, saved.width, saved.height, saved.hingeOnRight, saved.opensTowardCity))
        {
            Status = "固定枠を見つけました。実物ドアの手前でお待ちください。";
            return;
        }
        if (saved.manual) { saved.manual = false; Persist(saved); }
        phase = Phase.Monitoring;
        Report("保存した空間アンカーから固定枠を復元しました。");
    }

    private bool TryGetDoorFrame(Pose hinge, out Pose frame)
    {
        frame = default;
        float length = Quaternion.Dot(hinge.rotation, hinge.rotation);
        if (!float.IsFinite(hinge.position.x) || !float.IsFinite(hinge.position.y) || !float.IsFinite(hinge.position.z) ||
            !float.IsFinite(length) || Mathf.Abs(length - 1f) > .02f) return false;
        var rotation = hinge.rotation.normalized;
        if (Vector3.Angle(rotation * Vector3.up, Vector3.up) > 6f) return false;
        rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up), Vector3.up);
        float halfWidth = saved.hingeOnRight ? saved.width * .5f : -saved.width * .5f;
        frame = new Pose(hinge.position - rotation * new Vector3(halfWidth, 0, 0), rotation);
        return true;
    }

    public void Dispose()
    {
        disposed = true;
        Release();
        backend.Dispose();
    }
}
