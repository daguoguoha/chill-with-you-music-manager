// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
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
    static string Root { get { return Path.GetDirectoryName(Paths.ExecutablePath); } }
    internal static BaseUnityPlugin Original;
    internal static GameObject Host;
    internal static Component Panel;
    internal static bool Graphical;
    internal static bool Finished;

    internal static void Trace(string message)
    {
        File.AppendAllText(Path.Combine(Root, "frames.log"), message + " frame=" + Time.frameCount + Environment.NewLine);
    }

    internal static void Mark(string name)
    {
        Trace(name);
        File.WriteAllText(Path.Combine(Root, "stage-" + name), "");
    }

    // Only test-authored failure codes go into the result. Engine exceptions stay in the local logs.
    sealed class CheckFailure : Exception { internal CheckFailure(string code) : base(code) {} }
    internal static void Require(bool ok, string code) { if (!ok) throw new CheckFailure(code); }
    internal static void Fail(Exception e)
    {
        Exception cause = e.GetBaseException();
        if (!(cause is CheckFailure)) Debug.LogException(cause);
        Finish(false, cause is CheckFailure ? cause.Message : "unexpected-exception");
    }

    internal static void Finish(bool passed, string detail)
    {
        if (Finished) return;
        Finished = true;
        File.WriteAllText(Path.Combine(Root, "lifecycle.txt"), (passed ? "PASS " : "FAIL ") + detail);
        Mark("result-written");
        Application.Quit(passed ? 0 : 1);
    }

    void Awake()
    {
        try {
            Mark("probe-awake");
            Graphical = File.Exists(Path.Combine(Root, "physical-f9"));
            Require(Application.companyName.TrimEnd('_') == "CmmUnit" &&
                Application.productName.TrimEnd('_') == "QQPanelTest", "player-identity");
            Original = Chainloader.PluginInfos[PluginId].Instance;
            Require(Original, "startup-plugin");
            Host = (GameObject)Original.GetType().GetField("host", Fields).GetValue(Original);
            Require(Host, "startup-host");
            Panel = Host.GetComponent("QqPanel");
            Require(Panel, "startup-panel");
            SceneManager.sceneLoaded += OnFirstScene;
            Mark("probe-ready");
        }
        catch (Exception e) { Fail(e); }
    }

    // The observer must survive even when the regression destroys the original BepInEx object.
    static void OnFirstScene(Scene scene, LoadSceneMode mode)
    {
        SceneManager.sceneLoaded -= OnFirstScene;
        try {
            Mark("scene-loaded");
            var observer = new GameObject("QQ lifecycle test observer");
            UnityEngine.Object.DontDestroyOnLoad(observer);
            observer.AddComponent<PanelLifecycleFrames>().StartFrame = Time.frameCount;
        }
        catch (Exception e) { Fail(e); }
    }
}

public sealed class PanelLifecycleFrames : MonoBehaviour
{
    internal int StartFrame;
    // Two long presses (open and closed), followed by two separate taps.
    static readonly int[] HoldFrames = { 24, 24, 1, 1 };
    static bool injectedDown;
    static int keyPolls, polledKey;
    int previousPolls, cycle, heldFrames;
    bool ready, wasDown, lastPhysical;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    FieldInfo visible, sampledDown;

    static bool TestFocus() { return true; }
    static short TestKeyState(int key)
    {
        polledKey = key;
        keyPolls++;
        return injectedDown ? unchecked((short)0x8000) : (short)0;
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
        PanelLifecycleProbe.Require(focusSites == 1 && keySites == 1, "input-adapter");
    }

    void CheckSurvivors()
    {
        var entry = Chainloader.PluginInfos[PanelLifecycleProbe.PluginId].Instance;
        var host = PanelLifecycleProbe.Host;
        var panel = PanelLifecycleProbe.Panel;
        PanelLifecycleProbe.Require(entry && ReferenceEquals(entry, PanelLifecycleProbe.Original), "plugin-replaced");
        PanelLifecycleProbe.Require(host && host.activeInHierarchy &&
            host == (GameObject)entry.GetType().GetField("host", PanelLifecycleProbe.Fields).GetValue(entry), "host-replaced");
        PanelLifecycleProbe.Require(panel && ((Behaviour)panel).isActiveAndEnabled &&
            panel == host.GetComponent("QqPanel"), "panel-replaced");
    }

