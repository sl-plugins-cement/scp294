using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LabApi.Features.Audio;
using LabApi.Features.Wrappers;
using MEC;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp079;
using PlayerRoles.PlayableScps.Scp079.Cameras;
using Qlz.Audio;
using UnityEngine;
using VoiceChat.Playbacks;
using Logger = LabApi.Features.Console.Logger;

namespace Qlz;

// Owns only SCP294 sessions. Decoding is asynchronous; speaker creation, playback,
// following and cleanup all happen on Unity's main thread through native LabAPI.
internal sealed class JiahaoAudio
{
    private const int TunedOpusBitrate = 48_000;
    private const int NativeOpusBitrate = 120_000;
    private const int OpusSetBitrateRequest = 4002;
    private const float SpatialMarginMeters = 4f;

    private static readonly Dictionary<string, Task<float[]>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<JiahaoAudio> Sessions = new();
    private static readonly object BitrateGate = new();
    private static bool _bitrateInit;
    private static FieldInfo? _transmitterEncoderField;
    private static FieldInfo? _encoderHandleField;
    private static MethodInfo? _setEncoderSetting;
    private static object? _bitrateRequest;
    private static CancellationTokenSource? lifetime;
    private static CoroutineHandle preloadMonitor;
    private SpeakerToy? speaker;
    private CoroutineHandle pending;
    private bool cancelled;

    internal static void Preload(string path)
    {
        try
        {
            if (preloadMonitor.IsValid) Timing.KillCoroutines(preloadMonitor);
            preloadMonitor = Timing.RunCoroutine(ReportPreload(GetSamples(path), path));
        }
        catch (Exception ex) { Logger.Warn("[SCP-294?] BGM preload: " + ex.GetBaseException().Message); }
    }

