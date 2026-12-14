using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DEVPROPKEY { public Guid fmtid; public uint pid; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(ref Guid g, string enumerator, IntPtr hwnd, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint idx, ref SP_DEVINFO_DATA d);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA d, ref DEVPROPKEY k,
        out uint type, byte[] buf, uint size, out uint req, uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA d, StringBuilder id, int size, out int req);

    [DllImport("setupapi.dll")]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr icon);

    [DllImport("kernel32.dll")]
    public static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr h, int msg, int w, int l);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr h);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr h, int cmd);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr h);

    [DllImport("user32.dll")]
    public static extern void SwitchToThisWindow(IntPtr h, bool altTab);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr h, out RECT r);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr h, StringBuilder name, int max);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

sealed class BtDevice
{
    public readonly string Id;
    public readonly string Name;
    public readonly int Percent;
    public readonly bool? Connected;
    public BtDevice(string id, string name, int percent, bool? connected)
    {
        Id = id; Name = name; Percent = percent; Connected = connected;
    }
}

// One complete scan. A failed/incomplete scan throws and never publishes partial results.
static class BtReader
{
    static readonly Guid BatteryGuid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
    static readonly Guid NameGuid = new Guid("b725f130-47ef-101a-a5f1-02608c9eebac");
    static readonly Guid ConnGuid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29");
    static readonly Guid ContainerGuid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c");
    static readonly Guid SystemContainer = new Guid("00000000-0000-0000-ffff-ffffffffffff");
    static readonly string[] Suffixes = { " Hands-Free AG", " Hands-Free", " Stereo", " Avrcp Transport" };

    sealed class Group
    {
        public string Name, NameSource, BatterySource;
        public int NameRank = -1, BatteryRank = -1, Percent = -1;
        public bool? ParentConnected, ProfileConnected;
    }

    static bool Get(IntPtr set, ref Native.SP_DEVINFO_DATA d, Guid guid, uint pid,
                    ref byte[] buf, out uint len, out uint type)
    {
        Native.DEVPROPKEY k = new Native.DEVPROPKEY(); k.fmtid = guid; k.pid = pid;
        for (;;)
        {
            if (Native.SetupDiGetDevicePropertyW(set, ref d, ref k, out type, buf, (uint)buf.Length, out len, 0)) return true;
            int error = Marshal.GetLastWin32Error();
            if (error == 1168 || error == 13) return false; // property absent or no data
            if (error != 122 || len <= buf.Length) throw new System.ComponentModel.Win32Exception(error);
            buf = new byte[len];
        }
    }

    static bool? Merge(bool? previous, bool? current)
    {
        if (previous == true || current == true) return true;
        return previous ?? current;
    }

    static void Add(Dictionary<string, Group> groups, string instance, string container, string name, int pct, bool? conn)
    {
        bool parent = instance.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
                      instance.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase);
        if (!parent && (pct < 0 || pct > 100)) return;
        Guid guid;
        string id = Guid.TryParse(container, out guid) && guid != Guid.Empty &&
                    guid != SystemContainer
            ? guid.ToString("D") : instance.ToUpperInvariant();
        Group group;
        if (!groups.TryGetValue(id, out group)) groups[id] = group = new Group();
        if (parent) group.ParentConnected = Merge(group.ParentConnected, conn);
        else group.ProfileConnected = Merge(group.ProfileConnected, conn);
        foreach (string suffix in Suffixes)
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - suffix.Length);
        int rank = (parent ? 2 : 0) + (conn == true ? 1 : 0);
        if (name.Length > 0 && (rank > group.NameRank || (rank == group.NameRank && String.CompareOrdinal(instance, group.NameSource) < 0)))
        {
            group.Name = name; group.NameRank = rank; group.NameSource = instance;
        }
        int batteryRank = (conn == false ? 0 : (conn == true ? 4 : 2)) + (parent ? 1 : 0);
        if (pct >= 0 && pct <= 100 && (batteryRank > group.BatteryRank ||
            (batteryRank == group.BatteryRank && String.CompareOrdinal(instance, group.BatterySource) < 0)))
        {
            group.Percent = pct; group.BatteryRank = batteryRank; group.BatterySource = instance;
        }
    }

    static List<BtDevice> Finish(Dictionary<string, Group> groups)
    {
        List<BtDevice> list = new List<BtDevice>();
        foreach (KeyValuePair<string, Group> item in groups)
        {
            Group g = item.Value;
            list.Add(new BtDevice(item.Key, g.Name ?? "BT", g.Percent, g.ParentConnected ?? g.ProfileConnected));
        }
        return list;
    }

    public static List<BtDevice> Read(StringBuilder log)
    {
        var groups = new Dictionary<string, Group>();
        Guid none = Guid.Empty;
        IntPtr set = Native.SetupDiGetClassDevsW(ref none, null, IntPtr.Zero, 0x2 | 0x4);
        if (set == IntPtr.Zero || set == (IntPtr)(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            Native.SP_DEVINFO_DATA d = new Native.SP_DEVINFO_DATA();
            d.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA));
            byte[] buf = new byte[1024];
            StringBuilder sb = new StringBuilder(512);
            for (uint i = 0; ; i++)
            {
                if (!Native.SetupDiEnumDeviceInfo(set, i, ref d))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 259) throw new System.ComponentModel.Win32Exception(error); // ERROR_NO_MORE_ITEMS
                    if (log != null) log.AppendLine("Native device nodes: " + i);
                    break;
                }
                int required;
                sb.Length = 0;
                if (!Native.SetupDiGetDeviceInstanceIdW(set, ref d, sb, sb.Capacity, out required))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                string instance = sb.ToString();
                uint len, type;
                int pct = Get(set, ref d, BatteryGuid, 2, ref buf, out len, out type) && type == 3 && len == 1 ? buf[0] : -1;
                if (pct < 0 && !instance.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Get(set, ref d, NameGuid, 10, ref buf, out len, out type) && type == 18
                    ? Encoding.Unicode.GetString(buf, 0, (int)len).TrimEnd('\0') : "";
                bool? conn = Get(set, ref d, ConnGuid, 15, ref buf, out len, out type) && type == 17 && len == 1
                    ? (bool?)(buf[0] != 0) : null;
                string container = null;
                if (Get(set, ref d, ContainerGuid, 2, ref buf, out len, out type) && type == 13 && len == 16)
                {
                    byte[] bytes = new byte[16]; Array.Copy(buf, bytes, 16); container = new Guid(bytes).ToString();
                }
                if (log != null) log.AppendLine(name + " | " + instance + " | container=" + container + " | battery=" + pct + " | connected=" + conn);
                Add(groups, instance, container, name, pct, conn);
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return Finish(groups);
    }

    static string Decode(string field) { return Encoding.UTF8.GetString(Convert.FromBase64String(field)); }

    public static List<BtDevice> ReadViaPowerShell(StringBuilder log)
    {
        const string script = @"
$ErrorActionPreference = 'Stop'
function enc([string]$s) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s)) }
foreach ($d in @(Get-PnpDevice -PresentOnly)) {
    if ($d.InstanceId -notlike 'BTH*') { continue }
    $b = -1; $c = ''; $id = ''
    foreach ($p in @(Get-PnpDeviceProperty -InstanceId $d.InstanceId)) {
        switch ($p.KeyName) {
            '{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2' { if ($null -ne $p.Data) { $b = [int]$p.Data } }
            '{83DA6326-97A6-4088-9453-A1923F573B29} 15' { if ($p.Data -is [bool]) { $c = $p.Data.ToString() } }
            'DEVPKEY_Device_IsConnected' { if ($p.Data -is [bool]) { $c = $p.Data.ToString() } }
            'DEVPKEY_Device_ContainerId' { $id = [string]$p.Data }
        }
    }
    (enc $d.InstanceId) + '|' + $id + '|' + (enc $d.FriendlyName) + '|' + $b + '|' + $c
}
'END'
";
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        using (var process = System.Diagnostics.Process.Start(psi))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (!process.WaitForExit(30000) || !System.Threading.Tasks.Task.WaitAll(
                new System.Threading.Tasks.Task[] { output, errors }, Math.Max(0, 30000 - (int)clock.ElapsedMilliseconds)))
            {
                if (!process.HasExited) process.Kill();
                throw new TimeoutException("PowerShell battery scan timed out.");
            }
            if (log != null) log.AppendLine(output.Result + errors.Result);
            if (process.ExitCode != 0) throw new InvalidOperationException("PowerShell scan failed: " + errors.Result.Trim());
            var groups = new Dictionary<string, Group>();
            string[] lines = output.Result.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0 || lines[lines.Length - 1] != "END") throw new FormatException("Incomplete PowerShell result.");
            for (int i = 0; i < lines.Length - 1; i++)
            {
                string[] fields = lines[i].Split('|');
                if (fields.Length != 5) throw new FormatException("Invalid PowerShell device record.");
                bool? conn = fields[4].Length == 0 ? (bool?)null : bool.Parse(fields[4]);
                Add(groups, Decode(fields[0]), fields[1], Decode(fields[2]), int.Parse(fields[3]), conn);
            }
            return Finish(groups);
        }
    }
}

static class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        int OpenPropertyStore(int access, out IntPtr props);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr p);
        int UnregisterControlChangeNotify(IntPtr p);
        int GetChannelCount(out uint n);
        int SetMasterVolumeLevel(float level, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float level);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint ch, float level, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint ch, out float level);
        int GetChannelVolumeLevelScalar(uint ch, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        int GetPeakValue(out float peak);
        int GetMeteringChannelCount(out uint count);
        int GetChannelsPeakValues(uint count, [MarshalAs(UnmanagedType.LPArray)] float[] values);
        int QueryHardwareSupport(out uint mask);
    }

    static IAudioMeterInformation meter;
    static IAudioEndpointVolume ep;
    static DateTime lastAcquire = DateTime.MinValue;

    static void Release()
    {
        if (ep != null) { try { Marshal.ReleaseComObject(ep); } catch { } ep = null; }
        if (meter != null) { try { Marshal.ReleaseComObject(meter); } catch { } meter = null; }
    }

    // (re)attach to the current default playback device
    static void Acquire()
    {
        Release();
        lastAcquire = DateTime.UtcNow;
        object enumObj = null;
        IMMDevice dev = null;
        try
        {
            enumObj = new MMDeviceEnumeratorComObject();
            IMMDeviceEnumerator en = (IMMDeviceEnumerator)enumObj;
            if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return; // eRender, eMultimedia
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return; // CLSCTX_ALL
            ep = (IAudioEndpointVolume)o;

            Guid miid = typeof(IAudioMeterInformation).GUID;
            object mo;
            if (dev.Activate(ref miid, 23, IntPtr.Zero, out mo) == 0) meter = (IAudioMeterInformation)mo;
        }
        finally
        {
            if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
            if (enumObj != null) { try { Marshal.ReleaseComObject(enumObj); } catch { } }
        }
    }

    // current peak level (0..1) of everything playing on the default output device
    public static bool ReadPeak(out float peak)
    {
        peak = 0f;
        try { return meter != null && meter.GetPeakValue(out peak) == 0; }
        catch { return false; }
    }

    // flips the mute state of the default output device; returns the new state (true = muted)
    public static bool ToggleMute()
    {
        try
        {
            if (ep == null) Acquire();
            if (ep == null) return false;
            bool m;
            ep.GetMute(out m);
            Guid g = Guid.Empty;
            ep.SetMute(!m, ref g);
            return !m;
        }
        catch { Release(); return false; }
    }

    public static void Set(int pct)
    {
        try
        {
            if (ep == null) Acquire();
            if (ep == null) return;
            Guid g = Guid.Empty;
            float v = Math.Max(0, Math.Min(100, pct)) / 100f;
            ep.SetMasterVolumeLevelScalar(v, ref g);
            if (pct > 0) ep.SetMute(false, ref g); // moving the slider up also unmutes, like the Windows slider
        }
        catch { Release(); }
    }

    public static bool Read(out int pct, out bool muted)
    {
        pct = 0; muted = false;
        try
        {
            // re-check the default device every few seconds so switching outputs is picked up
            if (ep == null || (DateTime.UtcNow - lastAcquire).TotalSeconds > 5) Acquire();
            if (ep == null) return false;
            float v; bool m;
            if (ep.GetMasterVolumeLevelScalar(out v) != 0) { Release(); return false; }
            ep.GetMute(out m);
            pct = (int)Math.Round(v * 100.0);
            muted = m;
            return true;
        }
        catch { Release(); return false; }
    }
}

static class Media
{
    public static string LastError = "";
    public static int PlayState = 0; // 0 = nothing, 1 = paused, 2 = playing
    public static double ProgDuration = 0, ProgPos = 0, ProgStart = 0; // seconds (0 = unknown)
    public static Bitmap Cover;       // album art of the current track (null = none)
    public static int CoverVersion = 0;
    public static string SourceApp = ""; // app id of the player, as reported by Windows
    static string coverKey = "";
    static int coverTries = 0;
    static bool coverDone = false;
    static object mgr;
    static Type mgrType;
    static MethodInfo asTask;
    const string Ns = ", Windows.Media.Control, ContentType=WindowsRuntime";

    static MethodInfo FindMethod(Type t, string name)
    {
        MethodInfo m = t.GetMethod(name);
        if (m != null) return m;
        foreach (Type i in t.GetInterfaces()) { m = i.GetMethod(name); if (m != null) return m; }
        throw new MissingMethodException(t.Name + "." + name);
    }

    static object GetProp(object o, string name)
    {
        Type t = o.GetType();
        PropertyInfo p = t.GetProperty(name);
        if (p == null)
            foreach (Type i in t.GetInterfaces()) { p = i.GetProperty(name); if (p != null) break; }
        if (p == null) throw new MissingMemberException(t.Name + "." + name);
        return p.GetValue(o, null);
    }