    void Arm()
    {
        var panel = PanelLifecycleProbe.Panel;
        visible = panel.GetType().GetField("visible", PanelLifecycleProbe.Fields);
        sampledDown = panel.GetType().GetField("f9Down", PanelLifecycleProbe.Fields);
        PanelLifecycleProbe.Require(!(bool)visible.GetValue(panel) && !(bool)sampledDown.GetValue(panel), "initial-state");
        if (!PanelLifecycleProbe.Graphical) {
            var update = panel.GetType().GetMethod("Update", PanelLifecycleProbe.Fields);
            var adapter = new HarmonyMethod(typeof(PanelLifecycleFrames), "HeadlessInput");
            new Harmony("local.test.qqpanellifecycle.input").Patch(update, transpiler: adapter);
            injectedDown = true; // Production samples this on the next Update, before our LateUpdate.
        }
        ready = true;
        PanelLifecycleProbe.Mark("input-ready");
    }

    void CheckFrame()
    {
        var panel = PanelLifecycleProbe.Panel;
        bool down = (bool)sampledDown.GetValue(panel);
        if (PanelLifecycleProbe.Graphical) {
            // Losing focus clears the production latch and could masquerade as a key release.
            bool focused = Application.isFocused;
            PanelLifecycleProbe.Require(focused || (!wasDown && !down && !lastPhysical), "focus-lost");
            bool physical = focused && (GetAsyncKeyState(0x78) & 0x8000) != 0;
            // The key may change between production Update and this LateUpdate.
            if (physical == lastPhysical) PanelLifecycleProbe.Require(down == physical, "key-sample");
            lastPhysical = physical;
        } else {
            PanelLifecycleProbe.Require(keyPolls == previousPolls + 1, "poll-count");
            PanelLifecycleProbe.Require(polledKey == 0x78, "wrong-key");
            previousPolls = keyPolls;
            PanelLifecycleProbe.Require(down == injectedDown, "key-sample");
        }

        bool open = (bool)visible.GetValue(panel);
        // Before this press, even-numbered (zero-based) cycles start closed.
        bool initiallyOpen = cycle % 2 == 1;
        bool expected = down || wasDown ? !initiallyOpen : initiallyOpen;
        if (down != wasDown || open != expected)
            PanelLifecycleProbe.Trace("cycle=" + (cycle + 1) + " down=" + (down ? 1 : 0) +
                " open=" + (open ? 1 : 0) + " held=" + heldFrames);
        PanelLifecycleProbe.Require(open == expected, "visibility");
        if (down) {
            heldFrames++;
            if (heldFrames == HoldFrames[cycle]) PanelLifecycleProbe.Trace("hold-ready-" + (cycle + 1));
        } else if (wasDown) {
            PanelLifecycleProbe.Require(heldFrames >= HoldFrames[cycle], "short-hold");
            PanelLifecycleProbe.Mark("cycle-" + (++cycle));
            heldFrames = 0;
            if (cycle == HoldFrames.Length) {
                PanelLifecycleProbe.Finish(true, PanelLifecycleProbe.Graphical ? "physical-f9" : "simulated-f9");
                return;
            }
        }
        wasDown = down;
        if (!PanelLifecycleProbe.Graphical) injectedDown = heldFrames < HoldFrames[cycle];
    }

    void LateUpdate()
    {
        if (PanelLifecycleProbe.Finished || Time.frameCount - StartFrame < 8) return;
        try {
            CheckSurvivors();
            if (!ready) Arm();
            else CheckFrame();
        }
        catch (Exception e) { PanelLifecycleProbe.Fail(e); }
    }

    void OnGUI()
    {
        if (!PanelLifecycleProbe.Graphical || !ready || PanelLifecycleProbe.Finished) return;
        string action = !wasDown ? "Press and hold F9" : heldFrames < HoldFrames[cycle] ? "Keep holding F9" : "Release F9";
        GUI.Box(new Rect(8, 8, 300, 32), "QQ test " + (cycle + 1) + "/4 - " + action);
    }
}
