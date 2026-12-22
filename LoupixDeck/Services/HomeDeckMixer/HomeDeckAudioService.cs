using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Windows Core Audio mixer. Off Windows every method is a no-op stub.
/// </summary>
public sealed class HomeDeckAudioService : IHomeDeckAudioService, IDisposable
{
    private readonly object _gate = new();
    private List<HomeDeckAudioTarget> _cache = [];
    private Timer _timer;
    private bool _watching;

    public bool IsSupported => OperatingSystem.IsWindows();

    public event Action Changed;

    public IReadOnlyList<HomeDeckAudioTarget> ListTargets()
    {
        Refresh();
        lock (_gate) return _cache.ToList();
    }

    public HomeDeckAudioTarget Find(string kind, string id, string processName = null)
    {
        Refresh();
        lock (_gate)
        {
            var match = _cache.FirstOrDefault(t =>
                string.Equals(t.LinkKind, kind, StringComparison.OrdinalIgnoreCase) &&
                t.MatchesId(id));
            if (match != null) return match;

            if (!string.IsNullOrWhiteSpace(processName))
            {
                return _cache.FirstOrDefault(t =>
                    t.Kind == HomeDeckAudioKind.Session &&
                    string.Equals(t.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }
    }

    public bool TryGetVolume(string target, out float volume, out bool muted, out string label, out bool running)
    {
        volume = 0;
        muted = false;
        label = null;
        running = false;

        if (!TryResolve(target, out HomeDeckAudioTarget found) || found == null)
            return false;

        volume = found.Volume;
        muted = found.Muted;
        label = found.ShortLabel;
        running = found.Running;
        return true;
    }

    public bool Adjust(string target, int ticks, float step = 0.02f)
    {
        if (!TryResolve(target, out HomeDeckAudioTarget found) || found == null || !found.Running)
            return false;

        float next = Math.Clamp(found.Volume + ticks * step, 0f, 1f);
        bool ok = found.Kind == HomeDeckAudioKind.Session
            ? SetSessionVolume(found.Id, next)
            : SetEndpointVolume(found.Id, next);
        if (ok) Refresh(force: true);
        return ok;
    }

    public bool ToggleMute(string target)
    {
        if (!TryResolve(target, out HomeDeckAudioTarget found) || found == null || !found.Running)
            return false;

        bool ok = found.Kind == HomeDeckAudioKind.Session
            ? SetSessionMute(found.Id, !found.Muted)
            : SetEndpointMute(found.Id, !found.Muted);
        if (ok) Refresh(force: true);
        return ok;
    }

    public void StartWatching()
    {
        if (_watching) return;
        _watching = true;
        Refresh(force: true);
        _timer = new Timer(_ =>
        {
            try { Refresh(force: true); }
            catch (Exception ex) { Console.WriteLine($"[HomeDeck.Mixer] refresh failed: {ex.Message}"); }
        }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public void StopWatching()
    {
        _watching = false;
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose() => StopWatching();

    private bool TryResolve(string target, out HomeDeckAudioTarget found)
    {
        found = null;
        if (string.IsNullOrWhiteSpace(target) || target == "@default")
        {
            found = Find("endpoint", DefaultEndpointId()) ?? ListTargets().FirstOrDefault(t => t.Kind == HomeDeckAudioKind.Endpoint);
            if (found != null) return true;
            // Still allow default endpoint writes even if enumeration failed.
            string id = DefaultEndpointId();
            if (id == null) return false;
            found = new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Endpoint,
                Id = id,
                Name = "Main",
                Channel = "Main",
                Volume = GetEndpointVolume(id),
                Muted = GetEndpointMute(id),
                Running = true
            };
            return true;
        }

        if (target.StartsWith("session:", StringComparison.OrdinalIgnoreCase))
        {
            found = Find("session", target["session:".Length..]);
            return found != null;
        }

        if (target.StartsWith("endpoint:", StringComparison.OrdinalIgnoreCase))
        {
            string id = target["endpoint:".Length..];
            found = Find("endpoint", id);
            if (found != null) return true;
            found = new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Endpoint,
                Flow = HomeDeckAudioFlow.System,
                Id = id,
                Name = "Output",
                Volume = GetEndpointVolume(id),
                Muted = GetEndpointMute(id),
                Running = true
            };
            return true;
        }

        found = Find("endpoint", target) ?? Find("session", target);
        return found != null;
    }

    private DateTime _lastRefresh;

    private void Refresh(bool force = false)
    {
        if (!force && DateTime.UtcNow - _lastRefresh < TimeSpan.FromMilliseconds(250))
            return;

        List<HomeDeckAudioTarget> next = Enumerate();
        bool changed;
        lock (_gate)
        {
            changed = next.Count != _cache.Count ||
                      next.Zip(_cache).Any(p => p.First.Id != p.Second.Id ||
                                                Math.Abs(p.First.Volume - p.Second.Volume) > 0.004f ||
                                                p.First.Muted != p.Second.Muted);
            _cache = next;
            _lastRefresh = DateTime.UtcNow;
        }

        if (changed) Changed?.Invoke();
    }

    private static List<HomeDeckAudioTarget> Enumerate()
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows()) return [];
        try { return WindowsCoreAudio.Enumerate(); }
        catch (Exception ex)
        {
            Console.WriteLine($"[HomeDeck.Mixer] enumerate failed: {ex.Message}");
            return [];
        }
#else
        return [];
#endif
    }

    private static string DefaultEndpointId()
    {
#if WINDOWS
        return OperatingSystem.IsWindows() ? WindowsCoreAudio.DefaultEndpointId() : null;
#else
        return null;
#endif
    }

    private static float GetEndpointVolume(string id)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() ? WindowsCoreAudio.GetEndpointVolume(id) : 0;
#else
        return 0;
#endif
    }

    private static bool GetEndpointMute(string id)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() && WindowsCoreAudio.GetEndpointMute(id);
#else
        return false;
#endif
    }

