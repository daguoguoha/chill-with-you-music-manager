// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bulbul;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace ChillNeteasePlaylist
{
    public sealed partial class Plugin
    {
        const AudioTag CloudTag = (AudioTag)(1 << 20);
        const string CloudPrefix = "netease:";
        readonly object nativeGate = new object();
        readonly Dictionary<string, Song> nativeSongs = new Dictionary<string, Song>();
        readonly List<GameAudioInfo> nativeClips = new List<GameAudioInfo>();
        readonly Dictionary<AudioClip, DecodedAudio> streamingClips = new Dictionary<AudioClip, DecodedAudio>();
        readonly List<GameObject> nativeButtons = new List<GameObject>();
        MusicTagListUI nativeTagUI;
        int nativeMenuVersion = -1, nativeLoadVersion;
        bool nativeDelivering, classicUnavailable;
        float nativeNextCheck, nativeNoticeUntil;
        string nativeNoticeMessage;
        void NativeNotice(string message, float seconds)
        { status = message; nativeNoticeMessage = message; nativeNoticeUntil = Time.realtimeSinceStartup + seconds; }
        static bool IsCloud(GameAudioInfo info) { return info != null && info.UUID != null && info.UUID.StartsWith(CloudPrefix, StringComparison.Ordinal); }
        MusicService NativeService { get { return MusicService as MusicService; } }

        void SetupNative()
        {
            SetupNativeLyrics();
            harmony.Patch(AccessTools.Method(typeof(GameAudioInfo), "GetAudioClip"), prefix: new HarmonyMethod(typeof(Plugin), "NativeGetClip"));
            harmony.Patch(AccessTools.Method(typeof(MusicService), "PlayArugumentMusic"), prefix: new HarmonyMethod(typeof(Plugin), "NativePlayArgument"));
            harmony.Patch(AccessTools.Method(typeof(MusicService), "PlayMusicInPlaylist"), prefix: new HarmonyMethod(typeof(Plugin), "NativePlayIndex"));
            foreach (string name in new[] { "PlayNextMusic", "PlayBackMusic", "Stop" })
                harmony.Patch(AccessTools.Method(typeof(MusicService), name), prefix: new HarmonyMethod(typeof(Plugin), "NativeCancelSelection"));
            harmony.Patch(AccessTools.Method(typeof(MusicTagListUI), "Setup"), postfix: new HarmonyMethod(typeof(Plugin), "NativeTagSetup"));
            harmony.Patch(AccessTools.Method(typeof(MusicTagListUI), "SetTitle"), prefix: new HarmonyMethod(typeof(Plugin), "NativeTagTitle"));
            harmony.Patch(AccessTools.Method(typeof(MusicTagListUI), "<Setup>b__7_1"), prefix: new HarmonyMethod(typeof(Plugin), "NativeOriginalTag"));
            harmony.Patch(AccessTools.Method(typeof(MusicSettingV2), "SaveReady"), postfix: new HarmonyMethod(typeof(Plugin), "NativeSaveReady"));
            // These three lists belong to the game save. Cloud IDs remain runtime-only.
            harmony.Patch(AccessTools.Method(typeof(SaveDataManager), "SaveMusicSetting"), prefix: new HarmonyMethod(typeof(Plugin), "NativeSavePrefix"), finalizer: new HarmonyMethod(typeof(Plugin), "NativeSaveFinalizer"));
            harmony.Patch(AccessTools.Method(typeof(MusicService), "SetShuffle"), transpiler: new HarmonyMethod(typeof(Plugin), "NativeShuffleBounds"));
            harmony.Patch(AccessTools.Method(typeof(MusicService), "SetShuffle"), transpiler: new HarmonyMethod(typeof(Plugin), "NativeShuffleDisplaySource"));
            harmony.Patch(AccessTools.Method(typeof(MusicService), "<Setup>b__62_0"), transpiler: new HarmonyMethod(typeof(Plugin), "NativeShuffleDisplaySource"));
            var nextState=(System.Runtime.CompilerServices.AsyncStateMachineAttribute)System.Attribute.GetCustomAttribute(AccessTools.Method(typeof(MusicService), "GetNextGameAudio"),typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute));
            harmony.Patch(AccessTools.Method(nextState.StateMachineType,"MoveNext"),transpiler:new HarmonyMethod(typeof(Plugin),"NativeShufflePlayback"));
            harmony.Patch(AccessTools.Method(typeof(MusicPlayListView), "ScrollToPlayingMusic"), prefix: new HarmonyMethod(typeof(Plugin), "NativeFocusPlaying"));
            harmony.Patch(AccessTools.Method(typeof(MusicPlayListView), "ViewPlayList"), postfix: new HarmonyMethod(typeof(Plugin), "NativeFocusRebuilt"));
            foreach(string name in new[] { "OnChangeMusic", "ActivatePlayList" })
                harmony.Patch(AccessTools.Method(typeof(MusicUI), name), postfix: new HarmonyMethod(typeof(Plugin), "NativeFocusChanged"));
            SetupProgressiveAudio();
            Logger.LogInfo("原生网易云播放器接口已接入。");
        }
        static void NativeTagSetup(MusicTagListUI __instance) { if (Instance != null) { Instance.nativeTagUI = __instance; Instance.nativeMenuVersion = -1; } }
        static bool NativeTagTitle(MusicTagListUI __instance, AudioTag? __0)
        {
            if (Instance == null || !SaveDataManager.HasInstance) return true;
            AudioTag tag = __0 ?? SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value;
            if ((tag & CloudTag) == 0) return true;
            object pulldown = AccessTools.Field(typeof(MusicTagListUI), "_pulldown").GetValue(__instance);
            AccessTools.Method(pulldown.GetType(), "ChangeSelectContentText").Invoke(pulldown, new object[] { "网易云 · " + Instance.selectedPlaylistTitle });
            return false;
        }
        static void NativeOriginalTag()
        {
            if (SaveDataManager.HasInstance && (SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value & CloudTag) != 0)
                SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value = (AudioTag)0;
        }
        static void NativeSaveReady(MusicSettingV2 __instance)
        {
            AudioTag tag = (AudioTag)AccessTools.Field(typeof(MusicSettingV2), "_audioTagForSave").GetValue(__instance);
            if ((tag & CloudTag) != 0) AccessTools.Field(typeof(MusicSettingV2), "_audioTagForSave").SetValue(__instance, AudioTag.All);
            __instance.PlaylistOrder.RemoveAll(IsCloudId);
            __instance.FavoriteAudioUUIDs.RemoveAll(IsCloudId);
            __instance.ExcludedFromPlaylistUUIDs.RemoveAll(IsCloudId);
        }
        static bool IsCloudId(string id) { return id != null && id.StartsWith(CloudPrefix, StringComparison.Ordinal); }
        sealed class CloudSaveState { public MusicSettingV2 Setting; public List<string> Order, Favorite, Excluded; }
        static void NativeSavePrefix(out CloudSaveState __state)
        {
            __state = null;
            if (!SaveDataManager.HasInstance) return;
            MusicSettingV2 s = SaveDataManager.Instance.MusicSetting;
            if (s == null) return;
            __state = new CloudSaveState { Setting = s, Order = s.PlaylistOrder, Favorite = s.FavoriteAudioUUIDs, Excluded = s.ExcludedFromPlaylistUUIDs };
            s.PlaylistOrder = s.PlaylistOrder.Where(id => !IsCloudId(id)).ToList();
            s.FavoriteAudioUUIDs = s.FavoriteAudioUUIDs.Where(id => !IsCloudId(id)).ToList();
            s.ExcludedFromPlaylistUUIDs = s.ExcludedFromPlaylistUUIDs.Where(id => !IsCloudId(id)).ToList();
        }
        static Exception NativeSaveFinalizer(Exception __exception, CloudSaveState __state)
        {
            if (__state != null) { __state.Setting.PlaylistOrder = __state.Order; __state.Setting.FavoriteAudioUUIDs = __state.Favorite; __state.Setting.ExcludedFromPlaylistUUIDs = __state.Excluded; }
            return __exception;
        }
        static bool NativeGetClip(GameAudioInfo __instance, CancellationToken __0, ref UniTask<AudioClip> __result)
        {
            if (!IsCloud(__instance) || Instance == null) return true;
            var completion = new UniTaskCompletionSource<AudioClip>();
            Instance.StartCoroutine(Instance.NativeQueueClip(__instance, __0, completion));
            __result = completion.Task;
            return false;
        }
        IEnumerator NativeQueueClip(GameAudioInfo info, CancellationToken cancellation, UniTaskCompletionSource<AudioClip> completion)
        {
            var loading = BeginNativeLoad(info, cancellation);
            int version = nativeLoadVersion;
            while (loading.Status == UniTaskStatus.Pending) yield return null;
            AudioClip clip = null;
            try { clip = loading.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { completion.TrySetCanceled(); yield break; }
            catch (SongUnavailableException)
            {
                if (version == nativeLoadVersion) NativeNotice("已跳过「" + info.Title + "」：网易云暂无可用音源。", 8);
                Logger.LogWarning("切歌跳过暂无音源的歌曲：" + info.Title);
                // The native queue already searches at most CurrentPlayList.Count entries.
                // Returning null lets that bounded loop continue in the requested direction.
            }
            catch (Exception error)
            {
                Logger.LogWarning(PlaybackFailure.Diagnostic(CloudSongId(info), error));
                if (PlaybackFailure.StopQueue(error))
                {
                    if (version == nativeLoadVersion) NativeNotice("已停止自动跳曲：" + error.Message + " 请稍后重新点播。", 15);
                    completion.TrySetCanceled(); yield break;
                }
                if (version == nativeLoadVersion) NativeNotice("已跳过「" + info.Title + "」：" + error.Message, 10);
            }
            if (!SongRequestPolicy.CanDeliver(version, nativeLoadVersion, destroying, cancellation.IsCancellationRequested))
            { completion.TrySetCanceled(); yield break; }
            completion.TrySetResult(clip);
        }
        static bool NativePlayArgument(MusicService __instance, GameAudioInfo __0, MusicChangeKind __1)
        {
            if (Instance == null || Instance.nativeDelivering) return true;
            if (!IsCloud(__0)) { Instance.nativeLoadVersion++; Instance.pendingAudio = null; Instance.CancelNativePrefetch(); return true; }
            if (__0.AudioClip != null) { Instance.nativeLoadVersion++; Instance.pendingAudio = null; Instance.CancelNativePrefetch(); return true; }
            Instance.StartCoroutine(Instance.NativeSelect(__0, __1));
            return false;
        }
        static bool NativePlayIndex(MusicService __instance, int __0, ref bool __result)
        {
            if (Instance == null || __0 < 0 || __0 >= __instance.CurrentPlayList.Count) return true;
            GameAudioInfo info = __instance.CurrentPlayList[__0];
            if (!IsCloud(info)) { Instance.nativeLoadVersion++; return true; }
            Instance.StartCoroutine(Instance.NativeSelect(info, (MusicChangeKind)1));
            __result = true;
            return false;
        }
        static void NativeCancelSelection()
        {
            if (Instance == null || Instance.nativeDelivering) return;
            Instance.nativeLoadVersion++; Instance.pendingAudio = null;
            if (Instance.prefetchPromoted) Instance.CancelNativePrefetch();
        }
        IEnumerator NativeSelect(GameAudioInfo info, MusicChangeKind kind)
        {
            float selectedAt = Time.realtimeSinceStartup;
            bool cached = info.AudioClip != null;
            MusicService service = NativeService;
            if (service == null) yield break;
            CancellationTokenSource previous = AccessTools.Field(typeof(MusicService), "audioLoadCancellation").GetValue(service) as CancellationTokenSource;
            if (previous != null) { try { previous.Cancel(); } catch (ObjectDisposedException) { } }
            UniTask<AudioClip> loading = BeginNativeLoad(info, CancellationToken.None);
            int version = nativeLoadVersion;
            while (loading.Status == UniTaskStatus.Pending) yield return null;
            AudioClip result = null;
            try { result = loading.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { yield break; }
            catch (Exception ex)
            {
                if (version == nativeLoadVersion && !destroying)
                {
                    Logger.LogWarning(PlaybackFailure.Diagnostic(CloudSongId(info), ex));
                    if (PlaybackFailure.StopQueue(ex))
                    { NativeNotice("已停止自动跳曲：" + ex.Message + " 请稍后重新点播。", 15); yield break; }
                    NativeNotice("已跳过「" + info.Title + "」：" + ex.Message, 10);
                    var list = service.CurrentPlayList;
                    int selected = list.IndexOf(info);
                    if (selected >= 0 && list.Count > 1)
                        service.PlayNextMusic(NativeFailureOffset(service,info), kind).Forget();
                }
                yield break;
            }
            if (result == null || nativeLoadVersion != version || destroying) yield break;
            nativeDelivering = true;
            try { service.PlayArugumentMusic(info, kind); service.IsPause = false; }
            finally { nativeDelivering = false; }
            Logger.LogInfo("原生播放器开始播放网易云歌曲：" + info.Title);
            Logger.LogInfo("网易云切歌完成 cache=" + (cached ? "hit" : "miss") + " elapsedMs=" + ((Time.realtimeSinceStartup - selectedAt) * 1000).ToString("F0"));
        }
        UniTask<AudioClip> BeginNativeLoad(GameAudioInfo info, CancellationToken cancellation)
        {
            ProgressiveAudio cachedStream;
            if (info.AudioClip != null && progressiveClips.TryGetValue(info.AudioClip, out cachedStream) && cachedStream.Failure != null)
            { ReleaseNativeClip(info); nativeClips.Remove(info); }
            pendingAudio = info;
            int version = ++nativeLoadVersion;
            if (prefetchInfo == info && prefetchCompletion != null && prefetchCompletion.Task.Status == UniTaskStatus.Pending)
            {
                prefetchPromoted = true; prefetchSelectionVersion = version; prefetchSelectionCancellation = cancellation;
                Logger.LogInfo("网易云预载复用 inFlight=true"); return prefetchCompletion.Task;
            }
            CancelNativePrefetch();
            if (info.AudioClip != null) { nativeClips.Remove(info); nativeClips.Add(info); return UniTask.FromResult(info.AudioClip); }
            UniTaskCompletionSource<AudioClip> completion = new UniTaskCompletionSource<AudioClip>();
            StartCoroutine(NativeLoadClip(info, cancellation, version, completion));
            return completion.Task;
        }
        static long CloudSongId(GameAudioInfo info)
        { long id; return info != null && info.UUID != null && long.TryParse(info.UUID.Substring(CloudPrefix.Length), out id) ? id : 0; }
        IEnumerator NativeLoadClip(GameAudioInfo info, CancellationToken cancellation, int version, UniTaskCompletionSource<AudioClip> completion, bool background = false)
        {
            // Unity otherwise stops an iterator on an unexpected exception and leaves
            // its UniTask pending forever. Every exit must complete or cancel it.
            IEnumerator worker = NativeLoadClipCore(info, cancellation, version, completion, background);
            try
            {
                while (true)
                {
                    bool more; object current;
                    try { more = worker.MoveNext(); current = more ? worker.Current : null; }
                    catch (OperationCanceledException) { completion.TrySetCanceled(); yield break; }
                    catch (Exception error)
                    {
                        completion.TrySetException(new PlaybackFailure("加载", error.GetType().Name + "_" + error.HResult.ToString("X8"), "处理音频未完成，请重试。", false));
                        yield break;
                    }
                    if (!more) yield break;
                    yield return current;
                }
            }
            finally
            {
                var disposable = worker as IDisposable;
                if (disposable != null) disposable.Dispose();
                if (completion.Task.Status == UniTaskStatus.Pending) completion.TrySetCanceled();
                if (completion.Task.Status != UniTaskStatus.Succeeded && pendingAudio == info &&
                    (background ? prefetchInfo == info && prefetchPromoted : version == nativeLoadVersion)) pendingAudio = null;
            }
        }
        IEnumerator NativeLoadClipCore(GameAudioInfo info, CancellationToken cancellation, int version, UniTaskCompletionSource<AudioClip> completion, bool background = false)
        {
            Song song;
            if (!nativeSongs.TryGetValue(info.UUID, out song)) { completion.TrySetException(new PlaybackFailure("取地址", "STALE_QUEUE", "歌单条目已过期，请重新打开歌单。", false)); yield break; }
            Func<bool> canceled = delegate { return destroying || cancellation.IsCancellationRequested ||
                (background ? PrefetchSelectionCanceled(info) : version != nativeLoadVersion); };
            Func<bool> quiet = delegate { return background && !prefetchPromoted; };
            byte[] encoded = null;
            SongUrl url = null;
            string format = "";
            // A retry always resolves a fresh signed URL, including after 403/404/410.
            // Maximum three downloads; unavailable/unsupported tracks do not loop.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (canceled()) { completion.TrySetCanceled(); yield break; }
                if (!quiet()) status = "正在获取音源「" + song.name + "」…" + (attempt == 0 ? "" : "（重试 " + attempt + "/2）");
                Task<SongUrl> urlTask = Task.Factory.StartNew(delegate { return SongRequestPolicy.Resolve(
                    delegate
                    {
                        lock (nativeGate)
                        {
                            try { return JsonConvert.DeserializeObject<SongUrl>(Bridge.SongURL(song.id)); }
                            catch (JsonException) { throw new PlaybackFailure("取地址", "RESPONSE", "网易云返回的歌曲响应无效。", true); }
                        }
                    }, canceled, delegate { Thread.Sleep(500); }); });
                while (!urlTask.IsCompleted)
                {
                    if (canceled()) { completion.TrySetCanceled(); yield break; }
                    yield return null;
                }
                if (canceled() || urlTask.IsCanceled) { completion.TrySetCanceled(); yield break; }
                if (urlTask.IsFaulted) { completion.TrySetException(urlTask.Exception.GetBaseException()); yield break; }
                url = urlTask.Result;
                if (url == null || !Rules.IsMusicUrl(url.url))
                { completion.TrySetException(new PlaybackFailure("取地址", "INVALID_URL", "网易云没有返回可接受的音频地址。", false)); yield break; }
                format = (url.type ?? "").Trim().ToLowerInvariant();
                if (format != "mp3" && format != "m4a" && format != "aac" && format != "flac")
                { completion.TrySetException(new PlaybackFailure("取地址", "UNSUPPORTED_FORMAT", "音频格式不受支持。", false)); yield break; }
                if (url.size > 64L * 1024 * 1024)
                { completion.TrySetException(new PlaybackFailure("下载", "SIZE_LIMIT", "音频超过 64 MB，请选择较短曲目。", false)); yield break; }
                if ((background || progressivePlayback.Value || classicUnavailable) && ClassicPlaybackPolicy.CanStream(format, url.isTrial, song.duration))
                {
                    IEnumerator progressive = NativeProgressiveClip(info, song, url, canceled, completion, quiet);
                    try { while (progressive.MoveNext()) yield return progressive.Current; }
                    finally { var disposable = progressive as IDisposable; if (disposable != null) disposable.Dispose(); }
                    yield break;
                }
                PlaybackFailure failure = null;
                bool systemDownload = background || progressivePlayback.Value || classicUnavailable;
                if (!systemDownload)
                {
                    var classic = new TaskCompletionSource<byte[]>();
                    IEnumerator transfer = ClassicDownload(song, url, canceled, classic, quiet);
                    try { while (transfer.MoveNext()) yield return transfer.Current; }
                    finally { var disposable = transfer as IDisposable; if (disposable != null) disposable.Dispose(); }
                    if (classic.Task.IsCanceled || canceled()) { completion.TrySetCanceled(); yield break; }
                    if (classic.Task.IsFaulted) failure = classic.Task.Exception.GetBaseException() as PlaybackFailure ?? new PlaybackFailure("下载", "NETWORK_IO", "音频连接未完成。", true);
                    else encoded = classic.Task.Result;
                    systemDownload = ClassicPlaybackPolicy.Compatibility(failure);
                    if (systemDownload)
                    {
                        classicUnavailable = true;
                        if (failure.Code == "BUFFER_FALLBACK") Logger.LogInfo("网易云播放通道 switchedTo=buffered reason=CLASSIC_BUDGET");
                        else Logger.LogWarning(PlaybackFailure.Diagnostic(song.id, failure) + " compatibility=true");
                    }
                    if (systemDownload && ClassicPlaybackPolicy.CanStream(format, url.isTrial, song.duration))
                    {
                        IEnumerator compatible = NativeProgressiveClip(info, song, url, canceled, completion, quiet);
                        try { while (compatible.MoveNext()) yield return compatible.Current; }
                        finally { var disposable = compatible as IDisposable; if (disposable != null) disposable.Dispose(); }
                        yield break;
                    }
                }
                if (systemDownload) using (var downloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    failure = null;
                    CancellationToken downloadToken = downloadCancellation.Token;
                    long downloaded = 0;
                    Task<byte[]> download = Task.Factory.StartNew(delegate { return AudioDownload.Read(url.url, downloadToken, url.size, delegate(long bytes) { Interlocked.Exchange(ref downloaded, bytes); }); });
                    download.ContinueWith(delegate(Task<byte[]> task) { var observed = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    float nextProgress = 0;
                    try
                    {
                        while (!download.IsCompleted)
                        {
                            if (canceled()) { downloadCancellation.Cancel(); completion.TrySetCanceled(); yield break; }
                            if (!quiet() && Time.realtimeSinceStartup >= nextProgress)
                            {
                                nextProgress = Time.realtimeSinceStartup + 0.25f;
                                long bytes = Interlocked.Read(ref downloaded);
                                status = "正在下载「" + song.name + "」 " + (bytes / 1048576d).ToString("F1")
                                    + (url.size > 0 ? " / " + (url.size / 1048576d).ToString("F1") : "") + " MB"
                                    + (attempt == 0 ? "" : "（重试 " + attempt + "/2）");
                            }
                            yield return null;
                        }
                        if (canceled()) { completion.TrySetCanceled(); yield break; }
                        if (download.IsFaulted)
                        {
                            Exception error = download.Exception.GetBaseException();
                            if (error is OperationCanceledException) { completion.TrySetCanceled(); yield break; }
                            failure = error as PlaybackFailure ?? new PlaybackFailure("下载", "NETWORK_IO", "音频网络连接未完成，请稍后重试。", true);
                        }
                        else if (download.IsCanceled) { completion.TrySetCanceled(); yield break; }
                        else encoded = download.Result;
                    }
                    finally { downloadCancellation.Cancel(); }
                }
                if (failure == null) break;
                Logger.LogWarning(PlaybackFailure.Diagnostic(song.id, failure) + " attempt=" + (attempt + 1) + "/3");
                if (!failure.Retryable || attempt == 2 || quiet()) { completion.TrySetException(failure); yield break; }
                encoded = null;
                float retryAt = Time.realtimeSinceStartup + (attempt + 1) * 0.5f;
                while (Time.realtimeSinceStartup < retryAt)
                { if (canceled()) { completion.TrySetCanceled(); yield break; } yield return null; }
            }
            if (!quiet()) status = "正在解码「" + song.name + "」…";
            Task<DecodedAudio> decode = Task.Factory.StartNew(delegate { return AudioDecoder.Decode(encoded, format, canceled); });
            // Observe completion even when the user selects another song; the worker deletes its temporary file.
            while (!decode.IsCompleted) yield return null;
            if (decode.IsFaulted)
            {
                Exception error = decode.Exception.GetBaseException();
                if (error is OperationCanceledException) completion.TrySetCanceled();
                else completion.TrySetException(PlaybackFailure.Decode(error, format));
                yield break;
            }
            DecodedAudio pcm = decode.Result;
            if (canceled())
            { pcm.Dispose(); completion.TrySetCanceled(); yield break; }
            AudioClip clip = null;
            try
            {
                if (pcm.IsStreaming)
                {
                    clip = AudioClip.Create(CloudPrefix + song.id, pcm.Frames, pcm.Channels, pcm.SampleRate, true, pcm.Read, pcm.Seek);
                    if (clip == null) throw new InvalidOperationException("游戏无法创建流式音频。");
                    streamingClips.Add(clip, pcm);
                }
                else
                {
                    clip = AudioClip.Create(CloudPrefix + song.id, pcm.Frames, pcm.Channels, pcm.SampleRate, false);
                    if (clip == null || !clip.SetData(pcm.Samples, 0)) throw new InvalidOperationException("游戏无法接收解码音频。");
                    pcm.Dispose();
                }
            }
            catch (Exception)
            {
                if (clip != null) { streamingClips.Remove(clip); Destroy(clip); }
                pcm.Dispose(); completion.TrySetException(new PlaybackFailure("创建音频", "AUDIO_CLIP", "游戏无法创建此音频，请重新点播。", false)); yield break;
            }
            clip.name = CloudPrefix + song.id;
            info.AudioClip = clip;
            nativeClips.Remove(info); nativeClips.Add(info);
            TrimNativeAudioCache(info);
            if (!quiet()) status = "已交给游戏原生播放器 · " + song.name + (url.isTrial ? "（网易云试听片段）" : "");
            completion.TrySetResult(clip);
        }
        bool audioCacheClosed;
        void CloseAudioCache()
        {
            if (audioCacheClosed) return;
            audioCacheClosed = true; destroying = true; nativeLoadVersion++; CancelNativePrefetch();
            foreach (var item in nativeClips) ReleaseNativeClip(item);
            nativeClips.Clear();
            CloseProgressiveAudio();
            AudioTemporaryFiles.Cleanup(System.IO.Path.GetTempPath());
        }
        void ReleaseNativeClip(GameAudioInfo info)
        {
            AudioClip clip = info.AudioClip;
            if (!object.ReferenceEquals(clip, null))
            {
                ProgressiveAudio streaming;
                if (progressiveClips.TryGetValue(clip, out streaming)) { progressiveClips.Remove(clip); streaming.Dispose(); }
                DecodedAudio source;
                if (streamingClips.TryGetValue(clip, out source)) { streamingClips.Remove(clip); source.Dispose(); }
                if (clip != null) Destroy(clip);
            }
            info.AudioClip = null;
        }
        void RegisterNativePlaylist()
        {
            MusicService service = NativeService;
            if (service == null || !SaveDataManager.HasInstance) return;
            List<GameAudioInfo> all = AccessTools.Field(typeof(MusicService), "_allMusicList").GetValue(service) as List<GameAudioInfo>;
            if (all == null) return;
            nativeLoadVersion++;
            all.RemoveAll(IsCloud);
            foreach (Song song in songs)
            {
                string id = CloudPrefix + song.id;
                nativeSongs[id] = song;
                listeningSources[id] = selectedPlaylistId;
                GameAudioInfo info = nativeClips.Find(a => a.UUID == id);
                if (info == null) info = GameAudioInfo.CreateNormal(null, CloudTag, song.name, Artists(song), id, false, "", "");
                info.IsUnlocked = true;
                all.Add(info);
            }
            // A new tag rebuilds the native observable playlist and the existing native rows.
            AccessTools.Field(typeof(MusicService), "shuffleList").SetValue(service, ShufflePolicy.Build(all, service.IsShuffle, service.PlayingMusic, delegate(int max) { return UnityEngine.Random.Range(0, max); }));
            // Rebuild once even when reopening the same tag; avoid an intermediate full native list.
            if(SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value==CloudTag)
                AccessTools.Method(typeof(MusicService),"<Setup>b__62_0").Invoke(service,new object[]{CloudTag});
            else SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value = CloudTag;
            if (nativeTagUI != null) AccessTools.Method(typeof(MusicTagListUI), "SetTitle").Invoke(nativeTagUI, new object[] { (AudioTag?)CloudTag });
            service.SetIsAllExcludedMusicFromPlaylist();
            Logger.LogInfo("原生网易云歌单已载入：" + selectedPlaylistTitle + "，" + songs.Count + " 首。");
        }
        void NativeTick()
        {
            if (Time.realtimeSinceStartup < nativeNextCheck) return;
            nativeNextCheck = Time.realtimeSinceStartup + 0.5f;
            if (nativeTagUI == null) nativeTagUI = Resources.FindObjectsOfTypeAll<MusicTagListUI>().FirstOrDefault(a => a.gameObject.scene.IsValid());
            if (nativeTagUI != null && logged && playlists.Count > 0 && nativeMenuVersion != playlists.Count)
            { BuildNativeMenu(); nativeMenuVersion = playlists.Count; }
            for (int i = 0; i < nativeButtons.Count && i < playlists.Count; i++)
            {
                if (nativeButtons[i] == null) continue;
                MusicTagListButton button = nativeButtons[i].GetComponent<MusicTagListButton>();
                if (button != null) button.SetCheck(selectedPlaylistId == playlists[i].id && SaveDataManager.HasInstance && (SaveDataManager.Instance.MusicSetting.CurrentAudioTag.Value & CloudTag) != 0);
                TMP_Text label = nativeButtons[i].transform.Find("Buttons/TagName").GetComponent<TMP_Text>();
                label.text = "网易云 · " + playlists[i].name;
            }
        }
        void BuildNativeMenu()
        {
            MusicTagListButton[] originals = (MusicTagListButton[])AccessTools.Field(typeof(MusicTagListUI), "buttons").GetValue(nativeTagUI);
            if (originals == null || originals.Length == 0) return;
            foreach (GameObject old in nativeButtons) if (old != null) Destroy(old);
            nativeButtons.Clear();
            Transform content = originals[0].transform.parent;
            foreach (Playlist playlist in playlists)
            {
                Playlist item = playlist;
                GameObject row = Instantiate(originals[0].gameObject, content);
                row.name = "NeteasePlaylist_" + item.id;
                row.SetActive(true);
                Button click = row.GetComponent<Button>();
                if (click == null) click = row.GetComponentInChildren<Button>(true);
                click.onClick.RemoveAllListeners();
                click.onClick.AddListener(delegate
                {
                    if (busy) return;
                    OpenPlaylist(item.id, item.name);
                    nativeTagUI.CloseMusicTagList(false);
                });
                TMP_Text label = row.transform.Find("Buttons/TagName").GetComponent<TMP_Text>();
                foreach (MonoBehaviour behaviour in label.GetComponents<MonoBehaviour>()) if (!(behaviour is TMP_Text)) behaviour.enabled = false;
                label.text = "网易云 · " + item.name;
                label.enableAutoSizing = false; label.overflowMode = TextOverflowModes.Ellipsis;
                nativeButtons.Add(row);
            }
            object pulldown = AccessTools.Field(typeof(MusicTagListUI), "_pulldown").GetValue(nativeTagUI);
            RectTransform outer = (RectTransform)AccessTools.Field(pulldown.GetType(), "_pullDownParentRect").GetValue(pulldown);
            if (outer.Find("NeteaseViewport") == null)
            {
                GameObject viewport = new GameObject("NeteaseViewport", typeof(RectTransform), typeof(Image), typeof(Mask));
                viewport.transform.SetParent(outer, false);
                RectTransform v = viewport.GetComponent<RectTransform>();
                v.anchorMin = Vector2.zero; v.anchorMax = Vector2.one; v.offsetMin = new Vector2(24, 15); v.offsetMax = new Vector2(-24, -60);
                viewport.GetComponent<Image>().color = new Color(1, 1, 1, 0.01f);
                viewport.GetComponent<Mask>().showMaskGraphic = false;
                content.SetParent(v, false);
                RectTransform c = (RectTransform)content;
                c.anchorMin = new Vector2(0, 1); c.anchorMax = Vector2.one; c.pivot = new Vector2(0.5f, 1); c.anchoredPosition = Vector2.zero; c.sizeDelta = Vector2.zero;
                ContentSizeFitter fit = content.GetComponent<ContentSizeFitter>() ?? content.gameObject.AddComponent<ContentSizeFitter>();
                fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                ScrollRect scroll = outer.GetComponent<ScrollRect>() ?? outer.gameObject.AddComponent<ScrollRect>();
                scroll.viewport = v; scroll.content = c; scroll.horizontal = false; scroll.vertical = true; scroll.scrollSensitivity = 35; scroll.movementType = ScrollRect.MovementType.Clamped;
                AccessTools.Field(pulldown.GetType(), "_openPullDownSizeDeltaY").SetValue(pulldown, 420f);
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)content);
            Logger.LogInfo("原生下拉列表已加入 " + nativeButtons.Count + " 个网易云歌单。");
        }
        void NativePlayFromPanel(Song[] list, int index)
        {
            SessionManualSelection();
            if (busy || index < 0 || index >= list.Length) return;
            if (songs.Count != list.Length || NativeService == null || !NativeService.AllMusicList.Any(IsCloud)) RegisterNativePlaylist();
            GameAudioInfo info = NativeService == null ? null : NativeService.AllMusicList.FirstOrDefault(a => a.UUID == CloudPrefix + list[index].id);
            if (info == null) return;
            queue = list; current = index; currentName = list[index].Label;
            StartCoroutine(NativeSelect(info, (MusicChangeKind)1));
            SetMusicPanelOpen(false);
        }
    }
}
