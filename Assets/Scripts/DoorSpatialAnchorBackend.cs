using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using XROrigin = Unity.XR.CoreUtils.XROrigin;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using AnchorGuid = UnityEngine.XR.ARSubsystems.SerializableGuid;

public interface IDoorSpatialAnchorBackend : IDisposable
{
    bool TryPrepare(out string reason);
    Task<string> SaveAsync(Pose trackingPose, CancellationToken token);
    Task LoadAsync(string uuid, CancellationToken token);
    bool TryGetTrackedPose(out Pose trackingPose);
    void Release();
    Task EraseAsync(string uuid);
}

/// <summary>Door poses use the tracked camera's parent axes, independent of Cesium and the city camera.</summary>
public sealed class DoorSpatialAnchorBackend : IDoorSpatialAnchorBackend
{
    private readonly XROrigin origin;
    private readonly Transform trackingSpace;
    private ARAnchorManager manager;
    private ARAnchor active;
    private readonly HashSet<TrackableId> observed = new HashSet<TrackableId>();
    private int generation;
    private bool disposed;

    // Meta cannot cancel a native load. Share same-UUID requests across focus changes.
    private string wantedLoad, pendingUuid;
    private XRAnchorSubsystem pendingProvider;
    private Task<Result<ARAnchor>> pendingLoad;

    public DoorSpatialAnchorBackend(Transform xrOrigin, Transform trackingSpace)
    {
        origin = xrOrigin != null ? xrOrigin.GetComponent<XROrigin>() : null;
        this.trackingSpace = trackingSpace;
    }

    public bool TryPrepare(out string reason)
    {
        reason = null;
        if (disposed || origin == null || trackingSpace == null || origin.Camera == null ||
            origin.Camera.transform.parent != trackingSpace || origin.TrackablesParent == null)
            reason = "空間アンカーのQuest追跡空間が準備できていません。";
        else
        {
            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            var subsystem = loader != null ? loader.GetLoadedSubsystem<XRAnchorSubsystem>() : null;
            if (subsystem == null)
                reason = "Quest Linkの空間アンカーが利用できません。接続とOpenXRの設定を確認してください。";
            else if (!subsystem.subsystemDescriptor.supportsSaveAnchor || !subsystem.subsystemDescriptor.supportsLoadAnchor)
                reason = "現在のQuest Linkではアンカーの保存・読込を利用できません。";
            else
            {
                if (manager == null)
                {
                    manager = origin.GetComponent<ARAnchorManager>() ?? origin.gameObject.AddComponent<ARAnchorManager>();
                    manager.trackablesChanged.AddListener(AnchorsChanged);
                }
                if (!manager.isActiveAndEnabled || manager.subsystem != subsystem || !subsystem.running)
                    reason = "Questのアンカー追跡の開始を待っています。";
            }
        }
        return reason == null;
    }

    private ARAnchorManager RequireManager()
    {
        if (!TryPrepare(out var reason)) throw new InvalidOperationException(reason);
        return manager;
    }

    public async Task<string> SaveAsync(Pose trackingPose, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var owner = RequireManager();
        Release();
        int request = generation;
        ARAnchor candidate = null;
        try
        {
            // ARAnchorManager accepts a world pose, then synchronously converts it via
            // TrackablesParent. Use that exact parent for both halves of the conversion.
            var parent = origin.TrackablesParent;
            var worldPose = parent.TransformPose(trackingPose);
            if (!IsValidPose(trackingPose) || Vector3.Distance(parent.InverseTransformPose(worldPose).position, trackingPose.position) > .002f)
                throw new InvalidOperationException("部屋の座標が安定してから、ドア枠をもう一度登録してください。");
            var added = await owner.TryAddAnchorAsync(worldPose);
            candidate = added.value;
            CheckCurrent(request, token);
            if (!added.status.IsSuccess() || candidate == null)
                throw Failed("アンカーの作成", added.status);
            await WaitForTracking(owner, candidate, request, token);
            var saved = await owner.TrySaveAnchorAsync(candidate);
            if (!saved.status.IsSuccess() || saved.value.guid == Guid.Empty)
                throw Failed("アンカーの保存", saved.status);
            if (!IsCurrent(request, token))
            {
                // The native provider can finish saving after the visitor/session changed.
                await EraseOrphan(owner, saved.value);
                throw new OperationCanceledException();
            }
            active = candidate;
            candidate = null;
            return saved.value.guid.ToString("D");
        }
        finally { RemoveLive(owner, candidate); }
    }