    private static bool SetEndpointVolume(string id, float volume)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() && WindowsCoreAudio.SetEndpointVolume(id, volume);
#else
        return false;
#endif
    }

    private static bool SetEndpointMute(string id, bool muted)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() && WindowsCoreAudio.SetEndpointMute(id, muted);
#else
        return false;
#endif
    }

    private static bool SetSessionVolume(string id, float volume)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() && WindowsCoreAudio.SetSessionVolume(id, volume);
#else
        return false;
#endif
    }

    private static bool SetSessionMute(string id, bool muted)
    {
#if WINDOWS
        return OperatingSystem.IsWindows() && WindowsCoreAudio.SetSessionMute(id, muted);
#else
        return false;
#endif
    }
}

#if WINDOWS
internal static class WindowsCoreAudio
{
    private const int ERender = 0;
    private const int ECapture = 1;
    private const int DeviceStateActive = 1;
    private const int ClsCtxAll = 23;

    public static List<HomeDeckAudioTarget> Enumerate()
    {
        var list = new List<HomeDeckAudioTarget>();
        AddSystemControls(list);
        AddSystemChannels(list);
        AddPrograms(list, ERender, HomeDeckAudioFlow.Output);
        AddPrograms(list, ECapture, HomeDeckAudioFlow.Input);
        return list;
    }

    private static void AddSystemControls(List<HomeDeckAudioTarget> list)
    {
        string outputId = DefaultEndpointId();
        if (!string.IsNullOrEmpty(outputId))
        {
            list.Add(new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Endpoint,
                Flow = HomeDeckAudioFlow.System,
                Id = outputId,
                Name = "Speakers",
                Channel = "Output",
                Volume = GetEndpointVolume(outputId),
                Muted = GetEndpointMute(outputId),
                Running = true
            });
        }

