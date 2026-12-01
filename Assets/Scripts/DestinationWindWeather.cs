using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>入場した場所の地上10m風速を取得する。Open-Meteoのcurrentは気象モデルの現在値。</summary>
public sealed class DestinationWindWeather
{
    private const string Endpoint = "https://api.open-meteo.com/v1/forecast";
    private const double RefreshSeconds = 15 * 60;
    private const double RetrySeconds = 60;
    private double latitude = double.NaN, longitude = double.NaN;
    private double nextFetch;
    private UnityWebRequest pending;

    public bool HasWind { get; private set; }
    public float MetersPerSecond { get; private set; }
    public string Status { get; private set; } = "気象情報の取得待ち";

    public void Clear()
    {
        if (pending != null)
        {
            pending.Abort();
            pending.Dispose();
            pending = null;
        }
        latitude = longitude = double.NaN;
        nextFetch = 0;
        HasWind = false;
        MetersPerSecond = 0;
        Status = "気象情報の取得待ち";
    }

    // Called on the Unity main thread. Only one request can be active for this destination.
    public void Update(double destinationLatitude, double destinationLongitude)
    {
        if (!(destinationLatitude >= -90 && destinationLatitude <= 90 &&
              destinationLongitude >= -180 && destinationLongitude <= 180))
        {
            Clear();
            Status = "目的地の座標を確認できません";
            return;
        }
        if (latitude != destinationLatitude || longitude != destinationLongitude)
        {
            Clear();
            latitude = destinationLatitude;
            longitude = destinationLongitude;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        if (pending != null)
        {
            if (!pending.isDone) return;
            using (var finished = pending)
            {
                pending = null;
                if (finished.result == UnityWebRequest.Result.Success &&
                    TryReadWind(finished.downloadHandler.data, out float speed, out DateTimeOffset timestamp))
                {
                    HasWind = true;
                    MetersPerSecond = speed;
                    Status = $"Open-Meteo・地上10m風速 {speed:0.##} m/s（{timestamp.ToLocalTime():M/d HH:mm}）";
                    nextFetch = now + RefreshSeconds;
                }
                else
                {
                    MarkUnavailable(finished.error ?? "風速またはデータ時刻が無効", now);
                }
            }
            return;
        }
        if (now < nextFetch) return;
        string url = string.Format(CultureInfo.InvariantCulture,
            "{0}?latitude={1:F6}&longitude={2:F6}&current=wind_speed_10m&wind_speed_unit=ms&timeformat=unixtime",
            Endpoint, latitude, longitude);
        pending = UnityWebRequest.Get(url);
        pending.timeout = 12;
        try
        {
            pending.SendWebRequest();
            if (!HasWind) Status = "Open-Meteoの現在風速を取得中";
        }
        catch (InvalidOperationException error)
        {
            pending.Dispose();
            pending = null;
            MarkUnavailable(error.Message, now);
        }
    }

    private void MarkUnavailable(string reason, double now)
    {
        HasWind = false;
        MetersPerSecond = 0;
        Status = "気象情報を取得できません。1分後に再取得します（" + reason + "）";
        nextFetch = now + RetrySeconds;
    }

    // Missing or null values are distinguishable from a genuine calm reading of 0 m/s.
    [DataContract] private sealed class Report
    {
        [DataMember(Name = "current")] public Conditions Current { get; set; }
        [DataMember(Name = "current_units")] public Units CurrentUnits { get; set; }
    }
    [DataContract] private sealed class Conditions
    {
        [DataMember(Name = "time")] public long Time { get; set; }
        [DataMember(Name = "wind_speed_10m")] public float? Wind { get; set; }
    }
    [DataContract] private sealed class Units
    {
        [DataMember(Name = "wind_speed_10m")] public string Wind { get; set; }
    }
    private static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(Report));

    private static bool TryReadWind(byte[] data, out float speed, out DateTimeOffset timestamp)
    {
        speed = 0;
        timestamp = default;
        if (data == null || data.Length == 0) return false;
        try
        {
            using (var stream = new MemoryStream(data))
            {
                var report = (Report)Serializer.ReadObject(stream);
                if (report?.CurrentUnits?.Wind != "m/s" || report.Current?.Wind == null) return false;
                speed = report.Current.Wind.Value;
                if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0) return false;
                timestamp = DateTimeOffset.FromUnixTimeSeconds(report.Current.Time);
                var age = DateTimeOffset.UtcNow - timestamp;
                return age.TotalMinutes >= -15 && age.TotalHours <= 1;
            }
        }
        catch (SerializationException) { return false; }
        catch (XmlException) { return false; }
        catch (ArgumentOutOfRangeException) { return false; }
    }
}