    private static Task<float[]> GetSamples(string path)
    {
        EmbeddedVorbis.Initialize();
        lifetime ??= new CancellationTokenSource();
        string fullPath = Path.GetFullPath(path);
        if (Cache.TryGetValue(fullPath, out Task<float[]>? cached) && cached != null && !cached.IsFaulted && !cached.IsCanceled) return cached;
        if (Cache.Count >= 4) Cache.Clear();
        CancellationToken token = lifetime.Token;
        Task<float[]> task = Task.Run(() => OggDecoder.Decode(fullPath, token), token);
        // Observe failures even if a player leaves before the pending session completes.
        task.ContinueWith(failed => { _ = failed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        Cache[fullPath] = task;
        return task;
    }

    private static IEnumerator<float> ReportPreload(Task<float[]> task, string path)
    {
        while (!task.IsCompleted) yield return Timing.WaitForOneFrame;
        if (task.IsFaulted) Logger.Warn("[SCP-294?] BGM decode: " + task.Exception?.GetBaseException().Message);
        else if (!task.IsCanceled) Logger.Info($"[SCP-294?] 内嵌 BGM 就绪：{Path.GetFileName(path)}，{task.Result.Length / 48000f:0.0} 秒。");
    }

    internal static JiahaoAudio? Start(Player player, string path, float radius, float volume)
    {
        try
        {
            Task<float[]> task = GetSamples(path);
            var session = new JiahaoAudio();
            Sessions.Add(session);
            session.pending = Timing.RunCoroutine(session.WaitForPlayback(task, player, player.LifeId, radius, volume));
            return session;
        }
        catch (Exception ex) { ReportFailure(player, ex); return null; }
    }

    private IEnumerator<float> WaitForPlayback(Task<float[]> task, Player player, int lifeId, float radius, float volume)
    {
        while (!task.IsCompleted && !cancelled) yield return Timing.WaitForOneFrame;
        pending = default;
        if (cancelled) yield break;
        if (!player.IsAlive || player.LifeId != lifeId || task.IsCanceled) { Stop(); yield break; }
        try
        {
            float[] samples = task.GetAwaiter().GetResult();
            byte id = AllocateControllerId();
            speaker = SpeakerToy.Create(player.Position, networkSpawn: false);
            speaker.ControllerId = id;
            speaker.IsStatic = false;
            speaker.SyncInterval = 0.1f;
            speaker.IsSpatial = true;
            speaker.Volume = float.IsNaN(volume) || float.IsInfinity(volume) ? 1f : Math.Max(0f, Math.Min(2f, volume));
            speaker.MaxDistance = float.IsNaN(radius) || float.IsInfinity(radius) ? 5f : Math.Max(0.1f, radius);
            speaker.MinDistance = Math.Min(1f, speaker.MaxDistance);
            // Gate spatial packets to players whose audio camera is near the speaker instead of SendToAuthenticated().
            SpeakerToy boundSpeaker = speaker;
            float hearRadiusSqr = (boundSpeaker.MaxDistance + SpatialMarginMeters) * (boundSpeaker.MaxDistance + SpatialMarginMeters);
            speaker.ValidPlayers = candidate => CanHear(candidate, boundSpeaker, hearRadiusSqr);
            TrySetBitrate(speaker.Transmitter, TunedOpusBitrate);
            speaker.Spawn();
            speaker.Play(samples, queue: false, loop: true);
            Logger.Info($"[SCP-294?] 嘉豪 BGM 播放：{player.Nickname}，音源 {id}，半径 {speaker.MaxDistance:0.0} 米。");
        }
        catch (Exception ex) { ReportFailure(player, ex); Stop(); }
    }

    internal static bool CanHear(Player? player, SpeakerToy boundSpeaker, float hearRadiusSqr)
    {
        if (player == null || boundSpeaker.IsDestroyed || player.IsHost || player.IsDummy ||
            player.ConnectionToClient == null || !player.IsPlayer || !player.IsReady)
        {
            return false;
        }

        // Follow locked spectator's camera; free-cam spectators with no target fail-open.
        Player? viewpoint = player.IsAlive ? player : player.CurrentlySpectating;
        if (viewpoint == null)
        {
            return !player.IsAlive;
        }

        if (!viewpoint.IsAlive)
        {
            return false;
        }

        Vector3 camera = viewpoint.RoleBase is ICameraController controller ? controller.CameraPosition : viewpoint.Camera.position;
        if (viewpoint.RoleBase is Scp079Role scp079)
        {
            if (!scp079.SubroutineModule.TryGetSubroutine<Scp079CurrentCameraSync>(out var sync) || !sync.TryGetCurrentCamera(out var selected))
            {
                return false;
            }

            camera = selected.CameraPosition;
        }

        return (camera - boundSpeaker.Position).sqrMagnitude <= hearRadiusSqr;
    }

    private static void TrySetBitrate(AudioTransmitter? transmitter, int bitrate)
    {
        if (transmitter == null)
        {
            return;
        }

        lock (BitrateGate)
        {
            if (!_bitrateInit)
            {
                _bitrateInit = true;
                try
                {
                    _transmitterEncoderField = typeof(AudioTransmitter).GetField("_opusEncoder", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (_transmitterEncoderField != null)
                    {
                        Type encoderType = _transmitterEncoderField.FieldType;
                        _encoderHandleField = encoderType.GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic);
                        Type? wrapperType = encoderType.Assembly.GetType("VoiceChat.Codec.OpusWrapper");
                        Type? ctlEnum = encoderType.Assembly.GetType("VoiceChat.Codec.Enums.OpusCtlSetRequest");
                        if (wrapperType != null && ctlEnum != null)
                        {
                            _setEncoderSetting = wrapperType.GetMethod(
                                "SetEncoderSetting",
                                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                null,
                                new[] { typeof(IntPtr), ctlEnum, typeof(int) },
                                null);
                            _bitrateRequest = Enum.ToObject(ctlEnum, OpusSetBitrateRequest);
                        }
                    }
                }
                catch
                {
                    _setEncoderSetting = null;
                }
            }

            if (_transmitterEncoderField == null || _encoderHandleField == null || _setEncoderSetting == null || _bitrateRequest == null)
            {
                return;
            }

            try
            {
                object? encoder = _transmitterEncoderField.GetValue(transmitter);
                if (encoder != null && _encoderHandleField.GetValue(encoder) is IntPtr handle && handle != IntPtr.Zero)
                {
                    _setEncoderSetting.Invoke(null, new[] { (object)handle, _bitrateRequest, bitrate });
                }
            }
            catch
            {
                // Fail-safe: keep native bitrate.
            }
        }
    }

    private static byte AllocateControllerId()
    {
        // Account for other plugins' native toys AND playback controllers.
        var occupied = new HashSet<byte>(SpeakerToy.List.Select(s => s.ControllerId));
        foreach (SpeakerToyPlaybackBase playback in SpeakerToyPlaybackBase.AllInstances) occupied.Add(playback.ControllerId);
        for (int id = 254; id >= 0; id--) if (!occupied.Contains((byte)id)) return (byte)id;
        throw new InvalidOperationException("没有空闲扬声器 ControllerId。");
    }

    private static void ReportFailure(Player player, Exception ex)
    {
        Logger.Warn("[SCP-294?] 嘉豪 BGM 播放失败：" + ex.GetBaseException().Message);
        Hints.Show(player, "audio-error", "嘉豪 BGM 播放失败，请查看服务器日志。", 430f, 21, 5f);
    }

    internal void Follow(Player player)
    {
        if (cancelled || speaker == null) return;
        try { speaker.Position = player.Position; }
        catch (Exception ex) { ReportFailure(player, ex); Stop(); }
    }

    internal void Stop()
    {
        if (cancelled) return;
        cancelled = true;
        Sessions.Remove(this);
        if (pending.IsValid) Timing.KillCoroutines(pending);
        pending = default;
        SpeakerToy? owned = speaker;
        speaker = null;
        if (owned == null) return;
        try
        {
            owned.Stop();
            owned.ValidPlayers = null;
            TrySetBitrate(owned.Transmitter, NativeOpusBitrate);
        }
        catch (Exception ex) { Logger.Warn("[SCP-294?] BGM stop: " + ex.GetBaseException().Message); }
        finally
        {
            try { owned.Destroy(); }
            catch (Exception ex) { Logger.Warn("[SCP-294?] BGM destroy: " + ex.GetBaseException().Message); }
        }
    }

    internal static void StopAll()
    {
        foreach (JiahaoAudio session in Sessions.ToArray()) session.Stop();
    }

    internal static void Shutdown()
    {
        StopAll();
        if (preloadMonitor.IsValid) Timing.KillCoroutines(preloadMonitor);
        preloadMonitor = default;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        Cache.Clear();
        EmbeddedVorbis.Shutdown();
    }
}