    public async Task LoadAsync(string uuid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Guid.TryParse(uuid, out var id) || id == Guid.Empty) throw new ArgumentException("保存アンカーIDが正しくありません。");
        var owner = RequireManager();
        Release();
        int request = generation;
        wantedLoad = id.ToString("D");
        string key = wantedLoad;
        if (pendingLoad == null || pendingUuid != key || pendingProvider != owner.subsystem)
        {
            pendingUuid = key;
            pendingProvider = owner.subsystem;
            pendingLoad = LoadNative(owner, new AnchorGuid(id));
        }
        var loading = pendingLoad;
        ARAnchor candidate = null;
        try
        {
            var loaded = await loading;
            candidate = loaded.value;
            CheckCurrent(request, token);
            if (!loaded.status.IsSuccess() || candidate == null) throw Failed("保存アンカーの読込", loaded.status);
            await WaitForTracking(owner, candidate, request, token);
            active = candidate;
            candidate = null;
        }
        finally
        {
            // A newer waiter for this same persisted UUID may own this exact native handle.
            if (request == generation || wantedLoad != key)
            {
                RemoveLive(owner, candidate);
                if (pendingLoad == loading) pendingLoad = null;
            }
        }
    }

    private static async Task<Result<ARAnchor>> LoadNative(ARAnchorManager owner, AnchorGuid id) =>
        await owner.TryLoadAnchorAsync(id);

    private async Task WaitForTracking(ARAnchorManager owner, ARAnchor anchor, int request, CancellationToken token)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + 10;
        // Let ARAnchorManager process a fresh GetChanges cycle after a load or
        // relocalization, before the caller starts checking several stable frames.
        await Awaitable.NextFrameAsync();
        while (true)
        {
            CheckCurrent(request, token);
            if (owner == null || !owner.isActiveAndEnabled || owner.subsystem == null || !owner.subsystem.running || anchor == null)
                throw new InvalidOperationException("アンカーの追跡が中断されました。");
            if (Located(anchor)) return;
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                throw new InvalidOperationException("保存した位置を確認できません。閉じたドアの周囲を見て再試行してください。");
            await Awaitable.NextFrameAsync();
        }
    }

    public bool TryGetTrackedPose(out Pose trackingPose)
    {
        trackingPose = default;
        if (disposed || manager == null || !manager.isActiveAndEnabled || manager.subsystem == null ||
            !manager.subsystem.running || !Located(active)) return false;
        // ARTrackable.pose is the provider's session-relative pose, expressed in
        // the same axes as the Main Camera's local tracked pose. No world round trip.
        trackingPose = active.pose;
        return true;
    }

    private void AnchorsChanged(ARTrackablesChangedEventArgs<ARAnchor> changes)
    {
        foreach (var anchor in changes.added) observed.Add(anchor.trackableId);
        foreach (var anchor in changes.updated) observed.Add(anchor.trackableId);
        foreach (var entry in changes.removed) observed.Remove(entry.Key);
    }

    private bool Located(ARAnchor anchor) => anchor != null && observed.Contains(anchor.trackableId) &&
        anchor.trackingState == TrackingState.Tracking && ARSession.state == ARSessionState.SessionTracking &&
        IsValidPose(anchor.pose);

    private static bool IsValidPose(Pose pose)
    {
        float norm = Quaternion.Dot(pose.rotation, pose.rotation);
        return float.IsFinite(pose.position.x) && float.IsFinite(pose.position.y) && float.IsFinite(pose.position.z) &&
            Mathf.Abs(norm - 1f) < .01f;
    }

    private bool IsCurrent(int request, CancellationToken token) =>
        !disposed && request == generation && !token.IsCancellationRequested;

    private void CheckCurrent(int request, CancellationToken token)
    {
        if (!IsCurrent(request, token)) throw new OperationCanceledException();
    }

    private static InvalidOperationException Failed(string operation, XRResultStatus status) =>
        new InvalidOperationException(operation + "に失敗しました（" + status + "）。");

    private void RemoveLive(ARAnchorManager owner, ARAnchor anchor)
    {
        if (anchor != null && anchor != active && owner != null && owner.isActiveAndEnabled &&
            owner.subsystem != null && owner.subsystem.running)
            owner.TryRemoveAnchor(anchor);
    }

    public void Release()
    {
        generation++;
        wantedLoad = null;
        observed.Clear();
        var previous = active;
        active = null;
        RemoveLive(manager, previous);
    }

    private static async Task EraseOrphan(ARAnchorManager owner, AnchorGuid id)
    {
        if (owner == null || owner.subsystem == null || !owner.subsystem.running || !owner.subsystem.subsystemDescriptor.supportsEraseAnchor) return;
        try
        {
            var result = await owner.TryEraseAnchorAsync(id);
            if (result.IsError()) Debug.LogWarning(Failed("取り消されたアンカーの削除", result).Message);
        }
        catch (Exception e) { Debug.LogWarning("取り消されたアンカーを削除できませんでした。 " + e.Message); }
    }

    public async Task EraseAsync(string uuid)
    {
        if (!Guid.TryParse(uuid, out var id) || id == Guid.Empty) throw new ArgumentException("保存アンカーIDが正しくありません。");
        var owner = RequireManager();
        if (!owner.subsystem.subsystemDescriptor.supportsEraseAnchor)
            throw new InvalidOperationException("このQuest Linkでは保存アンカーを削除できません。");
        var result = await owner.TryEraseAnchorAsync(new AnchorGuid(id));
        if (result.IsError()) throw Failed("保存アンカーの削除", result);
    }

    public void Dispose()
    {
        disposed = true;
        Release();
        if (manager != null) manager.trackablesChanged.RemoveListener(AnchorsChanged);
    }
}
