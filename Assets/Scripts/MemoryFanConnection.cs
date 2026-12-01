using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

/// <summary>The AF-3 USB location is an operator setting for this PC, independent of the scene.</summary>
public sealed class MemoryFanConnection
{
    [Serializable]
    private sealed class Settings
    {
        public string mode, host;
        public int port = 9000;
    }

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MemoryDoor", "fan-output.json");

    public bool Remote { get; }
    public string Host { get; }
    public int Port { get; }
    public string Problem { get; }
    public bool HasRemoteEndpoint => Remote && Problem == null && Host.Length > 0;

    private MemoryFanConnection(bool remote, string host = "", int port = 9000, string problem = null)
    {
        Remote = remote;
        Host = host;
        Port = port;
        Problem = problem;
    }

    public static string ValidateRemote(string host, int port)
    {
        if (port < 1024 || port > 65535) return "UDPポートは1024～65535で指定してください。";
        if (string.IsNullOrWhiteSpace(host)) return null; // Unassigned remote PC keeps the output off.
        host = host.Trim();
        if (!IPAddress.TryParse(host, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != host || IPAddress.IsLoopback(address))
            return "受信PCのIPv4アドレスを入力してください。";
        byte first = address.GetAddressBytes()[0];
        return first == 0 || first >= 224 ? "受信PCに割り当てられたIPv4アドレスを指定してください。" : null;
    }

    public static MemoryFanConnection Load()
    {
        try
        {
            var settings = JsonUtility.FromJson<Settings>(File.ReadAllText(SettingsPath, Encoding.UTF8));
            if (settings?.mode == "local") return new MemoryFanConnection(false);
            if (settings?.mode != "remote") return new MemoryFanConnection(true, problem: "送風設定の接続方法を選び直してください。");
            string host = (settings.host ?? "").Trim();
            return new MemoryFanConnection(true, host, settings.port, ValidateRemote(host, settings.port));
        }
        catch (FileNotFoundException) { return new MemoryFanConnection(false); }
        catch (DirectoryNotFoundException) { return new MemoryFanConnection(false); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                                  e is System.Security.SecurityException)
        {
            return new MemoryFanConnection(true, problem: "送風設定を読み込めませんでした。 " + e.Message);
        }
    }

    public static void Save(bool remote, string host, int port)
    {
        host = (host ?? "").Trim();
        string problem = remote ? ValidateRemote(host, port) : null;
        if (problem != null) throw new ArgumentException(problem);
        var settings = new Settings { mode = remote ? "remote" : "local", host = host, port = port };
        string path = SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonUtility.ToJson(settings, true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
