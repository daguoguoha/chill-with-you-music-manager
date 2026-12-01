// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

[BepInPlugin("local.test.qqpanellifecycle", "QQ panel lifecycle check", "1.0.0")]
[BepInDependency("local.chill.qqofficial")]
public sealed class PanelLifecycleProbe : BaseUnityPlugin
{
    internal const string PluginId = "local.chill.qqofficial";
    internal const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    internal static BaseUnityPlugin Original;
    internal static void Trace(string message)
    {
        File.AppendAllText(Path.Combine(Path.GetDirectoryName(Paths.ExecutablePath), "frames.log"), message + Environment.NewLine);
    }

    internal static void Finish(bool passed, string detail)
    {
        string line = (passed ? "PASS " : "FAIL ") + detail;
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Paths.ExecutablePath), "lifecycle.txt"), line);
        Application.Quit(passed ? 0 : 1);
    }

    void Awake()
    {
        try {
            Trace("Awake at frame " + Time.frameCount + ", active scene " + SceneManager.GetActiveScene().name);
            if (Application.companyName.TrimEnd('_') != "CmmUnit" || Application.productName.TrimEnd('_') != "QQPanelTest")
                throw new InvalidOperationException("Unexpected Unity player identity");
            Original = Chainloader.PluginInfos[PluginId].Instance;
            if (!Original || !(GameObject)Original.GetType().GetField("host", Fields).GetValue(Original))
                throw new InvalidOperationException("Production plugin did not create a host at startup");
            SceneManager.sceneLoaded += OnFirstScene;
        }
        catch (Exception e) { Finish(false, e.GetBaseException().Message); }
    }

    // The observer must survive even when the regression destroys the original BepInEx object.
    static void OnFirstScene(Scene scene, LoadSceneMode mode)
    {
        SceneManager.sceneLoaded -= OnFirstScene;
        Trace("Loaded " + scene.name + " at frame " + Time.frameCount);
        var observer = new GameObject("QQ lifecycle test observer");
        UnityEngine.Object.DontDestroyOnLoad(observer);
        var driver = observer.AddComponent<PanelLifecycleFrames>();
        driver.SceneName = scene.name;
        driver.StartFrame = Time.frameCount;
    }
}

public sealed class PanelLifecycleFrames : MonoBehaviour
{
    internal string SceneName;
    internal int StartFrame;
    static bool pressed;
    static int keyPolls;
    int step;
    GameObject host;
    Component panel;
    FieldInfo visible;

    static bool TestFocus() { return true; }
    static short TestKeyState(int key)
    {
        if (key != 0x78) throw new InvalidOperationException("Panel polled a key other than F9");
        keyPolls++;
        return pressed ? unchecked((short)0x8000) : (short)0;
    }

    // Supply raw input only. The real player loop runs production Update, including its key-edge logic.
    static IEnumerable<CodeInstruction> HeadlessInput(IEnumerable<CodeInstruction> instructions)
    {
        int focusSites = 0, keySites = 0;
        foreach (var instruction in instructions) {
            var method = instruction.operand as MethodInfo;
            if (method != null && method.DeclaringType == typeof(Application) && method.Name == "get_isFocused") {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(PanelLifecycleFrames), "TestFocus");
                focusSites++;
            } else if (method != null && method.DeclaringType.FullName == "ChillQQMusicPlaylist.QqPanel" && method.Name == "GetAsyncKeyState") {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(PanelLifecycleFrames), "TestKeyState");
                keySites++;
            }
            yield return instruction;
        }
        if (focusSites != 1 || keySites != 1) throw new InvalidOperationException("F9 input adapter does not match this build");
    }

    void LateUpdate()
    {
        if (Time.frameCount == StartFrame + 1) PanelLifecycleProbe.Trace("First scene is running");
        if (Time.frameCount - StartFrame < 8) return;
        try {
            var entry = Chainloader.PluginInfos[PanelLifecycleProbe.PluginId].Instance;
            if (!entry || !ReferenceEquals(entry, PanelLifecycleProbe.Original))
                throw new InvalidOperationException("Original plugin was destroyed or replaced after loading " + SceneName);
            var currentHost = (GameObject)entry.GetType().GetField("host", PanelLifecycleProbe.Fields).GetValue(entry);
            if (!currentHost || !currentHost.activeInHierarchy || (step != 0 && currentHost != host))
                throw new InvalidOperationException("Production panel host did not survive " + SceneName);
            if (step == 0) {
                host = currentHost;
                panel = host.GetComponent("QqPanel");
                if (!panel || !((Behaviour)panel).isActiveAndEnabled)
                    throw new InvalidOperationException("No live production QQ panel on the host");
                visible = panel.GetType().GetField("visible", PanelLifecycleProbe.Fields);
                var update = panel.GetType().GetMethod("Update", PanelLifecycleProbe.Fields);
                var adapter = new HarmonyMethod(typeof(PanelLifecycleFrames), "HeadlessInput");
                new Harmony("local.test.qqpanellifecycle.input").Patch(update, transpiler: adapter);
            }
            // Six late updates observe closed, open, held, released, closed, released states.
            bool expected = step >= 1 && step <= 3;
            if ((bool)visible.GetValue(panel) != expected)
                throw new InvalidOperationException("Unexpected panel visibility at F9 step " + step);
            if (step == 5) {
                if (keyPolls < 5) throw new InvalidOperationException("Production Update did not poll F9 each frame");
                PanelLifecycleProbe.Finish(true, "scene=" + SceneName + ", framesAfterLoad=" + (Time.frameCount - StartFrame) +
                    ", original plugin and host live, F9 open/hold/release/close, keyPolls=" + keyPolls);
                return;
            }
            pressed = step == 0 || step == 1 || step == 3;
            step++;
        }
        catch (Exception e) { PanelLifecycleProbe.Finish(false, e.GetBaseException().Message); }
    }
}
