// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;

namespace ChillMusicHub
{
    internal sealed class Platform
    {
        internal readonly string Name, Shortcut;
        readonly string guid;
        BaseUnityPlugin instance;
        Func<bool> getOpen;
        Action<bool> setOpen;
        internal bool WasOpen;

        internal Platform(string suffix, string name, string shortcut)
        {
            guid = "local.chill." + suffix;
            Name = name;
            Shortcut = shortcut;
        }

        internal string StateText { get { return Available ? Shortcut : instance == null ? "未启用" : "需更新插件"; } }
        internal bool Available { get { return instance != null && getOpen != null && setOpen != null; } }
        internal bool Open { get { return Available && getOpen(); } }
        internal void SetOpen(bool value) { if (Available && getOpen() != value) setOpen(value); }

        internal void Refresh()
        {
            PluginInfo entry;
            BaseUnityPlugin current = Chainloader.PluginInfos.TryGetValue(guid, out entry) ? entry.Instance : null;
            if (ReferenceEquals(instance, current)) return;
            instance = current;
            getOpen = null;
            setOpen = null;
            WasOpen = false;
            if (instance == null) return;
            Type type = instance.GetType();
            PropertyInfo property = type.GetProperty("MusicPanelOpen");
            MethodInfo getter = property == null ? null : property.GetGetMethod();
            MethodInfo setter = type.GetMethod("SetMusicPanelOpen", new[] { typeof(bool) });
            if (getter == null || getter.ReturnType != typeof(bool) || setter == null || setter.ReturnType != typeof(void)) return;
            getOpen = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), instance, getter);
            setOpen = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), instance, setter);
        }
    }
}
