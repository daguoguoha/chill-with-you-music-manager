// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using UnityEngine;

public static class PanelLifecycleBootstrap
{
    // Exercise the normal BepInEx Application entry point during Unity's early startup.
    // This is the only managed startup callback registered in the isolated player.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Initialize() { GC.KeepAlive(Application.isBatchMode); }
}
