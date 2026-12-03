// SPDX-License-Identifier: GPL-3.0-or-later
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ChillMusicHub
{
    [BepInPlugin("local.chill.musichub", "音乐平台", "1.0.1")]
    [BepInProcess("Chill With You.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        GameObject host;

        void Awake()
        {
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += SceneReady;
            EnsureHost();
            Logger.LogInfo("音乐平台入口已加载，F4 可选择音乐平台。");
        }

        void SceneReady(Scene scene, LoadSceneMode mode) { EnsureHost(); }

        void EnsureHost()
        {
            if (host != null) return;
            host = new GameObject("ChillMusicHub.Panel");
            host.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(host);
            host.AddComponent<HubPanel>();
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= SceneReady;
            if (host != null) Destroy(host);
        }
    }
}