    // waits for a WinRT IAsyncOperation<T> (done through reflection, so nothing special is needed at build time)
    static object Await(object op, Type resultType)
    {
        if (asTask == null)
        {
            Assembly a = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            Type ext = a.GetType("System.WindowsRuntimeSystemExtensions");
            foreach (MethodInfo m in ext.GetMethods())
            {
                ParameterInfo[] ps = m.GetParameters();
                if (m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 &&
                    ps.Length == 1 && ps[0].ParameterType.Name.StartsWith("IAsyncOperation`1")) { asTask = m; break; }
            }
            if (asTask == null) throw new MissingMethodException("AsTask");
        }
        object task = asTask.MakeGenericMethod(resultType).Invoke(null, new object[] { op });
        System.Threading.Tasks.Task t = (System.Threading.Tasks.Task)task;
        if (!t.Wait(5000)) throw new TimeoutException("WinRT call timed out");
        return task.GetType().GetProperty("Result").GetValue(task, null);
    }

    // album art: loaded once per track (some players publish the picture a moment after the title, so retry a few times)
    static void UpdateCover(object props, string key)
    {
        if (key != coverKey)
        {
            coverKey = key;
            coverTries = 0;
            coverDone = false;
            if (Cover != null) { Cover = null; CoverVersion++; }
        }
        if (coverDone || coverTries >= 8) return;
        coverTries++;
        object thumb = GetProp(props, "Thumbnail");
        if (thumb == null) return;
        Bitmap bmp = LoadCover(thumb);
        if (bmp != null) { Cover = bmp; coverDone = true; CoverVersion++; }
    }

    static Bitmap LoadCover(object thumb)
    {
        object op = FindMethod(thumb.GetType(), "OpenReadAsync").Invoke(thumb, null);
        Type st = Type.GetType("Windows.Storage.Streams.IRandomAccessStreamWithContentType, Windows.Storage.Streams, ContentType=WindowsRuntime");
        if (st == null) return null;
        object ras = Await(op, st);
        if (ras == null) return null;
        try
        {
            Assembly a = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            Type ext = a.GetType("System.IO.WindowsRuntimeStreamExtensions");
            MethodInfo asRead = null;
            foreach (MethodInfo m in ext.GetMethods())
                if (m.Name == "AsStreamForRead" && m.GetParameters().Length == 1) { asRead = m; break; }
            if (asRead == null) return null;

            System.IO.MemoryStream ms = new System.IO.MemoryStream();
            using (System.IO.Stream s = (System.IO.Stream)asRead.Invoke(null, new object[] { ras }))
                s.CopyTo(ms);
            if (ms.Length < 16) return null;
            ms.Position = 0;

            // keep a small square copy (centre crop), enough for a sharp 40 px picture at 200% scaling
            using (Image img = Image.FromStream(ms))
            {
                int side = Math.Min(img.Width, img.Height);
                Rectangle src = new Rectangle((img.Width - side) / 2, (img.Height - side) / 2, side, side);
                Bitmap bmp = new Bitmap(96, 96);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(img, new Rectangle(0, 0, 96, 96), src, GraphicsUnit.Pixel);
                }
                return bmp;
            }
        }
        finally
        {
            try { IDisposable d = ras as IDisposable; if (d != null) d.Dispose(); } catch { }
        }
    }

    // brings the app that plays the current track to the front (a browser comes up as a whole, tabs cannot be selected)
    public static void OpenSource()
    {
        try
        {
            string id = SourceApp;
            if (string.IsNullOrEmpty(id)) { LastError = "open source: the player did not report its app id"; return; }

            if (id.IndexOf('!') >= 0)
            {
                // packaged (Store) app: starting its id activates the running instance
                System.Diagnostics.Process.Start("explorer.exe", "shell:AppsFolder\\" + id);
                return;
            }

            string core = id;
            if (core.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) core = core.Substring(0, core.Length - 4);

            int me = System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr hwnd = IntPtr.Zero;
            string exePath = null;
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me) continue;
                    string pn = p.ProcessName;
                    bool match = pn.Equals(core, StringComparison.OrdinalIgnoreCase) ||
                                 (pn.Length >= 3 && core.Length >= 3 &&
                                  (core.IndexOf(pn, StringComparison.OrdinalIgnoreCase) >= 0 || pn.IndexOf(core, StringComparison.OrdinalIgnoreCase) >= 0));
                    if (!match) continue;
                    if (p.MainWindowHandle != IntPtr.Zero) { hwnd = p.MainWindowHandle; break; }
                    if (exePath == null) { try { exePath = p.MainModule.FileName; } catch { } }
                }
                catch { }
                finally { p.Dispose(); }
            }

            if (hwnd != IntPtr.Zero)
            {
                if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9); // SW_RESTORE
                Native.SwitchToThisWindow(hwnd, true);
                Native.SetForegroundWindow(hwnd);
                return;
            }
            // running without a visible window (for example only in the tray): starting it again usually shows the window
            if (exePath != null) { System.Diagnostics.Process.Start(exePath); return; }
            LastError = "open source: no running app found for " + id;
        }
        catch (Exception ex) { LastError = "open source: " + ex.GetType().Name + ": " + ex.Message; }
    }

    // jumps to a position in the current track (0..1); players that do not allow seeking simply ignore it
    public static void Seek(double frac)
    {
        try
        {
            if (mgr == null || ProgDuration <= 0) return;
            object session = FindMethod(mgrType, "GetCurrentSession").Invoke(mgr, null);
            if (session == null) return;
            double secs = ProgStart + Math.Max(0.0, Math.Min(1.0, frac)) * ProgDuration;
            long ticks = (long)(secs * 10000000.0);
            object op = FindMethod(session.GetType(), "TryChangePlaybackPositionAsync").Invoke(session, new object[] { ticks });
            Await(op, typeof(bool));
        }
        catch (Exception ex)
        {
            Exception e = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
            LastError = "seek: " + e.GetType().Name + ": " + e.Message;
        }
    }

    // returns "Artist — Title" (or just the title) while something is playing, otherwise ""
    public static string Read()
    {
        PlayState = 0;
        ProgDuration = 0;
        ProgPos = 0;
        try
        {
            if (mgr == null)
            {
                mgrType = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager" + Ns);
                if (mgrType == null) { LastError = "media session API not found (needs Windows 10 1809 or newer)"; return ""; }
                object op = FindMethod(mgrType, "RequestAsync").Invoke(null, null);
                mgr = Await(op, mgrType);
            }
            object session = FindMethod(mgrType, "GetCurrentSession").Invoke(mgr, null);
            if (session == null) { LastError = ""; return ""; }
            Type st = session.GetType();
            try { SourceApp = (GetProp(session, "SourceAppUserModelId") as string) ?? ""; } catch { }

            object info = FindMethod(st, "GetPlaybackInfo").Invoke(session, null);
            if (info == null) return "";
            int status = Convert.ToInt32(GetProp(info, "PlaybackStatus"));
            if (status != 4 && status != 5) { LastError = ""; return ""; } // 4 = Playing, 5 = Paused
            PlayState = status == 4 ? 2 : 1;

            try // track length and position (optional, not every player reports them)
            {
                object tl = FindMethod(st, "GetTimelineProperties").Invoke(session, null);
                if (tl != null)
                {
                    TimeSpan start = (TimeSpan)GetProp(tl, "StartTime");
                    TimeSpan end = (TimeSpan)GetProp(tl, "EndTime");
                    TimeSpan pos = (TimeSpan)GetProp(tl, "Position");
                    DateTimeOffset upd = (DateTimeOffset)GetProp(tl, "LastUpdatedTime");
                    double dur = (end - start).TotalSeconds;
                    double p = (pos - start).TotalSeconds;
                    double dt = (DateTimeOffset.Now - upd).TotalSeconds;
                    if (status == 4 && dt >= 0 && dt < 600) p += dt; // the position was stamped a moment ago, add the time since then
                    if (dur > 1) { ProgDuration = dur; ProgStart = start.TotalSeconds; ProgPos = Math.Max(0, Math.Min(dur, p)); }
                }
            }
            catch { ProgDuration = 0; ProgPos = 0; }

            Type propsType = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties" + Ns);
            object pop = FindMethod(st, "TryGetMediaPropertiesAsync").Invoke(session, null);
            object props = Await(pop, propsType);
            if (props == null) return "";

            string title = (GetProp(props, "Title") as string) ?? "";
            string artist = (GetProp(props, "Artist") as string) ?? "";
            title = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
            artist = artist.Replace('\r', ' ').Replace('\n', ' ').Trim();
            try { UpdateCover(props, artist + "|" + title); } catch { }
            LastError = "";
            if (title.Length == 0) return artist;
            return artist.Length > 0 ? artist + " \u2014 " + title : title;
        }
        catch (Exception ex)
        {
            Exception e = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
            LastError = e.GetType().Name + ": " + e.Message;
            mgr = null;
            PlayState = 0;
            return "";
        }
    }
}

static class Dpi
{
    public static float K = 1f; // system DPI / 96

    public static void Init()
    {
        try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) K = g.DpiX / 96f; }
        catch { }
        if (K < 1f) K = 1f;
    }
}

static class AppInfo
{
    public const string Name = "BtBattery";
    public const bool BatteryFirst = true;   // device name + charge above the player
    public const int DefaultTheme = 3;       // custom colours
    public const double RailT = 0.14;
    public static readonly Color DefBg = Color.FromArgb(30, 30, 29);
    public static readonly Color DefText = Color.White;
    public static readonly Color DefAccent = Color.FromArgb(235, 235, 235);
    public const int DefaultLang = 0;        // settings language: 0 English, 1 Russian
    public const int DefaultTransparentBg = 1; // background fully transparent: only text, icons and controls are visible
}

// settings window / menu language
static class Lang
{
    public static bool Ru = Cfg.Get("Lang", AppInfo.DefaultLang) == 1;
    public static string T(string en, string ru) { return Ru ? ru : en; }
}

// small registry-backed settings store (HKCU\Software\BarDeck)
static class Cfg
{
    const string Key = @"Software\" + AppInfo.Name;

    public static string GetText(string name)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
            return k == null ? "" : k.GetValue(name) as string ?? "";
    }

    public static void SetText(string name, string value)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(name, value);
    }

    public static int Get(string name, int def)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k != null) { object v = k.GetValue(name); if (v is int) return (int)v; }
            }
        }
        catch { }
        return def;
    }

    public static void Set(string name, int val)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                k.SetValue(name, val, RegistryValueKind.DWord);
        }
        catch { }
    }

    public static void Delete(string name)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key, true))
            {
                if (k != null) k.DeleteValue(name, false);
            }
        }
        catch { }
    }
}

sealed class DevicePrefs
{
    public string Id, Name, Label;
    public int Low; // zero inherits the global threshold
    public bool Alerts = true, Connections = true, Pinned;
    public bool HasBattery;
    public override string ToString() { return Label; }

    public static readonly Dictionary<string, DevicePrefs> All = new Dictionary<string, DevicePrefs>();
    const string Root = @"Software\" + AppInfo.Name + @"\Devices";

    public static void Load()
    {
        using (RegistryKey root = Registry.CurrentUser.OpenSubKey(Root))
        {
            if (root == null) return;
            foreach (string key in root.GetSubKeyNames())
            using (RegistryKey k = root.OpenSubKey(key))
            {
                if (k == null) continue;
                string id = k.GetValue("Id") as string;
                if (string.IsNullOrEmpty(id)) continue;
                DevicePrefs p = new DevicePrefs(); p.Id = id; p.Name = k.GetValue("Name", "BT") as string ?? "BT";
                p.Low = CfgNumber(k, "Low", 0); p.Alerts = CfgNumber(k, "Alerts", 1) != 0;
                p.Connections = CfgNumber(k, "Connections", 1) != 0; p.Pinned = CfgNumber(k, "Pinned", 0) != 0;
                p.HasBattery = CfgNumber(k, "Battery", 0) != 0; All[id] = p;
            }
        }
        UpdateLabels();
    }

    static int CfgNumber(RegistryKey k, string name, int def)
    {
        object value = k.GetValue(name); return value is int ? (int)value : def;
    }

    public void Save()
    {
        string key;
        // A PnP instance path can exceed the maximum registry key length when encoded.
        using (var sha = System.Security.Cryptography.SHA256.Create())
            key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Id))).Replace("-", "");
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Root + @"\" + key))
        {
            k.SetValue("Id", Id); k.SetValue("Name", Name); k.SetValue("Low", Low);
            k.SetValue("Alerts", Alerts ? 1 : 0); k.SetValue("Connections", Connections ? 1 : 0);
            k.SetValue("Pinned", Pinned ? 1 : 0); k.SetValue("Battery", HasBattery ? 1 : 0);
        }
    }

    public int Threshold(int global) { return Low >= 5 && Low <= 50 ? Low : global; }

    public static bool Remember(List<BtDevice> devices)
    {
        bool changed = false;
        foreach (BtDevice d in devices)
        {
            DevicePrefs p;
            if (!All.TryGetValue(d.Id, out p)) { All[d.Id] = p = new DevicePrefs(); p.Id = d.Id; }
            if (p.Name == d.Name && (d.Percent < 0 || p.HasBattery)) continue;
            p.Name = d.Name; p.HasBattery |= d.Percent >= 0; p.Save(); changed = true;
        }
        if (changed) UpdateLabels();
        return changed;
    }

    static void UpdateLabels()
    {
        var groups = new Dictionary<string, List<DevicePrefs>>(StringComparer.OrdinalIgnoreCase);
        foreach (DevicePrefs p in All.Values)
        {
            List<DevicePrefs> group;
            if (!groups.TryGetValue(p.Name, out group)) groups[p.Name] = group = new List<DevicePrefs>();
            group.Add(p);
        }
        foreach (List<DevicePrefs> group in groups.Values)
        {
            foreach (DevicePrefs p in group)
            {
                p.Label = p.Name;
                if (group.Count <= 1) continue;
                int length = 4;
                while (length < p.Id.Length && group.Exists(delegate(DevicePrefs other) {
                    return other != p && other.Id.EndsWith(p.Id.Substring(p.Id.Length - length), StringComparison.OrdinalIgnoreCase);
                })) length++;
                p.Label += " [" + p.Id.Substring(Math.Max(0, p.Id.Length - length)) + "]";
            }
        }
    }
}

