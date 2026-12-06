// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using Bulbul;
using HarmonyLib;
using KanKikuchi.AudioManager;
using UnityEngine;
namespace ChillPlaybackSpeed
{
    [BepInPlugin("local.chill.playbackspeed", "播放倍速", "1.0.0")]
    [BepInProcess("Chill With You.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        static Plugin instance;
        MusicService service;
        MusicManager manager;
        Harmony harmony;
        SpeedRuntimeHost host;
        readonly SpeedController controller = new SpeedController();
        ConfigEntry<float> rate;
        ConfigEntry<bool> speedEnabled;
        bool visible, wasDown, failed;
        GUIStyle windowStyle, textStyle, captionStyle, buttonStyle, selectedStyle, presetText;
        Font interfaceFont;
        bool ownsFont;
        static readonly float[] presets = { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f };
        readonly List<Texture2D> surfaces = new List<Texture2D>();
        Rect rect = new Rect(550, 44, 500, 404);
        string hint = "适用于五个游戏内平台，QQ 音乐由网页控制。";
        AudioSource reportedSource;
        float reportedPitch;
        public bool MusicPanelOpen { get { return visible; } }

        public void SetMusicPanelOpen(bool open) { visible = open; }

        void Awake()
        {
            instance = this;
            gameObject.hideFlags = HideFlags.HideAndDontSave; DontDestroyOnLoad(gameObject);
            rate = Config.Bind("Speed", "Rate", 1f, new ConfigDescription("五个游戏内平台的音频倍速，0.5～2，步长 0.05；会随速度改变音调。", new AcceptableValueRange<float>(0.5f,2f)));
            speedEnabled = Config.Bind("Speed", "Enabled", true, "启用五个游戏内平台的音频倍速；不会改变游戏、角色语音或环境音速度。");
            rate.Value = SpeedController.Rate(rate.Value);
            var runtime = new GameObject("ChillPlaybackSpeed.Runtime"); runtime.hideFlags = HideFlags.HideAndDontSave; DontDestroyOnLoad(runtime);
            host = runtime.AddComponent<SpeedRuntimeHost>(); host.Owner = this;
            harmony = new Harmony("local.chill.playbackspeed");
            try
            {
                foreach (ConstructorInfo ctor in typeof(MusicService).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(Plugin), "Capture"));
                Logger.LogInfo("游戏内平台倍速已启用，按 F5 设置，0.5×～2×，默认 1×。倍速会改变音调。");
            }
            catch(Exception e) { failed = true; harmony.UnpatchSelf(); Logger.LogError("倍速未启用：" + e.GetType().Name); }
        }
        static void Capture(MusicService __instance) { if (instance != null) instance.service = __instance; }
        internal void Tick()
        {
            bool down = SpeedRuntimeHost.F5Down();
            if (down && !wasDown) SetMusicPanelOpen(!MusicPanelOpen);
            wasDown = down;
        }
        internal void ApplySpeed()
        {
            if (failed) return;
            try
            {
                var info = service == null ? null : service.PlayingMusic;
                AudioSource source = null;
                if (info != null && SpeedController.Supported(info.UUID) && info.AudioClip != null)
                {
                    if (manager == null) { var all = Resources.FindObjectsOfTypeAll<MusicManager>(); if (all.Length > 0) manager = all[0]; }
                    var player = manager == null ? null : manager.GetPlayer(info.AudioClip);
                    if (player != null && player.AudioSource != null && player.AudioSource.clip == info.AudioClip) source = player.AudioSource;
                }
                controller.Apply(source, info == null ? null : info.UUID, rate.Value, speedEnabled.Value);
                if (source != null && speedEnabled.Value && (source != reportedSource || Math.Abs(source.pitch-reportedPitch)>0.001f))
                { reportedSource=source; reportedPitch=source.pitch; Logger.LogInfo("音乐音源实际倍速：" + source.pitch.ToString("0.##",CultureInfo.InvariantCulture) + "×"); }
                hint = source == null ? "适用于五个游戏内平台，QQ 音乐由网页控制。" : speedEnabled.Value ? "当前音频 · " + DisplayRate() : "倍速已关闭，按原速度播放。";
            }
            catch(Exception e) { controller.Release(); failed = true; Logger.LogWarning("倍速暂不可用：" + e.GetType().Name); }
        }
        string DisplayRate() { return SpeedController.Rate(rate.Value).ToString("0.##", CultureInfo.InvariantCulture) + "×"; }
        Texture2D Surface(Color color) { var t = GameTheme.Surface(color,true); surfaces.Add(t); return t; }
        void EnsureUI()
        {
            if (textStyle != null) return;
            interfaceFont = GameTheme.InterfaceFont(out ownsFont);
            textStyle = new GUIStyle(); textStyle.font = interfaceFont; textStyle.fontSize = 27; textStyle.fontStyle = FontStyle.Normal;
            textStyle.alignment = TextAnchor.MiddleLeft; textStyle.normal.textColor = GameTheme.Ink;
            captionStyle = new GUIStyle(textStyle); captionStyle.fontSize = 15; captionStyle.normal.textColor = GameTheme.Muted;
            captionStyle.fontStyle = FontStyle.Normal; captionStyle.wordWrap = true;
            windowStyle = new GUIStyle(); windowStyle.normal.background = Surface(GameTheme.Window);
            buttonStyle = new GUIStyle(); buttonStyle.font = interfaceFont; buttonStyle.fontSize = 16;
            buttonStyle.alignment = TextAnchor.MiddleCenter; buttonStyle.border = new RectOffset(8, 8, 8, 8);
            buttonStyle.normal.textColor = buttonStyle.hover.textColor = buttonStyle.active.textColor = GameTheme.Ink;
            buttonStyle.normal.background = Surface(GameTheme.Button); buttonStyle.hover.background = Surface(GameTheme.Hover); buttonStyle.active.background = Surface(GameTheme.Selected);
            selectedStyle = new GUIStyle(buttonStyle); selectedStyle.normal.background = buttonStyle.active.background;
            presetText = new GUIStyle(captionStyle); presetText.alignment = TextAnchor.MiddleCenter; presetText.normal.textColor = GameTheme.Ink;
        }
        internal void Draw()
        {
            if (!visible) return;
            Matrix4x4 oldMatrix = GUI.matrix; int oldDepth = GUI.depth;
            try
            {
                float scale = Math.Max(0.35f, Math.Min(Screen.width/1600f,Screen.height/900f)); GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1)); GUI.depth = -100;
                EnsureUI(); rect.x = Mathf.Clamp(rect.x,0,Mathf.Max(0,Screen.width/scale-rect.width)); rect.y = Mathf.Clamp(rect.y,0,Mathf.Max(0,Screen.height/scale-rect.height));
                rect = GUI.Window(186050,rect,DrawWindow,"",GUIStyle.none);
            }
            finally { GUI.matrix = oldMatrix; GUI.depth = oldDepth; }
        }
        void SetRate(float value) { rate.Value = SpeedController.Rate(value); Config.Save(); ApplySpeed(); Logger.LogInfo("播放倍速已保存：" + DisplayRate()); }
        void DrawWindow(int id)
        {
            GameTheme.FindSprites();
            Rect background = new Rect(0, 0, rect.width, rect.height);
            if (!GameTheme.Draw(background, "t_ui_back", true)) GUI.Box(background, "", windowStyle);
            GUI.Label(new Rect(20,12,410,42),"播放倍速",textStyle);
            if (GameTheme.Action(new Rect(456,12,28,28),new GUIContent("×","收起 F5"),"t_ui_close","t_ui_close_active",buttonStyle,null,false)) SetMusicPanelOpen(false);
            GameTheme.Draw(new Rect(0,63,500,2),"t_ui_back_bar",false);
            GUI.Label(new Rect(20,79,300,36),"当前速度   "+DisplayRate(),textStyle);
            if(GUI.Button(new Rect(361,82,119,33),speedEnabled.Value?"倍速：开":"倍速：关",buttonStyle))
            { speedEnabled.Value=!speedEnabled.Value; Config.Save(); ApplySpeed(); }
            GUI.Label(new Rect(20,121,460,26),hint,captionStyle);
            for(int i=0;i<presets.Length;i++)
            {
                bool selected = Math.Abs(rate.Value-presets[i])<0.001f;
                Rect option = new Rect(20+(i%4)*117,162+(i/4)*44,107,36);
                GUIContent label = new GUIContent(presets[i].ToString("0.##",CultureInfo.InvariantCulture)+"×");
                string sprite = selected ? "t_ui_letterbutton_active" : "t_ui_letterbutton";
                if(GameTheme.Action(option,label,sprite,"t_ui_letterbutton_active",selected?selectedStyle:buttonStyle,presetText,true)) SetRate(presets[i]);
            }
            if(GUI.Button(new Rect(20,262,107,36),"− 0.05",buttonStyle)) SetRate(rate.Value-0.05f);
            if(GUI.Button(new Rect(137,262,107,36),"+ 0.05",buttonStyle)) SetRate(rate.Value+0.05f);
            if(GUI.Button(new Rect(254,262,107,36),"恢复 1×",buttonStyle)) SetRate(1);
            GameTheme.Draw(new Rect(0,318,500,2),"t_ui_back_bar",false);
            GUI.Label(new Rect(20,329,460,61),"音调随倍速改变。切歌和重启后保留设置。",captionStyle);
            GUI.DragWindow(new Rect(0,0,449,63));
        }
        void OnDestroy()
        {
            controller.Release(); if(harmony!=null) harmony.UnpatchSelf();
            if(instance==this) instance=null; if(host!=null) Destroy(host.gameObject);
            foreach(var texture in surfaces) if(texture!=null) Destroy(texture);
            if (ownsFont && interfaceFont != null) Destroy(interfaceFont);
        }
    }
    public sealed class SpeedRuntimeHost : MonoBehaviour
    {
        internal Plugin Owner;
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle,out uint id);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        internal static bool F5Down()
        {
            uint id; GetWindowThreadProcessId(GetForegroundWindow(),out id); if(id!=GetCurrentProcessId()) return false;
            foreach(int modifier in new[]{0x10,0x11,0x12,0x5B,0x5C}) if((GetAsyncKeyState(modifier)&0x8000)!=0) return false;
            try { if(Input.GetKey(KeyCode.F5) || Input.GetKeyDown(KeyCode.F5)) return true; }catch(InvalidOperationException){}
            return (GetAsyncKeyState(0x74)&0x8000)!=0;
        }
        void Update() { if(Owner!=null) Owner.Tick(); }
        void LateUpdate() { if(Owner!=null) Owner.ApplySpeed(); }
        void OnGUI() { if(Owner!=null) Owner.Draw(); }
    }
}
