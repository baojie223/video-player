using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal enum PlaybackState { Idle, Opening, Buffering, Playing, Paused, Stopped, Ended, Error }

internal sealed class SubtitleTrack
{
    public readonly int Id;
    public readonly string Name;

    public SubtitleTrack(int id, string name) { Id = id; Name = name; }
}

internal sealed class VlcPlayer : IDisposable
{
    private IntPtr instance;
    private IntPtr player;

    public VlcPlayer(IntPtr videoWindow)
    {
        string[] roots = { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetEnvironmentVariable("ProgramW6432") };
        bool loaded = false;
        foreach (string root in roots)
        {
            if (String.IsNullOrEmpty(root)) continue;
            string dll = Path.Combine(root, "VideoLAN", "VLC", "libvlc.dll");
            if (File.Exists(dll) && LoadLibraryEx(dll, IntPtr.Zero, 0x00001100) != IntPtr.Zero)
            {
                loaded = true;
                break;
            }
        }
        if (!loaded) throw new InvalidOperationException("找不到 VLC 播放引擎。请在默认位置安装 64 位 VLC 3.x。");

        string[] options = { "--ignore-config", "--no-video-title-show", "--no-sub-autodetect-file", "--freetype-font=Microsoft YaHei", "--sub-language=zh,zho,chi,en,eng" };
        var arguments = new IntPtr[options.Length];
        try
        {
            for (int i = 0; i < options.Length; i++) arguments[i] = Marshal.StringToHGlobalAnsi(options[i]);
            instance = libvlc_new(arguments.Length, arguments);
            if (instance == IntPtr.Zero) throw new InvalidOperationException("VLC 播放引擎启动失败。");
            player = libvlc_media_player_new(instance);
            if (player == IntPtr.Zero) throw new InvalidOperationException("无法创建 VLC 播放器。");
            AttachVideoWindow(videoWindow);
            libvlc_video_set_key_input(player, 0);
            libvlc_video_set_mouse_input(player, 0);
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            foreach (IntPtr argument in arguments) Marshal.FreeHGlobal(argument);
        }
    }

    public void AttachVideoWindow(IntPtr window) { libvlc_media_player_set_hwnd(player, window); }
    public PlaybackState State { get { return libvlc_media_player_get_state(player); } }
    public long Duration { get { return libvlc_media_player_get_length(player); } }
    public long Time { get { return libvlc_media_player_get_time(player); } }
    public bool CanSeek { get { return libvlc_media_player_is_seekable(player) != 0; } }
    public int ActiveSubtitle { get { return libvlc_video_get_spu(player); } }

    public bool Open(VideoItem item)
    {
        Stop();
        IntPtr media = libvlc_media_new_path(instance, item.FilePath);
        if (media == IntPtr.Zero) return false;
        try
        {
            libvlc_media_player_set_media(player, media);
        }
        finally { libvlc_media_release(media); }
        return libvlc_media_player_play(player) == 0;
    }

    public void SetPaused(bool paused) { libvlc_media_player_set_pause(player, paused ? 1 : 0); }
    public void Stop() { libvlc_media_player_stop(player); }
    public void Seek(long milliseconds) { libvlc_media_player_set_time(player, milliseconds); }
    public void SetVolume(int volume) { libvlc_audio_set_volume(player, volume); }
    public bool SetRate(float rate) { return libvlc_media_player_set_rate(player, rate) == 0; }
    public bool SetSubtitle(int id) { return libvlc_video_set_spu(player, id) == 0; }
    public bool AddSubtitle(string path)
    {
        return libvlc_media_player_add_slave(player, 0, new Uri(path).AbsoluteUri, true) == 0;
    }

    public List<SubtitleTrack> GetSubtitles()
    {
        var tracks = new List<SubtitleTrack>();
        IntPtr first = libvlc_video_get_spu_description(player);
        try
        {
            for (IntPtr current = first; current != IntPtr.Zero;)
            {
                var track = (TrackDescription)Marshal.PtrToStructure(current, typeof(TrackDescription));
                if (track.Id != -1) tracks.Add(new SubtitleTrack(track.Id, ReadUtf8(track.Name)));
                current = track.Next;
            }
        }
        finally { if (first != IntPtr.Zero) libvlc_track_description_list_release(first); }
        return tracks;
    }

    public void Dispose()
    {
        if (player != IntPtr.Zero)
        {
            Stop();
            libvlc_media_player_release(player);
            player = IntPtr.Zero;
        }
        if (instance != IntPtr.Zero)
        {
            libvlc_release(instance);
            instance = IntPtr.Zero;
        }
    }

    private static string ReadUtf8(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return String.Empty;
        int length = 0;
        while (Marshal.ReadByte(pointer, length) != 0) length++;
        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackDescription { public int Id; public IntPtr Name; public IntPtr Next; }

    private const string Vlc = "libvlc.dll";
    private const CallingConvention C = CallingConvention.Cdecl;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport(Vlc, CallingConvention = C)] private static extern IntPtr libvlc_new(int argc, IntPtr[] argv);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_release(IntPtr vlc);
    [DllImport(Vlc, CallingConvention = C)] private static extern IntPtr libvlc_media_player_new(IntPtr vlc);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_release(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_set_hwnd(IntPtr player, IntPtr window);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_video_set_key_input(IntPtr player, uint enabled);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_video_set_mouse_input(IntPtr player, uint enabled);
    [DllImport(Vlc, CallingConvention = C)] private static extern IntPtr libvlc_media_new_path(IntPtr vlc, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_release(IntPtr media);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_media_player_add_slave(IntPtr player, int type, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri, [MarshalAs(UnmanagedType.I1)] bool select);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_set_media(IntPtr player, IntPtr media);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_media_player_play(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_set_pause(IntPtr player, int paused);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_stop(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern PlaybackState libvlc_media_player_get_state(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern long libvlc_media_player_get_length(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern long libvlc_media_player_get_time(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_media_player_set_time(IntPtr player, long time);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_media_player_is_seekable(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_media_player_set_rate(IntPtr player, float rate);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_audio_set_volume(IntPtr player, int volume);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_video_get_spu(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern int libvlc_video_set_spu(IntPtr player, int id);
    [DllImport(Vlc, CallingConvention = C)] private static extern IntPtr libvlc_video_get_spu_description(IntPtr player);
    [DllImport(Vlc, CallingConvention = C)] private static extern void libvlc_track_description_list_release(IntPtr tracks);
}