sealed class DeviceDialog : Form
{
    readonly ComboBox picker = new ComboBox();
    readonly CheckBox inherit = new CheckBox(), alerts = new CheckBox(), connections = new CheckBox(), pin = new CheckBox();
    readonly NumericUpDown low = new NumericUpDown();
    readonly App app;
    bool loading;
    public DeviceDialog(App owner)
    {
        app = owner; Text = Lang.T("Bluetooth devices", "Устройства Bluetooth");
        FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false; Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(398, 249);
        picker.DropDownStyle = ComboBoxStyle.DropDownList; picker.SetBounds(14, 12, 370, 26);
        picker.DropDownWidth = 460; Controls.Add(picker);
        Check(inherit, Lang.T("Use the global battery threshold", "Использовать общий порог заряда"), 48);
        low.Minimum = 5; low.Maximum = 50; low.SetBounds(26, 76, 54, 24); Controls.Add(low);
        Label unit = new Label(); unit.AutoSize = true; unit.Text = "%"; unit.Location = new Point(84, 79); Controls.Add(unit);
        Check(alerts, Lang.T("Low battery notifications", "Уведомлять о низком заряде"), 105);
        Check(connections, Lang.T("Connection notifications", "Уведомлять о подключении и отключении"), 134);
        Check(pin, Lang.T("Pin first on the overlay", "Закрепить в начале плашки"), 163);
        Button close = new Button(); close.Text = Lang.T("Close", "Закрыть"); close.DialogResult = DialogResult.OK;
        close.SetBounds(294, 207, 90, 28); Controls.Add(close); AcceptButton = close; CancelButton = close;
        picker.SelectedIndexChanged += delegate { ShowValues(); };
        inherit.CheckedChanged += delegate { SaveValues(); };
        alerts.CheckedChanged += delegate { SaveValues(); }; connections.CheckedChanged += delegate { SaveValues(); };
        pin.CheckedChanged += delegate { SaveValues(); }; low.ValueChanged += delegate { SaveValues(); };
        RefreshDevices();
    }

    void Check(CheckBox control, string text, int y)
    {
        control.Text = text; control.SetBounds(14, y, 365, 25); Controls.Add(control);
    }

    public void RefreshDevices()
    {
        DevicePrefs current = picker.SelectedItem as DevicePrefs;
        List<DevicePrefs> entries = new List<DevicePrefs>(DevicePrefs.All.Values);
        entries.Sort(delegate(DevicePrefs a, DevicePrefs b) { return String.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase); });
        loading = true; picker.BeginUpdate(); picker.Items.Clear();
        foreach (DevicePrefs p in entries) picker.Items.Add(p);
        if (entries.Count == 0) picker.Items.Add(Lang.T("No Bluetooth devices found yet", "Устройства Bluetooth ещё не обнаружены"));
        picker.SelectedIndex = current != null && entries.Contains(current) ? entries.IndexOf(current) : 0;
        picker.EndUpdate(); loading = false; ShowValues();
    }

    void ShowValues()
    {
        if (loading) return;
        loading = true;
        DevicePrefs p = picker.SelectedItem as DevicePrefs;
        bool bat = p != null && p.HasBattery;
        inherit.Enabled = alerts.Enabled = pin.Enabled = bat;
        connections.Enabled = p != null;
        inherit.Checked = p == null || p.Low == 0;
        low.Value = Math.Max(5, Math.Min(50, p == null ? app.OV.LowPct : p.Threshold(app.OV.LowPct)));
        low.Enabled = bat && !inherit.Checked;
        alerts.Checked = p != null && p.Alerts; connections.Checked = p != null && p.Connections; pin.Checked = p != null && p.Pinned;
        loading = false;
    }

    void SaveValues()
    {
        DevicePrefs p = picker.SelectedItem as DevicePrefs;
        if (loading || p == null) return;
        p.Low = inherit.Checked ? 0 : (int)low.Value;
        p.Alerts = alerts.Checked; p.Connections = connections.Checked; p.Pinned = pin.Checked;
        p.Save(); ShowValues(); app.RefreshBatteries();
    }
}

class Overlay : Form
{
    static readonly string Ff = PickFont();

    // Windows 11 uses Segoe UI Variable; fall back to Segoe UI on older systems
    static string PickFont()
    {
        try
        {
            foreach (FontFamily f in FontFamily.Families)
                if (f.Name == "Segoe UI Variable Text") return f.Name;
        }
        catch { }
        return "Segoe UI";
    }