        string inputId = DefaultCaptureId();
        if (!string.IsNullOrEmpty(inputId))
        {
            list.Add(new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Endpoint,
                Flow = HomeDeckAudioFlow.System,
                Id = inputId,
                Name = "Microphone",
                Channel = "Input",
                Volume = GetEndpointVolume(inputId),
                Muted = GetEndpointMute(inputId),
                Running = true
            });
        }

        foreach (HomeDeckAudioTarget sounds in EnumerateSystemSounds())
            list.Add(sounds);
    }

    private static void AddSystemChannels(List<HomeDeckAudioTarget> list)
    {
        string defaultOutput = DefaultEndpointId();
        AddEndpointChannels(list, ERender, HomeDeckAudioFlow.Output, defaultOutput, "System");
        AddEndpointChannels(list, ECapture, HomeDeckAudioFlow.Input, DefaultCaptureId(), "Mic");
    }

    private static void AddEndpointChannels(List<HomeDeckAudioTarget> list, int flow, HomeDeckAudioFlow page,
        string defaultId, string defaultLabel)
    {
        var enumerator = CreateEnumerator();
        enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out IMMDeviceCollection devices);
        devices.GetCount(out uint count);
        for (uint i = 0; i < count; i++)
        {
            devices.Item(i, out IMMDevice device);
            device.GetId(out string id);
            string raw = ReadName(device);
            if (HomeDeckAudioFilter.IsNoiseEndpoint(raw))
                continue;

            bool isDefault = !string.IsNullOrEmpty(defaultId) &&
                             string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
            string name = isDefault && page == HomeDeckAudioFlow.Output
                ? defaultLabel
                : HomeDeckAudioNames.Clean(raw);
            if (string.IsNullOrWhiteSpace(name))
                name = isDefault ? defaultLabel : "Audio";

            list.Add(new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Endpoint,
                Flow = page,
                Id = id,
                Name = name,
                Channel = page == HomeDeckAudioFlow.Input ? "Input" : "Output",
                Volume = GetEndpointVolume(id),
                Muted = GetEndpointMute(id),
                Running = true,
                SystemChannel = true
            });
        }
    }

    private static void AddPrograms(List<HomeDeckAudioTarget> list, int flow, HomeDeckAudioFlow page)
    {
        var enumerator = CreateEnumerator();
        enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out IMMDeviceCollection devices);
        devices.GetCount(out uint count);

        for (uint i = 0; i < count; i++)
        {
            devices.Item(i, out IMMDevice device);
            string channel = ReadName(device);
            if (HomeDeckAudioFilter.IsNoiseEndpoint(channel))
                continue;

            foreach (HomeDeckAudioTarget session in EnumerateSessions(device, channel, page))
            {
                if (session.SystemSounds || string.IsNullOrWhiteSpace(session.ProcessName))
                    continue;

                if (MergeSession(list, page, session))
                    continue;

                list.Add(session);
            }
        }
    }

    public static string DefaultEndpointId()
    {
        var enumerator = CreateEnumerator();
        enumerator.GetDefaultAudioEndpoint(ERender, 1, out IMMDevice device);
        device.GetId(out string id);
        return id;
    }

    public static string DefaultCaptureId()
    {
        try
        {
            var enumerator = CreateEnumerator();
            enumerator.GetDefaultAudioEndpoint(ECapture, 1, out IMMDevice device);
            device.GetId(out string id);
            return id;
        }
        catch
        {
            return null;
        }
    }

    public static float GetEndpointVolume(string id)
    {
        if (!TryFindDevice(id, out IMMDevice device) || !TryEndpointVolume(device, out var vol))
            return 0;
        vol.GetMasterVolumeLevelScalar(out float value);
        return value;
    }

    public static bool GetEndpointMute(string id)
    {
        if (!TryFindDevice(id, out IMMDevice device) || !TryEndpointVolume(device, out var vol))
            return false;
        vol.GetMute(out bool muted);
        return muted;
    }

    public static bool SetEndpointVolume(string id, float volume)
    {
        if (!TryFindDevice(id, out IMMDevice device) || !TryEndpointVolume(device, out var vol))
            return false;
        vol.SetMasterVolumeLevelScalar(volume, Guid.Empty);
        return true;
    }

    public static bool SetEndpointMute(string id, bool muted)
    {
        if (!TryFindDevice(id, out IMMDevice device) || !TryEndpointVolume(device, out var vol))
            return false;
        vol.SetMute(muted, Guid.Empty);
        return true;
    }

    public static bool SetSessionVolume(string sessionId, float volume)
    {
        return MutateMatchingSessions(sessionId, simple => simple.SetMasterVolume(volume, Guid.Empty));
    }

    public static bool SetSessionMute(string sessionId, bool muted)
    {
        return MutateMatchingSessions(sessionId, simple => simple.SetMute(muted, Guid.Empty));
    }

    private static bool MutateMatchingSessions(string sessionId, Action<ISimpleAudioVolume> action)
    {
        string processName = null;
        string displayName = null;
        foreach (var (_, session, _) in AllSessions())
        {
            session.GetSessionInstanceIdentifier(out string id);
            if (!string.Equals(id, sessionId, StringComparison.OrdinalIgnoreCase))
                continue;
            session.GetProcessId(out uint pid);
            session.GetDisplayName(out displayName);
            processName = ProcessNameOf(pid);
            break;
        }

        bool any = false;
        foreach (var (_, session, simple) in AllSessions())
        {
            session.GetSessionInstanceIdentifier(out string id);
            session.GetProcessId(out uint pid);
            session.GetDisplayName(out string display);
            string process = ProcessNameOf(pid);
            bool match = string.Equals(id, sessionId, StringComparison.OrdinalIgnoreCase) ||
                         HomeDeckSessionMatch.SameApp(processName, displayName, process, display);
            if (!match) continue;
            action(simple);
            any = true;
        }

        return any;
    }

    private static string ProcessNameOf(uint pid)
    {
        if (pid == 0) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool MergeSession(List<HomeDeckAudioTarget> list, HomeDeckAudioFlow page, HomeDeckAudioTarget session)
    {
        int index = list.FindIndex(t =>
            t.Kind == HomeDeckAudioKind.Session &&
            t.Flow == page &&
            HomeDeckSessionMatch.SameApp(t.ProcessName, t.Name, session.ProcessName, session.Name));
        if (index < 0) return false;

        HomeDeckAudioTarget current = list[index];
        var ids = new List<string>();
        if (current.SessionIds is { Length: > 0 }) ids.AddRange(current.SessionIds);
        else if (!string.IsNullOrWhiteSpace(current.Id)) ids.Add(current.Id);
        if (!string.IsNullOrWhiteSpace(session.Id) &&
            !ids.Exists(id => string.Equals(id, session.Id, StringComparison.OrdinalIgnoreCase)))
            ids.Add(session.Id);

        list[index] = new HomeDeckAudioTarget
        {
            Kind = current.Kind,
            Flow = current.Flow,
            Id = current.Id,
            SessionIds = ids.ToArray(),
            Name = current.Name,
            Channel = current.Channel,
            ProcessName = current.ProcessName,
            ProcessId = current.ProcessId,
            IconPath = current.IconPath,
            Volume = Math.Max(current.Volume, session.Volume),
            Muted = current.Muted && session.Muted,
            Running = current.Running || session.Running,
            SystemSounds = current.SystemSounds
        };
        return true;
    }

    private static IEnumerable<(IMMDevice Device, IAudioSessionControl2 Session, ISimpleAudioVolume Volume)> AllSessions()
    {
        var enumerator = CreateEnumerator();
        foreach (int flow in new[] { ERender, ECapture })
        {
        enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out IMMDeviceCollection devices);
        devices.GetCount(out uint count);
        for (uint i = 0; i < count; i++)
        {
            devices.Item(i, out IMMDevice device);
            string name = ReadName(device);
            if (HomeDeckAudioFilter.IsNoiseEndpoint(name)) continue;

            Guid iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object obj);
            if (obj is not IAudioSessionManager2 manager) continue;
            manager.GetSessionEnumerator(out IAudioSessionEnumerator sessions);
            sessions.GetCount(out int sessionCount);
            for (int s = 0; s < sessionCount; s++)
            {
                sessions.GetSession(s, out IAudioSessionControl control);
                if (control is not IAudioSessionControl2 session) continue;
                if (control is not ISimpleAudioVolume volume) continue;
                yield return (device, session, volume);
            }
        }
        }
    }

    private static IEnumerable<HomeDeckAudioTarget> EnumerateSystemSounds()
    {
        var enumerator = CreateEnumerator();
        enumerator.EnumAudioEndpoints(ERender, DeviceStateActive, out IMMDeviceCollection devices);
        devices.GetCount(out uint count);
        for (uint i = 0; i < count; i++)
        {
            devices.Item(i, out IMMDevice device);
            foreach (HomeDeckAudioTarget session in EnumerateSessions(device, "System", HomeDeckAudioFlow.System))
            {
                if (session.SystemSounds)
                    yield return session;
            }
        }
    }

    private static IEnumerable<HomeDeckAudioTarget> EnumerateSessions(IMMDevice device, string channel,
        HomeDeckAudioFlow flow)
    {
        Guid iid = typeof(IAudioSessionManager2).GUID;
        device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object obj);
        if (obj is not IAudioSessionManager2 manager) yield break;
        manager.GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        sessions.GetCount(out int count);
        for (int i = 0; i < count; i++)
        {
            sessions.GetSession(i, out IAudioSessionControl control);
            if (control is not IAudioSessionControl2 session || control is not ISimpleAudioVolume volume)
                continue;

            bool systemSounds = session.IsSystemSoundsSession() == 0;
            session.GetProcessId(out uint pid);
            session.GetSessionInstanceIdentifier(out string id);
            session.GetDisplayName(out string display);
            session.GetIconPath(out string iconPath);
            volume.GetMasterVolume(out float level);
            volume.GetMute(out bool muted);

            string processName = null;
            string name = display;
            if (pid != 0)
            {
                try
                {
                    using var process = Process.GetProcessById((int)pid);
                    processName = process.ProcessName;
                    if (string.IsNullOrWhiteSpace(name))
                        name = process.MainWindowTitle;
                    if (string.IsNullOrWhiteSpace(name))
                        name = process.ProcessName;
                }
                catch (ArgumentException)
                {
                    // Process exited.
                }
            }

            if (systemSounds)
                name = "System Sounds";
            else if (string.IsNullOrWhiteSpace(name))
                name = processName ?? "App";
            else
                name = HomeDeckAudioNames.Clean(name);

            yield return new HomeDeckAudioTarget
            {
                Kind = HomeDeckAudioKind.Session,
                Flow = systemSounds ? HomeDeckAudioFlow.System : flow,
                Id = id,
                SessionIds = string.IsNullOrWhiteSpace(id) ? [] : [id],
                Name = name,
                Channel = ShortChannel(channel),
                ProcessName = processName,
                ProcessId = (int)pid,
                IconPath = iconPath,
                Volume = level,
                Muted = muted,
                Running = true,
                SystemSounds = systemSounds
            };
        }
    }

    private static bool TryFindDevice(string id, out IMMDevice device)
    {
        device = null;
        var enumerator = CreateEnumerator();
        if (string.IsNullOrWhiteSpace(id))
        {
            enumerator.GetDefaultAudioEndpoint(ERender, 1, out device);
            return device != null;
        }

        enumerator.GetDevice(id, out device);
        return device != null;
    }

    private static bool TryEndpointVolume(IMMDevice device, out IAudioEndpointVolume volume)
    {
        volume = null;
        Guid iid = typeof(IAudioEndpointVolume).GUID;
        device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object obj);
        volume = obj as IAudioEndpointVolume;
        return volume != null;
    }

    private static string ReadName(IMMDevice device)
    {
        device.OpenPropertyStore(0, out IPropertyStore store);
        var key = new PROPERTYKEY
        {
            FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
            PropertyId = 14
        };
        store.GetValue(ref key, out PROPVARIANT value);
        return value.GetString() ?? "Output";
    }

    private static string ShortChannel(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        int paren = name.IndexOf(" (", StringComparison.Ordinal);
        return paren > 0 ? name[..paren] : name;
    }

    private static IMMDeviceEnumerator CreateEnumerator() =>
        (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        void OpenPropertyStore(int access, out IPropertyStore properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public short vt;
        [FieldOffset(8)] public IntPtr pointer;

        public string GetString() => vt == 31 && pointer != IntPtr.Zero ? Marshal.PtrToStringUni(pointer) : null;
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr notify);
        void UnregisterControlChangeNotify(IntPtr notify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float level, Guid context);
        void SetMasterVolumeLevelScalar(float level, Guid context);
        void GetMasterVolumeLevel(out float level);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float level, Guid context);
        void SetChannelVolumeLevelScalar(uint channel, float level, Guid context);
        void GetChannelVolumeLevel(uint channel, out float level);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid context);
        void GetMute(out bool mute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr session, uint flags, out IAudioSessionControl control);
        void GetSimpleAudioVolume(IntPtr session, uint flags, out ISimpleAudioVolume volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        void GetState(out int state);
        void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, Guid context);
        void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, Guid context);
        void GetGroupingParam(out Guid grouping);
        void SetGroupingParam(Guid grouping, Guid context);
        void RegisterAudioSessionNotification(IntPtr notify);
        void UnregisterAudioSessionNotification(IntPtr notify);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out int state);
        void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, Guid context);
        void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, Guid context);
        void GetGroupingParam(out Guid grouping);
        void SetGroupingParam(Guid grouping, Guid context);
        void RegisterAudioSessionNotification(IntPtr notify);
        void UnregisterAudioSessionNotification(IntPtr notify);
        void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        void SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, Guid context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid context);
        void GetMute(out bool mute);
    }
}
#endif