    static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t),
                              (int)Math.Round(a.G + (b.G - a.G) * t),
                              (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    static bool IsDark(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 128; }

    List<BtDevice> items = new List<BtDevice>();
    bool batteriesOnly = Cfg.Get("BatteriesOnly", 0) != 0;
    bool batteryStale;
    readonly ToolTip batteryTip = new ToolTip();
    public bool BatteriesOnly
    {
        get { return batteriesOnly; }
        set
        {
            batteriesOnly = value; Cfg.Set("BatteriesOnly", value ? 1 : 0);
            viz.Enabled = !value; Relayout(); UpdateMarquee(); Invalidate();
        }
    }
    // sizes are in logical pixels (96 dpi); everything is drawn through a scale transform, so it stays sharp at 125%/150%
    Font fontName = new Font(Ff, 8.7f, GraphicsUnit.Pixel);
    Font fontPct = new Font(Ff, 13.3f, FontStyle.Bold, GraphicsUnit.Pixel);
    Font fontNp = new Font(Ff, 9.3f, GraphicsUnit.Pixel);
    Font fontSys = new Font(Ff, 12f, FontStyle.Bold, GraphicsUnit.Pixel);

    // system monitor block (CPU / GPU / RAM): small icon on the left, values in a column to its right
    const int SROWH = 14, SICON = 13, SICONX = 3, SVALX = SICONX + SICON + 1;
    const int SGAPI = 4, SGAPV = 6, SGAPG = 16;
    class SItem { public int Type; public Rectangle R; }            // Type: 0 load, 1 temperature, 2 frequency
    class SCell { public int Kind; public Rectangle Icon; public List<SItem> Items = new List<SItem>(); } // Kind: 0 CPU, 1 GPU, 2 RAM
    List<SCell> sCells = new List<SCell>();
    List<int> sSepsV = new List<int>();   // horizontal divider lines (y) of the block in the vertical layout
    Rectangle rSys = Rectangle.Empty;
    float[] sValW = new float[] { 0, 0, 0 };
    Snap snap = new Snap();
    string sysSig = "";
    bool showSys = true, showTemp = true, showFreq = true, showGpu = true, showRam = true;
    int warnTemp = 85;

    // vertical layout (taskbar on the side)
    const int W = 58, ROW = 34, SLH = 16, NPH = 16, PRH = 6, CTH = 18, VIZH = 16, VB = 10, MUTEW = 14, COVH = 44, COVS = 40;
    // horizontal layout (taskbar at the bottom; Windows 11 taskbar is 48 px high)
    const int MW = 150, SW = 104, VW = 56, GAP = 10, CH = 44, CVS = 36;

    float K = Dpi.K;
    int hh = 48;                 // horizontal layout height (taskbar height)
    bool horizontal = false;
    int themeMode = 0;           // 0 auto (follow Windows), 1 dark, 2 light, 3 custom
    bool isLight = false;
    int slow = 0;

    // settings
    bool showViz = true;
    int lowPct = 15;
    Color customBg, customText, customAccent;

    Rectangle rStrip = Rectangle.Empty;
    Rectangle rProg = Rectangle.Empty;
    Rectangle rCtrl = Rectangle.Empty;
    Rectangle rVis = Rectangle.Empty;
    Rectangle rMute = Rectangle.Empty;
    Rectangle rSlider = Rectangle.Empty;
    Rectangle[] rItems = new Rectangle[0];
    int[] seps = new int[0];

    Color cBg, cText, cText2, cText3, cWarn, cCaution, cRail, cAccent, cMuted, cThumb, cThumbBorder, cHoverBg, cDiv, cDot;

    int playState = 0;  // 0 none, 1 paused, 2 playing
    int hover = -1;     // media button under the mouse
    bool hoverMute = false;
    bool draggingVol = false;
    bool locked = false;
    public event Action MediaClicked;
    public event Action RightClicked;
    string np = "";
    float npW = 0, npOff = 0;
    float[] nameW = new float[0];   // pixel width of every device name
    float nameOff = 0;
    bool nameOver = false;          // at least one device name is wider than the plank
    double progDur = 0, progPos = 0;
    Bitmap cover;            // album art (owned by the overlay)
    int coverVer = 0;
    bool showCover = true;
    Rectangle rCover = Rectangle.Empty;
    public event Action<double> SeekRequested;
    public event Action CoverDoubleClicked;
    bool coverDown = false;
    Point coverDownPt;
    DateTime lastCoverClick = DateTime.MinValue;
    Point lastCoverPt;
    DateTime progStamp = DateTime.UtcNow;
    Timer marquee = new Timer();
    int vol = -1;
    bool muted = false;
    bool suppressed = false;

    // equalizer strip
    float[] bars = new float[VB];
    float runMax = 0.05f;
    int idleTicks = 0;
    Timer viz = new Timer();

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;

        customBg = Color.FromArgb(Cfg.Get("CBg", AppInfo.DefBg.ToArgb()));
        customText = Color.FromArgb(Cfg.Get("CText", AppInfo.DefText.ToArgb()));
        customAccent = Color.FromArgb(Cfg.Get("CAccent", AppInfo.DefAccent.ToArgb()));
        showViz = Cfg.Get("Viz", 1) != 0;
        showCover = Cfg.Get("Cover", 1) != 0;
        lowPct = Cfg.Get("LowPct", 15);
        showSys = Cfg.Get("SysShow", 1) != 0;
        showTemp = Cfg.Get("SysTemp", 1) != 0;
        showFreq = Cfg.Get("SysFreq", 1) != 0;
        showGpu = Cfg.Get("SysGpu", 1) != 0;
        showRam = Cfg.Get("SysRam", 1) != 0;
        warnTemp = Cfg.Get("WarnTemp", 85);
        Opacity = Math.Max(30, Math.Min(100, Cfg.Get("Opacity", 100))) / 100.0;
        transBg = Cfg.Get("TransparentBg", AppInfo.DefaultTransparentBg) != 0;
        ApplyTheme(Cfg.Get("Theme", AppInfo.DefaultTheme));

        SetLogicalSize(W, SLH + VIZH);
        marquee.Interval = 40;
        marquee.Tick += delegate { MarqueeStep(); };
        viz.Interval = 40;
        viz.Tick += delegate { VizStep(); };
        viz.Enabled = !batteriesOnly;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x08000000 | 0x8; // TOOLWINDOW | NOACTIVATE | TOPMOST
            return cp;
        }
    }

    // Windows 11: rounded corners and no system border (ignored on Windows 10)
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int round = 2; // DWMWCP_ROUND
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
            int none = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
            Native.DwmSetWindowAttribute(Handle, 34, ref none, 4);
        }
        catch { }
    }

    // ------------------------------------------------------------------ DPI helpers
    int Px(int v) { return (int)Math.Round(v * K); }
    Point L(Point p) { return new Point((int)(p.X / K), (int)(p.Y / K)); }

    void InvL(Rectangle r)
    {
        if (r.IsEmpty) return;
        Invalidate(new Rectangle((int)Math.Floor(r.X * K) - 1, (int)Math.Floor(r.Y * K) - 1,
                                 (int)Math.Ceiling(r.Width * K) + 3, (int)Math.Ceiling(r.Height * K) + 3));
    }

    void SetLogicalSize(int w, int h)
    {
        Size = new Size(Px(w), Px(h));
    }

    // ------------------------------------------------------------------ settings exposed to the settings window
    public bool Locked
    {
        get { return locked; }
        set { locked = value; Cursor = value ? Cursors.Default : Cursors.SizeAll; }
    }

    public int ThemeMode { get { return themeMode; } }
    public Color CustomBg { get { return customBg; } }
    public Color CustomText { get { return customText; } }
    public Color CustomAccent { get { return customAccent; } }

    public int LowPct
    {
        get { return lowPct; }
        set { lowPct = value; Cfg.Set("LowPct", value); Invalidate(); }
    }

    public bool ShowViz
    {
        get { return showViz; }
        set { showViz = value; Cfg.Set("Viz", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowCover
    {
        get { return showCover; }
        set { showCover = value; Cfg.Set("Cover", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowSys
    {
        get { return showSys; }
        set { showSys = value; Cfg.Set("SysShow", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowTemp
    {
        get { return showTemp; }
        set { showTemp = value; Cfg.Set("SysTemp", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowFreq
    {
        get { return showFreq; }
        set { showFreq = value; Cfg.Set("SysFreq", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowGpu
    {
        get { return showGpu; }
        set { showGpu = value; Cfg.Set("SysGpu", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    public bool ShowRam
    {
        get { return showRam; }
        set { showRam = value; Cfg.Set("SysRam", value ? 1 : 0); Relayout(); Invalidate(); }
    }

    // whole plank transparency, 30..100 % (100 = solid)
    public int OpacityPct
    {
        get { return (int)Math.Round(Opacity * 100); }
        set
        {
            int v = Math.Max(30, Math.Min(100, value));
            Cfg.Set("Opacity", v);
            Opacity = v / 100.0;
        }
    }

    public int WarnTemp
    {
        get { return warnTemp; }
        set { warnTemp = value; Cfg.Set("WarnTemp", value); InvL(rSys); }
    }

    public void SetCustomColors(Color bg, Color text, Color accent)
    {
        customBg = bg; customText = text; customAccent = accent;
        Cfg.Set("CBg", bg.ToArgb());
        Cfg.Set("CText", text.ToArgb());
        Cfg.Set("CAccent", accent.ToArgb());
        if (themeMode == 3) ApplyTheme(3);
    }

    public void ResetCustomColors()
    {
        SetCustomColors(AppInfo.DefBg, AppInfo.DefText, AppInfo.DefAccent);
    }

    // ------------------------------------------------------------------ theme
    static bool SystemUsesLight()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (k != null)
                {
                    object v = k.GetValue("SystemUsesLightTheme");
                    if (v is int) return (int)v != 0;
                }
            }
        }
        catch { }
        return false;
    }

    // the user's Windows accent colour: Windows 11 uses "light 2" in dark mode and "dark 1" in light mode
    static Color ReadAccent(bool light)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
            {
                if (k != null)
                {
                    byte[] pal = k.GetValue("AccentPalette") as byte[];
                    if (pal != null && pal.Length >= 32)
                    {
                        int i = light ? 4 : 1;
                        return Color.FromArgb(pal[i * 4], pal[i * 4 + 1], pal[i * 4 + 2]);
                    }
                }
            }
        }
        catch { }
        return light ? Color.FromArgb(0, 95, 184) : Color.FromArgb(76, 194, 255);
    }

    public void ApplyTheme(int mode)
    {
        themeMode = mode;
        if (mode == 3)
        {
            // custom: everything else is derived from background, text and accent colour
            Color bg = customBg, tx = customText;
            bool dark = IsDark(bg);
            isLight = !dark;
            cAccent = customAccent;
            cBg = bg;
            cText = tx;
            cText2 = Mix(bg, tx, 0.62);
            cText3 = Mix(bg, tx, 0.42);
            cRail = Mix(bg, tx, AppInfo.RailT);
            cMuted = Mix(bg, tx, 0.36);
            cThumb = Mix(bg, tx, 0.16);
            cThumbBorder = Mix(bg, tx, 0.24);
            cHoverBg = Mix(bg, tx, 0.11);
            cDiv = Mix(bg, tx, 0.09);
            cDot = Mix(bg, tx, 0.16);
            if (dark)
            {
                cWarn = Color.FromArgb(255, 90, 90);
                cCaution = Color.FromArgb(255, 200, 80);
            }
            else
            {
                cWarn = Color.FromArgb(196, 43, 28);
                cCaution = Color.FromArgb(157, 93, 0);
            }
        }
        else
        {
            isLight = mode == 2 || (mode == 0 && SystemUsesLight());
            cAccent = ReadAccent(isLight);
            if (isLight)
            {
                cBg = Color.FromArgb(243, 243, 243);
                cText = Color.FromArgb(26, 26, 26);
                cText2 = Color.FromArgb(96, 96, 96);
                cText3 = Color.FromArgb(134, 134, 134);
                cWarn = Color.FromArgb(196, 43, 28);
                cCaution = Color.FromArgb(157, 93, 0);
                cRail = Color.FromArgb(134, 134, 134);
                cMuted = Color.FromArgb(150, 150, 150);
                cThumb = Color.FromArgb(255, 255, 255);
                cThumbBorder = Color.FromArgb(222, 222, 222);
                cHoverBg = Color.FromArgb(228, 228, 228);
                cDiv = Color.FromArgb(226, 226, 226);
                cDot = Color.FromArgb(204, 204, 204);
            }
            else
            {
                cBg = Color.FromArgb(32, 32, 32);
                cText = Color.FromArgb(255, 255, 255);
                cText2 = Color.FromArgb(197, 197, 197);
                cText3 = Color.FromArgb(157, 157, 157);
                cWarn = Color.FromArgb(255, 153, 164);
                cCaution = Color.FromArgb(252, 225, 0);
                cRail = Color.FromArgb(140, 140, 140);
                cMuted = Color.FromArgb(110, 110, 110);
                cThumb = Color.FromArgb(69, 69, 69);
                cThumbBorder = Color.FromArgb(85, 85, 85);
                cHoverBg = Color.FromArgb(56, 56, 56);
                cDiv = Color.FromArgb(52, 52, 52);
                cDot = Color.FromArgb(66, 66, 66);
            }
        }
        ApplyBackground();
        Invalidate();
    }

    // transparent background: the window is filled with a key colour that Windows does not draw.
    // The key differs from the theme background by one step, so anti-aliased text edges blend
    // with a colour close to the taskbar instead of leaving a visible halo.
    bool transBg = false;

    void ApplyBackground()
    {
        if (transBg)
        {
            Color key = Color.FromArgb(cBg.R, cBg.G, cBg.B < 255 ? cBg.B + 1 : cBg.B - 1);
            BackColor = key;
            TransparencyKey = key;
        }
        else
        {
            TransparencyKey = Color.Empty;
            BackColor = cBg;
        }
    }

    public bool TransparentBg
    {
        get { return transBg; }
        set { transBg = value; Cfg.Set("TransparentBg", value ? 1 : 0); ApplyBackground(); Invalidate(); }
    }

    // ------------------------------------------------------------------ layout
    static bool TaskbarOnSide()
    {
        Screen sc = Screen.PrimaryScreen;
        Rectangle b = sc.Bounds, wa = sc.WorkingArea;
        return wa.Width < b.Width && wa.Height >= b.Height - 2; // taskbar docked left or right
    }

    // height of a bottom taskbar in logical pixels (48 by default on Windows 11)
    int DetectTaskbarHeight()
    {
        Screen sc = Screen.PrimaryScreen;
        Rectangle b = sc.Bounds, wa = sc.WorkingArea;
        int h = b.Bottom - wa.Bottom;
        if (wa.Width == b.Width && h >= 30 && h <= 140)
            return Math.Max(36, Math.Min(64, (int)Math.Round(h / K)));
        return 48;
    }

    public void SetLayout(int mode)
    {
        horizontal = mode == 2 || (mode == 0 && !TaskbarOnSide());
        hh = DetectTaskbarHeight();
        Relayout();
        LoadPosition();
        UpdateMarquee();
        Invalidate();
    }

    bool HasProg { get { return progDur > 0 && playState > 0; } }

    int PlaceMediaV(int y)
    {
        if (playState <= 0) { rStrip = Rectangle.Empty; rProg = Rectangle.Empty; rCtrl = Rectangle.Empty; return y; }
        rStrip = new Rectangle(0, y, W, NPH);
        y += NPH;
        if (HasProg) { rProg = new Rectangle(0, y, W, PRH); y += PRH; } else rProg = Rectangle.Empty;
        rCtrl = new Rectangle(0, y, W, CTH);
        return y + CTH;
    }

    int PlaceItemsV(int y)
    {
        rItems = new Rectangle[items.Count];
        for (int i = 0; i < items.Count; i++) rItems[i] = new Rectangle(0, y + 1 + i * ROW, W, ROW);
        return y + items.Count * ROW + (items.Count > 0 ? 2 : 0);
    }

    int PlaceMediaH(int x, int oy, List<int> sp)
    {
        if (playState <= 0) { rStrip = Rectangle.Empty; rProg = Rectangle.Empty; rCtrl = Rectangle.Empty; return x; }
        int yy = oy + 2;
        rStrip = new Rectangle(x, yy, MW, NPH);
        yy += NPH;
        if (HasProg) { rProg = new Rectangle(x, yy, MW, PRH); yy += PRH; } else { rProg = Rectangle.Empty; yy += 2; }
        rCtrl = new Rectangle(x + (MW - 90) / 2, yy, 90, CTH);
        x += MW;
        sp.Add(x + GAP / 2);
        return x + GAP;
    }

    int PlaceItemsH(int x, int oy, List<int> sp)
    {
        rItems = new Rectangle[items.Count];
        if (items.Count == 0) return x;
        for (int i = 0; i < items.Count; i++)
        {
            rItems[i] = new Rectangle(x, oy + 5, W, ROW);
            x += W + (i < items.Count - 1 ? 4 : 0);
        }
        sp.Add(x + GAP / 2);
        return x + GAP;
    }

    bool HasCover { get { return showCover && cover != null && playState > 0; } }

    int PlaceCoverV(int y)
    {
        if (!HasCover) { rCover = Rectangle.Empty; return y; }
        rCover = new Rectangle(0, y, W, COVH);
        return y + COVH;
    }

    int PlaceCoverH(int x)
    {
        if (!HasCover) { rCover = Rectangle.Empty; return x; }
        rCover = new Rectangle(x, 0, CVS, hh);
        return x + CVS + 6;
    }

    // ------------------------------------------------------------------ system monitor block
    string SysSignature()
    {
        return (showSys ? "S" : "s") + (showGpu && snap.HasGpu ? "G" : "g") + (showRam ? "R" : "r") + (showTemp ? "T" : "t") +
               (showFreq ? "F" : "f") + (showTemp && !double.IsNaN(snap.GpuTemp) ? "X" : "x");
    }

    SCell MakeSysCell(int kind)
    {
        SCell c = new SCell();
        c.Kind = kind;
        SItem load = new SItem(); load.Type = 0; c.Items.Add(load);
        if (kind == 0)
        {
            if (showTemp) { SItem t = new SItem(); t.Type = 1; c.Items.Add(t); }
            if (showFreq) { SItem f = new SItem(); f.Type = 2; c.Items.Add(f); }
        }
        else if (kind == 1 && showTemp && !double.IsNaN(snap.GpuTemp)) { SItem t = new SItem(); t.Type = 1; c.Items.Add(t); }
        return c;
    }

    void BuildSysCells()
    {
        sysSig = SysSignature();
        sCells = new List<SCell>();
        sSepsV = new List<int>();
        if (!showSys) return;
        sCells.Add(MakeSysCell(0));
        if (showGpu && snap.HasGpu) sCells.Add(MakeSysCell(1));
        if (showRam) sCells.Add(MakeSysCell(2));
    }

    int PlaceSysV(int y)
    {
        BuildSysCells();
        if (sCells.Count == 0) { rSys = Rectangle.Empty; return y; }
        int top = y;
        y += 3;
        for (int c = 0; c < sCells.Count; c++)
        {
            SCell cell = sCells[c];
            int rowsH = cell.Items.Count * SROWH;
            int h = Math.Max(rowsH, SICON);
            cell.Icon = new Rectangle(SICONX, y + (h - SICON) / 2, SICON, SICON);
            int ry = y + (h - rowsH) / 2;
            foreach (SItem it in cell.Items) { it.R = new Rectangle(SVALX, ry, W - SVALX - 1, SROWH); ry += SROWH; }
            y += h;
            if (c < sCells.Count - 1) { y += 3; sSepsV.Add(y); y += 4; }
        }
        y += 3;
        sSepsV.Add(y); // divider between the system block and the Bluetooth / player part
        y += 2;
        rSys = new Rectangle(0, top, W, y - top);
        return y;
    }

    int PlaceSysH(int x, List<int> sp)
    {
        BuildSysCells();
        if (sCells.Count == 0) { rSys = Rectangle.Empty; return x; }
        if (sValW[0] <= 0)
        {
            string[] samples = new string[] { "100%", "100°", "5.8GHz" };
            using (Graphics g = CreateGraphics())
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                for (int i = 0; i < 3; i++) sValW[i] = g.MeasureString(samples[i], fontSys, 10000, sf).Width + 4f;
        }
        int x0 = x;
        x += 6;
        for (int c = 0; c < sCells.Count; c++)
        {
            SCell cell = sCells[c];
            cell.Icon = new Rectangle(x, (hh - SICON) / 2, SICON, SICON);
            x += SICON + SGAPI;
            for (int i = 0; i < cell.Items.Count; i++)
            {
                SItem it = cell.Items[i];
                int w = (int)Math.Ceiling(sValW[it.Type]);
                it.R = new Rectangle(x, 0, w, hh);
                x += w + (i < cell.Items.Count - 1 ? SGAPV : 0);
            }
            if (c < sCells.Count - 1) { x += SGAPG / 2; sp.Add(x); x += SGAPG / 2; }
        }
        x += 4;
        rSys = new Rectangle(x0, 0, x - x0, hh);
        sp.Add(x + GAP / 2);
        return x + GAP;
    }

    public void SetSys(Snap s)
    {
        snap = s;
        if (SysSignature() != sysSig) { Relayout(); Invalidate(); }
        else InvL(rSys);
    }

    double SysVal(int kind, int type)
    {
        if (kind == 0) return type == 0 ? snap.CpuLoad : (type == 1 ? snap.CpuTemp : snap.CpuGhz);
        if (kind == 1) return type == 0 ? snap.GpuLoad : snap.GpuTemp;
        return snap.Ram;
    }

    string SysText(int kind, int type)
    {
        double v = SysVal(kind, type);
        if (double.IsNaN(v)) return "--";
        if (type == 1) return Math.Round(v).ToString("0") + "°";
        if (type == 2) return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "GHz";
        return Math.Round(v).ToString("0") + "%";
    }

    Color SysColor(int kind, int type)
    {
        double v = SysVal(kind, type);
        if (double.IsNaN(v)) return cText3;
        if (type == 1) return v >= warnTemp ? cWarn : (v >= warnTemp - 10 ? cCaution : cText);
        return cText;
    }

    void DrawSys(Graphics g)
    {
        if (sCells.Count == 0) return;
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.None;
            sf.FormatFlags = StringFormatFlags.NoWrap;
            foreach (SCell c in sCells)
            {
                Glyphs.Draw(g, c.Kind, c.Icon.X, c.Icon.Y, SICON / 18f, cText2);
                foreach (SItem it in c.Items)
                    using (SolidBrush b = new SolidBrush(SysColor(c.Kind, it.Type)))
                        g.DrawString(SysText(c.Kind, it.Type), fontSys, b, new RectangleF(it.R.X, it.R.Y, it.R.Width, it.R.Height), sf);
            }
        }
        if (!horizontal)
        {
            g.SmoothingMode = SmoothingMode.None;
            using (Pen p = new Pen(cDiv))
                foreach (int sy in sSepsV) g.DrawLine(p, 6, sy, W - 6, sy);
        }
    }

    void Relayout()
    {
        if (batteriesOnly)
        {
            rCover = rStrip = rProg = rCtrl = rVis = rMute = rSlider = rSys = Rectangle.Empty;
            sCells.Clear(); sSepsV.Clear(); seps = new int[0];
            if (horizontal)
            {
                List<int> gaps = new List<int>();
                int width = PlaceItemsH(0, Math.Max(0, (hh - CH) / 2), gaps);
                SetLogicalSize(Math.Max(W, width - GAP), hh);
            }
            else SetLogicalSize(W, Math.Max(ROW, PlaceItemsV(0)));
            return;
        }
        bool bf = AppInfo.BatteryFirst;
        if (!horizontal)
        {
            int y = PlaceSysV(0);
            if (bf) { y = PlaceItemsV(y); y = PlaceCoverV(y); y = PlaceMediaV(y); }
            else { y = PlaceMediaV(y); y = PlaceCoverV(y); y = PlaceItemsV(y); }
            if (showViz) { rVis = new Rectangle(0, y, W, VIZH); y += VIZH; } else rVis = Rectangle.Empty;
            rMute = new Rectangle(0, y, MUTEW, SLH);
            rSlider = new Rectangle(MUTEW, y, W - MUTEW, SLH);
            y += SLH;
            seps = new int[0];
            SetLogicalSize(W, y);
        }
        else
        {
            int oy = Math.Max(0, (hh - CH) / 2); // centre the content in the taskbar height
            List<int> sp = new List<int>();
            int x = PlaceSysH(0, sp);
            if (bf) { x = PlaceItemsH(x, oy, sp); x = PlaceCoverH(x); x = PlaceMediaH(x, oy, sp); }
            else { x = PlaceMediaH(x, oy, sp); x = PlaceCoverH(x); x = PlaceItemsH(x, oy, sp); }
            if (showViz)
            {
                rVis = new Rectangle(x, 0, VW, hh);
                x += VW;
                sp.Add(x + GAP / 2);
                x += GAP;
            }
            else rVis = Rectangle.Empty;
            rMute = new Rectangle(x, 0, MUTEW + 6, hh);
            x += MUTEW + 6;
            rSlider = new Rectangle(x, 0, SW, hh);
            x += SW;
            seps = sp.ToArray();
            SetLogicalSize(x, hh);
        }
    }

    public void SetItems(List<BtDevice> list, bool stale, string status)
    {
        items = list; batteryStale = stale;
        batteryTip.SetToolTip(this, status);
        nameW = new float[items.Count];
        nameOver = false;
        if (items.Count > 0)
        {
            using (Graphics g = CreateGraphics())
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                for (int i = 0; i < items.Count; i++)
                {
                    nameW[i] = g.MeasureString(DevicePrefs.All[items[i].Id].Label, fontName, 10000, sf).Width;
                    if (nameW[i] > W - 6) nameOver = true;
                }
        }
        Relayout();
        UpdateMarquee();
        if (!Visible && !suppressed) Show();
        Invalidate();
    }

    // ------------------------------------------------------------------ now playing
    bool TrackScrolls { get { return !batteriesOnly && np.Length > 0 && playState == 2 && npW > rStrip.Width - 6; } }

    void UpdateMarquee()
    {
        if (TrackScrolls || nameOver) marquee.Start(); else marquee.Stop();
    }

    // text for the scrolling strip, player state (0 none, 1 paused, 2 playing), track length and position in seconds
    public void SetNowPlaying(string text, int state, double dur, double pos, Bitmap cov, int covVer)
    {
        if (text == null || state == 0) { text = ""; dur = 0; pos = 0; }
        bool hadProg = HasProg;
        bool hadCover = HasCover;
        if (covVer != coverVer)
        {
            Bitmap old = cover;
            cover = cov;
            coverVer = covVer;
            if (old != null && old != cov) old.Dispose();
        }
        progDur = dur;
        progPos = pos;
        progStamp = DateTime.UtcNow;
        bool textChanged = text != np;
        bool stateChanged = state != playState;
        np = text;
        playState = state;
        if (textChanged)
        {
            npOff = 0;
            if (np.Length > 0)
            {
                using (Graphics g = CreateGraphics())
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                    npW = g.MeasureString(np, fontNp, 10000, sf).Width;
            }
            else npW = 0;
        }
        if (textChanged || stateChanged || hadProg != HasProg || hadCover != HasCover)
        {
            Relayout();
            UpdateMarquee();
            Invalidate();
        }
        else InvL(rProg);
    }

    void MarqueeStep()
    {
        if (!Visible) return;
        if (TrackScrolls)
        {
            float loop = npW + 28;
            npOff += 1.2f;
            if (npOff >= loop) npOff -= loop;
            InvL(rStrip);
        }
        if (nameOver)
        {
            nameOff += 1.2f;
            if (nameOff > 1000000f) nameOff = 0f;
            for (int i = 0; i < rItems.Length && i < nameW.Length; i++)
                if (nameW[i] > W - 6) InvL(new Rectangle(rItems[i].X, rItems[i].Y, W, 14));
        }
    }

    void DrawNowPlaying(Graphics g)
    {
        if (np.Length == 0 || playState == 0 || rStrip.IsEmpty) return;
        g.SetClip(new Rectangle(rStrip.X + 2, rStrip.Y + 1, rStrip.Width - 4, rStrip.Height - 2));
        using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
        using (SolidBrush b = new SolidBrush(playState == 2 ? cText : cText3))
        {
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            float ty = rStrip.Y + 2;
            if (npW <= rStrip.Width - 6)
                g.DrawString(np, fontNp, b, rStrip.X + (rStrip.Width - npW) / 2f, ty, sf);
            else
            {
                float loop = npW + 28;
                float x = rStrip.X + 3 - npOff;
                g.DrawString(np, fontNp, b, x, ty, sf);
                g.DrawString(np, fontNp, b, x + loop, ty, sf);
            }
        }
        g.ResetClip();
    }

    // thin progress line under the track name; moves by itself between player updates
    double ProgFrac()
    {
        if (progDur <= 0) return 0;
        double p = progPos;
        if (playState == 2) p += (DateTime.UtcNow - progStamp).TotalSeconds;
        return Math.Max(0.0, Math.Min(1.0, p / progDur));
    }

    void DrawProgress(Graphics g)
    {
        if (!HasProg || rProg.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int th = 3;
        int x0 = rProg.X + 6, x1 = rProg.Right - 6;
        int y = rProg.Y + (rProg.Height - th) / 2;
        int w = x1 - x0;
        using (GraphicsPath rail = Pill(x0, y, w, th))
        using (SolidBrush rb = new SolidBrush(cDot))
            g.FillPath(rb, rail);
        int fw = (int)Math.Round(w * ProgFrac());
        if (fw >= 1)
            using (GraphicsPath fill = Pill(x0, y, Math.Max(th, fw), th))
            using (SolidBrush fb = new SolidBrush(playState == 2 ? cAccent : cMuted))
                g.FillPath(fb, fill);
    }

    // ------------------------------------------------------------------ fullscreen handling + periodic work
    // called every second: theme/accent follow, progress line, hides the overlay while a fullscreen app is active, keeps it on top
    public void Tick()
    {
        if (playState == 2 && HasProg) InvL(rProg);
        if (++slow >= 5)
        {
            slow = 0;
            if (themeMode != 3)
            {
                bool light = SystemUsesLight();
                Color acc = ReadAccent(themeMode == 2 || (themeMode == 0 && light));
                if ((themeMode == 0 && light != isLight) || acc != cAccent) ApplyTheme(themeMode);
            }
        }
        bool fs = IsFullscreenActive();
        if (fs && !suppressed) { suppressed = true; Hide(); }
        else if (!fs && suppressed) { suppressed = false; Show(); }
        KeepOnTop();
    }

    static bool IsFullscreenActive()
    {
        try
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return false;

            // the desktop, taskbar and other shell windows are never "fullscreen apps"
            StringBuilder cn = new StringBuilder(64);
            Native.GetClassName(h, cn, 64);
            string c = cn.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "SHELLDLL_DefView")
                return false;

            bool candidate = false;
            int st;
            // 2 = fullscreen app, 3 = fullscreen Direct3D game, 4 = presentation mode
            if (Native.SHQueryUserNotificationState(out st) == 0 && (st == 2 || st == 3 || st == 4)) candidate = true;

            if (!candidate)
            {
                Native.RECT r;
                if (Native.GetWindowRect(h, out r))
                {
                    Rectangle b = Screen.FromHandle(h).Bounds;
                    candidate = r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
                }
            }
            if (!candidate) return false;

            // anything owned by explorer.exe (desktop, shell UI) is not a fullscreen app
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            try
            {
                using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById((int)pid))
                    if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch { }
            return true;
        }
        catch { return false; }
    }

    public void KeepOnTop()
    {
        if (Visible)
            Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); // NOSIZE|NOMOVE|NOACTIVATE|SHOWWINDOW
    }

    // ------------------------------------------------------------------ painting
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.ScaleTransform(K, K);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        DrawSys(g);
        StringFormat sf = new StringFormat();
        sf.Alignment = StringAlignment.Center;
        sf.Trimming = StringTrimming.EllipsisCharacter;
        sf.FormatFlags = StringFormatFlags.NoWrap;
        for (int i = 0; i < items.Count && i < rItems.Length; i++)
        {
            Rectangle r = rItems[i];
            int p = items[i].Percent;
            int threshold = DevicePrefs.All[items[i].Id].Threshold(lowPct);
            Color c = batteryStale ? cText3 : (p <= threshold ? cWarn : (p <= threshold * 2 ? cCaution : cText));
            if (i < nameW.Length && nameW[i] > W - 6)
            {
                // long device name: scrolls in a loop, same as the track title
                float loopN = nameW[i] + 28;
                float xo = r.X + 3 - (nameOff % loopN);
                g.SetClip(new Rectangle(r.X + 2, r.Y, W - 4, 14));
                using (StringFormat sfl = new StringFormat(StringFormat.GenericTypographic))
                using (SolidBrush b1 = new SolidBrush(cText2))
                {
                    sfl.FormatFlags |= StringFormatFlags.NoWrap;
                    g.DrawString(DevicePrefs.All[items[i].Id].Label, fontName, b1, xo, r.Y, sfl);
                    g.DrawString(DevicePrefs.All[items[i].Id].Label, fontName, b1, xo + loopN, r.Y, sfl);
                }
                g.ResetClip();
            }
            else
                using (SolidBrush b1 = new SolidBrush(cText2))
                    g.DrawString(DevicePrefs.All[items[i].Id].Label, fontName, b1, new RectangleF(r.X, r.Y, W, 14), sf);
            using (SolidBrush b2 = new SolidBrush(c))
                g.DrawString((batteryStale ? "~" : "") + p + "%", fontPct, b2, new RectangleF(r.X, r.Y + 12, W, 20), sf);
        }
        if (batteriesOnly && items.Count == 0)
        {
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(cText3))
                g.DrawString(batteryStale ? "?" : "—", fontPct, b, new RectangleF(0, 0, W, horizontal ? hh : ROW), sf);
        }
        sf.Dispose();
        if (batteriesOnly) return;
        DrawNowPlaying(g);
        DrawCover(g);
        DrawProgress(g);
        DrawControls(g);
        DrawSeparators(g);
        DrawViz(g);
        DrawMute(g);
        DrawVolume(g);
    }

    // rounded album art
    void DrawCover(Graphics g)
    {
        if (!HasCover || rCover.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        int sz = horizontal ? CVS : COVS;
        int x = rCover.X + (rCover.Width - sz) / 2;
        int y = rCover.Y + (rCover.Height - sz) / 2;
        using (GraphicsPath p = RoundRect(x, y, sz, sz, 6))
        {
            g.SetClip(p);
            g.DrawImage(cover, new Rectangle(x, y, sz, sz));
            g.ResetClip();
            using (Pen bp = new Pen(cDiv, 1f)) g.DrawPath(bp, p);
        }
    }

    void DrawSeparators(Graphics g)
    {
        if (!horizontal) return;
        using (Pen p = new Pen(cDiv))
            foreach (int sx in seps) g.DrawLine(p, sx, 10, sx, hh - 10);
    }

    static GraphicsPath Pill(int x, int y, int w, int h)
    {
        GraphicsPath p = new GraphicsPath();
        int d = Math.Min(w, h);
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath RoundRect(int x, int y, int w, int h, int r)
    {
        GraphicsPath p = new GraphicsPath();
        int d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    int SliderLeft { get { return rSlider.X + 7; } }
    int SliderRight { get { return rSlider.Right - 7; } }

    void DrawVolume(Graphics g)
    {
        if (vol < 0 || rSlider.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cy = rSlider.Y + rSlider.Height / 2;
        int left = SliderLeft, right = SliderRight;
        int trackW = right - left;
        float frac = Math.Max(0f, Math.Min(1f, vol / 100f));
        int knobX = left + (int)(frac * trackW);
        Color fillC = muted ? cMuted : cAccent;
        // classic look: thicker rail, plain round knob
        int th = 6;
        int ty = cy - th / 2;
        using (GraphicsPath track = Pill(left - 3, ty, trackW + 6, th))
        using (SolidBrush tb = new SolidBrush(cRail))
            g.FillPath(tb, track);
        using (SolidBrush fb = new SolidBrush(fillC))
        {
            if (frac > 0.02f)
                using (GraphicsPath fill = Pill(left - 3, ty, Math.Max(th, knobX - left + 3), th))
                    g.FillPath(fb, fill);
            g.FillEllipse(fb, knobX - 5, cy - 5, 10, 10);
        }
    }

    // speaker icon left of the slider: click = mute / unmute
    void DrawMute(Graphics g)
    {
        if (vol < 0 || rMute.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cy = rMute.Y + rMute.Height / 2;
        int x = rMute.X + 5;
        if (hoverMute)
            using (GraphicsPath hp = RoundRect(rMute.X, cy - 8, Math.Min(rMute.Width, 20), 16, 4))
            using (SolidBrush hb = new SolidBrush(cHoverBg))
                g.FillPath(hb, hp);
        Color c = muted ? cText3 : cText;
        using (SolidBrush b = new SolidBrush(c))
            g.FillPolygon(b, new Point[] { new Point(x - 5, cy - 2), new Point(x - 2, cy - 2), new Point(x + 1, cy - 5),
                                           new Point(x + 1, cy + 5), new Point(x - 2, cy + 2), new Point(x - 5, cy + 2) });
        using (Pen p = new Pen(c, 1.3f))
        {
            if (muted)
            {
                g.DrawLine(p, x + 3, cy - 3, x + 8, cy + 2);
                g.DrawLine(p, x + 3, cy + 2, x + 8, cy - 3);
            }
            else
            {
                g.DrawArc(p, x - 3, cy - 3, 6, 6, -45, 90);
                g.DrawArc(p, x - 5, cy - 5, 10, 10, -45, 90);
            }
        }
    }

    // ------------------------------------------------------------------ equalizer strip
    // ~25 fps while there is sound, slows down to 5 fps when everything is silent
    void VizStep()
    {
        if (!Visible || suppressed || !showViz) return;
        float pk;
        if (!Volume.ReadPeak(out pk)) pk = 0f;

        float level = 0f;
        if (pk >= 0.003f)
        {
            runMax = Math.Max(pk, runMax * 0.995f);
            if (runMax < 0.05f) runMax = 0.05f;
            level = Math.Min(1f, pk / runMax); // auto gain: the loudest recent peak fills the whole strip
        }

        float nv = Math.Max(level, bars[VB - 1] * 0.8f); // quick attack, smooth release
        for (int i = 0; i < VB - 1; i++) bars[i] = bars[i + 1];
        bars[VB - 1] = nv < 0.01f ? 0f : nv;

        bool any = false;
        for (int i = 0; i < VB; i++) if (bars[i] > 0.01f) { any = true; break; }
        if (any) InvL(rVis);

        if (!any && pk < 0.003f)
        {
            idleTicks++;
            if (idleTicks > 25 && viz.Interval != 200) viz.Interval = 200;
        }
        else
        {
            idleTicks = 0;
            if (viz.Interval != 40) viz.Interval = 40;
        }
    }

    // thin rounded accent-coloured bars that move with the music; older bars are fainter
    void DrawViz(Graphics g)
    {
        if (!showViz || rVis.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int bw = 3, gap = 2;
        int total = VB * bw + (VB - 1) * gap;
        int x0 = rVis.X + (rVis.Width - total) / 2;
        int cy = rVis.Y + rVis.Height / 2;
        int maxH = Math.Min(rVis.Height, VIZH) - 4;
        for (int i = 0; i < VB; i++)
        {
            float v = bars[i];
            int h = 2 + (int)Math.Round(v * (maxH - 2));
            int x = x0 + i * (bw + gap);
            Color c = v > 0.01f ? Color.FromArgb(80 + i * 18, cAccent) : cDot;
            using (GraphicsPath p = Pill(x, cy - h / 2, bw, h))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }
    }

    // called ~3x per second; reads the system volume and repaints only when it changed
    public void UpdateVolume()
    {
        if (batteriesOnly || suppressed || draggingVol) return;
        int v; bool m;
        if (!Volume.Read(out v, out m)) { if (vol != -1) { vol = -1; Invalidate(); } return; }
        if (v != vol || m != muted) { vol = v; muted = m; InvL(rMute); InvL(rSlider); }
    }

    // ------------------------------------------------------------------ media buttons
    void DrawControls(Graphics g)
    {
        if (playState == 0 || rCtrl.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cy = rCtrl.Y + rCtrl.Height / 2;
        int cell = rCtrl.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            int cx = rCtrl.X + (int)((i + 0.5f) * rCtrl.Width / 3f);
            bool hv = hover == i;
            if (hv)
                using (GraphicsPath hp = RoundRect(cx - Math.Min(11, cell / 2 - 1), cy - 8, Math.Min(22, cell - 2), 16, 4))
                using (SolidBrush hb = new SolidBrush(cHoverBg))
                    g.FillPath(hb, hp);
            using (SolidBrush b = new SolidBrush(cText))
            {
                if (i == 0)
                {
                    g.FillRectangle(b, cx - 5, cy - 4, 2, 8);
                    g.FillPolygon(b, new Point[] { new Point(cx + 5, cy - 4), new Point(cx + 5, cy + 4), new Point(cx - 3, cy) });
                }
                else if (i == 2)
                {
                    g.FillPolygon(b, new Point[] { new Point(cx - 5, cy - 4), new Point(cx - 5, cy + 4), new Point(cx + 3, cy) });
                    g.FillRectangle(b, cx + 3, cy - 4, 2, 8);
                }
                else if (playState == 2) // playing -> show "pause"
                {
                    g.FillRectangle(b, cx - 4, cy - 4, 3, 8);
                    g.FillRectangle(b, cx + 1, cy - 4, 3, 8);
                }
                else // paused -> show "play"
                    g.FillPolygon(b, new Point[] { new Point(cx - 3, cy - 5), new Point(cx - 3, cy + 5), new Point(cx + 5, cy) });
            }
        }
    }

    // ------------------------------------------------------------------ mouse (coordinates converted to logical pixels)
    int HitButton(Point p)
    {
        if (playState == 0 || rCtrl.IsEmpty || !rCtrl.Contains(p)) return -1;
        int i = (p.X - rCtrl.X) * 3 / rCtrl.Width;
        return (i < 0 || i > 2) ? -1 : i;
    }

    Rectangle CoverArt()
    {
        int sz = horizontal ? CVS : COVS;
        return new Rectangle(rCover.X + (rCover.Width - sz) / 2, rCover.Y + (rCover.Height - sz) / 2, sz, sz);
    }

    bool IsCover(Point p)
    {
        return HasCover && !rCover.IsEmpty && CoverArt().Contains(p);
    }

    bool IsProg(Point p)
    {
        if (!HasProg || rProg.IsEmpty) return false;
        Rectangle r = rProg;
        r.Inflate(0, 4);
        return r.Contains(p);
    }

    bool IsMute(Point p)
    {
        return vol >= 0 && !rMute.IsEmpty && rMute.Contains(p);
    }

    bool IsSlider(Point p)
    {
        if (vol < 0 || rSlider.IsEmpty) return false;
        Rectangle r = rSlider;
        r.Inflate(0, 2);
        return r.Contains(p);
    }

    // sends the same keys as the keyboard's media buttons: 0 = previous, 1 = play/pause, 2 = next
    static void SendMediaKey(int button)
    {
        byte vk = (byte)(button == 0 ? 0xB1 : (button == 1 ? 0xB3 : 0xB0));
        Native.keybd_event(vk, 0, 0x1, UIntPtr.Zero);        // key down (extended key)
        Native.keybd_event(vk, 0, 0x1 | 0x2, UIntPtr.Zero);  // key up
    }

    // maps the mouse x position (logical) to 0..100 and applies it as the system volume
    void SetVolFromX(int x)
    {
        int left = SliderLeft, right = SliderRight;
        float f = (x - left) / (float)(right - left);
        f = Math.Max(0f, Math.Min(1f, f));
        int pct = (int)Math.Round(f * 100.0);
        vol = pct;
        if (pct > 0) muted = false;
        Volume.Set(pct);
        InvL(rSlider);
        InvL(rMute);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point lp = L(e.Location);
        if (draggingVol) { SetVolFromX(lp.X); base.OnMouseMove(e); return; }
        if (coverDown && (e.Button & MouseButtons.Left) != 0)
        {
            // pressing on the cover and moving still drags the plank (unless it is locked)
            Size ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - coverDownPt.X) > ds.Width || Math.Abs(e.Y - coverDownPt.Y) > ds.Height)
            {
                coverDown = false;
                lastCoverClick = DateTime.MinValue;
                if (!locked) { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, 2, 0); }
                return;
            }
        }
        int h = HitButton(lp);
        bool hm = IsMute(lp);
        if (h != hover) { hover = h; InvL(rCtrl); }
        if (hm != hoverMute) { hoverMute = hm; InvL(rMute); }
        Cursor c = (h >= 0 || hm || IsSlider(lp) || IsProg(lp) || IsCover(lp)) ? Cursors.Hand : (locked ? Cursors.Default : Cursors.SizeAll);
        if (Cursor != c) Cursor = c;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hover != -1 || hoverMute)
        {
            hover = -1;
            hoverMute = false;
            Cursor = locked ? Cursors.Default : Cursors.SizeAll;
            InvL(rCtrl);
            InvL(rMute);
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (draggingVol) { draggingVol = false; Capture = false; }
        if (e.Button == MouseButtons.Left && coverDown)
        {
            coverDown = false;
            DateTime now = DateTime.UtcNow;
            bool second = lastCoverClick != DateTime.MinValue &&
                          (now - lastCoverClick).TotalMilliseconds <= SystemInformation.DoubleClickTime &&
                          Math.Abs(e.X - lastCoverPt.X) <= SystemInformation.DoubleClickSize.Width &&
                          Math.Abs(e.Y - lastCoverPt.Y) <= SystemInformation.DoubleClickSize.Height;
            if (second)
            {
                lastCoverClick = DateTime.MinValue;
                if (CoverDoubleClicked != null) CoverDoubleClicked();
            }
            else { lastCoverClick = now; lastCoverPt = e.Location; }
        }
        if (e.Button == MouseButtons.Right && RightClicked != null) RightClicked();
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Point lp = L(e.Location);
        if (IsSlider(lp) || IsMute(lp))
        {
            int step = e.Delta > 0 ? 2 : -2;
            int pct = Math.Max(0, Math.Min(100, vol + step));
            vol = pct;
            if (pct > 0) muted = false;
            Volume.Set(pct);
            InvL(rSlider);
            InvL(rMute);
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Point lp = L(e.Location);
        if (e.Button == MouseButtons.Left && IsMute(lp))
        {
            muted = Volume.ToggleMute();
            InvL(rMute);
            InvL(rSlider);
            return;
        }
        if (e.Button == MouseButtons.Left && IsProg(lp))
        {
            double f = Math.Max(0.0, Math.Min(1.0, (lp.X - (rProg.X + 6)) / (double)(rProg.Width - 12)));
            progPos = f * progDur; // move the line right away, the player confirms a moment later
            progStamp = DateTime.UtcNow;
            InvL(rProg);
            if (SeekRequested != null) SeekRequested(f);
            return;
        }
        if (e.Button == MouseButtons.Left && IsSlider(lp))
        {
            draggingVol = true;
            Capture = true;
            SetVolFromX(lp.X);
            return;
        }
        int hb = HitButton(lp);
        if (e.Button == MouseButtons.Left && hb >= 0)
        {
            SendMediaKey(hb);
            if (MediaClicked != null) MediaClicked();
            return;
        }
        if (e.Button == MouseButtons.Left && IsCover(lp))
        {
            coverDown = true;
            coverDownPt = e.Location;
            return;
        }
        if (e.Button == MouseButtons.Left && !locked) { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, 2, 0); }
        base.OnMouseDown(e);
    }

    // ------------------------------------------------------------------ position (physical pixels)
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x232) // WM_EXITSIZEMOVE: remember where the user dropped the window (separately per layout)
        {
            Cfg.Set(horizontal ? "HX" : "X", Left);
            Cfg.Set(horizontal ? "HY" : "Y", Top);
        }
    }

    Point DefaultPosition()
    {
        Rectangle b = Screen.PrimaryScreen.Bounds;
        if (horizontal) return new Point(Math.Max(b.Left, b.Right - Width - Px(360)), b.Bottom - Height); // on the bottom taskbar, left of the tray area
        return new Point(b.Left, Math.Max(b.Top, b.Bottom - Px(400)));
    }

    public void ResetPosition()
    {
        Cfg.Delete(horizontal ? "HX" : "X");
        Cfg.Delete(horizontal ? "HY" : "Y");
        Location = DefaultPosition();
    }

    public void LoadPosition()
    {
        int x = Cfg.Get(horizontal ? "HX" : "X", int.MinValue);
        int y = Cfg.Get(horizontal ? "HY" : "Y", int.MinValue);
        bool ok = false;
        if (x != int.MinValue && y != int.MinValue)
            foreach (Screen sc in Screen.AllScreens)
                if (sc.Bounds.Contains(x + 5, y + 5)) ok = true;
        if (!ok) { Point dp = DefaultPosition(); x = dp.X; y = dp.Y; }
        Location = new Point(x, y);
    }
}

// ====================================================================== settings window
class SettingsForm : Form
{
    App app;
    Overlay ov;
    bool loading = true;
    ComboBox cbTheme, cbLayout, cbLang;
    Button bBg, bText, bAccent;
    CheckBox chViz, chCover, chLock, chStart, chAlert, chConn, chTransBg;
    CheckBox chSys, chTemp, chFreq, chGpu, chRam;
    NumericUpDown numLow, numWarn, numOpacity;

    const int FW = 440;   // client width
    const int CX = 190;   // x of the controls on the right
    static string T(string en, string ru) { return Lang.T(en, ru); }

    public SettingsForm(App a)
    {
        app = a;
        ov = a.OV;
        Text = AppInfo.Name + " — " + T("settings", "настройки");
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new Size(FW, 470);

        int y = 14;
        AddLabel("Language / Язык", 16, y + 3);
        cbLang = AddCombo(y, new object[] { "English", "Русский" });
        cbLang.SelectedIndexChanged += delegate
        {
            if (loading) return;
            Lang.Ru = cbLang.SelectedIndex == 1;
            Cfg.Set("Lang", cbLang.SelectedIndex);
            BeginInvoke(new MethodInvoker(delegate { app.ReopenSettings(); })); // rebuild the window in the new language
        };
        y += 40;

        AddHeader(T("Appearance", "Внешний вид"), ref y);

        AddLabel(T("Theme", "Тема"), 16, y + 3);
        cbTheme = AddCombo(y, new object[] { T("Auto (follow Windows)", "Авто (как в Windows)"), T("Dark", "Тёмная"), T("Light", "Светлая"), T("Custom colors", "Свои цвета") });
        cbTheme.SelectedIndexChanged += delegate { if (loading) return; Cfg.Set("Theme", cbTheme.SelectedIndex); ov.ApplyTheme(cbTheme.SelectedIndex); };
        y += 34;

        AddLabel(T("Layout", "Расположение"), 16, y + 3);
        cbLayout = AddCombo(y, new object[] { T("Auto (detect taskbar)", "Авто (по панели задач)"), T("Vertical (taskbar on the side)", "Вертикально (панель сбоку)"), T("Horizontal (taskbar at the bottom)", "Горизонтально (панель снизу)") });
        cbLayout.SelectedIndexChanged += delegate { if (loading) return; Cfg.Set("Layout", cbLayout.SelectedIndex); ov.SetLayout(cbLayout.SelectedIndex); };
        y += 34;

        AddLabel(T("Transparency (opacity)", "Прозрачность (непрозрачность)"), 16, y + 3);
        numOpacity = AddNum(CX, y, 30, 100, 5);
        numOpacity.ValueChanged += delegate { if (loading) return; ov.OpacityPct = (int)numOpacity.Value; };
        AddLabel("%", CX + 66, y + 3);
        y += 30;
        chTransBg = AddCheck(T("Transparent background (only text and icons are visible)", "Прозрачный фон (видно только текст и значки)"), y);
        chTransBg.CheckedChanged += delegate { if (!loading) ov.TransparentBg = chTransBg.Checked; };
        y += 34;

        AddLabel(T("Your colors (click a square to change):", "Свои цвета (нажми на квадрат, чтобы изменить):"), 16, y);
        y += 24;
        bBg = AddColorRow(T("Background", "Фон"), y); y += 30;
        bText = AddColorRow(T("Text", "Текст"), y); y += 30;
        bAccent = AddColorRow(T("Accent (slider, lines, progress)", "Акцент (ползунок, линии, полоска)"), y); y += 32;

        Button reset = new Button();
        reset.Text = T("Reset colors", "Сбросить цвета");
        reset.SetBounds(CX, y, 140, 26);
        reset.Click += delegate { ov.ResetCustomColors(); LoadSwatches(); };
        Controls.Add(reset);
        y += 42;

        chViz = AddCheck(T("Show equalizer lines", "Показывать линии-визуализатор"), y); y += 28;
        chCover = AddCheck(T("Show album cover", "Показывать обложку альбома"), y); y += 36;

        AddHeader(T("System monitor", "Мониторинг системы"), ref y);
        chSys = AddCheck(T("Show CPU / GPU / RAM", "Показывать CPU / GPU / RAM"), y); y += 28;
        chTemp = AddCheck(T("Temperatures", "Температуры"), y, 34); y += 28;
        chFreq = AddCheck(T("CPU frequency", "Частота процессора"), y, 34); y += 28;
        chGpu = AddCheck(T("Graphics card (GPU)", "Видеокарта (GPU)"), y, 34); y += 28;
        chRam = AddCheck(T("Memory (RAM)", "Память (RAM)"), y, 34); y += 28;
        AddLabel(T("Highlight temperature from", "Подсвечивать температуру от"), 34, y + 3);
        numWarn = AddNum(CX + 40, y - 1, 50, 110, 1);
        numWarn.ValueChanged += delegate { if (loading) return; ov.WarnTemp = (int)numWarn.Value; };
        AddLabel("°C", CX + 106, y + 3);
        y += 36;

        AddHeader(T("Behavior", "Поведение"), ref y);
        chLock = AddCheck(T("Lock position (unlock: right click on the plank)", "Закрепить плашку (открепить: правый клик по плашке)"), y); y += 28;
        chStart = AddCheck(T("Run at startup", "Запускать вместе с Windows"), y); y += 28;
        chAlert = AddCheck(T("Low battery alert at", "Предупреждать о заряде ниже"), y);
        chAlert.Width = CX + 24;
        numLow = AddNum(CX + 40, y - 1, 5, 50, 1);
        numLow.ValueChanged += delegate { if (loading) return; ov.LowPct = (int)numLow.Value; app.RefreshBatteries(); };
        AddLabel("%", CX + 102, y + 2);
        y += 28;
        chConn = AddCheck(T("Notify when a Bluetooth device connects / disconnects", "Уведомлять о подключении / отключении Bluetooth"), y); y += 36;

        Button devices = new Button();
        devices.Text = T("Bluetooth devices…", "Устройства Bluetooth…");
        devices.SetBounds(16, y, 180, 28);
        devices.Click += delegate { app.ShowDeviceSettings(this); };
        Controls.Add(devices);
        Button close = new Button();
        close.Text = T("Close", "Закрыть");
        close.SetBounds(FW - 110, y, 90, 28);
        close.Click += delegate { Close(); };
        Controls.Add(close);
        AcceptButton = close;
        ClientSize = new Size(FW, y + 44);

        chViz.CheckedChanged += delegate { if (!loading) ov.ShowViz = chViz.Checked; };
        chCover.CheckedChanged += delegate { if (!loading) ov.ShowCover = chCover.Checked; };
        chSys.CheckedChanged += delegate { if (!loading) { ov.ShowSys = chSys.Checked; UpdateSysEnabled(); } };
        chTemp.CheckedChanged += delegate { if (!loading) ov.ShowTemp = chTemp.Checked; };
        chFreq.CheckedChanged += delegate { if (!loading) ov.ShowFreq = chFreq.Checked; };
        chGpu.CheckedChanged += delegate { if (!loading) ov.ShowGpu = chGpu.Checked; };
        chRam.CheckedChanged += delegate { if (!loading) ov.ShowRam = chRam.Checked; };
        chLock.CheckedChanged += delegate { if (!loading) { ov.Locked = chLock.Checked; Cfg.Set("Locked", chLock.Checked ? 1 : 0); } };
        chStart.CheckedChanged += delegate { if (!loading) app.SetAutostart(chStart.Checked); };
        chAlert.CheckedChanged += delegate { if (!loading) { app.AlertsOn = chAlert.Checked; Cfg.Set("Alerts", chAlert.Checked ? 1 : 0); } };
        chConn.CheckedChanged += delegate { if (!loading) { app.NotifyConn = chConn.Checked; Cfg.Set("NotifyConn", chConn.Checked ? 1 : 0); } };

        Reload();
    }

    void AddHeader(string text, ref int y)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = new Font(Font, FontStyle.Bold);
        l.AutoSize = true;
        l.Location = new Point(12, y);
        Controls.Add(l);
        y += 28;
    }

    Label AddLabel(string text, int x, int y)
    {
        Label l = new Label();
        l.Text = text;
        l.AutoSize = true;
        l.Location = new Point(x, y);
        Controls.Add(l);
        return l;
    }

    CheckBox AddCheck(string text, int y) { return AddCheck(text, y, 16); }

    CheckBox AddCheck(string text, int y, int x)
    {
        CheckBox c = new CheckBox();
        c.Text = text;
        c.AutoSize = false;
        c.SetBounds(x, y, FW - x - 10, 24);
        Controls.Add(c);
        return c;
    }

    ComboBox AddCombo(int y, object[] list)
    {
        ComboBox cb = new ComboBox();
        cb.DropDownStyle = ComboBoxStyle.DropDownList;
        cb.Items.AddRange(list);
        cb.SetBounds(CX, y, FW - CX - 20, 24);
        Controls.Add(cb);
        return cb;
    }

    NumericUpDown AddNum(int x, int y, int min, int max, int step)
    {
        NumericUpDown n = new NumericUpDown();
        n.Minimum = min; n.Maximum = max; n.Increment = step;
        n.SetBounds(x, y, 60, 24);
        Controls.Add(n);
        return n;
    }

    Button AddColorRow(string text, int y)
    {
        AddLabel(text, 16, y + 4);
        Button b = new Button();
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.Gray;
        b.SetBounds(FW - 110, y, 90, 24);
        b.Click += delegate { PickColor(b); };
        Controls.Add(b);
        return b;
    }

    void PickColor(Button b)
    {
        using (ColorDialog cd = new ColorDialog())
        {
            cd.FullOpen = true;
            cd.Color = b.BackColor;
            if (cd.ShowDialog(this) != DialogResult.OK) return;
            Color bg = b == bBg ? cd.Color : bBg.BackColor;
            Color tx = b == bText ? cd.Color : bText.BackColor;
            Color ac = b == bAccent ? cd.Color : bAccent.BackColor;
            ov.SetCustomColors(bg, tx, ac);
            Cfg.Set("Theme", 3);
            ov.ApplyTheme(3);
            Reload();
        }
    }

    void LoadSwatches()
    {
        Button[] bs = new Button[] { bBg, bText, bAccent };
        Color[] cs = new Color[] { ov.CustomBg, ov.CustomText, ov.CustomAccent };
        for (int i = 0; i < 3; i++)
        {
            bs[i].BackColor = cs[i];
            bs[i].ForeColor = (0.299 * cs[i].R + 0.587 * cs[i].G + 0.114 * cs[i].B) < 128 ? Color.White : Color.Black;
            bs[i].Text = "#" + cs[i].R.ToString("X2") + cs[i].G.ToString("X2") + cs[i].B.ToString("X2");
        }
    }

    // fills the controls from the current settings without triggering their change handlers
    void Reload()
    {
        loading = true;
        cbLang.SelectedIndex = Lang.Ru ? 1 : 0;
        numOpacity.Value = Math.Max(30, Math.Min(100, ov.OpacityPct));
        chTransBg.Checked = ov.TransparentBg;
        cbTheme.SelectedIndex = Math.Max(0, Math.Min(3, ov.ThemeMode));
        cbLayout.SelectedIndex = Math.Max(0, Math.Min(2, Cfg.Get("Layout", 0)));
        LoadSwatches();
        chViz.Checked = ov.ShowViz;
        chCover.Checked = ov.ShowCover;
        chSys.Checked = ov.ShowSys;
        chTemp.Checked = ov.ShowTemp;
        chFreq.Checked = ov.ShowFreq;
        chGpu.Checked = ov.ShowGpu;
        chRam.Checked = ov.ShowRam;
        numWarn.Value = Math.Max(50, Math.Min(110, ov.WarnTemp));
        UpdateSysEnabled();
        chLock.Checked = ov.Locked;
        chStart.Checked = app.IsAutostart();
        chAlert.Checked = app.AlertsOn;
        numLow.Value = Math.Max(5, Math.Min(50, ov.LowPct));
        chConn.Checked = app.NotifyConn;
        loading = false;
    }

    void UpdateSysEnabled()
    {
        bool on = chSys.Checked;
        chTemp.Enabled = chFreq.Enabled = chGpu.Enabled = chRam.Enabled = numWarn.Enabled = on;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Reload(); // the lock state may have changed from the tray menu in the meantime
    }
}

// ====================================================================== application
class App : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = AppInfo.Name;

    NotifyIcon tray = new NotifyIcon();
    public Overlay OV = new Overlay();
    Timer pollTimer = new Timer();
    Timer topTimer = new Timer();
    Timer volTimer = new Timer();
    Timer mediaTimer = new Timer();
    Timer afterKey = new Timer();
    Timer sysTimer = new Timer();
    bool sysBusy = false;
    ToolStripMenuItem autoItem = new ToolStripMenuItem("Run at startup");
    ContextMenuStrip menu;
    SettingsForm settings;

    public bool AlertsOn = true;
    public bool NotifyConn = true;
    Dictionary<string, int> alerted = new Dictionary<string, int>();
    Dictionary<string, bool> knownConn = new Dictionary<string, bool>();
    bool connInit = false;
    bool busy = false;
    bool mediaBusy = false;

    List<BtDevice> latest = new List<BtDevice>(), batteries = new List<BtDevice>();
    DateTime lastGood = DateTime.MinValue;
    bool stale;
    string primary = Cfg.GetText("PrimaryDevice"), iconKey;
    Icon batteryIcon;
    DeviceDialog deviceDialog;

    public App()
    {
        DevicePrefs.Load();
        AlertsOn = Cfg.Get("Alerts", 1) != 0;
        NotifyConn = Cfg.Get("NotifyConn", 1) != 0;
        OV.Locked = Cfg.Get("Locked", 0) != 0;
        OV.SetLayout(Cfg.Get("Layout", 0)); // also loads the saved position for that layout
        IntPtr unused = OV.Handle; // create the window handle (not shown) so background results can be posted to the UI thread

        menu = new ContextMenuStrip();
        ToolStripMenuItem lockItem = new ToolStripMenuItem("Lock position");
        lockItem.Click += delegate { OV.Locked = !OV.Locked; Cfg.Set("Locked", OV.Locked ? 1 : 0); };
        ToolStripMenuItem setItem = new ToolStripMenuItem("Settings...");
        setItem.Click += delegate { ShowSettings(); };
        ToolStripMenuItem rst = new ToolStripMenuItem("Reset position");
        rst.Click += delegate { OV.ResetPosition(); };
        ToolStripMenuItem upd = new ToolStripMenuItem("Refresh now");
        upd.Click += delegate { Poll(); };
        ToolStripMenuItem dbg = new ToolStripMenuItem("Diagnostics (open log)");
        dbg.Click += delegate { Diagnostics(); };
        ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
        exit.Click += delegate { Quit(); };
        autoItem.Click += delegate { SetAutostart(!IsAutostart()); };

        ToolStripMenuItem compact = new ToolStripMenuItem();
        compact.Click += delegate
        {
            OV.BatteriesOnly = !OV.BatteriesOnly;
            if (!OV.BatteriesOnly) { OV.UpdateVolume(); PollMedia(); PollSys(); }
        };
        ToolStripMenuItem trayDevice = new ToolStripMenuItem();
        menu.Items.Add(lockItem);
        menu.Items.Add(compact);
        menu.Items.Add(trayDevice);
        menu.Items.Add(setItem);
        menu.Items.Add(rst);
        menu.Items.Add(upd);
        menu.Items.Add(autoItem);
        menu.Items.Add(dbg);
        menu.Items.Add(exit);
        menu.Opening += delegate
        {
            compact.Text = Lang.T("Batteries only", "Только батареи"); compact.Checked = OV.BatteriesOnly;
            trayDevice.Text = Lang.T("Tray device", "Устройство в трее"); BuildDeviceMenu(trayDevice);
            // texts are set every time, so a language change applies right away
            setItem.Text = Lang.T("Settings...", "Настройки...");
            rst.Text = Lang.T("Reset position", "Сбросить положение");
            upd.Text = Lang.T("Refresh now", "Обновить сейчас");
            autoItem.Text = Lang.T("Run at startup", "Запускать вместе с Windows");
            dbg.Text = Lang.T("Diagnostics (open log)", "Диагностика (открыть отчёт)");
            exit.Text = Lang.T("Exit", "Выход");
            autoItem.Checked = IsAutostart();
            lockItem.Text = OV.Locked ? Lang.T("Unlock position", "Открепить плашку") : Lang.T("Lock position", "Закрепить плашку");
            lockItem.Checked = OV.Locked;
            rst.Enabled = !OV.Locked;
        };

        tray.Icon = SystemIcons.Application;
        tray.Text = AppInfo.Name;
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowSettings(); };
        OV.RightClicked += delegate { ShowTrayMenu(); };
        tray.Visible = true;

        pollTimer.Interval = 20000;
        pollTimer.Tick += delegate { Poll(); };
        pollTimer.Start();

        topTimer.Interval = 1000;
        topTimer.Tick += delegate { OV.Tick(); };
        topTimer.Start();

        volTimer.Interval = 300;
        volTimer.Tick += delegate { OV.UpdateVolume(); };
        volTimer.Start();

        mediaTimer.Interval = 2000;
        mediaTimer.Tick += delegate { PollMedia(); };
        mediaTimer.Start();

        sysTimer.Interval = 1000;
        sysTimer.Tick += delegate { PollSys(); };
        sysTimer.Start();

        // right after a button click, refresh the player state quickly so play/pause icon and title update
        afterKey.Interval = 500;
        afterKey.Tick += delegate { afterKey.Stop(); PollMedia(); };
        OV.MediaClicked += delegate { afterKey.Stop(); afterKey.Start(); };
        OV.SeekRequested += delegate(double frac)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Media.Seek(frac); });
            afterKey.Stop(); afterKey.Start();
        };
        OV.CoverDoubleClicked += delegate { Media.OpenSource(); };

        OV.SetItems(batteries, false, ""); // show the volume slider right away
        OV.UpdateVolume();

        Poll();
    }

    // called after the language was switched: the window is rebuilt at the same place
    public void ReopenSettings()
    {
        Point loc = Point.Empty;
        if (settings != null && !settings.IsDisposed) { loc = settings.Location; settings.Close(); }
        settings = new SettingsForm(this);
        if (loc != Point.Empty) { settings.StartPosition = FormStartPosition.Manual; settings.Location = loc; }
        settings.Show();
        settings.Activate();
    }

    void ShowSettings()
    {
        if (settings == null || settings.IsDisposed) settings = new SettingsForm(this);
        settings.Show();
        settings.Activate();
        settings.BringToFront();
    }

    // right click on the plank opens the same menu as the tray icon (shown the way NotifyIcon shows it)
    void ShowTrayMenu()
    {
        try
        {
            MethodInfo mi = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi != null) { mi.Invoke(tray, null); return; }
        }
        catch { }
        menu.Show(Cursor.Position);
    }


    // CPU / GPU / RAM, once a second (skipped while the block is turned off or the plank is hidden)
    void PollSys()
    {
        if (OV.BatteriesOnly || sysBusy || !OV.ShowSys || !OV.Visible) return;
        sysBusy = true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            Snap s;
            try { s = Sensors.Read(null); }
            catch { s = new Snap(); }
            try { OV.BeginInvoke(new MethodInvoker(delegate { OV.SetSys(s); sysBusy = false; })); }
            catch { sysBusy = false; }
        });
    }

    void PollMedia()
    {
        if (OV.BatteriesOnly || mediaBusy || !OV.Visible) return;
        mediaBusy = true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            string t = "";
            int st = 0;
            double dur = 0, pos = 0;
            Bitmap cv = null;
            int cvv = 0;
            try { t = Media.Read(); st = Media.PlayState; dur = Media.ProgDuration; pos = Media.ProgPos; cv = Media.Cover; cvv = Media.CoverVersion; }
            catch { t = ""; st = 0; dur = 0; pos = 0; }
            try { OV.BeginInvoke(new MethodInvoker(delegate { OV.SetNowPlaying(t, st, dur, pos, cv, cvv); mediaBusy = false; })); }
            catch { mediaBusy = false; }
        });
    }

    void Poll()
    {
        if (busy) return;
        busy = true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            List<BtDevice> devices = null;
            try { devices = BtReader.Read(null); }
            catch
            {
                try { devices = BtReader.ReadViaPowerShell(null); }
                catch { } // keep the preceding snapshot and retry on the next tick
            }
            try { OV.BeginInvoke(new MethodInvoker(delegate
            {
                try { Apply(devices); }
                finally { busy = false; }
            })); }
            catch (InvalidOperationException) { } // overlay closed
        });
    }

    void Apply(List<BtDevice> devices)
    {
        stale = devices == null;
        if (!stale)
        {
            lastGood = DateTime.Now; latest = devices;
            if (DevicePrefs.Remember(devices) && deviceDialog != null && !deviceDialog.IsDisposed) deviceDialog.RefreshDevices();
        }
        RefreshBatteries();
        if (stale) return;
        CheckConnections(devices);
        foreach (BtDevice d in batteries) CheckAlert(d);
    }

    public void RefreshBatteries()
    {
        batteries = latest.FindAll(delegate(BtDevice d) { return d.Percent >= 0 && d.Connected != false; });
        batteries.Sort(delegate(BtDevice a, BtDevice b)
        {
            DevicePrefs pa = DevicePrefs.All[a.Id], pb = DevicePrefs.All[b.Id];
            int pin = pb.Pinned.CompareTo(pa.Pinned);
            int byName = String.Compare(pa.Label, pb.Label, StringComparison.CurrentCultureIgnoreCase);
            return pin != 0 ? pin : (byName != 0 ? byName : String.CompareOrdinal(a.Id, b.Id));
        });
        string status = "";
        if (stale) status = lastGood == DateTime.MinValue ? Lang.T("Battery scan failed", "Ошибка чтения заряда") :
            Lang.T("Last update ", "Обновлено ") + lastGood.ToString("g");
        OV.SetItems(batteries, stale, status);

        BtDevice selected = primary.Length == 0 ? (batteries.Count == 0 ? null : batteries[0]) :
            batteries.Find(delegate(BtDevice d) { return d.Id == primary; });
        UpdateTrayIcon(selected);
        string tip = "";
        if (selected != null) tip = DevicePrefs.All[selected.Id].Label + " " + selected.Percent + "%";
        else if (primary.Length > 0 && DevicePrefs.All.ContainsKey(primary))
            tip = DevicePrefs.All[primary].Label + Lang.T(" (unavailable)", " (нет данных)");
        if (stale) tip = status + (tip.Length == 0 ? "" : " · " + tip);
        else
        {
            foreach (BtDevice d in batteries)
                if (d != selected) tip += (tip.Length == 0 ? "" : ", ") + DevicePrefs.All[d.Id].Label + " " + d.Percent + "%";
        }
        if (tip.Length == 0) tip = Lang.T("No devices with battery info", "Нет устройств с данными о заряде");
        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
    }

    void UpdateTrayIcon(BtDevice selected)
    {
        bool warn = selected != null && selected.Percent <= DevicePrefs.All[selected.Id].Threshold(OV.LowPct);
        string value = selected == null ? "–" : selected.Percent.ToString();
        string key = value + ":" + warn + ":" + stale;
        if (key == iconKey) return;
        Icon next;
        using (Bitmap b = new Bitmap(32, 32))
        using (Graphics g = Graphics.FromImage(b))
        using (Font f = new Font(FontFamily.GenericSansSerif, value.Length == 3 ? 17 : 22, FontStyle.Bold, GraphicsUnit.Pixel))
        using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush bg = new SolidBrush(stale ? Color.FromArgb(85, 85, 85) :
                    (warn ? Color.FromArgb(156, 48, 47) : Color.FromArgb(42, 42, 42))))
                g.FillRectangle(bg, 0, 0, 32, 32);
            format.Alignment = StringAlignment.Center; format.LineAlignment = StringAlignment.Center;
            format.FormatFlags |= StringFormatFlags.NoWrap;
            g.DrawString(value, f, Brushes.White, new RectangleF(0, 0, 32, 32), format);
            if (stale) g.FillRectangle(Brushes.Gold, 3, 28, 26, 2);
            IntPtr h = b.GetHicon();
            try { using (Icon borrowed = Icon.FromHandle(h)) next = (Icon)borrowed.Clone(); }
            finally { Native.DestroyIcon(h); }
        }
        Icon old = batteryIcon; tray.Icon = next; batteryIcon = next; iconKey = key;
        if (old != null) old.Dispose();
    }

    void BuildDeviceMenu(ToolStripMenuItem parent)
    {
        while (parent.DropDownItems.Count > 0) parent.DropDownItems[0].Dispose();
        AddPrimaryOption(parent, "", Lang.T("Automatic (first on overlay)", "Авто (первое на плашке)"));
        List<DevicePrefs> choices = new List<DevicePrefs>(DevicePrefs.All.Values);
        choices.Sort(delegate(DevicePrefs a, DevicePrefs b) { return String.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase); });
        foreach (DevicePrefs p in choices) if (p.HasBattery) AddPrimaryOption(parent, p.Id, p.Label);
    }

    void AddPrimaryOption(ToolStripMenuItem parent, string id, string label)
    {
        ToolStripMenuItem item = new ToolStripMenuItem(label.Replace("&", "&&")); item.Checked = primary == id;
        item.Click += delegate { primary = id; Cfg.SetText("PrimaryDevice", id); RefreshBatteries(); };
        parent.DropDownItems.Add(item);
    }

    public void ShowDeviceSettings(IWin32Window owner)
    {
        using (DeviceDialog dialog = new DeviceDialog(this))
        {
            deviceDialog = dialog;
            try { dialog.ShowDialog(owner); } finally { deviceDialog = null; }
        }
    }

    void CheckConnections(List<BtDevice> devices)
    {
        Dictionary<string, bool> now = new Dictionary<string, bool>();
        foreach (BtDevice d in devices)
        {
            if (d.Connected == true || (d.Connected == null && knownConn.ContainsKey(d.Id))) now[d.Id] = true;
            if (!connInit || !NotifyConn || d.Connected != true || knownConn.ContainsKey(d.Id)) continue;
            DevicePrefs p = DevicePrefs.All[d.Id];
            if (p.Connections) tray.ShowBalloonTip(5000, "Bluetooth", p.Label + Lang.T(" connected", " подключено") +
                (d.Percent >= 0 ? " (" + d.Percent + "%)" : ""), ToolTipIcon.Info);
        }
        if (connInit && NotifyConn)
            foreach (string id in knownConn.Keys)
            {
                DevicePrefs p = DevicePrefs.All[id];
                if (p.Connections && !now.ContainsKey(id)) tray.ShowBalloonTip(5000, "Bluetooth",
                    p.Label + Lang.T(" disconnected", " отключено"), ToolTipIcon.Info);
            }
        knownConn = now; connInit = true;
    }

    void CheckAlert(BtDevice d)
    {
        DevicePrefs p = DevicePrefs.All[d.Id];
        int threshold = p.Threshold(OV.LowPct);
        int critical = threshold > 5 ? 5 : Math.Max(1, threshold / 2);
        int previous;
        alerted.TryGetValue(d.Id, out previous);
        if (d.Percent > threshold + 5) { alerted.Remove(d.Id); return; }
        int level = d.Percent <= critical ? 2 : (d.Percent <= threshold ? 1 : 0);
        if (!AlertsOn || !p.Alerts || level <= previous) return;
        alerted[d.Id] = level;
        tray.ShowBalloonTip(8000, Lang.T("Low battery", "Низкий заряд"), p.Label + ": " +
            Lang.T(d.Percent + "% left", "осталось " + d.Percent + "%"), ToolTipIcon.Warning);
        System.Media.SystemSounds.Exclamation.Play();
    }

    void Diagnostics()
    {
        System.Threading.ThreadPool.QueueUserWorkItem(delegate { DiagnosticsWork(); });
    }

    void DiagnosticsWork()
    {
        try
        {
            StringBuilder log = new StringBuilder();
            try { BtReader.Read(log); }
            catch (Exception ex) { log.AppendLine("native reader EXCEPTION: " + ex); }
            log.AppendLine("--- PowerShell fallback ---");
            try { BtReader.ReadViaPowerShell(log); } catch (Exception ex) { log.AppendLine(ex.ToString()); }
            log.AppendLine("--- Now playing ---");
            string np = Media.Read();
            log.AppendLine("result: [" + np + "]");
            log.AppendLine("state: " + Media.PlayState + ", length: " + Media.ProgDuration + " s, position: " + Media.ProgPos + " s");
            log.AppendLine("source app: [" + Media.SourceApp + "]");
            log.AppendLine("cover: " + (Media.Cover != null ? "loaded" : "none") + ", version " + Media.CoverVersion);
            log.AppendLine("media last error: " + Media.LastError);
            log.AppendLine("--- System monitor ---");
            try
            {
                Sensors.Read(null); // primes the counters
                System.Threading.Thread.Sleep(1200);
                Sensors.Read(log);
            }
            catch (Exception ex) { log.AppendLine("sensor reader EXCEPTION: " + ex); }
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), AppInfo.Name.ToLower() + "_log.txt");
            System.IO.File.WriteAllText(path, log.ToString(), Encoding.UTF8);
            System.Diagnostics.Process.Start("notepad.exe", path);
        }
        catch { }
    }

    public bool IsAutostart()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunName) != null;
    }

    public void SetAutostart(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
        {
            if (k == null) return;
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
            else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
        }
    }

    void Quit()
    {
        pollTimer.Stop(); topTimer.Stop(); volTimer.Stop(); mediaTimer.Stop(); sysTimer.Stop();
        afterKey.Stop(); tray.Visible = false; tray.Dispose();
        if (batteryIcon != null) batteryIcon.Dispose();
        if (settings != null && !settings.IsDisposed) settings.Close();
        OV.Close();
        ExitThread();
    }

    [STAThread]
    static void Main()
    {
        bool created;
        using (System.Threading.Mutex mx = new System.Threading.Mutex(true, AppInfo.Name + "SingleInstance", out created))
        {
            if (!created) return;
            Native.SetProcessDPIAware(); // crisp rendering at 125% / 150% scaling
            Dpi.Init();
            Application.EnableVisualStyles();
            Application.Run(new App());
        }
    }
}
